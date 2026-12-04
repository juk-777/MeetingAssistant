using System.Text;
using MeetingAssistant.Domain.Meetings;

namespace MeetingAssistant.Application.Meetings.Interview;

/// <summary>
/// Быстрые подсказки собеседования одной встречи: поводы приходят от записи, ответ модели идёт потоком в панель окна
/// и в журнал роли (<c>docs/specs/2026-12-04-interview-in-window.md</c>).
/// </summary>
/// <remarks>
/// Входы зовут поток записи, наблюдатель экрана и окно; ни один не ждёт модели: подсказка и описание экрана идут
/// своими задачами. Новый повод обрывает недописанную подсказку. Описание экрана идёт отдельно от подсказки и ею
/// не обрывается; смена во время описания ждёт, после текущего описывается последняя.
/// </remarks>
public sealed class InterviewHints : IDisposable
{
    private const int MinWords = 3;
    private const int ContextLines = 30;
    private const string AnswerEndReason = "конец ответа";
    private const string MarkReason = "оцени";
    private const string ScreenTaskReason = "задача на экране";
    private const string Interrupted = " … (прервано)";
    private const int ErrorLength = 200;
    private const string ScreenPrompt = "Снимок экрана встречи.";

    private static readonly string[] InterviewerHintStarts = ["верно", "Верно", "неполно", "Неполно", "ошибка", "Ошибка"];

    private readonly Lock _gate = new();
    private readonly List<Utterance> _utterances = [];
    private readonly InterviewSettings _settings;
    private readonly IHintModel _model;
    private readonly IHintPanel _panel;
    private readonly IInterviewJournal _journal;
    private readonly IHintNotifier _notifier;
    private readonly string _rules;
    private readonly CancellationTokenSource _screenStop = new();

    private Answer? _answer;
    private int _answerFrom;
    private bool _stopped;
    private bool _describing;
    private (TimeSpan At, string ImagePath)? _pendingScreen;
    private (string Stamp, string Body)? _lastScreen;
    private string _lastTask = string.Empty;
    private Task _description = Task.CompletedTask;

    public InterviewHints(
        InterviewSettings settings,
        IHintModel model,
        IHintPanel panel,
        IInterviewJournal journal,
        IHintNotifier notifier)
    {
        _settings = settings;
        _model = model;
        _panel = panel;
        _journal = journal;
        _notifier = notifier;
        _rules = InterviewRules.For(settings);
    }

    private string NoAnswer => _settings.Role == InterviewRole.Candidate ? "(нет ответа)" : "(нет подсказки)";

    /// <summary>
    /// Реплика встречи; у кандидата реплика «Собеседников» от <see cref="MinWords"/> слов - повод для подсказки.
    /// </summary>
    public void OnUtterance(Utterance utterance)
    {
        lock (_gate)
        {
            _utterances.Add(utterance);

            if (_stopped || _settings.Role != InterviewRole.Candidate || utterance.Channel != Channel.Others)
            {
                return;
            }

            if (utterance.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length < MinWords)
            {
                return;
            }

            StartAnswer(UtteranceLine.Stamp(utterance.Span.Start), utterance.Text, CandidatePrompt(utterance.Text), null);
        }
    }

    /// <summary>
    /// Конец ответа кандидата по номеру последней реплики ответа; повод только у интервьюера.
    /// </summary>
    public void OnAnswerEnded(int utteranceNumber)
    {
        lock (_gate)
        {
            if (!_stopped && _settings.Role == InterviewRole.Interviewer)
            {
                Evaluate(AnswerEndReason, utteranceNumber);
            }
        }
    }

    /// <summary>
    /// «Оцени» из чата сессии: оценка ответа по последнюю реплику; повод только у интервьюера.
    /// </summary>
    public void OnMark()
    {
        lock (_gate)
        {
            if (!_stopped && _settings.Role == InterviewRole.Interviewer)
            {
                Evaluate(MarkReason, _utterances.Count > 0 ? _utterances[^1].Number : 0);
            }
        }
    }

    /// <summary>
    /// Смена экрана, записанная в каталог встречи.
    /// </summary>
    /// <param name="at">Время смены от начала встречи.</param>
    /// <param name="imagePath">PNG снимка.</param>
    public void OnScreen(TimeSpan at, string imagePath)
    {
        lock (_gate)
        {
            if (_stopped)
            {
                return;
            }

            if (_describing)
            {
                _pendingScreen = (at, imagePath);
                return;
            }

            _describing = true;
            _description = Task.Run(() => Describe(at, imagePath));
        }
    }

    /// <summary>
    /// Конец записи: новых поводов и описаний нет, начатые дописываются.
    /// </summary>
    public void OnStopped()
    {
        lock (_gate)
        {
            _stopped = true;
            _pendingScreen = null;
        }
    }

    /// <summary>
    /// Окно закрывается: подсказка и описание обрываются; задача кончается, когда оборванное записано в журнал.
    /// </summary>
    public Task Interrupt()
    {
        Task answer;
        Task description;

        lock (_gate)
        {
            _stopped = true;
            _pendingScreen = null;
            _answer?.Interrupt();
            answer = _answer?.Done ?? Task.CompletedTask;
            description = _description;
        }

        _screenStop.Cancel();
        return Task.WhenAll(answer, description);
    }

