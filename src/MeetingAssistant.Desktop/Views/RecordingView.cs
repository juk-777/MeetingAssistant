using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using MeetingAssistant.Desktop.Recording;

namespace MeetingAssistant.Desktop.Views;

/// <summary>
/// Ход записи: время, уровни каналов, последние строки, «Пауза» и «Остановить запись»; после конца - итог и «Новая
/// встреча».
/// </summary>
internal sealed class RecordingView : UserControl
{
    private const string RecordingState = "Идёт запись";
    private const string PausedState = "Пауза: звук и экран не пишутся";
    private const string PauseText = "Пауза";
    private const string ResumeText = "Продолжить";

    private readonly TextBlock _state = new() { Foreground = Ui.Text, FontSize = 13 };
    private readonly Ellipse _dot = Ui.Dot(Ui.Red);
    private readonly TextBlock _elapsed = new() { FontSize = 20, FontWeight = FontWeight.SemiBold, Foreground = Ui.Text, Text = "00:00:00" };
    private readonly ProgressBar _me = Ui.Meter(Ui.Green);
    private readonly ProgressBar _others = Ui.Meter(Ui.AccentBrush);
    private readonly TextBlock _count = Ui.Caption("Фраз пока нет");
    private readonly StackPanel _lines = new() { Spacing = 6 };
    private readonly ScrollViewer _transcript = new();
    private int _shownUtterances = -1;
    private bool _followEnd = true;
    private readonly StackPanel _bottom = new() { Spacing = 12, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _note = Ui.Caption(string.Empty);
    private readonly TextBlock _problem = Ui.Caption(string.Empty, Ui.Red);

    public RecordingView(string directory, string microphone, string systemSound, string? warning, Control themeButton)
    {
        _state.Text = RecordingState;
        Pause = Ui.SecondaryButton(PauseText);
        Pause.Margin = default;
        Pause.Height = 44;
        Pause.HorizontalAlignment = HorizontalAlignment.Stretch;
        Pause.HorizontalContentAlignment = HorizontalAlignment.Center;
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
        _transcript.ScrollChanged += OnTranscriptScrolled;

        var top = new StackPanel { Spacing = 12, Children = { Ui.Header("Запись встречи", Ui.Pill(_state, _dot), themeButton), levels } };
        DockPanel.SetDock(top, Dock.Top);
        _bottom.Children.Add(Pause);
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
            Children = { top, _bottom, transcript },
        };
    }

    public Button Pause { get; }

    public Button Stop { get; }

    public Button Next { get; }

    public void Update(TimeSpan elapsed, ProgressSnapshot snapshot)
    {
        _elapsed.Text = elapsed.ToString(@"hh\:mm\:ss", System.Globalization.CultureInfo.InvariantCulture);
        _me.Value = Ui.MeterValue(snapshot.MePeak);
        _others.Value = Ui.MeterValue(snapshot.OthersPeak);
        _count.Text = snapshot.Utterances == 0 ? "Фраз пока нет" : $"Распознано фраз: {snapshot.Utterances}";

        // Строки пересобираются только с новой фразой: пересборка каждый тик сбивала бы прокрутку человека.
        if (snapshot.Utterances == _shownUtterances)
        {
            return;
        }

        _shownUtterances = snapshot.Utterances;
        _lines.Children.Clear();

        foreach (string line in snapshot.Lines)
        {
            _lines.Children.Add(Line(line));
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
        Pause.Content = paused ? ResumeText : PauseText;
        _state.Text = paused ? PausedState : RecordingState;
        _dot.Fill = paused ? Ui.Amber : Ui.Red;
    }

    /// <summary>
    /// Остановка идёт: последние фразы дописываются. Кнопка паузы выключается вместе с остановкой: нажатая во время
    /// остановки, она затёрла бы строку остановки.
    /// </summary>
    public void ShowStopping(string text)
    {
        Pause.IsEnabled = false;
        Stop.IsEnabled = false;
        _state.Text = text;
        _dot.Fill = Ui.Amber;
    }

    /// <summary>
    /// Запись кончилась: итог и «Новая встреча».
    /// </summary>
    public void ShowFinished(string summary, string? failure)
    {
        Pause.IsVisible = false;
        Stop.IsVisible = false;
        _state.Text = failure is null ? "Запись закончилась" : "Запись прервана";
        _dot.Fill = failure is null ? Ui.Green : Ui.Red;
        _me.Value = 0;
        _others.Value = 0;
        _bottom.Children.Insert(0, Ui.Card("Итог", Ui.Caption(failure is null ? summary : $"{failure}\n{summary}", Ui.Text)));
        Next.IsVisible = true;
    }

    /// <summary>
    /// Длинные фразы не помещаются все сразу, а человек смотрит на последние: пока прокрутка у конца, конец остаётся
    /// виден — и с новой фразой, и когда область транскрипта ужимается (итог после остановки, окно ниже). Прокрутку,
    /// отведённую человеком вверх, это не сбрасывает.
    /// </summary>
    private void OnTranscriptScrolled(object? sender, ScrollChangedEventArgs e)
    {
        bool resized = e.ExtentDelta.Y != 0 || e.ViewportDelta.Y != 0;

        if (resized && _followEnd)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(_transcript.ScrollToEnd, Avalonia.Threading.DispatcherPriority.Loaded);
            return;
        }

        _followEnd = _transcript.Offset.Y >= _transcript.Extent.Height - _transcript.Viewport.Height - 1;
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
    /// Строка транскрипта: говорящий цветом, текст рядом.
    /// </summary>
    private static TextBlock Line(string line)
    {
        int colon = line.IndexOf(':', StringComparison.Ordinal);
        var block = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Ui.Text, FontSize = 13 };

        if (colon <= 0)
        {
            block.Text = line;
            return block;
        }

        string speaker = line[..colon];
        block.Inlines =
        [
            new Avalonia.Controls.Documents.Run(speaker)
            {
                FontWeight = FontWeight.SemiBold,
                Foreground = speaker == "Я" ? Ui.Green : Ui.AccentBrush,
            },
            new Avalonia.Controls.Documents.Run(line[colon..]),
        ];
        return block;
    }
}
