using MeetingAssistant.Application.Meetings.Interview;
using MeetingAssistant.Application.Meetings.Screen;
using MeetingAssistant.Domain.Meetings;
using MeetingAssistant.Infrastructure.Storage;
using MeetingAssistant.SharedKernel;

namespace MeetingAssistant.Desktop.Recording;

/// <summary>
/// Подсказки собеседования текущей записи окна: поводы из записи идут им, пока они есть.
/// </summary>
internal sealed class CurrentHints
{
    private InterviewHints? _hints;
    private string? _meetingDirectory;

    public InterviewHints? Hints => Volatile.Read(ref _hints);

    public string? MeetingDirectory => Volatile.Read(ref _meetingDirectory);

    public void Use(InterviewHints hints, string meetingDirectory)
    {
        Volatile.Write(ref _meetingDirectory, meetingDirectory);
        Volatile.Write(ref _hints, hints);
    }
}

/// <summary>
/// Реплика встречи - подсказкам.
/// </summary>
internal sealed class HintUtterance(CurrentHints current) : IDomainEventSubscriber<UtteranceRecorded>
{
    public Task Handle(UtteranceRecorded domainEvent, CancellationToken cancellationToken)
    {
        current.Hints?.OnUtterance(domainEvent.Utterance);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Конец ответа кандидата - подсказкам.
/// </summary>
internal sealed class HintAnswerEnd(CurrentHints current) : IDomainEventSubscriber<AnswerEnded>
{
    public Task Handle(AnswerEnded domainEvent, CancellationToken cancellationToken)
    {
        current.Hints?.OnAnswerEnded(domainEvent.UtteranceNumber);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Конец записи - подсказкам: новых поводов больше нет.
/// </summary>
internal sealed class HintStop(CurrentHints current) : IDomainEventSubscriber<MeetingStopped>
{
    public Task Handle(MeetingStopped domainEvent, CancellationToken cancellationToken)
    {
        current.Hints?.OnStopped();
        return Task.CompletedTask;
    }
}

/// <summary>
/// Смена экрана, записанная в каталог встречи, - подсказкам на описание.
/// </summary>
internal sealed class HintScreenWriter(IScreenWriter inner, CurrentHints current) : IScreenWriter
{
    public async Task Write(ScreenFrame frame, TimeSpan at, CancellationToken cancellationToken)
    {
        await inner.Write(frame, at, cancellationToken);

        if (current.Hints is { } hints && current.MeetingDirectory is { } directory)
        {
            hints.OnScreen(at, ScreenImages.Path(directory, at));
        }
    }
}

/// <summary>
/// «Оцени» из чата сессии: строки <c>marks.log</c> каталога встречи (пишет <c>meeting-mark</c>). Это единственный
/// повод подсказок из файла: его пишет другой процесс.
/// </summary>
internal static class MarksLog
{
    public const string FileName = "marks.log";

    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// Следит за файлом до отмены: новые строки с прошлой проверки - один повод. Строки до начала слежения поводами
    /// не бывают.
    /// </summary>
    public static async Task Watch(string meetingDirectory, Action onMark, TimeSpan interval, CancellationToken cancellationToken)
    {
        string path = Path.Combine(meetingDirectory, FileName);
        int? seen = Count(path);
        using var timer = new PeriodicTimer(interval);

        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                if (Count(path) is not { } count)
                {
                    continue;
                }

                if (seen is { } before && count > before)
                {
                    onMark();
                }

                seen = count;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Окно закрыто.
        }
    }

    // Не прочитался (дописывается прямо сейчас) - null: следующая проверка его увидит.
    private static int? Count(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllLines(path).Length : 0;
        }
        catch (IOException)
        {
            return null;
        }
    }
}
