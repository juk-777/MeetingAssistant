using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace MeetingAssistant.Domain.Meetings;

/// <summary>
/// Вопрос без «?»: предложение, которое начинается с вопросительного слова или задания («каковы …», «назови …»).
/// </summary>
/// <remarks>
/// «?» ставит распознавание по интонации, а вопрос с вопросительным словом произносится с понижением тона, как
/// утверждение, и знак у него ненадёжен. Списки подобраны замером на записях созвонов и повторены в
/// <c>prototype/question_rule.py</c>: правка одного без другого делает замер не про продукт
/// (docs/measurements.md, «Вопрос без «?»»).
/// </remarks>
public static partial class QuestionStart
{
    private static readonly FrozenSet<string> Starts = FrozenSet.Create(
        StringComparer.Ordinal,
        "как", "какой", "какая", "какое", "какие", "каким", "какую", "каких", "какими", "каком", "какого", "какому",
        "каков", "какова", "каково", "каковы", "почему", "зачем", "отчего", "где", "куда", "откуда", "когда",
        "сколько", "кто", "кого", "кому", "кем", "ком", "что", "чего", "чему", "чем", "чей", "чья", "чье", "чьи",
        "назови", "назовите", "перечисли", "перечислите", "объясни", "объясните", "поясни", "поясните", "раскрой",
        "раскройте", "расскажи", "расскажите", "опиши", "опишите", "сравни", "сравните", "приведи", "приведите");

    /// <summary>
    /// Вводные слова перед вопросом: «а как …», «хорошо, какой …».
    /// </summary>
    private static readonly FrozenSet<string> Leading = FrozenSet.Create(
        StringComparer.Ordinal, "а", "и", "ну", "так", "вот", "хорошо", "ладно", "окей", "слушай", "слушайте");

    /// <summary>
    /// Предлог перед вопросительным словом: «для каких …», «на основании каких …».
    /// </summary>
    private static readonly FrozenSet<string> Prepositions = FrozenSet.Create(
        StringComparer.Ordinal,
        "в", "во", "на", "с", "со", "по", "для", "о", "об", "за", "из", "от", "к", "у", "при", "через", "про", "без",
        "до", "под", "над");

    /// <summary>
    /// Указательное слово после предлога делает начало утверждением: «в том, что …».
    /// </summary>
    private static readonly FrozenSet<string> Demonstratives = FrozenSet.Create(
        StringComparer.Ordinal,
        "том", "тот", "то", "той", "этом", "этот", "это", "этой", "так", "таком", "такой", "всем");

    /// <summary>
    /// Начала утверждений: связки («так что», «как бы») и «когда» с местоимением - время, а не вопрос. Слова связки
    /// идут подряд, без запятой: «так, что …» - вводное слово и вопрос. Сверяются с началом предложения и после
    /// каждого вводного слова. «Когда» - только с теми местоимениями, на которых замер нашёл ложные поводы: «когда вы
    /// сможете …» - частый вопрос собеседования.
    /// </summary>
    private static readonly string[][] Excluded =
    [
        ["так", "что"], ["так", "как"], ["вот", "что"], ["как", "бы"], ["как", "раз"], ["как", "я"], ["как", "мы"],
        ["когда", "я"], ["когда", "ты"], ["когда", "он"],
    ];

    private const string Comma = ",";

    /// <summary>
    /// Есть ли во фразе предложение, начатое как вопрос, не короче <see cref="WakePolicy.MinQuestionWords"/> слов
    /// без вводных. Предложения делятся по знакам конца, которые ставит распознавание, и по «:» («Второе задание:
    /// опишите …»).
    /// </summary>
    public static bool Matches(string text)
    {
        foreach (Match sentence in Sentence().Matches(text))
        {
            string[] tokens = Token().Matches(sentence.Value)
                .Select(token => token.Value.ToLowerInvariant().Replace('ё', 'е'))
                .ToArray();

            if (WordsAfterLeading(tokens) is { } rest &&
                rest.Length >= WakePolicy.MinQuestionWords &&
                StartsAsQuestion(rest))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Слова предложения после вводных и запятых за ними; <see langword="null"/> - начало утверждения.
    /// </summary>
    private static string[]? WordsAfterLeading(string[] tokens)
    {
        int start = SkipCommas(tokens, 0);

        while (true)
        {
            if (IsExcluded(tokens.AsSpan(start)))
            {
                return null;
            }

            if (start >= tokens.Length || !Leading.Contains(tokens[start]))
            {
                break;
            }

            start = SkipCommas(tokens, start + 1);
        }

        return tokens[start..].Where(token => token != Comma).ToArray();
    }

    // Предложение начинается с запятой, когда распознавание ставит её после точки: она связку не разрывает.
    private static int SkipCommas(string[] tokens, int start)
    {
        while (start < tokens.Length && tokens[start] == Comma)
        {
            start++;
        }

        return start;
    }

    private static bool StartsAsQuestion(ReadOnlySpan<string> words)
    {
        if (Starts.Contains(words[0]) || (words.Length > 1 && words[1] == "ли"))
        {
            return true;
        }

        return words.Length > 2 && Prepositions.Contains(words[0]) &&
               (Starts.Contains(words[1]) || (!Demonstratives.Contains(words[1]) && Starts.Contains(words[2])));
    }

    private static bool IsExcluded(ReadOnlySpan<string> words)
    {
        foreach (string[] excluded in Excluded)
        {
            if (words.StartsWith(excluded))
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"[^.!?…:]+")]
    private static partial Regex Sentence();

    // Слово с дефисом - одно слово: «что-то», «как-то» вопросом не начинают. Запятая - отдельный знак: она разрывает
    // связку («так, что …»).
    [GeneratedRegex(@"[\p{L}\p{N}]+(?:-[\p{L}\p{N}]+)*|,")]
    private static partial Regex Token();
}
