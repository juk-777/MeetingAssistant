using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace MeetingAssistant.Desktop.Views;

/// <summary>
/// Цвета и общие элементы окна записи: фон, карточки, акцентный цвет кнопок — в светлой и тёмной теме.
/// </summary>
/// <remarks>
/// Кисти общие для всех элементов окна, смена темы меняет их цвет на месте: элементы перерисовываются сами.
/// </remarks>
internal static class Ui
{
    public static readonly Color LightAccent = Color.Parse("#3B5BDB");
    public static readonly Color DarkAccent = Color.Parse("#4C6EF5");

    public static readonly SolidColorBrush Background = new();
    public static readonly SolidColorBrush Surface = new();
    public static readonly SolidColorBrush Border = new();
    public static readonly SolidColorBrush Text = new();
    public static readonly SolidColorBrush Muted = new();
    public static readonly SolidColorBrush AccentBrush = new();
    public static readonly SolidColorBrush Green = new();
    public static readonly SolidColorBrush Red = new();
    public static readonly SolidColorBrush Amber = new();
    public static readonly SolidColorBrush Track = new();
    public static readonly SolidColorBrush Inset = new();
    public static readonly SolidColorBrush Danger = new();
    public static readonly SolidColorBrush DangerHover = new();
    public static readonly SolidColorBrush DangerPressed = new();

    private const string MicrophoneIcon =
        "M12 14a3 3 0 0 0 3-3V5a3 3 0 0 0-6 0v6a3 3 0 0 0 3 3zm5-3a5 5 0 0 1-10 0H5a7 7 0 0 0 6 6.92V21h2v-3.08A7 7 0 0 0 19 11z";

    private const string MoonIcon = "M12 3a9 9 0 1 0 9 9 7 7 0 0 1-9-9z";

    private const string SunIcon =
        "M12 7a5 5 0 1 0 0 10 5 5 0 0 0 0-10zM11 1h2v3h-2zM11 20h2v3h-2zM1 11h3v2H1zM20 11h3v2h-3zM4.22 5.64l1.42-1.42 2.12 2.12-1.42 1.42zM16.24 17.66l1.42-1.42 2.12 2.12-1.42 1.42zM4.22 18.36l2.12-2.12 1.42 1.42-2.12 2.12zM16.24 6.34l2.12-2.12 1.42 1.42-2.12 2.12z";

    private const string SpeakerIcon =
        "M3 9v6h4l5 5V4L7 9H3zm13.5 3A4.5 4.5 0 0 0 14 7.97v8.05A4.47 4.47 0 0 0 16.5 12zM14 3.23v2.06a7 7 0 0 1 0 13.42v2.06A9 9 0 0 0 14 3.23z";

    public static Geometry Microphone { get; } = Geometry.Parse(MicrophoneIcon);

    public static Geometry Speaker { get; } = Geometry.Parse(SpeakerIcon);

    static Ui() => ApplyTheme(dark: false);

    public static bool Dark { get; private set; }

    /// <summary>
    /// Тема поменялась: кнопки темы перерисовывают подпись.
    /// </summary>
    public static event EventHandler? ThemeChanged;

    /// <summary>
    /// Цвета темы — в общие кисти; тему Fluent у элементов переключает вызывающий.
    /// </summary>
    public static void ApplyTheme(bool dark)
    {
        Dark = dark;
        Set(Background, dark ? "#0E121A" : "#F3F5F9");
        Set(Surface, dark ? "#171D28" : "#FFFFFF");
        Set(Border, dark ? "#273042" : "#E3E7EF");
        Set(Text, dark ? "#E8ECF4" : "#1B2230");
        Set(Muted, dark ? "#98A2B3" : "#667085");
        Set(AccentBrush, dark ? "#91A7FF" : "#3B5BDB");
        Set(Danger, "#E03131");
        Set(DangerHover, dark ? "#F03E3E" : "#C92A2A");
        Set(DangerPressed, dark ? "#C92A2A" : "#A61E1E");
        Set(Green, dark ? "#38D9A9" : "#12B886");
        Set(Red, dark ? "#FF6B6B" : "#E03131");
        Set(Amber, dark ? "#FFC078" : "#B76E00");
        Set(Track, dark ? "#232B3A" : "#E9EDF5");
        Set(Inset, dark ? "#121823" : "#F3F5F9");
        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Кнопка «Светлая / Тёмная» для шапки: показывает тему, на которую переключит.
    /// </summary>
    public static Button ThemeButton(Action<bool> switchTo)
    {
        var icon = new PathIcon { Width = 14, Height = 14, Foreground = Text };
        var label = new TextBlock { FontSize = 12, Foreground = Text, VerticalAlignment = VerticalAlignment.Center };
        var button = new Button
        {
            Background = Surface,
            BorderBrush = Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(10, 5),
            VerticalAlignment = VerticalAlignment.Top,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { icon, label } },
        };

        void Show()
        {
            icon.Data = Geometry.Parse(Dark ? SunIcon : MoonIcon);
            label.Text = Dark ? "Светлая" : "Тёмная";
        }

        Show();
        ThemeChanged += (_, _) => Show();
        button.Click += (_, _) => switchTo(!Dark);
        return button;
    }

