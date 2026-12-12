using MeetingAssistant.Application.Meetings.Recording;
using Shouldly;

namespace MeetingAssistant.Application.UnitTests.Meetings;

public sealed class EchoCheckTests : IDisposable
{
    private const int Rate = SpeechAudio.SampleRate;

    // Фраза «Я» - 2 с с первой секунды записи; окно «Собеседников» - на 300 мс раньше и на 50 мс позже неё.
    private const int PhraseStart = Rate;
    private const int PhraseLength = 2 * Rate;
    private const int Before = Rate * 300 / 1000;
    private const int After = Rate * 50 / 1000;

    // Эхо в гарнитуре на замере - в сотни раз тише собеседника.
    private const float EchoGain = 0.005f;

    private readonly ScenarioHarness _harness = new();

    [Theory]
    [InlineData(12, EchoGain)]
    [InlineData(250, EchoGain)]
    [InlineData(12, -EchoGain)]
    [InlineData(-30, EchoGain)]
    public void IsEcho_WhenPhraseRepeatsOthersWithinShiftWindow_ReturnsTrue(int delayMilliseconds, float gain)
    {
        float[] others = Noise(seed: 1, 4 * Rate);
        float[] me = Echo(others, delayMilliseconds, gain);

        IsEcho(me, others).ShouldBeTrue();
    }

    [Theory]
    [InlineData(400)]
    [InlineData(-200)]
    public void IsEcho_WhenPhraseRepeatsOthersOutsideShiftWindow_ReturnsFalse(int delayMilliseconds)
    {
        float[] others = Noise(seed: 1, 4 * Rate);
        float[] me = Echo(others, delayMilliseconds, EchoGain);

        IsEcho(me, others).ShouldBeFalse();
    }

    // Шум того же уровня, что эхо, в noise раз громче: корреляция 1 / √(1 + noise²) - 0.6 и 0.4 по обе стороны порога.
    [Theory]
    [InlineData(1.33, true)]
    [InlineData(2.29, false)]
    public void IsEcho_WhenEchoMixedWithMicrophoneSound_DecidesByThreshold(double noise, bool expected)
    {
        float[] others = Noise(seed: 1, 4 * Rate);
        float[] me = Echo(others, delayMilliseconds: 12, EchoGain, (float)noise);

        IsEcho(me, others).ShouldBe(expected);
    }

    [Fact]
    public void IsEcho_WhenOwnSpeechOverOtherSpeech_ReturnsFalse()
    {
        float[] others = Noise(seed: 1, 4 * Rate);
        float[] me = Noise(seed: 2, 4 * Rate);

        IsEcho(me, others).ShouldBeFalse();
    }

    [Fact]
    public void IsEcho_WhenOthersSilent_ReturnsFalse()
    {
        float[] me = Noise(seed: 2, 4 * Rate);

        IsEcho(me, new float[4 * Rate]).ShouldBeFalse();
    }

    public void Dispose() => _harness.Dispose();

    private static float[] Noise(int seed, int length)
    {
        var random = new Random(seed);
        return [.. Enumerable.Range(0, length).Select(_ => (float)(random.NextDouble() - 0.5))];
    }

    /// <summary>
    /// «Я» - звук «Собеседников», позже на <paramref name="delayMilliseconds"/> (минус - раньше), с шумом микрофона
    /// в <paramref name="noise"/> от уровня эха.
    /// </summary>
    private static float[] Echo(float[] others, int delayMilliseconds, float gain, float noise = 0.2f)
    {
        int delay = Rate * delayMilliseconds / 1000;
        float[] microphone = Noise(seed: 3, others.Length);
        var me = new float[others.Length];

        for (int index = 0; index < me.Length; index++)
        {
            int source = index - delay;
            float echo = source >= 0 && source < others.Length ? others[source] : 0;
            me[index] = (gain * echo) + (Math.Abs(gain) * noise * microphone[index]);
        }

        return me;
    }

    private bool IsEcho(float[] me, float[] others) =>
        _harness.EchoCheck().IsEcho(
            me.AsSpan(PhraseStart, PhraseLength),
            others.AsSpan(PhraseStart - Before, Before + PhraseLength + After));
}
