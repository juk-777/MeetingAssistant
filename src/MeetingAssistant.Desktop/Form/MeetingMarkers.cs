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

    public static void MarkClosed(string meetingsRoot, RecordingForm form)
    {
        if (!form.Started && Directory.Exists(meetingsRoot))
        {
            File.WriteAllBytes(Path.Combine(meetingsRoot, WindowClosed), []);
        }
    }
}
