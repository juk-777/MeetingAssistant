namespace MeetingAssistant.Desktop.Form;

/// <summary>
/// Файлы-отметки, по которым окно говорит со скриптами скилла.
/// </summary>
internal static class MeetingMarkers
{
    /// <summary>
    /// Отметка встречи: всплывающие уведомления подсказок включены (её проверяет <c>meeting-notify</c>).
    /// </summary>
    public const string Notify = "notify";

    /// <summary>
    /// Отметка корня встреч: окно закрыли без старта (её ждёт <c>meeting-start</c>, чтобы не ждать срока).
    /// </summary>
    public const string WindowClosed = "window-closed";

    public static void MarkNotify(string meetingDirectory, bool enabled)
    {
        if (enabled)
        {
            File.WriteAllBytes(Path.Combine(meetingDirectory, Notify), []);
        }
    }

    /// <summary>
    /// Окно закрывается: без старта — отметка в корне встреч, если корень известен и абсолютен.
    /// </summary>
    public static void MarkClosed(string? meetingsRoot, bool started)
    {
        if (!started && !string.IsNullOrEmpty(meetingsRoot) && Path.IsPathFullyQualified(meetingsRoot) && Directory.Exists(meetingsRoot))
        {
            File.WriteAllBytes(Path.Combine(meetingsRoot, WindowClosed), []);
        }
    }
}