    /// <summary>
    /// Шапка окна одной строкой: заголовок, плашка состояния, справа — кнопка темы.
    /// </summary>
    public static DockPanel Header(string title, Control status, Control? right = null)
    {
        var header = new DockPanel { LastChildFill = true };

        if (right is not null)
        {
            DockPanel.SetDock(right, Dock.Right);
            right.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(right);
        }

        status.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children =
            {
                new TextBlock
                {
                    Text = title,
                    FontSize = 18,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = Text,
                    VerticalAlignment = VerticalAlignment.Center,
                },
                status,
            },
        });
        return header;
    }

    /// <summary>
    /// Строка «подпись слева — элемент справа».
    /// </summary>
    public static DockPanel Row(Control left, Control right)
    {
        DockPanel.SetDock(right, Dock.Right);
        right.VerticalAlignment = VerticalAlignment.Center;
        left.VerticalAlignment = VerticalAlignment.Center;
        return new DockPanel { LastChildFill = true, Children = { right, left } };
    }

    /// <summary>
    /// Белая карточка с заголовком раздела.
    /// </summary>
    public static Border Card(string title, params Control[] children)
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(CardTitle(title));
        panel.Children.AddRange(children);
        return CardFrame(panel);
    }

    public static TextBlock CardTitle(string title) => new()
    {
        Text = title.ToUpperInvariant(),
        FontSize = 11,
        FontWeight = FontWeight.SemiBold,
        LetterSpacing = 0.6,
        Foreground = Muted,
    };

    /// <summary>
    /// Рамка карточки вокруг готового содержимого — для карточки, которая растягивается на свободное место.
    /// </summary>
    public static Border CardFrame(Control child) => new()
    {
        Background = Surface,
        BorderBrush = Border,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(12),
        Padding = new Thickness(14, 12),
        Child = child,
    };

    /// <summary>
    /// Подпись поля с иконкой слева.
    /// </summary>
    public static Control FieldLabel(string text, Geometry? icon = null)
    {
        var label = new TextBlock { Text = text, FontWeight = FontWeight.SemiBold, Foreground = Text, VerticalAlignment = VerticalAlignment.Center };

        if (icon is null)
        {
            return label;
        }

        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { Icon(icon, AccentBrush), label },
        };
    }

    public static PathIcon Icon(Geometry geometry, IBrush brush) =>
        new() { Data = geometry, Width = 16, Height = 16, Foreground = brush };

    public static TextBlock Caption(string text, IBrush? brush = null) => new()
    {
        Text = text,
        FontSize = 12,
        Foreground = brush ?? Muted,
        TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>
    /// Плашка состояния: точка цвета состояния и текст.
    /// </summary>
    public static Border Pill(TextBlock text, Ellipse dot) => new()
    {
        Background = Surface,
        BorderBrush = Border,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(999),
        Padding = new Thickness(10, 4),
        HorizontalAlignment = HorizontalAlignment.Left,
        Child = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { dot, text },
        },
    };

    public static Ellipse Dot(IBrush brush) => new() { Width = 8, Height = 8, Fill = brush, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>
    /// Главная кнопка экрана: во всю ширину, акцентная.
    /// </summary>
    /// <remarks>
    /// Цвет — стилем «accent» темы Fluent (акцент палитры), а не своим фоном кнопки: свой фон тема не меняла бы при
    /// наведении и нажатии. Кнопка остановки красная — тем же стилем с переопределёнными цветами.
    /// </remarks>
    public static Button PrimaryButton(string text, bool danger = false)
    {
        var button = new Button
        {
            Content = text,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Height = 44,
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            CornerRadius = new CornerRadius(10),
            Classes = { "accent" },
        };

        if (danger)
        {
            button.Resources["AccentButtonBackground"] = Danger;
            button.Resources["AccentButtonBackgroundPointerOver"] = DangerHover;
            button.Resources["AccentButtonBackgroundPressed"] = DangerPressed;
        }

        return button;
    }

    /// <summary>
    /// Второстепенная кнопка в цветах карточки.
    /// </summary>
    public static Button SecondaryButton(string text) => new()
    {
        Content = text,
        Background = Surface,
        BorderBrush = Border,
        BorderThickness = new Thickness(1),
        Foreground = Text,
        CornerRadius = new CornerRadius(4),
        Margin = new Thickness(8, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Center,
    };

    /// <summary>
    /// Полоса уровня канала.
    /// </summary>
    public static ProgressBar Meter(IBrush brush) => new()
    {
        Minimum = 0,
        Maximum = 1,
        Height = 10,
        MinHeight = 10,
        CornerRadius = new CornerRadius(5),
        Foreground = brush,
        Background = Track,
    };

    /// <summary>
    /// Пик канала (0..1) — на шкалу полосы: децибелы от −60 до 0, чтобы речь была видна, а не жалась к нулю.
    /// </summary>
    public static double MeterValue(float peak) =>
        peak <= 0 ? 0 : Math.Clamp((20 * Math.Log10(peak) + 60) / 60, 0, 1);

    private static void Set(SolidColorBrush brush, string color) => brush.Color = Color.Parse(color);
}
