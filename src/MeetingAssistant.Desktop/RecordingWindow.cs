using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using MeetingAssistant.Application.Meetings.Interview;
using MeetingAssistant.Desktop.Form;
using MeetingAssistant.Desktop.Recording;
using MeetingAssistant.Desktop.Views;
using MeetingAssistant.Infrastructure.Audio;
using MeetingAssistant.Infrastructure.Hints;
using MeetingAssistant.SharedKernel;

namespace MeetingAssistant.Desktop;

/// <summary>
/// Окно записи: форма старта (<see cref="FormView"/>), затем ход записи и итог (<see cref="RecordingView"/>). Состояние
/// формы — в <see cref="RecordingForm"/>, запись — в <see cref="RecordingSession"/>; окно связывает их с видами.
/// </summary>
internal sealed class RecordingWindow : Window
{
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(100);
    private const double RecordingHeight = 700;
    private const double MinRecordingHeight = 480;
    private static readonly TimeSpan HintsCloseLimit = TimeSpan.FromSeconds(5);

    private readonly WindowArguments _arguments;
    private readonly string? _argumentsError;
    private readonly WindowSettingsFile _settings = WindowSettingsFile.ForUser();
    private readonly TextBlock _loading = Ui.Caption("Загрузка настроек…", Ui.Text);

    private RecordingSession? _session;
    private RecordingForm? _form;
    private FormView? _formView;
    private RecordingView? _recordingView;
    private CancellationTokenSource? _recording;
    private Task? _recordingTask;
    private bool _closingAfterStop;
    private bool _recordingFinished;
    private bool _hintsInterrupted;

    /// <summary>
    /// «Новая встреча» открыла следующее окно: цепочка окон продолжается, отметка закрытия не ставится.
    /// </summary>
    private bool _handedOver;

    public RecordingWindow(WindowArguments arguments, string? argumentsError)
    {
        _arguments = arguments;
        _argumentsError = argumentsError;
        Title = "Запись встречи";
        Width = 540;
        MinWidth = 440;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Ui.Background;
        Content = new Border { Padding = new Thickness(20), Child = _loading };

        Opened += async (_, _) => await Guarded(Prepare);
        Closing += OnClosing;
    }

    /// <summary>
    /// Исключение обработчика окна — текстом в окне, а не падением: оконная программа Windows исчезла бы без следа, а
    /// <c>meeting-start</c> ждал бы встречу до срока.
    /// </summary>
    private async Task Guarded(Func<Task> handler)
    {
        try
        {
            await handler();
        }
#pragma warning disable CA1031 // граница обработчика окна: любой отказ показывается человеку
        catch (Exception exception)
#pragma warning restore CA1031
        {
            ShowProblem($"Сбой: {exception.Message}");
        }
    }

    private void ShowProblem(string text)
    {
        if (_formView is not null)
        {
            _formView.SetStatus("Ошибка", Ui.Red);
            _formView.SetProblem(text);
        }
        else
        {
            _loading.Text = text;
            _loading.Foreground = Ui.Red;
        }
    }

    private async Task Prepare()
    {
        Result<RecordingSession> built = await Task.Run(RecordingSession.Build);

        if (built.IsFailure)
        {
            ShowProblem(Describe(built.Error));
            return;
        }

        _session = built.Value;
        RecordingSession session = _session;
        Result<AudioDeviceList> devices = await Task.Run(session.Devices);
        _form = new RecordingForm(_arguments, _settings.Read(), devices.IsSuccess ? devices.Value : new AudioDeviceList([], []));
        _formView = new FormView(
            _form,
            devices.IsFailure ? Describe(devices.Error) : null,
            _argumentsError,
            Ui.ThemeButton(SwitchTheme),
            Screens.ScreenCount,
            OperatingSystem.IsWindows());
        _formView.Changed += (_, _) => Refresh();
        // Поля собеседования растят окно вниз: окно сдвигается обратно в рабочую область экрана, если помещается.
        _formView.ModeList.SelectionChanged += (_, _) => PlaceAfterLayout(center: false);
        _formView.Start.Click += async (_, _) => await Guarded(Start);
        _formView.SetStatus("Загрузка модели распознавания…", Ui.Muted);
        Content = _formView;
        PlaceAfterLayout(center: true);

        if (OperatingSystem.IsWindows() && _form.ClaudeWsl is null)
        {
            _ = FindWslClaude(_formView);
        }

        try
        {
            await session.LoadModel();
            _form.Ready = true;
            _formView.SetStatus("Готово к записи", Ui.Green);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            _formView.SetStatus("Модель не загрузилась", Ui.Red);
            _formView.SetProblem(exception.Message);
        }

        Refresh();
    }

