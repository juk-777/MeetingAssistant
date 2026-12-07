using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using MeetingAssistant.Application.Meetings.Interview;
using MeetingAssistant.Desktop.Form;
using MeetingAssistant.Infrastructure.Hints;
using MeetingAssistant.SharedKernel;

namespace MeetingAssistant.Desktop.Views;

/// <summary>
/// Форма старта: встреча, устройства, уведомления, кнопка «Начать запись» и строка состояния.
/// </summary>
internal sealed class FormView : UserControl
{
    private readonly TextBlock _status = new() { Foreground = Ui.Text, FontSize = 13 };
    private readonly Ellipse _dot = Ui.Dot(Ui.Muted);
    private readonly TextBlock _problem = Ui.Caption(string.Empty, Ui.Red);
    private readonly RecordingForm _form;
    private readonly ComboBox _claude = new() { Width = 180 };
    private readonly TextBlock _claudeNote = Ui.Caption(string.Empty);
    private List<ClaudePlace> _claudePlaces = [];

    /// <param name="form">Состояние формы.</param>
    /// <param name="devicesError">Отказ списка устройств; <see langword="null"/> - список есть.</param>
    /// <param name="argumentsError">Отказ разбора аргументов окна.</param>
    /// <param name="themeButton">Переключатель темы в шапке.</param>
    /// <param name="monitors">Число мониторов для выбора снимаемого (Windows).</param>
    /// <param name="windows">Окно в Windows: выбор монитора и места <c>claude</c>.</param>
    public FormView(RecordingForm form, string? devicesError, string? argumentsError, Control themeButton, int monitors = 1, bool windows = false)
    {
        _form = form;
        Start = Ui.PrimaryButton("Начать запись");
        Start.IsEnabled = false;

        var name = new TextBox { Text = form.Name, PlaceholderText = "Имя встречи" };
        name.TextChanged += (_, _) =>
        {
            form.Name = name.Text ?? string.Empty;
            Changed?.Invoke(this, EventArgs.Empty);
        };

        var glossary = new TextBox { Text = form.Glossary, PlaceholderText = "Словарь терминов - необязательно" };
        glossary.TextChanged += (_, _) => form.Glossary = string.IsNullOrWhiteSpace(glossary.Text) ? null : glossary.Text;
        Button browse = Ui.SecondaryButton("Выбрать…");
        browse.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not { } top)
            {
                return;
            }

            IReadOnlyList<IStorageFile> files = await top.StorageProvider.OpenFilePickerAsync(
                new FilePickerOpenOptions { Title = "Словарь встречи", AllowMultiple = false });

