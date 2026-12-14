using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using MeetingAssistant.Desktop.Recording;

namespace MeetingAssistant.Desktop.Views;

/// <summary>
/// Ход записи: время, уровни каналов, последние строки, «Пауза», «Выключить микрофон» и «Остановить запись»; после
/// конца - итог и «Новая встреча».
/// </summary>
internal sealed class RecordingView : UserControl
{
    private const string RecordingState = "Идёт запись";
    private const string PausedState = "Пауза: звук и экран не пишутся";
    private const string MicrophoneOffState = "Микрофон выключен";
    private const string PauseText = "Пауза";
    private const string ResumeText = "Продолжить";
    private const string MicrophoneOffText = "Выключить микрофон";
    private const string MicrophoneOnText = "Включить микрофон";
    private const string OthersSpeaker = "Собеседники";
    private const string OthersShort = "С";

    // Выделение мышью живёт внутри одного блока. Один текст раскладывается целиком на каждую новую строку, блок
    // ограничивает раскладку последним блоком (docs/decisions.md, «Почему транскрипт окна - блоки по 20 строк»).
    internal const int LinesPerBlock = 20;

    // Разрядка строк вместо прежних 6 px между фразами; шаг на границе блоков тот же, что внутри блока.
    private const double TranscriptLineHeight = 19;

    private readonly TextBlock _state = new() { Foreground = Ui.Text, FontSize = 13 };
    private readonly Ellipse _dot = Ui.Dot(Ui.Red);
    private readonly TextBlock _elapsed = new() { FontSize = 20, FontWeight = FontWeight.SemiBold, Foreground = Ui.Text, Text = "00:00:00" };
    private readonly ProgressBar _me = Ui.Meter(Ui.Green);
    private readonly ProgressBar _others = Ui.Meter(Ui.AccentBrush);
    private readonly TextBlock _count = Ui.Caption("Фраз пока нет");
    private readonly StackPanel _lines = new();
    private readonly ScrollViewer _transcript = new();
    private readonly StackPanel _bottom = new() { Spacing = 12, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _note = Ui.Caption(string.Empty);
    private readonly TextBlock _problem = Ui.Caption(string.Empty, Ui.Red);
    private readonly Grid _switches;
    private bool _paused;
    private bool _microphoneOff;
    private int _lastBlockLines;

    /// <param name="directory">Каталог встречи.</param>
    /// <param name="microphone">Устройство «Я».</param>
    /// <param name="systemSound">Устройство «Собеседников».</param>
    /// <param name="warning">Что не удалось при старте, хотя запись идёт.</param>
    /// <param name="themeButton">Переключатель темы в шапке.</param>
    /// <param name="hints">Панель подсказок собеседования; <see langword="null"/> - рабочая встреча, панели нет.</param>
    public RecordingView(string directory, string microphone, string systemSound, string? warning, Control themeButton, HintPanelView? hints = null)
    {
        _state.Text = RecordingState;
        Pause = Ui.SecondaryButton(PauseText);
        Pause.Margin = default;
        Pause.Height = 44;
        Pause.HorizontalAlignment = HorizontalAlignment.Stretch;
        Pause.HorizontalContentAlignment = HorizontalAlignment.Center;
        Microphone = Ui.SecondaryButton(MicrophoneOffText);
        Microphone.Margin = default;
        Microphone.Height = 44;
        Microphone.HorizontalAlignment = HorizontalAlignment.Stretch;
        Microphone.HorizontalContentAlignment = HorizontalAlignment.Center;
        ToolTip.SetTip(Microphone, "Микрофон выключается только для записи: в программе созвона вас по-прежнему слышно");
        Stop = Ui.PrimaryButton("Остановить запись", danger: true);
        Next = Ui.PrimaryButton("Новая встреча");
        Next.IsVisible = false;

        Button folder = Ui.SecondaryButton("Открыть папку");
        folder.Margin = default;
        folder.Click += (_, _) => OpenFolder(directory);
        var levels = Ui.Card(
            "Запись",
            Ui.Row(_elapsed, folder),
            Level("«Я»", microphone, Ui.Microphone, _me),
            Level("«Собеседники»", systemSound, Ui.Speaker, _others));
        // Транскрипт занимает всё место между уровнями и кнопками внизу: итог после остановки ужимает его, а не
        // сдвигает кнопку.
        var transcriptTop = new StackPanel { Spacing = 10, Margin = new Thickness(0, 0, 0, 10), Children = { Ui.CardTitle("Транскрипт"), _count } };
        DockPanel.SetDock(transcriptTop, Dock.Top);
        var transcript = Ui.CardFrame(new DockPanel
        {
            LastChildFill = true,
            Children =
            {
                transcriptTop,
                new Border
                {
                    Background = Ui.Inset,
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12, 10),
                    MinHeight = 80,
                    Child = _transcript,
                },
            },
        });
        transcript.Margin = new Thickness(0, 12, 0, 0);
        _transcript.Content = _lines;
        EndFollower.Attach(_transcript);

        var top = new StackPanel { Spacing = 12, Children = { Ui.Header("Запись встречи", Ui.Pill(_state, _dot), themeButton), levels } };
        DockPanel.SetDock(top, Dock.Top);
        _switches = Buttons(Pause, Microphone);
        _bottom.Children.Add(_switches);
        _bottom.Children.Add(Stop);
        _bottom.Children.Add(Next);
        _bottom.Children.Add(_note);
        _note.Text = warning ?? string.Empty;
        _note.Foreground = Ui.Amber;
        _note.IsVisible = warning is not null;
        _bottom.Children.Add(_problem);
        _problem.IsVisible = false;
        DockPanel.SetDock(_bottom, Dock.Bottom);

        Content = new DockPanel
        {
            Margin = new Thickness(16),
            LastChildFill = true,
            Children = { top, _bottom, hints is null ? transcript : Split(transcript, hints) },
        };
    }

