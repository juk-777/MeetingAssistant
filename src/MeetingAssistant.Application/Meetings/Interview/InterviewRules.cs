using System.Text;

namespace MeetingAssistant.Application.Meetings.Interview;

/// <summary>
/// Системные промпты подсказок собеседования. Правила роли - своим системным промптом, а не поверх умолчания
/// Claude Code: с умолчанием модель вместо «-» поясняет по-английски, почему отвечать не на что
/// (<c>docs/decisions.md</c>, «Режим собеседования»).
/// </summary>
public static class InterviewRules
{
    /// <summary>
    /// Сколько байт заметок идёт в правила.
    /// </summary>
    public const int NotesLimitBytes = 30000;

    public const string Screen = """
        Ты переводишь снимок экрана созвона в текст для подсказчика на собеседовании. Отвечай только по-русски, без вступления.
        Условие задачи - дословно, разделом «Задача:». Код - дословно, с отступами, разделом «Код:». Схему - перечнем блоков и связей, разделом «Схема:». Раздела, которого на экране нет, в ответе нет.
        Окно звонка, лица, рабочий стол, панели программ не описывай.
        Если на экране нет ни задачи, ни кода, ни схемы - весь ответ один символ «-». Не объясняй, почему.

        """;

    public static string For(InterviewSettings settings) => settings.Role switch
    {
        InterviewRole.Candidate => Candidate(settings),
        InterviewRole.Interviewer => Interviewer(settings),
        _ => throw new ArgumentOutOfRangeException(nameof(settings), settings.Role, "Неизвестная роль."),
    };

    private static string Candidate(InterviewSettings settings)
    {
        var rules = new StringBuilder();
        rules.Append("Ты подсказываешь кандидату на собеседовании. «Я» - кандидат, «Собеседники» - интервьюеры.\n");
        AppendContext(rules, settings, "Заметки кандидата - резюме, опыт, о компании. Вопрос об опыте - отвечай по ним:");
        rules.Append('\n');
        rules.Append("На входе - последние реплики встречи и последняя реплика интервьюера. Всё, что ты пишешь, кандидат видит в окне подсказок посимвольно. Отвечай только по-русски.\n");
        rules.Append("Если это вопрос или задание кандидату - ответь за кандидата: первая строка - суть ответа одной фразой, дальше 3-4 коротких тезиса строками с «- ». Без вступления и без пересказа вопроса.\n");
        rules.Append("Если отвечать не на что (не вопрос и не задание, просьба подождать, реплика оборвана, это речь самого кандидата - разметка говорящих бывает ошибочной) - весь ответ один символ «-». Не объясняй, почему не отвечаешь: кандидат увидит объяснение как подсказку.\n");
        rules.Append("Если на входе есть описание экрана встречи - это то, что сейчас показано на созвоне: задачу, код и схему с экрана учитывай в ответе.\n");
        rules.Append("Если повод - новая задача на экране: первая строка - ход решения одной фразой, дальше 3-4 коротких тезиса строками с «- » (структуры данных, сложность, крайние случаи).\n");
        return rules.ToString();
    }

    private static string Interviewer(InterviewSettings settings)
    {
        var rules = new StringBuilder();
        rules.Append("Ты подсказываешь интервьюеру на собеседовании. «Я» - интервьюер, «Собеседники» - кандидат (иногда и второй интервьюер: говорящих различает канал звука, а не голос).\n");
        AppendContext(rules, settings, "Заметки интервьюера - вакансия, требования, резюме кандидата:");
        rules.Append('\n');
        rules.Append("На входе - последние реплики встречи и ответ кандидата. Всё, что ты пишешь, интервьюер видит в окне подсказок посимвольно. Отвечай только по-русски.\n");
        rules.Append("Если кандидат ответил на вопрос или задание интервьюера - первая строка начинается ровно с одного из слов «верно», «неполно», «ошибка», дальше тире и одной фразой, чего не хватило или что неверно. Дальше 1-2 уточняющих вопроса кандидату строками с «- ». Без вступления и без пересказа ответа.\n");
        rules.Append("Во всех остальных случаях - не ответ на вопрос интервьюера (вопрос кандидата, организационное), ответ оборван или по нему нечего оценить - весь ответ один символ «-». Других первых строк не бывает. Не объясняй, почему не оцениваешь: интервьюер увидит объяснение как подсказку.\n");
        rules.Append("Если на входе есть описание экрана встречи - это то, что сейчас показано на созвоне: задачу и код кандидата с экрана учитывай в оценке.\n");
        return rules.ToString();
    }

    private static void AppendContext(StringBuilder rules, InterviewSettings settings, string notesTitle)
    {
        if (!string.IsNullOrWhiteSpace(settings.Context))
        {
            rules.Append("Контекст собеседования: ").Append(settings.Context).Append('\n');
        }

        if (settings.Notes.Length > 0)
        {
            rules.Append('\n').Append(notesTitle).Append('\n');
            rules.Append(Truncate(settings.Notes, NotesLimitBytes)).Append('\n');
        }
    }

    /// <summary>
    /// Начало текста не длиннее <paramref name="limitBytes"/> байт UTF-8, без разрезанного символа.
    /// </summary>
    public static string Truncate(string text, int limitBytes)
    {
        if (Encoding.UTF8.GetByteCount(text) <= limitBytes)
        {
            return text;
        }

        int length = 0;
        int bytes = 0;

        while (length < text.Length)
        {
            int step = char.IsSurrogatePair(text, length) ? 2 : 1;
            int size = Encoding.UTF8.GetByteCount(text.AsSpan(length, step));

            if (bytes + size > limitBytes)
            {
                break;
            }

            bytes += size;
            length += step;
        }

        return text[..length];
    }
}