            if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            {
                glossary.Text = path;
            }
        };
        DockPanel.SetDock(browse, Dock.Right);

        var notify = new ToggleSwitch { IsChecked = form.Notify, OnContent = string.Empty, OffContent = string.Empty, MinWidth = 0 };
        notify.IsCheckedChanged += (_, _) => form.Notify = notify.IsChecked == true;

        var meeting = Ui.Card(
            "Встреча",
            name,
            new DockPanel { LastChildFill = true, Children = { browse, glossary } },
            Ui.Row(Ui.FieldLabel("Всплывающие подсказки"), notify));

        List<Control> channels =
        [
            Channel("«Я» - микрофон", Ui.Microphone, form.Microphones, option => form.Microphone = option),
            Channel("«Собеседники» - звук устройства вывода", Ui.Speaker, form.SystemSounds, option => form.SystemSound = option),
        ];

        if (devicesError is not null)
        {
            channels.Add(Ui.Caption(devicesError, Ui.Red));
        }

        var sound = Ui.Card("Звук", [.. channels]);

        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(Ui.Header("Запись встречи", Ui.Pill(_status, _dot), themeButton));

        if (argumentsError is not null)
        {
            body.Children.Add(Ui.Caption(argumentsError, Ui.Red));
        }

        body.Children.Add(meeting);
        body.Children.Add(sound);
        body.Children.Add(InterviewCard(form, monitors, windows));
        body.Children.Add(Start);
        body.Children.Add(_problem);
        _problem.IsVisible = false;
        Content = new Border { Padding = new Thickness(16), Child = body };
    }

    /// <summary>
    /// Имя изменилось — доступность «Начать запись» пересчитывается.
    /// </summary>
    public event EventHandler? Changed;

    public Button Start { get; }

    /// <summary>
    /// Выбор режима: рабочая встреча, кандидат, интервьюер.
    /// </summary>
    public ComboBox ModeList { get; } = new() { HorizontalAlignment = HorizontalAlignment.Stretch };

    /// <summary>
    /// Поля режима собеседования: видны только при нём.
    /// </summary>
    public StackPanel InterviewFields { get; } = new() { Spacing = 8 };

    /// <summary>
    /// Где запускать <c>claude</c> (Windows): Windows и, когда известен, WSL.
    /// </summary>
    public IReadOnlyList<ClaudePlace> ClaudePlaces => _claudePlaces;

    /// <summary>
    /// Поиск <c>claude</c> в WSL идёт: выбор ждёт его.
    /// </summary>
    public void SearchingWsl() => ShowClaudeNote("Ищу claude в WSL…");

    /// <summary>
    /// Поиск <c>claude</c> в WSL кончился: найденный становится выбором, отказ - строкой под выбором.
    /// </summary>
    public void ShowWsl(Result<ClaudeLocation> found)
    {
        if (found.IsSuccess && found.Value is { Path: { } path, WslDistribution: { } distribution })
        {
            _form.FoundWsl(new WslClaude(distribution, path));
            FillClaude();
            ShowClaudeNote(string.Empty);
            return;
        }

        ShowClaudeNote($"claude в WSL не найден: {found.Error.Description}");
    }

    /// <summary>
    /// Состояние в плашке шапки: загрузка, готово, отказ.
    /// </summary>
    public void SetStatus(string text, IBrush dot)
    {
        _status.Text = text;
        _dot.Fill = dot;
    }

    /// <summary>
    /// Причина отказа под кнопкой; пусто — убрать.
    /// </summary>
    public void SetProblem(string text)
    {
        _problem.Text = text;
        _problem.IsVisible = text.Length > 0;
    }

    public void SetCanStart(bool canStart) => Start.IsEnabled = canStart;

    /// <summary>
    /// Режим собеседования: роль, контекст, заметки, модели, экран и в Windows - где запускать <c>claude</c>.
    /// </summary>
    private Border InterviewCard(RecordingForm form, int monitors, bool windows)
    {
        ModeList.ItemsSource = Modes.Select(mode => mode.Label).ToList();
        ModeList.SelectedIndex = Array.FindIndex(Modes, mode => mode.Role == form.Mode);
        ModeList.SelectionChanged += (_, _) =>
        {
            form.Mode = Modes[Math.Max(0, ModeList.SelectedIndex)].Role;
            InterviewFields.IsVisible = form.InterviewEnabled;
        };

        var context = new TextBox { Text = form.Context, PlaceholderText = "Контекст: вакансия, уровень - необязательно" };
        context.TextChanged += (_, _) => form.Context = context.Text ?? string.Empty;

        var notes = new StackPanel { Spacing = 4 };
        Button addNotes = Ui.SecondaryButton("Добавить заметки…");
        addNotes.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not { } top)
            {
                return;
            }

            // Заметки читаются как текст и уходят в правила модели: по умолчанию диалог показывает текстовые файлы,
            // PDF или DOCX дали бы ей мусор вместо резюме. «Все файлы» - для текста с другим расширением.
            IReadOnlyList<IStorageFile> files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Заметки собеседования: резюме, вакансия",
                AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("Текст") { Patterns = ["*.md", "*.txt"] }, FilePickerFileTypes.All],
            });

            foreach (IStorageFile file in files)
            {
                if (file.TryGetLocalPath() is { } path && !form.Notes.Contains(path))
                {
                    form.Notes.Add(path);
                }
            }

            ShowNotes(form, notes);
        };
        ShowNotes(form, notes);

        InterviewFields.Children.Add(context);
        InterviewFields.Children.Add(notes);
        InterviewFields.Children.Add(addNotes);
        InterviewFields.Children.Add(Ui.Row(Ui.FieldLabel("Модель подсказок"), ModelChoice(form.HintModel, model => form.HintModel = model)));
        InterviewFields.Children.Add(Ui.Row(Ui.FieldLabel("Модель описания экрана"), ModelChoice(form.ScreenModel, model => form.ScreenModel = model)));
        InterviewFields.Children.Add(ScreenChoice(form, monitors, windows));

        if (windows)
        {
            _claude.SelectionChanged += (_, _) =>
            {
                if (_claude.SelectedIndex >= 0)
                {
                    form.ClaudePlace = _claudePlaces[_claude.SelectedIndex];
                }
            };
            FillClaude();
            _claudeNote.IsVisible = false;
            InterviewFields.Children.Add(Ui.Row(Ui.FieldLabel("Подсказки зовут claude"), _claude));
            InterviewFields.Children.Add(_claudeNote);
        }

        InterviewFields.IsVisible = form.InterviewEnabled;
        return Ui.Card("Режим", ModeList, InterviewFields);
    }

    private static ComboBox ModelChoice(string selected, Action<string> choose)
    {
        var list = new ComboBox { ItemsSource = WindowSettings.Models, SelectedItem = selected, Width = 140 };
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is string model)
            {
                choose(model);
            }
        };

        return list;
    }

    private static readonly (string Label, InterviewRole? Role)[] Modes =
    [
        ("Рабочая встреча", null),
        ("Собеседование: я кандидат", InterviewRole.Candidate),
        ("Собеседование: я интервьюер", InterviewRole.Interviewer),
    ];

    private static void ShowNotes(RecordingForm form, StackPanel notes)
    {
        notes.Children.Clear();

        foreach (string path in form.Notes)
        {
            Button remove = Ui.SecondaryButton("Убрать");
            remove.Click += (_, _) =>
            {
                _ = form.Notes.Remove(path);
                ShowNotes(form, notes);
            };
            notes.Children.Add(Ui.Row(Ui.Caption(System.IO.Path.GetFileName(path), Ui.Text), remove));
        }
    }

    /// <summary>
    /// Галка экрана и, в Windows с несколькими мониторами, номер монитора: 1 - основной, как у <c>ScreenCapture</c>.
    /// </summary>
    private static StackPanel ScreenChoice(RecordingForm form, int monitors, bool windows)
    {
        var screen = new CheckBox { Content = "Снимать экран", IsChecked = form.Screen is not null };
        var monitor = new ComboBox
        {
            ItemsSource = Enumerable.Range(1, Math.Max(1, monitors))
                .Select(number => number == 1 ? "Монитор 1 - основной" : $"Монитор {number.ToString(CultureInfo.InvariantCulture)}")
                .ToList(),
            SelectedIndex = Math.Clamp((form.Screen?.Monitor ?? 1) - 1, 0, Math.Max(1, monitors) - 1),
            IsVisible = windows && monitors > 1,
            IsEnabled = form.Screen is not null,
        };

        void Apply()
        {
            monitor.IsEnabled = screen.IsChecked == true;
            form.Screen = screen.IsChecked == true
                ? new ScreenArgument(monitor.SelectedIndex > 0 ? monitor.SelectedIndex + 1 : null)
                : null;
        }

        screen.IsCheckedChanged += (_, _) => Apply();
        monitor.SelectionChanged += (_, _) => Apply();

        return new StackPanel
        {
            Spacing = 4,
            Children =
            {
                Ui.Row(screen, monitor),
                Ui.Caption("Снимки всего монитора описывает модель: они уходят в Anthropic."),
            },
        };
    }

    /// <summary>
    /// Где запускать <c>claude</c> в Windows: WSL можно выбрать, только если известны дистрибутив и путь.
    /// </summary>
    private void FillClaude()
    {
        // Замена списка сбрасывает выбор: место формы берётся до неё.
        ClaudePlace chosen = _form.ClaudePlace;
        List<string> labels = ["Windows"];
        _claudePlaces = [ClaudePlace.Os];

        if (_form.ClaudeWsl is { } wsl)
        {
            labels.Add($"WSL ({wsl.Distribution})");
            _claudePlaces.Add(ClaudePlace.Wsl);
        }

        _claude.ItemsSource = labels;
        _claude.SelectedIndex = _claudePlaces.IndexOf(chosen);
        _claude.IsEnabled = _claudePlaces.Count > 1;
    }

    private void ShowClaudeNote(string text)
    {
        _claudeNote.Text = text;
        _claudeNote.IsVisible = text.Length > 0;
    }

    private static StackPanel Channel(string title, Geometry icon, ChannelSelection selection, Action<DeviceOption> choose)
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

        var channel = new StackPanel { Spacing = 6, Children = { Ui.FieldLabel(title, icon), list } };

        if (selection.Missing is not null)
        {
            channel.Children.Add(Ui.Caption(selection.Missing, Ui.Amber));
        }

        return channel;
    }
}