    public Button Pause { get; }

    public Button Microphone { get; }

    public Button Stop { get; }

    public Button Next { get; }

    public void Update(TimeSpan elapsed, ProgressSnapshot snapshot)
    {
        _elapsed.Text = elapsed.ToString(@"hh\:mm\:ss", System.Globalization.CultureInfo.InvariantCulture);
        _me.Value = Ui.MeterValue(snapshot.MePeak);
        _others.Value = Ui.MeterValue(snapshot.OthersPeak);
        _count.Text = snapshot.Utterances == 0 ? "Фраз пока нет" : $"Распознано фраз: {snapshot.Utterances}";

        // Окно держит весь транскрипт встречи блоками по LinesPerBlock строк: новая строка дописывается в последний
        // блок, заполненные не трогаются, чтобы прокрутка и выделение человека не сбивались.
        foreach (string line in snapshot.NewLines)
        {
            if (_lines.Children.Count == 0 || _lastBlockLines == LinesPerBlock)
            {
                _lines.Children.Add(NewBlock());
                _lastBlockLines = 0;
            }

            var inlines = ((SelectableTextBlock)_lines.Children[^1]).Inlines!;

            if (_lastBlockLines > 0)
            {
                inlines.Add(new Avalonia.Controls.Documents.LineBreak());
            }

            AddLine(inlines, line);
            _lastBlockLines++;
        }
    }

    /// <summary>
    /// Отказ, который человек должен прочитать целиком: строкой под кнопками, с переносом.
    /// </summary>
    public void ShowProblem(string text)
    {
        _problem.Text = text;
        _problem.IsVisible = true;
    }

    /// <summary>
    /// Пауза включена или снята: кнопка зовёт к обратному, строка состояния говорит, что пишется.
    /// </summary>
    public void ShowPaused(bool paused)
    {
        _paused = paused;
        Pause.Content = paused ? ResumeText : PauseText;
        ShowRecordingState();
    }

    /// <summary>
    /// Микрофон выключен или включён: кнопка зовёт к обратному, строка состояния говорит, что канал «Я» не пишется.
    /// </summary>
    public void ShowMicrophoneOff(bool off)
    {
        _microphoneOff = off;
        Microphone.Content = off ? MicrophoneOnText : MicrophoneOffText;
        ShowRecordingState();
    }

    /// <summary>
    /// Остановка идёт: последние фразы дописываются. Кнопки паузы и микрофона выключаются вместе с остановкой:
    /// нажатые во время остановки, они затёрли бы строку остановки.
    /// </summary>
    public void ShowStopping(string text)
    {
        Pause.IsEnabled = false;
        Microphone.IsEnabled = false;
        Stop.IsEnabled = false;
        _state.Text = text;
        _dot.Fill = Ui.Amber;
    }

    /// <summary>
    /// Запись кончилась: итог и «Новая встреча».
    /// </summary>
    public void ShowFinished(string summary, string? failure)
    {
        // Прячется вся строка: пустая строка оставила бы в нижней панели лишний отступ над «Новая встреча».
        _switches.IsVisible = false;
        Stop.IsVisible = false;
        _state.Text = failure is null ? "Запись закончилась" : "Запись прервана";
        _dot.Fill = failure is null ? Ui.Green : Ui.Red;
        _me.Value = 0;
        _others.Value = 0;
        _bottom.Children.Insert(0, Ui.Card("Итог", Ui.Caption(failure is null ? summary : $"{failure}\n{summary}", Ui.Text)));
        Next.IsVisible = true;
    }