    /// <summary>
    /// После <see cref="Interrupt"/> и его задачи.
    /// </summary>
    public void Dispose() => _screenStop.Dispose();

    private void Evaluate(string reason, int upto)
    {
        List<Utterance> answer = [.. _utterances.Where(line => line.Channel == Channel.Others && line.Number > _answerFrom && line.Number <= upto)];

        if (answer.Count == 0)
        {
            _ = _panel.Open($"({reason}: нового ответа кандидата нет)");
            return;
        }

        StartAnswer(UtteranceLine.Stamp(answer[^1].Span.Start), reason, InterviewerPrompt(upto, answer), upto);
    }

    private string CandidatePrompt(string? question)
    {
        var prompt = new StringBuilder("Последние реплики встречи:\n");
        AppendLines(prompt, _utterances.Count);
        AppendScreen(prompt);
        prompt.Append('\n');
        prompt.Append(question is null ? "Повод: на экране новая задача.\n" : $"Последняя реплика интервьюера: {question}\n");
        return prompt.ToString();
    }

    private string InterviewerPrompt(int upto, List<Utterance> answer)
    {
        var prompt = new StringBuilder("Последние реплики встречи:\n");
        AppendLines(prompt, _utterances.Count(line => line.Number <= upto));
        AppendScreen(prompt);
        prompt.Append("\nОтвет кандидата:\n");

        foreach (Utterance line in answer)
        {
            prompt.Append(line.Text).Append('\n');
        }

        return prompt.ToString();
    }

    // Реплики идут в порядке номеров, поэтому первые count - это реплики до границы.
    private void AppendLines(StringBuilder prompt, int count)
    {
        foreach (Utterance line in _utterances.Take(count).TakeLast(ContextLines))
        {
            prompt.Append(UtteranceLine.Format(line)).Append('\n');
        }
    }

    private void AppendScreen(StringBuilder prompt)
    {
        if (_lastScreen is { } screen)
        {
            prompt.Append("\nЭкран встречи (описание снимка на ").Append(screen.Stamp).Append("):\n").Append(screen.Body).Append('\n');
        }
    }

    private void StartAnswer(string stamp, string reason, string prompt, int? upto)
    {
        Answer? previous = _answer;
        previous?.Interrupt();
        var answer = new Answer(stamp, reason, upto, _panel.Open($"▶ {stamp} {reason}"));
        _answer = answer;
        answer.Done = Task.Run(() => Run(answer, new HintRequest(_settings.Model, _rules, prompt), previous?.Done ?? Task.CompletedTask));
    }

    private async Task Run(Answer answer, HintRequest request, Task previous)
    {
        var text = new StringBuilder();
        string? failure = null;
        bool notified = false;

        try
        {
            await foreach (string delta in _model.Stream(request, answer.Cancellation.Token))
            {
                if (answer.IsInterrupted)
                {
                    break;
                }

                text.Append(delta);
                answer.Block.Append(delta);

                if (!notified && delta.Contains('\n', StringComparison.Ordinal))
                {
                    notified = true;
                    Notify(FirstLine(text.ToString()));
                }
            }
        }
        catch (OperationCanceledException) when (answer.IsInterrupted)
        {
            // Оборвана новым поводом или закрытием окна.
        }
#pragma warning disable CA1031 // граница вызова модели: любой отказ - строкой в панели и журнале, а не падением записи
        catch (Exception exception)
#pragma warning restore CA1031
        {
            failure = exception.Message;
        }

        bool finished = answer.TryFinish();
        string body = text.ToString();
        bool failed = failure is not null || body.Length == 0;

        // Начало следующего ответа сдвигается сразу, а не после журнала: «оцени» в это время не должно получить
        // уже оценённые строки.
        if (finished && !failed && answer.Upto is { } upto)
        {
            lock (_gate)
            {
                _answerFrom = Math.Max(_answerFrom, upto);
            }
        }

        if (!finished)
        {
            answer.Block.Append(Interrupted);
            body += Interrupted;
        }
        else if (failed)
        {
            body = $"(модель не ответила: {Shorten(failure ?? string.Empty)})";
            answer.Block.Append(body);
        }
        else
        {
            if (!notified)
            {
                Notify(FirstLine(body));
            }

            if (!IsHint(FirstLine(body)))
            {
                body = NoAnswer;
            }
        }

        // Журнал - в порядке поводов: оборванная прошлая подсказка записывается раньше этой. Ждём её конца, а не
        // успеха: её отказ - её строка в панели.
        await Task.WhenAny(previous);
        await WriteJournal(answer, body);
    }