    /// <summary>
    /// Тема переключается сразу и запоминается: следующее окно откроется в ней же.
    /// </summary>
    private void SwitchTheme(bool dark)
    {
        if (Avalonia.Application.Current is WindowApp app)
        {
            app.ApplyTheme(dark);
        }

        if (_form is not null)
        {
            // Тема — и в форму: «Начать запись» записывает настройки формы целиком.
            _form.Dark = dark;
        }

        try
        {
            _settings.RememberTheme(dark);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Тема — удобство: не запомнилась, так не запомнилась.
        }
    }

    /// <summary>
    /// После раскладки нового содержимого: форма — по центру рабочей области экрана (центр при открытии считался по
    /// окну с одной строкой загрузки); ход записи — там, куда человек отодвинул окно, но целиком в рабочей области.
    /// </summary>
    private void PlaceAfterLayout(bool center) => Dispatcher.UIThread.Post(
        () =>
        {
            if (Screens.ScreenFromWindow(this) is not { } screen)
            {
                return;
            }

            PixelRect area = screen.WorkingArea;
            PixelSize size = PixelSize.FromSize(FrameSize ?? Bounds.Size, DesktopScaling);
            Position = center
                ? new PixelPoint(area.X + Math.Max(0, (area.Width - size.Width) / 2), area.Y + Math.Max(0, (area.Height - size.Height) / 2))
                : new PixelPoint(
                    Math.Clamp(Position.X, area.X, Math.Max(area.X, area.Right - size.Width)),
                    Math.Clamp(Position.Y, area.Y, Math.Max(area.Y, area.Bottom - size.Height)));
        },
        DispatcherPriority.Loaded);

    /// <summary>
    /// Высота окна хода записи: не ниже обычной, но не выше рабочей области экрана — иначе кнопка остановки уходит
    /// под панель задач.
    /// </summary>
    private double RecordingWindowHeight()
    {
        double height = Math.Max(Bounds.Height, RecordingHeight);

        if (Screens.ScreenFromWindow(this) is not { } screen)
        {
            return height;
        }

        double frame = FrameSize is { } outer ? outer.Height - Bounds.Height : 0;
        double available = screen.WorkingArea.Height / DesktopScaling - frame;
        return Math.Min(height, Math.Max(MinRecordingHeight, available));
    }

    private void Refresh() => _formView?.SetCanStart(_form?.CanStart == true && _session?.DevicesHeld != true);

    // claude в WSL не передан ключом окна и не запомнен: ищется рядом с загрузкой модели, не задерживая её.
    private static async Task FindWslClaude(FormView view)
    {
        view.SearchingWsl();
        view.ShowWsl(await WslClaudeLookup.Find());
    }

    private async Task Start()
    {
        if (_session is null || _form is null || _formView is null || !_form.CanStart)
        {
            return;
        }

        _formView.SetCanStart(false);
        _formView.SetStatus("Открываю устройства…", Ui.Muted);
        _formView.SetProblem(string.Empty);

        try
        {
            _settings.Write(_form.Remembered);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Как и при чтении: настройки окна не стоят отказа в записи.
        }

        HintPanelView? hints = _form.Mode is { } mode
            ? new HintPanelView(mode == InterviewRole.Candidate ? "Подсказки кандидату" : "Подсказки интервьюеру")
            : null;
        Result<StartedRecording> started = await _session.Start(_form, hints, CancellationToken.None);

        if (started.IsFailure)
        {
            _formView.SetStatus("Запись не началась", Ui.Red);
            _formView.SetProblem(_session.DevicesHeld
                ? $"{Describe(started.Error)}\nУстройства уже открыты: закройте окно и откройте его снова."
                : Describe(started.Error));
            Refresh();
            return;
        }

        ShowRecording(_session, started.Value, hints);
    }

    private void ShowRecording(RecordingSession session, StartedRecording started, HintPanelView? hints)
    {
        // Ход записи — выше формы: место отдаётся транскрипту, его высоту человек может менять.
        SizeToContent = SizeToContent.Manual;
        Height = RecordingWindowHeight();
        MinHeight = MinRecordingHeight;
        var view = new RecordingView(started.Directory, started.Microphone, started.SystemSound, started.Warning, Ui.ThemeButton(SwitchTheme), hints);
        _recordingView = view;
        Content = view;
        PlaceAfterLayout(center: false);

        var clock = Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = ProgressInterval };
        void ShowProgress() => view.Update(clock.Elapsed, session.Progress.Take());
        timer.Tick += (_, _) => ShowProgress();
        timer.Start();