    /// <summary>
    /// Строка состояния и точка по двум независимым флагам: пауза важнее выключенного микрофона.
    /// </summary>
    private void ShowRecordingState()
    {
        _state.Text = _paused ? PausedState : _microphoneOff ? MicrophoneOffState : RecordingState;
        _dot.Fill = _paused ? Ui.Amber : Ui.Red;
    }

    /// <summary>
    /// Две кнопки в одной строке пополам.
    /// </summary>
    private static Grid Buttons(Button left, Button right)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8 };
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    /// <summary>
    /// Каталог встречи — в проводнике ОС; не открылся — молча: путь виден в итоге <c>meeting-start</c> и сессии.
    /// </summary>
    private static void OpenFolder(string directory)
    {
        try
        {
            using var opened = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(directory) { UseShellExecute = true });
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // Нечем открыть каталог (нет проводника или xdg-open) — запись от этого не зависит.
        }
    }

    /// <summary>
    /// Собеседование: место между уровнями и кнопками делят транскрипт сверху и подсказки снизу.
    /// </summary>
    private static Grid Split(Control transcript, HintPanelView hints)
    {
        var split = new Grid { RowDefinitions = new RowDefinitions("*,*") };
        hints.Margin = new Thickness(0, 12, 0, 0);
        Grid.SetRow(hints, 1);
        split.Children.Add(transcript);
        split.Children.Add(hints);
        return split;
    }

    private static StackPanel Level(string title, string device, Geometry icon, ProgressBar meter) => new()
    {
        Spacing = 6,
        Children =
        {
            new DockPanel
            {
                LastChildFill = true,
                Children =
                {
                    Docked(Ui.FieldLabel(title, icon), Dock.Left),
                    new TextBlock
                    {
                        Text = device,
                        Foreground = Ui.Muted,
                        FontSize = 12,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(12, 0, 0, 0),
                    },
                },
            },
            meter,
        },
    };

    private static Control Docked(Control control, Dock side)
    {
        DockPanel.SetDock(control, side);
        return control;
    }

    /// <summary>
    /// Блок транскрипта. Высота строки задана, а отступа между блоками нет: шаг строк на границе блоков тот же.
    /// </summary>
    private static SelectableTextBlock NewBlock()
    {
        var block = new SelectableTextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Foreground = Ui.Text,
            FontSize = 13,
            LineHeight = TranscriptLineHeight,
            IsTabStop = false,
            // Выделенное - белым по фону выделения: цвет говорящего «С» совпадает с фоном и пропал бы.
            SelectionForegroundBrush = Brushes.White,
            Inlines = [],
        };
        block.ContextMenu = CopyMenu(block);
        return block;
    }

    /// <summary>
    /// Меню блока с одним пунктом по-русски.
    /// </summary>
    private static ContextMenu CopyMenu(SelectableTextBlock text)
    {
        var copy = new MenuItem { Header = "Копировать", IsEnabled = false };
        copy.Click += (_, _) => text.Copy();
        text.PropertyChanged += (_, change) =>
        {
            if (change.Property == SelectableTextBlock.SelectionStartProperty || change.Property == SelectableTextBlock.SelectionEndProperty)
            {
                copy.IsEnabled = text.SelectionEnd != text.SelectionStart;
            }
        };
        return new ContextMenu { Items = { copy } };
    }

    /// <summary>
    /// Строка транскрипта: говорящий цветом, текст рядом. «Собеседники» в окне - «С»: строка короче, файл встречи
    /// остаётся прежним.
    /// </summary>
    private static void AddLine(Avalonia.Controls.Documents.InlineCollection inlines, string line)
    {
        int colon = line.IndexOf(':', StringComparison.Ordinal);

        if (colon <= 0)
        {
            inlines.Add(new Avalonia.Controls.Documents.Run(line));
            return;
        }

        string speaker = line[..colon];
        inlines.Add(new Avalonia.Controls.Documents.Run(speaker == OthersSpeaker ? OthersShort : speaker)
        {
            FontWeight = FontWeight.SemiBold,
            Foreground = speaker == "Я" ? Ui.Green : Ui.AccentBrush,
        });
        inlines.Add(new Avalonia.Controls.Documents.Run(line[colon..]));
    }
}
