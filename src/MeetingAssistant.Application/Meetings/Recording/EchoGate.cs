using System.Buffers;

namespace MeetingAssistant.Application.Meetings.Recording;

/// <summary>
/// Фразы «Я» ждут звука «Собеседников» вокруг себя и идут дальше, если они не эхо.
/// </summary>
/// <remarks>
/// Звук «Собеседников» на отрезок фразы может прийти позже самой фразы: каналы живого захвата идут кусками каждый
/// в своём темпе. Фраза ждёт, пока «Собеседники» не дойдут до её конца плюс <see cref="EchoCheck.MaxLead"/>, -
/// по позиции канала, а не по часам: <c>meeting replay</c> подаёт звук быстрее реального времени. В конце подачи
/// ждущие фразы сверяются с тем, что пришло, недостающее - тишина. Порядок фраз «Я» сохраняется.
/// </remarks>
internal sealed class EchoGate(IEchoCheck echoCheck)
{
    /// <summary>
    /// Сколько звука «Собеседников» держится: с запасом больше самой длинной фразы на замерах (36 с). Фраза, чей
    /// отрезок старше, не сверяется.
    /// </summary>
    private static readonly TimeSpan Kept = TimeSpan.FromSeconds(120);

    private static readonly int KeptSamples = (int)Samples(Kept);
    private static readonly long Before = Samples(EchoCheck.MaxDelay);
    private static readonly long After = Samples(EchoCheck.MaxLead);

    // Кольцо: отсчёт канала с номером n лежит в ячейке n % KeptSamples.
    private readonly float[] _others = new float[KeptSamples];
    private readonly Queue<DetectedPhrase> _waiting = new();
    private long _othersLength;

    /// <returns>Фразы, которые сверены и не эхо, по порядку.</returns>
    public IReadOnlyList<DetectedPhrase> AcceptOwn(IReadOnlyList<DetectedPhrase> phrases)
    {
        foreach (DetectedPhrase phrase in phrases)
        {
            _waiting.Enqueue(phrase);
        }

        return Release(final: false);
    }

    /// <returns>Ждавшие фразы, которые кусок позволил сверить и которые не эхо, по порядку.</returns>
    public IReadOnlyList<DetectedPhrase> AcceptOthers(ReadOnlySpan<float> samples)
    {
        // От куска длиннее запаса держится только конец.
        ReadOnlySpan<float> kept = samples.Length > KeptSamples ? samples[^KeptSamples..] : samples;
        int offset = (int)((_othersLength + samples.Length - kept.Length) % KeptSamples);
        int head = Math.Min(kept.Length, KeptSamples - offset);
        kept[..head].CopyTo(_others.AsSpan(offset));
        kept[head..].CopyTo(_others);
        _othersLength += samples.Length;

        return Release(final: false);
    }

    /// <returns>Все ждущие фразы, сверенные с тем, что пришло, кроме эха, по порядку.</returns>
    public IReadOnlyList<DetectedPhrase> Flush() => Release(final: true);

    private static long Samples(TimeSpan duration) => duration.Ticks * SpeechAudio.SampleRate / TimeSpan.TicksPerSecond;

    private DetectedPhrase[] Release(bool final)
    {
        // Без ждущих фраз - без выделения: кусок «Собеседников» приходит каждые 100 мс.
        if (_waiting.Count == 0)
        {
            return [];
        }

        var released = new List<DetectedPhrase>();

        while (_waiting.TryPeek(out DetectedPhrase? phrase))
        {
            long start = Samples(phrase.Start);
            long end = start + phrase.Samples.Length;

            if (!final && _othersLength < end + After)
            {
                break;
            }

            _ = _waiting.Dequeue();

            if (!IsEcho(phrase, start - Before, end + After))
            {
                released.Add(phrase);
            }
        }

        return [.. released];
    }

    private bool IsEcho(DetectedPhrase phrase, long from, long to)
    {
        if (from < _othersLength - KeptSamples)
        {
            return false;
        }

        int length = (int)(to - from);
        float[] window = ArrayPool<float>.Shared.Rent(length);

        try
        {
            Span<float> others = window.AsSpan(0, length);
            others.Clear();

            for (long sample = Math.Max(from, 0); sample < Math.Min(to, _othersLength); sample++)
            {
                others[(int)(sample - from)] = _others[sample % KeptSamples];
            }

            return echoCheck.IsEcho(phrase.Samples.Span, others);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(window);
        }
    }
}
