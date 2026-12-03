using System.Text.Json;
using System.Text.Json.Serialization;

namespace MeetingAssistant.Desktop.Form;

/// <summary>
/// Что окно помнит между встречами (<c>window.json</c>): устройства, уведомления и тему.
/// </summary>
/// <param name="Microphone">Микрофон «Я»; <see langword="null"/> — по умолчанию.</param>
/// <param name="SystemSound">Устройство вывода «Собеседников»; <see langword="null"/> — по умолчанию.</param>
/// <param name="Notify">Всплывающие уведомления подсказок.</param>
/// <param name="Dark">Тёмная тема окна; по умолчанию — светлая.</param>
internal sealed record WindowSettings(RememberedDevice? Microphone, RememberedDevice? SystemSound, bool Notify, bool Dark = false)
{
    public static readonly WindowSettings Defaults = new(null, null, false);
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
