using System.Text.Json;
using System.Text.Json.Serialization;

namespace MeetingAssistant.Desktop.Form;

/// <summary>
/// Что окно помнит между встречами (<c>window.json</c>): устройства, уведомления, тему, модели подсказок и где
/// запускать <c>claude</c>. Режим собеседования, контекст, заметки и экран не запоминаются: они относятся к одной
/// встрече, и запомненный режим тихо превратил бы следующую рабочую встречу в собеседование.
/// </summary>
/// <param name="Microphone">Микрофон «Я»; <see langword="null"/> — по умолчанию.</param>
/// <param name="SystemSound">Устройство вывода «Собеседников»; <see langword="null"/> — по умолчанию.</param>
/// <param name="Notify">Всплывающие уведомления подсказок.</param>
/// <param name="Dark">Тёмная тема окна; по умолчанию — светлая.</param>
internal sealed record WindowSettings(RememberedDevice? Microphone, RememberedDevice? SystemSound, bool Notify, bool Dark = false)
{
    public const string DefaultHintModel = "opus";
    public const string DefaultScreenModel = "haiku";

    /// <summary>
    /// Модели на выбор в форме - псевдонимы последних моделей, которые понимает <c>claude --model</c>.
    /// </summary>
    public static readonly IReadOnlyList<string> Models = ["fable", "opus", "sonnet", "haiku"];

    public static readonly WindowSettings Defaults = new(null, null, false);

    public string HintModel { get; init; } = DefaultHintModel;

    public string ScreenModel { get; init; } = DefaultScreenModel;

    /// <summary>
    /// Путь к <c>claude</c> самой ОС; <see langword="null"/> - из <c>PATH</c>.
    /// </summary>
    public string? ClaudePath { get; init; }

    /// <summary>
    /// <c>claude</c> в WSL; <see langword="null"/> - не известен.
    /// </summary>
    public WslClaude? ClaudeWsl { get; init; }

    /// <summary>
    /// Последний выбор, где запускать <c>claude</c> в Windows.
    /// </summary>
    public ClaudePlace ClaudePlace { get; init; }
}

/// <summary>
/// <c>claude</c> внутри WSL.
/// </summary>
/// <param name="Distribution">Дистрибутив.</param>
/// <param name="Path">Путь внутри дистрибутива: <c>wsl.exe</c> не читает профиль, и <c>PATH</c> там без него.</param>
internal sealed record WslClaude(string Distribution, string Path);

/// <summary>
/// Где запускать <c>claude</c>.
/// </summary>
internal enum ClaudePlace
{
    /// <summary>
    /// В самой ОС.
    /// </summary>
    Os,

    /// <summary>
    /// В WSL (только Windows).
    /// </summary>
    Wsl,
}

/// <summary>
/// Выбранное устройство.
/// </summary>
/// <param name="Id">По нему устройство ищется среди активных и открывается.</param>
/// <param name="Name">Подпись — только для строки «не найдено».</param>
internal sealed record RememberedDevice(string Id, string Name);

/// <summary>
/// Файл <c>window.json</c> пользователя — вне каталога установки: обновление приложения заменяет его целиком.
/// </summary>
internal sealed class WindowSettingsFile(string path)
{
    public const string FileName = "window.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public string Path { get; } = path;

    /// <summary>
    /// Windows — <c>%LOCALAPPDATA%\MeetingAssistant</c>, Linux — <c>${XDG_CONFIG_HOME:-~/.config}/meeting-assistant</c>.
    /// </summary>
    public static WindowSettingsFile ForUser()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowSettingsFile(System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MeetingAssistant", FileName));
        }

        string? config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");

        if (string.IsNullOrEmpty(config))
        {
            config = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        }

        return new WindowSettingsFile(System.IO.Path.Combine(config, "meeting-assistant", FileName));
    }

    /// <summary>
    /// Нет файла или он нечитаем — всё по умолчанию: настройки окна не стоят отказа в записи.
    /// </summary>
    public WindowSettings Read()
    {
        try
        {
            return File.Exists(Path)
                ? JsonSerializer.Deserialize<WindowSettings>(File.ReadAllText(Path), Json) ?? WindowSettings.Defaults
                : WindowSettings.Defaults;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return WindowSettings.Defaults;
        }
    }

    /// <summary>
    /// Тема — в файл сразу; устройства в файле остаются сохранёнными «Начать запись», а не выбранными в форме без старта.
    /// </summary>
    public void RememberTheme(bool dark) => Write(Read() with { Dark = dark });

    public void Write(WindowSettings settings)
    {
        string? directory = System.IO.Path.GetDirectoryName(Path);

        if (!string.IsNullOrEmpty(directory))
        {
            _ = Directory.CreateDirectory(directory);
        }

        File.WriteAllText(Path, JsonSerializer.Serialize(settings, Json));
    }
}
