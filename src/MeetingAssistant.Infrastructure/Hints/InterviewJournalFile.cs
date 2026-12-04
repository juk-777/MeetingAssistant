using MeetingAssistant.Application.Meetings.Interview;
using MeetingAssistant.Infrastructure.Storage;

namespace MeetingAssistant.Infrastructure.Hints;

/// <summary>
/// Журнал подсказок роли в каталоге встречи: <c>candidate.md</c> или <c>interviewer.md</c>. Запись -
/// <c>## &lt;таймкод&gt; &lt;повод&gt;</c>, пустая строка, ответ, пустая строка; её читает протокол сессии.
/// </summary>
public sealed class InterviewJournalFile(string meetingDirectory, InterviewRole role) : IInterviewJournal
{
    public string Path { get; } = System.IO.Path.Combine(meetingDirectory, FileName(role));

    public static string FileName(InterviewRole role) => role switch
    {
        InterviewRole.Candidate => "candidate.md",
        InterviewRole.Interviewer => "interviewer.md",
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Неизвестная роль."),
    };

    public Task Append(string stamp, string reason, string body, CancellationToken cancellationToken) =>
        MeetingFileLine.Append(Path, $"## {stamp} {reason}\n\n{body}\n", cancellationToken);
}
