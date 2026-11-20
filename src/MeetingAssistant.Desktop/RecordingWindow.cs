using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using MeetingAssistant.Desktop.Form;
using MeetingAssistant.Desktop.Recording;
using MeetingAssistant.Infrastructure.Audio;
using MeetingAssistant.SharedKernel;

namespace MeetingAssistant.Desktop;

/// <summary>
/// Окно записи: форма старта, затем ход записи и итог. Состояние формы — в <see cref="RecordingForm"/>, запись —
/// в <see cref="RecordingSession"/>; окно только связывает их с элементами.
/// </summary>
internal sealed class RecordingWindow : Window
{
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(100);

    private readonly WindowArguments _arguments;
    private readonly string? _argumentsError;
    private readonly WindowSettingsFile _settings = WindowSettingsFile.ForUser();
    private readonly StackPanel _content = new() { Margin = new Thickness(16), Spacing = 8 };
    private readonly TextBlock _status = Note();
    private readonly Button _start = new() { Content = "Старт", IsEnabled = false };

    private RecordingSession? _session;
    private RecordingForm? _form;
    private CancellationTokenSource? _recording;
    private Task? _recordingTask;
    private bool _closingAfterStop;

    public RecordingWindow(WindowArguments arguments, string? argumentsError)
    {
        _arguments = arguments;
        _argumentsError = argumentsError;
        Title = "Запись встречи";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        Content = new ScrollViewer { Content = _content };

        _content.Children.Add(_status);
        _status.Text = "Загрузка настроек…";
        Opened += async (_, _) => await Prepare();
        Closing += OnClosing;
    }