        view.Pause.Click += (_, _) =>
        {
            started.Pause.Paused = !started.Pause.Paused;
            view.ShowPaused(started.Pause.Paused);
        };

        view.Microphone.Click += (_, _) =>
        {
            started.Pause.MicrophoneOff = !started.Pause.MicrophoneOff;
            view.ShowMicrophoneOff(started.Pause.MicrophoneOff);
        };

        var recording = new CancellationTokenSource();
        _recording = recording;
        view.Stop.Click += (_, _) =>
        {
            view.ShowStopping("Останавливаю: дописываю последние фразы…");
            recording.Cancel();
        };

        _recordingTask = Record(session, started, view, timer, ShowProgress, recording.Token);
    }

    private async Task Record(
        RecordingSession session,
        StartedRecording started,
        RecordingView view,
        DispatcherTimer timer,
        Action showProgress,
        CancellationToken stopping)
    {
        Result result;
        string summary;

        try
        {
            (result, summary) = await Task.Run(() => session.Record(started.Source, started.Screen, stopping), CancellationToken.None);
        }
#pragma warning disable CA1031 // граница записи в окне: сбой — текстом, а окно должно закрываться
        catch (Exception exception)
#pragma warning restore CA1031
        {
            (result, summary) = (Result.Failure(new Error("Recording.Failed", exception.Message)), string.Empty);
        }
        finally
        {
            _recordingFinished = true;
            timer.Stop();
        }

        if (_closingAfterStop)
        {
            Close();
            return;
        }

        // Фразы, дописанные при остановке после последнего тика, — в окно до итога: число фраз сходится с итогом.
        showProgress();
        view.ShowFinished(summary, result.IsSuccess ? null : Describe(result.Error));

        if (_form is not null)
        {
            WindowArguments arguments = _form.Next();
            view.Next.Click += (_, _) => OpenNext(arguments);
        }
    }

    /// <summary>
    /// Следующая встреча — новым процессом окна с той же формой: запись этого процесса закончена, а состояние встречи
    /// (текущая встреча, итог, распознаватель) у приложения на процесс одно.
    /// </summary>
    private void OpenNext(WindowArguments arguments)
    {
        if (Environment.ProcessPath is not { } program)
        {
            _recordingView?.ShowProblem("Не найден путь программы окна: откройте окно записи заново.");
            return;
        }

        var start = new ProcessStartInfo(program) { UseShellExecute = false };

        foreach (string argument in arguments.Format())
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            using Process? opened = Process.Start(start);
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            // Программу окна заменили или удалили (переустановка), пока окно было открыто.
            _recordingView?.ShowProblem($"Новое окно не открылось: {exception.Message}");
            return;
        }

        _handedOver = true;
        Close();
    }

    /// <summary>
    /// Закрытие во время записи — та же остановка, что «Остановить запись»: окно закрывается, когда запись
    /// дочистилась. Закрытие, не передавшее встречу следующему окну, отмечается для <c>meeting-start</c>
    /// и <c>meeting-next</c> (<see cref="MeetingMarkers.MarkClosed"/>).
    /// </summary>
    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_recordingTask is not null && !_recordingFinished)
        {
            e.Cancel = true;
            _closingAfterStop = true;
            _recordingView?.ShowStopping("Останавливаю запись, окно закроется само…");
            _recording?.Cancel();
            return;
        }

        if (_session is { HasHints: true } session && !_hintsInterrupted)
        {
            e.Cancel = true;
            _hintsInterrupted = true;
            _ = CloseAfterHints(session);
            return;
        }

        // Окно, где приложение не собралось, тоже отмечается: корень встреч — из той же переменной, что у сессии.
        MeetingMarkers.MarkClosed(
            _session?.MeetingsRoot ?? Environment.GetEnvironmentVariable("Storage__MeetingsRoot"),
            _form?.Started == true,
            _arguments.Session,
            _handedOver);

        _session?.Dispose();
        _recording?.Dispose();
    }

    /// <summary>
    /// Недописанная подсказка обрывается и пишется в журнал до выхода процесса; повисший журнал окно не держит.
    /// </summary>
    private async Task CloseAfterHints(RecordingSession session)
    {
        try
        {
            await session.InterruptHints().WaitAsync(HintsCloseLimit);
        }
        catch (TimeoutException)
        {
            // Журнал оборванной подсказки не записался за срок: окно закрывается без него.
        }
        finally
        {
            // Окно закрывается при любом исходе обрыва: иначе его пришлось бы закрывать второй раз.
            Close();
        }
    }

    private static string Describe(Error error) => $"{error.Code}: {error.Description}";
}
