using System.Text;
using MeetingAssistant.SharedKernel;

namespace MeetingAssistant.Desktop.Form;

/// <summary>
/// Заметки собеседования одним текстом: каждая под заголовком <c># &lt;имя файла&gt;</c>.
/// </summary>
internal static class InterviewNotes
{
    public const string NotFoundCode = "Notes.NotFound";

    public static Result<string> Read(IReadOnlyList<string> files)
    {
        var notes = new StringBuilder();

        foreach (string file in files)
        {
            if (!File.Exists(file))
            {
                return Result.Failure<string>(new Error(NotFoundCode, $"Нет файла заметок: {file}"));
            }

            notes.Append("# ").Append(Path.GetFileName(file)).Append("\n\n");
            notes.Append(File.ReadAllText(file)).Append("\n\n");
        }

        return Result.Success(notes.ToString());
    }
}