    // Отказ журнала (файл занят, диск) - строкой в панели: подсказки идут дальше, следующая запись пробует снова.
    private async Task WriteJournal(Answer answer, string body)
    {
        try
        {
            await _journal.Append(answer.Stamp, answer.Reason, body, CancellationToken.None);
        }
#pragma warning disable CA1031 // граница записи журнала: отказ не останавливает подсказки и закрытие окна
        catch (Exception exception)
#pragma warning restore CA1031
        {
            _ = _panel.Open($"(журнал подсказок не записался: {Shorten(exception.Message)})");
        }
    }

    private async Task Describe(TimeSpan at, string imagePath)
    {
        while (true)
        {
            string stamp = UtteranceLine.Stamp(at);
            var text = new StringBuilder();
            string? failure = null;

            try
            {
                await foreach (string delta in _model.Stream(new HintRequest(_settings.ScreenModel, InterviewRules.Screen, ScreenPrompt, imagePath), _screenStop.Token))
                {
                    text.Append(delta);
                }
            }
            catch (OperationCanceledException) when (_screenStop.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // граница вызова модели: отказ - строкой в панели
            catch (Exception exception)
#pragma warning restore CA1031
            {
                failure = exception.Message;
            }

            string body = text.ToString().Trim();

            lock (_gate)
            {
                if (failure is not null || body.Length == 0)
                {
                    _ = _panel.Open($"(экран {stamp}: модель не ответила: {Shorten(failure ?? string.Empty)})");
                }
                else
                {
                    if (body != "-")
                    {
                        _lastScreen = (stamp, body);
                    }

                    _ = _panel.Open($"▷ экран {stamp}: описание обновлено");
                    StartScreenTask();
                }

                if (_pendingScreen is not { } next || _stopped)
                {
                    _describing = false;
                    return;
                }

                (at, imagePath) = next;
                _pendingScreen = null;
            }
        }
    }

    // Новая задача на экране - повод подсказки кандидату; та же задача на следующем снимке - нет.
    private void StartScreenTask()
    {
        if (_stopped || _settings.Role != InterviewRole.Candidate || _lastScreen is not { } screen)
        {
            return;
        }

        string task = ScreenTask(screen.Body);

        if (task.Length == 0 || task == _lastTask)
        {
            return;
        }

        _lastTask = task;
        StartAnswer(screen.Stamp, ScreenTaskReason, CandidatePrompt(null), null);
    }

    /// <summary>
    /// Раздел «Задача:» описания экрана без пробелов и переводов строк: та же задача на соседних снимках
    /// переписывается с разными пустыми строками, и это не новая задача.
    /// </summary>
    public static string ScreenTask(string description)
    {
        var task = new StringBuilder();
        bool inside = false;

        foreach (string line in description.Split('\n'))
        {
            if (line.StartsWith("Код:", StringComparison.Ordinal) || line.StartsWith("Схема:", StringComparison.Ordinal))
            {
                inside = false;
            }

            if (line.StartsWith("Задача:", StringComparison.Ordinal))
            {
                inside = true;
            }

            if (inside)
            {
                task.Append(line);
            }
        }

        return string.Concat(task.ToString().Where(symbol => !char.IsWhiteSpace(symbol)));
    }

    // «-» - модель решила, что отвечать не на что; у интервьюера первая строка не по образцу - пояснение модели,
    // почему она не подсказывает, а не подсказка.
    private bool IsHint(string firstLine) =>
        firstLine.Length > 0
        && firstLine != "-"
        && (_settings.Role != InterviewRole.Interviewer
            || InterviewerHintStarts.Any(start => firstLine.StartsWith(start, StringComparison.Ordinal)));

    // Включены ли уведомления у встречи, решает уведомитель: переключатель окна - отметка в каталоге встречи, её можно
    // поставить и снять по ходу встречи.
    private void Notify(string firstLine)
    {
        if (IsHint(firstLine))
        {
            _notifier.Notify(firstLine);
        }
    }

    private static string FirstLine(string text)
    {
        int end = text.IndexOf('\n', StringComparison.Ordinal);
        return end < 0 ? text : text[..end];
    }

    private static string Shorten(string error)
    {
        string line = error.ReplaceLineEndings(" ");
        return line.Length <= ErrorLength ? line : line[..ErrorLength];
    }

    private sealed class Answer(string stamp, string reason, int? upto, IHintBlock block)
    {
        private const int Running = 0;
        private const int Finished = 1;
        private const int Stopped = 2;

        private int _state;

        public string Stamp { get; } = stamp;

        public string Reason { get; } = reason;

        /// <summary>
        /// Номер последней реплики оценённого ответа (интервьюер): дописанная подсказка сдвигает до него начало
        /// следующего ответа.
        /// </summary>
        public int? Upto { get; } = upto;

        public IHintBlock Block { get; } = block;

        public CancellationTokenSource Cancellation { get; } = new();

        public Task Done { get; set; } = Task.CompletedTask;

        public bool IsInterrupted => Volatile.Read(ref _state) == Stopped;

        public void Interrupt()
        {
            if (Interlocked.CompareExchange(ref _state, Stopped, Running) == Running)
            {
                Cancellation.Cancel();
            }
        }

        public bool TryFinish() => Interlocked.CompareExchange(ref _state, Finished, Running) == Running;
    }
}
