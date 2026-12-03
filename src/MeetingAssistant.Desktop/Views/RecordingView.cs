using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using MeetingAssistant.Desktop.Recording;

namespace MeetingAssistant.Desktop.Views;

/// <summary>
/// Ход записи: время, уровни каналов, последние строки, «Остановить»; после конца — итог и «Новая встреча».
/// </summary>
internal sealed class RecordingView : UserControl
{
    private readonly TextBlock _state = new() { Foreground = Ui.Text, FontSize = 13 };
    private readonly Ellipse _dot = Ui.Dot(Ui.Red);
    private readonly TextBlock _elapsed = new() { FontSize = 40, FontWeight = FontWeight.Light, Foreground = Ui.Text, Text = "00:00:00" };
    private readonly ProgressBar _me = Ui.Meter(Ui.Green);
    private readonly ProgressBar _others = Ui.Meter(Ui.AccentBrush);
    private readonly TextBlock _count = Ui.Caption("Фраз пока нет");
    private readonly StackPanel _lines = new() { Spacing = 6 };
    private readonly StackPanel _body = new() { Spacing = 14 };
    private readonly TextBlock _note = Ui.Caption(string.Empty);

    public RecordingView(string directory, string microphone, string systemSound, string? warning, Control? themeButton)
    {
        _state.Text = "Идёт запись";
        Stop = Ui.PrimaryButton("Остановить запись", danger: true);
        Next = Ui.PrimaryButton("Новая встреча");
        Next.IsVisible = false;

        var time = Ui.Card("Время записи", _elapsed, Ui.Caption(directory));
        var levels = Ui.Card(
            "Уровни",
            Level("«Я»", microphone, Ui.Microphone, _me),
            Level("«Собеседники»", systemSound, Ui.Speaker, _others));
        var transcript = Ui.Card(
            "Транскрипт",
            _count,
            new Border
            {
                Background = Ui.Inset,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10),
                MinHeight = 120,
                Child = _lines,
            });

        _body.Children.Add(Ui.Header("Запись встречи", Ui.Pill(_state, _dot), themeButton));
        _body.Children.Add(time);
        _body.Children.Add(levels);
        _body.Children.Add(transcript);
        _body.Children.Add(Stop);
        _body.Children.Add(Next);
        _body.Children.Add(_note);
        _note.Text = warning ?? string.Empty;
        _note.Foreground = Ui.Amber;
        Content = new ScrollViewer { Content = new Border { Padding = new Thickness(20), Child = _body } };
    }

    public Button Stop { get; }

    public Button Next { get; }

    public void Update(TimeSpan elapsed, ProgressSnapshot snapshot)
    {
        _elapsed.Text = elapsed.ToString(@"hh\:mm\:ss", System.Globalization.CultureInfo.InvariantCulture);
        _me.Value = Ui.MeterValue(snapshot.MePeak);
        _others.Value = Ui.MeterValue(snapshot.OthersPeak);
        _count.Text = snapshot.Utterances == 0 ? "Фраз пока нет" : $"Распознано фраз: {snapshot.Utterances}";
        _lines.Children.Clear();

        foreach (string line in snapshot.Lines)
        {
            _lines.Children.Add(Line(line));
        }
    }

    /// <summary>
    /// Остановка идёт: последние фразы дописываются.
    /// </summary>
    public void ShowStopping(string text)
    {
        Stop.IsEnabled = false;
        _state.Text = text;
        _dot.Fill = Ui.Amber;
    }

    /// <summary>
    /// Запись кончилась: итог и «Новая встреча».
    /// </summary>
    public void ShowFinished(string summary, string? failure)
    {
        Stop.IsVisible = false;
        _state.Text = failure is null ? "Запись закончилась" : "Запись прервана";
        _dot.Fill = failure is null ? Ui.Green : Ui.Red;
        _me.Value = 0;
        _others.Value = 0;
        _body.Children.Insert(_body.Children.IndexOf(Next), Ui.Card("Итог", Ui.Caption(failure is null ? summary : $"{failure}\n{summary}", Ui.Text)));
        Next.IsVisible = true;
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
