using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MeetingAssistant.Application.Meetings.Recording;
using MeetingAssistant.Domain.Meetings;

namespace MeetingAssistant.Application.UnitTests.Meetings;

/// <summary>
/// Детекторы, у которых кусок звука становится фразой, когда приходит следующий кусок канала или дочистка.
/// </summary>
/// <remarks>
/// Последний кусок канала доходит до распознавания только через <see cref="IVoiceActivityDetector.Flush"/>.
/// </remarks>
internal sealed class HoldingDetectors : IVoiceActivityDetectorFactory
{
    private readonly List<HoldingDetector> _created = [];

    public IReadOnlyList<HoldingDetector> Created => _created;

    /// <summary>
    /// Дочистка бросает — как сбой нативного детектора.
    /// </summary>
    public bool FailFlush { get; set; }

    public IVoiceActivityDetector Create()
    {
        var detector = new HoldingDetector { FailFlush = FailFlush };
        _created.Add(detector);
        return detector;
    }
}

internal sealed class HoldingDetector : IVoiceActivityDetector
{
    // Паузы узнаются по массиву, а не по значениям: звук паузы - тишина, как в окне сверки эха у настоящего канала.
    private static readonly ConditionalWeakTable<float[], object> Pauses = new();

    private long _position;
    private DetectedPhrase? _held;

    public bool FailFlush { get; init; }

    public bool Disposed { get; private set; }

    /// <summary>
    /// Удержанный кусок — речь, которая идёт с его начала.
    /// </summary>
    public TimeSpan? SpeakingSince => _held?.Start;

    /// <summary>
    /// Пауза: тишина, которая фразой не становится и закрывает удержанную.
    /// </summary>
    public static float[] Pause(int length)
    {
        var samples = new float[length];
        Pauses.Add(samples, samples);
        return samples;
    }

    public IReadOnlyList<DetectedPhrase> Accept(ReadOnlyMemory<float> samples)
    {
        DetectedPhrase? previous = _held;
        bool pause = MemoryMarshal.TryGetArray(samples, out ArraySegment<float> segment)
            && segment.Array is not null
            && Pauses.TryGetValue(segment.Array, out _);
        _held = pause ? null : new DetectedPhrase(SpeechAudio.Duration(_position), samples);
        _position += samples.Length;
        return previous is null ? [] : [previous];
    }

    public IReadOnlyList<DetectedPhrase> Flush()
    {
        if (FailFlush)
        {
            throw new InvalidOperationException("Детектор не дочистился");
        }

        DetectedPhrase? held = _held;
        _held = null;
        return held is null ? [] : [held];
    }

    public void Dispose() => Disposed = true;
}

/// <summary>
/// Источник с заданными кусками; бесконечный после них ждёт отмены, как живой захват; со сбоем — бросает его.
/// </summary>
internal sealed class ScriptedSource(IReadOnlyList<AudioChunk> chunks, bool endless = false, Exception? failure = null)
    : IAudioSource
{
    private readonly TaskCompletionSource _exhausted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Все куски отданы.
    /// </summary>
    public Task Exhausted => _exhausted.Task;

    public static AudioChunk Seconds(Channel channel, int seconds) =>
        new(channel, new float[SpeechAudio.SampleRate * seconds]);

    /// <summary>
    /// Пауза для <see cref="HoldingDetector"/>.
    /// </summary>
    public static AudioChunk Pause(Channel channel, int seconds) =>
        new(channel, HoldingDetector.Pause(SpeechAudio.SampleRate * seconds));

    public async IAsyncEnumerable<AudioChunk> Read([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (AudioChunk chunk in chunks)
        {
            await Task.Yield();
            yield return chunk;
        }

        _exhausted.TrySetResult();

        if (failure is not null)
        {
            throw failure;
        }

        if (endless)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
    }
}

/// <summary>
/// Синтетический звук для сверки эха: шум с фиксированным зерном и его ослабленная сдвинутая копия.
/// </summary>
internal static class SyntheticSound
{
    public static float[] Noise(int seed, int length)
    {
        var random = new Random(seed);
        return [.. Enumerable.Range(0, length).Select(_ => (float)(random.NextDouble() - 0.5))];
    }

    /// <summary>
    /// Звук <paramref name="others"/>, позже на <paramref name="delayMilliseconds"/> (минус - раньше), с шумом
    /// микрофона в <paramref name="noise"/> от уровня копии.
    /// </summary>
    public static float[] Echo(float[] others, int delayMilliseconds, float gain, float noise = 0.2f)
    {
        int delay = SpeechAudio.SampleRate * delayMilliseconds / 1000;
        float[] microphone = Noise(seed: 3, others.Length);
        var echo = new float[others.Length];

        for (int index = 0; index < echo.Length; index++)
        {
            int source = index - delay;
            float copy = source >= 0 && source < others.Length ? others[source] : 0;
            echo[index] = (gain * copy) + (Math.Abs(gain) * noise * microphone[index]);
        }

        return echo;
    }
}
