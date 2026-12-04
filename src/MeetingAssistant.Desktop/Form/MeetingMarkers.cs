using MeetingAssistant.Application.Meetings.Interview;
using MeetingAssistant.Infrastructure.Hints;

namespace MeetingAssistant.Desktop.Form;

/// <summary>
/// Файлы-отметки, по которым окно говорит со скриптами скилла.
/// </summary>
internal static class MeetingMarkers
{
    /// <summary>
    /// Отметка встречи: всплывающие уведомления подсказок включены (её проверяют <c>meeting-notify</c> сессии и
    /// <see cref="HintNotifier"/> панели).
    /// </summary>
    public const string Notify = HintNotifier.MarkerName;

    /// <summary>
    /// Отметка встречи: метка сессии, открывшей окно (по ней <c>meeting-next</c> узнаёт встречу «Новой встречи»).
    /// </summary>
    public const string Session = "session";

    /// <summary>
    /// Отметка встречи: режим собеседования (<see cref="MarkMode"/>).
    /// </summary>
    public const string Mode = "mode.json";

    /// <summary>
    /// Отметка корня встреч: окно закрыли, и следующего окна оно не открыло. Внутри - метка сессии окна: по ней
    /// <c>meeting-start</c> и <c>meeting-next</c> отличают своё окно от чужого.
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
    /// Отметка встречи: режим собеседования. Сессия читает из неё только поле <c>mode</c> («Подключение»,
    /// «Протокол» скилла); рабочая встреча - без файла.
    /// </summary>
    public static void MarkMode(string meetingDirectory, InterviewRole? mode)
    {
        if (mode is { } role)
        {
            File.WriteAllText(Path.Combine(meetingDirectory, Mode), $"{{\"mode\": \"{WindowArguments.FormatMode(role)}\"}}\n");
        }
    }

    public static void MarkSession(string meetingDirectory, string? session)
    {
        if (session is not null)
        {
            File.WriteAllText(Path.Combine(meetingDirectory, Session), session);
        }
    }

    /// <summary>
    /// Окно закрывается, не передав встречи следующему окну: окно сессии - отметка с её меткой при любом закрытии
    /// (сессия ждёт, пока цепочка окон не кончится); окно без метки - пустая отметка, только если запись не начата.
    /// Пишется, если корень известен и абсолютен.
    /// </summary>
    public static void MarkClosed(string? meetingsRoot, bool started, string? session, bool handedOver)
    {
        if (handedOver || (session is null && started))
        {
            return;
        }

        if (!string.IsNullOrEmpty(meetingsRoot) && Path.IsPathFullyQualified(meetingsRoot) && Directory.Exists(meetingsRoot))
        {
            File.WriteAllText(Path.Combine(meetingsRoot, WindowClosed), session ?? string.Empty);
        }
    }
}
