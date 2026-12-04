namespace MeetingAssistant.Application.Meetings.Interview;

/// <summary>
/// Роль «Я» на собеседовании.
/// </summary>
public enum InterviewRole
{
    Candidate,
    Interviewer,
}

/// <summary>
/// Режим собеседования одной встречи.
/// </summary>
/// <param name="Role">Роль «Я».</param>
/// <param name="Context">Контекст собеседования одной строкой; пусто - без контекста.</param>
/// <param name="Notes">Заметки подряд, каждая под заголовком <c># &lt;имя файла&gt;</c>; пусто - без заметок.</param>
/// <param name="Model">Модель подсказок.</param>
/// <param name="ScreenModel">Модель описания экрана.</param>
/// <param name="Notify">Первая строка подсказки всплывает уведомлением.</param>
public sealed record InterviewSettings(
    InterviewRole Role,
    string Context,
    string Notes,
    string Model,
    string ScreenModel,
    bool Notify);
