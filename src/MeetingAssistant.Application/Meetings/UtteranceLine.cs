using System.Globalization;
using System.Text.RegularExpressions;
using MeetingAssistant.Domain.Meetings;

namespace MeetingAssistant.Application.Meetings;

/// <summary>
/// Реплика одной строкой: <c>[чч:мм:сс] Я|Собеседники: текст</c>. Так её видят транскрипт встречи и запрос подсказки
/// собеседования.
/// </summary>
public static partial class UtteranceLine
{
    public static string Format(Utterance utterance) =>
        $"{Stamp(utterance.Span.Start)} {ChannelName(utterance.Channel)}: {SingleLine(utterance.Text)}";

    /// <summary>
    /// Время от начала встречи в квадратных скобках: <c>[чч:мм:сс]</c>.
    /// </summary>
    public static string Stamp(TimeSpan at) =>
        string.Create(CultureInfo.InvariantCulture, $"[{(int)at.TotalHours:D2}:{at.Minutes:D2}:{at.Seconds:D2}]");

    private static string ChannelName(Channel channel) => channel switch
    {
        Channel.Me => "Я",
        Channel.Others => "Собеседники",
        _ => throw new ArgumentOutOfRangeException(nameof(channel), channel, "Неизвестный канал."),
    };

    private static string SingleLine(string text) => LineBreaks().Replace(text, " ");

    [GeneratedRegex(@"[\t\r\n]+")]
    private static partial Regex LineBreaks();
}
