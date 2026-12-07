using MeetingAssistant.Application.Meetings.Interview;
using MeetingAssistant.Infrastructure.Audio;
using MeetingAssistant.Infrastructure.Hints;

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
        Mode = arguments.Mode;
        Context = arguments.Context ?? string.Empty;
        Notes = [.. arguments.Notes];
        HintModel = KnownModel(arguments.HintModel ?? settings.HintModel, WindowSettings.DefaultHintModel);
        ScreenModel = KnownModel(arguments.ScreenModel ?? settings.ScreenModel, WindowSettings.DefaultScreenModel);

        // Ключи меняют только своё место: запуск из Git Bash не стирает запомненный WSL, и наоборот. WSL без пути
        // к claude не годится: wsl.exe не читает профиль, и claude из PATH внутри не находится.
        ClaudePath = settings.ClaudePath;
        ClaudeWsl = settings.ClaudeWsl;
        ClaudePlace = settings.ClaudePlace;

        if (arguments.ClaudeWsl is { } distribution && arguments.ClaudePath is { } wslPath)
        {
            ClaudeWsl = new WslClaude(distribution, wslPath);
            ClaudePlace = ClaudePlace.Wsl;
        }
        else if (arguments.ClaudeWsl is null && arguments.ClaudePath is { } path)
        {
            ClaudePath = path;
            ClaudePlace = ClaudePlace.Os;
        }

        if (ClaudeWsl is null)
        {
            ClaudePlace = ClaudePlace.Os;
        }
    }

    public string Name { get; set; }

    /// <summary>
    /// Только из аргумента или выбора в форме: словарь прошлой встречи в чужую не подставляется.
    /// </summary>
    public string? Glossary { get; set; }

    /// <summary>
    /// Снимать экран; <see langword="null"/> - не снимать. Снимки описывает только режим собеседования.
    /// </summary>
    public ScreenArgument? Screen { get; set; }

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
    /// Режим собеседования; <see langword="null"/> - рабочая встреча.
    /// </summary>
    public InterviewRole? Mode { get; set; }

    /// <summary>
    /// Поля режима (контекст, заметки, модели, экран) действуют только на собеседовании.
    /// </summary>
    public bool InterviewEnabled => Mode is not null;

    public string Context { get; set; }

    /// <summary>
    /// Файлы заметок в порядке выбора.
    /// </summary>
    public List<string> Notes { get; }

    public string HintModel { get; set; }

    public string ScreenModel { get; set; }

    /// <summary>
    /// Путь к <c>claude</c> самой ОС; <see langword="null"/> - из <c>PATH</c>.
    /// </summary>
    public string? ClaudePath { get; }

    /// <summary>
    /// <c>claude</c> в WSL; <see langword="null"/> - не известен, выбрать WSL нельзя.
    /// </summary>
    public WslClaude? ClaudeWsl { get; private set; }

    public ClaudePlace ClaudePlace { get; set; }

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

    /// <summary>
    /// Экран снимается только на собеседовании: без режима его снимки никто не описывает.
    /// </summary>
    public ScreenArgument? RecordedScreen => InterviewEnabled ? Screen : null;

    public ClaudeLocation Claude => ClaudePlace == ClaudePlace.Wsl && ClaudeWsl is { } wsl
        ? new ClaudeLocation(wsl.Path, wsl.Distribution)
        : new ClaudeLocation(ClaudePath, null);

    public WindowSettings Remembered =>
        new(ChannelSelection.Remember(Microphone), ChannelSelection.Remember(SystemSound), Notify, Dark)
        {
            HintModel = KnownModel(HintModel, WindowSettings.DefaultHintModel),
            ScreenModel = KnownModel(ScreenModel, WindowSettings.DefaultScreenModel),
            ClaudePath = ClaudePath,
            ClaudeWsl = ClaudeWsl,
            ClaudePlace = ClaudePlace,
        };

    public void MarkStarted() => Started = true;

    /// <summary>
    /// Форма нашла <c>claude</c> в WSL сама; известный (из ключей окна или запомненный) не подменяется.
    /// </summary>
    public void FoundWsl(WslClaude found) => ClaudeWsl ??= found;

    /// <summary>
    /// Режим собеседования для записи; <see langword="null"/> - рабочая встреча.
    /// </summary>
    /// <param name="notes">Заметки, уже склеенные (<see cref="InterviewNotes.Read"/>).</param>
    public InterviewSettings? Interview(string notes) => Mode is { } mode
        ? new InterviewSettings(
            mode,
            Context.Trim(),
            notes,
            KnownModel(HintModel, WindowSettings.DefaultHintModel),
            KnownModel(ScreenModel, WindowSettings.DefaultScreenModel))
        : null;

    /// <summary>
    /// Аргументы окна следующей встречи: та же форма, метка сессии и место <c>claude</c>, устройства - из запомненного.
    /// </summary>
    public WindowArguments Next()
    {
        ClaudeLocation claude = Claude;

        return new WindowArguments(Name, Glossary, Screen, Session)
        {
            Mode = Mode,
            Context = Context.Length > 0 ? Context : null,
            Notes = [.. Notes],
            HintModel = HintModel,
            ScreenModel = ScreenModel,
            ClaudePath = claude.Path,
            ClaudeWsl = claude.WslDistribution,
        };
    }

    // Модель не из списка формы (запомненная старым окном, из ключа окна) claude не понял бы: ошибка вылезла бы только
    // строкой в панели на каждой подсказке, уже на собеседовании.
    // null - поле window.json, стёртое руками: System.Text.Json кладёт его и в ненулевое свойство.
    private static string KnownModel(string? model, string fallback) =>
        model?.Trim() is { } trimmed && WindowSettings.Models.Contains(trimmed) ? trimmed : fallback;
}