    private static TextBlock Note() => new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.75 };

    private static TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold };

    private async Task Prepare()
    {
        Result<RecordingSession> built = await Task.Run(RecordingSession.Build);

        if (built.IsFailure)
        {
            _status.Text = Describe(built.Error);
            return;
        }

        _session = built.Value;
        Result<AudioDeviceList> devices = _session.Devices();
        _form = new RecordingForm(_arguments, _settings.Read(), devices.IsSuccess ? devices.Value : new AudioDeviceList([], []));
        ShowForm(_form, devices.IsFailure ? Describe(devices.Error) : null);
        _status.Text = "Загрузка модели распознавания…";

        try
        {
            await _session.LoadModel();
            _form.Ready = true;
            _status.Text = string.Empty;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            _status.Text = $"Модель не загрузилась: {exception.Message}";
        }

        Refresh();
    }

    private void ShowForm(RecordingForm form, string? devicesError)
    {
        _content.Children.Clear();

        if (_argumentsError is not null)
        {
            _content.Children.Add(new TextBlock { Text = _argumentsError, TextWrapping = TextWrapping.Wrap });
        }

        var name = new TextBox { Text = form.Name, PlaceholderText = "Имя встречи" };
        name.TextChanged += (_, _) =>
        {
            form.Name = name.Text ?? string.Empty;
            Refresh();
        };

        var glossary = new TextBox { Text = form.Glossary, PlaceholderText = "Файл словаря (необязательно)" };
        glossary.TextChanged += (_, _) => form.Glossary = string.IsNullOrWhiteSpace(glossary.Text) ? null : glossary.Text;
        var browse = new Button { Content = "Выбрать…" };
        browse.Click += async (_, _) =>
        {
            IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(
                new FilePickerOpenOptions { Title = "Словарь встречи", AllowMultiple = false });

            if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            {
                glossary.Text = path;
            }
        };

        var notify = new CheckBox { Content = "Всплывающие уведомления подсказок", IsChecked = form.Notify };
        notify.IsCheckedChanged += (_, _) => form.Notify = notify.IsChecked == true;

        _start.Click += async (_, _) => await Start();

        _content.Children.Add(Label("Встреча"));
        _content.Children.Add(name);
        _content.Children.Add(new DockPanel
        {
            Children = { Dock(browse, Avalonia.Controls.Dock.Right), glossary },
            LastChildFill = true,
        });
        AddChannel("«Я» — микрофон", form.Microphones, option => form.Microphone = option);
        AddChannel("«Собеседники» — звук устройства вывода", form.SystemSounds, option => form.SystemSound = option);

        if (devicesError is not null)
        {
            _content.Children.Add(new TextBlock { Text = devicesError, TextWrapping = TextWrapping.Wrap });
        }

        _content.Children.Add(notify);

        if (form.Screen is not null)
        {
            string monitor = form.Screen.Monitor?.ToString(CultureInfo.InvariantCulture) ?? "основной";
            _content.Children.Add(Note($"Экран: монитор {monitor} (из /meeting start)."));
        }

        _content.Children.Add(_start);
        _content.Children.Add(_status);
    }

    private static Control Dock(Control control, Avalonia.Controls.Dock side)
    {
        DockPanel.SetDock(control, side);
        return control;
    }

    private static TextBlock Note(string text)
    {
        TextBlock note = Note();
        note.Text = text;
        return note;
    }

    private void AddChannel(string title, ChannelSelection selection, Action<DeviceOption> choose)
    {
        var list = new ComboBox
        {
            ItemsSource = selection.Options,
            SelectedItem = selection.Selected,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is DeviceOption option)
            {
                choose(option);
            }
        };

        _content.Children.Add(Label(title));
        _content.Children.Add(list);

        if (selection.Missing is not null)
        {
            _content.Children.Add(Note(selection.Missing));
        }
    }

    private void Refresh() => _start.IsEnabled = _form?.CanStart == true && _session?.DevicesHeld != true;

    private async Task Start()
    {
        if (_session is null || _form is null || !_form.CanStart)
        {
            return;
        }

        _start.IsEnabled = false;
        _status.Text = "Открываю устройства…";
        _settings.Write(_form.Remembered);

        Result<StartedRecording> started = await _session.Start(_form, CancellationToken.None);

        if (started.IsFailure)
        {
            _status.Text = _session.DevicesHeld
                ? $"{Describe(started.Error)}\nУстройства уже открыты: закройте окно и откройте его снова."
                : Describe(started.Error);
            Refresh();
            return;
        }

        ShowRecording(_session, started.Value);
    }

    private void ShowRecording(RecordingSession session, StartedRecording started)
    {
        var me = new ProgressBar { Maximum = 1 };
        var others = new ProgressBar { Maximum = 1 };
        var elapsed = new TextBlock();
        var count = new TextBlock();
        var lines = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var stop = new Button { Content = "Стоп" };

        _content.Children.Clear();
        _content.Children.Add(Note($"Каталог встречи: {started.Directory}"));
        _content.Children.Add(elapsed);
        _content.Children.Add(Label($"«Я»: {started.Microphone}"));
        _content.Children.Add(me);
        _content.Children.Add(Label($"«Собеседники»: {started.SystemSound}"));
        _content.Children.Add(others);
        _content.Children.Add(count);
        _content.Children.Add(lines);
        _content.Children.Add(stop);
        _content.Children.Add(_status);
        _status.Text = "Идёт запись.";

        var clock = Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = ProgressInterval };
        timer.Tick += (_, _) =>
        {
            ProgressSnapshot snapshot = session.Progress.Take();
            elapsed.Text = $"Время записи: {clock.Elapsed:hh\\:mm\\:ss}";
            me.Value = snapshot.MePeak;
            others.Value = snapshot.OthersPeak;
            count.Text = $"Фраз распознано: {snapshot.Utterances}";
            lines.Text = string.Join(Environment.NewLine, snapshot.Lines);
        };
        timer.Start();

        var recording = new CancellationTokenSource();
        _recording = recording;
        stop.Click += (_, _) =>
        {
            stop.IsEnabled = false;
            _status.Text = "Останавливаю: дописываю последние фразы…";
            recording.Cancel();
        };

        _recordingTask = Record(session, started, timer, stop, recording.Token);
    }

    private async Task Record(
        RecordingSession session,
        StartedRecording started,
        DispatcherTimer timer,
        Button stop,
        CancellationToken stopping)
    {
        (Result result, string summary) = await Task.Run(() => session.Record(started.Source, started.Screen, stopping), CancellationToken.None);

        timer.Stop();
        stop.IsEnabled = false;
        _status.Text = result.IsSuccess ? $"Запись закончилась.\n{summary}" : $"{Describe(result.Error)}\n{summary}";

        if (_closingAfterStop)
        {
            Close();
        }
    }

    /// <summary>
    /// Закрытие во время записи — та же остановка, что «Стоп»: окно закрывается, когда запись дочистилась. Закрытие
    /// без старта отмечается для <c>meeting-start</c>.
    /// </summary>
    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_recordingTask is { IsCompleted: false })
        {
            e.Cancel = true;
            _closingAfterStop = true;
            _status.Text = "Останавливаю запись, окно закроется само…";
            _recording?.Cancel();
            return;
        }

        if (_form is not null && _session is not null)
        {
            MeetingMarkers.MarkClosed(_session.MeetingsRoot, _form);
        }

        _session?.Dispose();
        _recording?.Dispose();
    }

    private static string Describe(Error error) => $"{error.Code}: {error.Description}";
}
