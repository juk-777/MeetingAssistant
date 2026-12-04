using MeetingAssistant.Infrastructure.Audio;

namespace MeetingAssistant.Desktop.Form;

/// <summary>
/// Состояние формы окна записи без элементов окна: что выбрано, когда можно начать, что запомнить и что передать
/// записи.
/// </summary>
internal sealed class RecordingForm
{
    public RecordingForm(WindowArguments arguments, WindowSettings settings, AudioDeviceList devices)
    {
        Name = arguments.Name ?? string.Empty;
        Glossary = arguments.Glossary;
        Screen = arguments.Screen;
        Session = arguments.Session;
        Microphones = ChannelSelection.Build(devices.Microphones, settings.Microphone);
        SystemSounds = ChannelSelection.Build(devices.SystemSounds, settings.SystemSound);
        Microphone = Microphones.Selected;
        SystemSound = SystemSounds.Selected;
        Notify = settings.Notify;
        Dark = settings.Dark;
    }

    public string Name { get; set; }

    /// <summary>
    /// Только из аргумента или выбора в форме: словарь прошлой встречи в чужую не подставляется.
    /// </summary>
    public string? Glossary { get; set; }

    public ScreenArgument? Screen { get; }

    /// <summary>
    /// Метка сессии, открывшей окно; <see langword="null"/> - окно открыто не сессией.
    /// </summary>
    public string? Session { get; }

    public ChannelSelection Microphones { get; }

    public ChannelSelection SystemSounds { get; }

    public DeviceOption Microphone { get; set; }

    public DeviceOption SystemSound { get; set; }

    public bool Notify { get; set; }

    public bool Dark { get; set; }

    /// <summary>
    /// Модель распознавания загружена и настройки проверены.
    /// </summary>
    public bool Ready { get; set; }

    /// <summary>
    /// Запись начата: дальше форма не меняется, а закрытие окна — остановка записи.
    /// </summary>
    public bool Started { get; private set; }

    public bool CanStart => Ready && !Started && !string.IsNullOrWhiteSpace(Name);

    public DeviceChoice Choice => new(Microphone.Id, SystemSound.Id);

    public WindowSettings Remembered =>
        new(ChannelSelection.Remember(Microphone), ChannelSelection.Remember(SystemSound), Notify, Dark);

    public void MarkStarted() => Started = true;

    /// <summary>
    /// Аргументы окна следующей встречи: та же форма и метка сессии, устройства - из запомненного.
    /// </summary>
    public WindowArguments Next() => new(Name, Glossary, Screen, Session);
}
