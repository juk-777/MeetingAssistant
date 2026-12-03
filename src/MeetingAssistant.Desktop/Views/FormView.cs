using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using MeetingAssistant.Desktop.Form;

namespace MeetingAssistant.Desktop.Views;

/// <summary>
/// Форма старта: встреча, устройства, уведомления, кнопка «Начать запись» и строка состояния.
/// </summary>
internal sealed class FormView : UserControl
{
    private readonly TextBlock _status = new() { Foreground = Ui.Text, FontSize = 13 };
    private readonly Ellipse _dot = Ui.Dot(Ui.Muted);
    private readonly TextBlock _problem = Ui.Caption(string.Empty, Ui.Red);

    public FormView(RecordingForm form, string? devicesError, string? argumentsError, Control? themeButton)
    {
        Start = Ui.PrimaryButton("Начать запись");
        Start.IsEnabled = false;

        var name = new TextBox { Text = form.Name, PlaceholderText = "Например: обсуждение релиза" };
        name.TextChanged += (_, _) =>
        {
            form.Name = name.Text ?? string.Empty;
            Changed?.Invoke(this, EventArgs.Empty);
        };

        var glossary = new TextBox { Text = form.Glossary, PlaceholderText = "Не выбран — без словаря" };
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

        var meeting = Ui.Card(
            "Встреча",
            Ui.FieldLabel("Имя"),
            name,
            Ui.FieldLabel("Словарь терминов"),
            new DockPanel { LastChildFill = true, Children = { browse, glossary } });

        List<Control> channels =
        [
            Channel("«Я» — ваш микрофон", Ui.Microphone, form.Microphones, option => form.Microphone = option),
            Channel("«Собеседники» — звук, который вы слышите", Ui.Speaker, form.SystemSounds, option => form.SystemSound = option),
        ];

        if (devicesError is not null)
        {
            channels.Add(Ui.Caption(devicesError, Ui.Red));
        }

        var sound = Ui.Card("Звук", [.. channels]);

        var notify = new ToggleSwitch
        {
            IsChecked = form.Notify,
            OnContent = "Включены",
            OffContent = "Выключены",
        };
        notify.IsCheckedChanged += (_, _) => form.Notify = notify.IsChecked == true;
        var hints = Ui.Card(
            "Подсказки",
            Ui.FieldLabel("Всплывающие уведомления"),
            Ui.Caption("Суть подсказки поверх звонка. На показанном собеседникам экране она тоже видна."),
            notify);

        var body = new StackPanel { Spacing = 14 };
        body.Children.Add(Ui.Header("Запись встречи", Ui.Pill(_status, _dot), themeButton));

        if (argumentsError is not null)
        {
            body.Children.Add(Ui.Caption(argumentsError, Ui.Red));
        }

        body.Children.Add(meeting);
        body.Children.Add(sound);
        body.Children.Add(hints);

        if (form.Screen is not null)
        {
            string monitor = form.Screen.Monitor?.ToString(CultureInfo.InvariantCulture) ?? "основной";
            body.Children.Add(Ui.Caption($"Экран снимается: монитор {monitor} (из /meeting start)."));
        }

        body.Children.Add(Start);
        body.Children.Add(_problem);
        Content = new ScrollViewer { Content = new Border { Padding = new Thickness(20), Child = body } };
    }

    /// <summary>
    /// Имя изменилось — доступность «Начать запись» пересчитывается.
    /// </summary>
    public event EventHandler? Changed;

    public Button Start { get; }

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
    public void SetProblem(string text) => _problem.Text = text;

    public void SetCanStart(bool canStart) => Start.IsEnabled = canStart;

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
