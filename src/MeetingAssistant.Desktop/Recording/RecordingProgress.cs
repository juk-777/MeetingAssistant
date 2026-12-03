using MeetingAssistant.Application.Meetings.Recording;
using MeetingAssistant.Domain.Meetings;
using MeetingAssistant.SharedKernel;

namespace MeetingAssistant.Desktop.Recording;

/// <summary>
/// Ход записи для окна: пики каналов и последние строки. Пишут поток записи и подписчик событий, читает окно по
/// таймеру.
/// </summary>
internal sealed class RecordingProgress
{
    public const int ShownLines = 10;

    private readonly Lock _gate = new();
    private readonly Queue<string> _lines = new();
    private float _mePeak;
    private float _othersPeak;
    private int _utterances;

    /// <summary>
    /// Пик канала с прошлого чтения.
    /// </summary>
    public void AddPeak(Channel channel, float peak)
    {
        lock (_gate)
        {
            if (channel == Channel.Me)
            {
                _mePeak = Math.Max(_mePeak, peak);
            }
            else
            {
                _othersPeak = Math.Max(_othersPeak, peak);
            }
        }
    }

    public void AddUtterance(Utterance utterance)
    {
        lock (_gate)
        {
            _utterances++;
            _lines.Enqueue($"{(utterance.Channel == Channel.Me ? "Я" : "Собеседники")}: {utterance.Text}");

            while (_lines.Count > ShownLines)
            {
                _ = _lines.Dequeue();
            }
        }
    }

    /// <summary>
    /// Снимок для окна; пики с прошлого снимка обнуляются.
    /// </summary>
    public ProgressSnapshot Take()
    {
        lock (_gate)
        {
            var snapshot = new ProgressSnapshot(_mePeak, _othersPeak, _utterances, [.. _lines]);
            _mePeak = 0;
            _othersPeak = 0;
            return snapshot;
        }
    }
}

/// <summary>
/// Ход записи на момент чтения.
/// </summary>
/// <param name="MePeak">Пик «Я» с прошлого снимка, 0..1.</param>
/// <param name="OthersPeak">Пик «Собеседников» с прошлого снимка, 0..1.</param>
/// <param name="Utterances">Распознано фраз.</param>
/// <param name="Lines">Последние строки, старые первыми.</param>
internal sealed record ProgressSnapshot(float MePeak, float OthersPeak, int Utterances, IReadOnlyList<string> Lines);

/// <summary>
/// Пики каналов для окна: звук проходит дальше без изменений.
/// </summary>
internal sealed class LevelMeterAudioSource(IAudioSource source, RecordingProgress progress) : IAudioSource
{
    public async IAsyncEnumerable<AudioChunk> Read([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (AudioChunk chunk in source.Read(cancellationToken))
        {
            progress.AddPeak(chunk.Channel, Peak(chunk.Samples.Span));
            yield return chunk;
        }
    }

    private static float Peak(ReadOnlySpan<float> samples)
    {
        float peak = 0;

        foreach (float sample in samples)
        {
            peak = Math.Max(peak, Math.Abs(sample));
        }

        return Math.Min(peak, 1);
    }
}

/// <summary>
/// Строки транскрипта в окно — рядом с подписчиком, который пишет их в файл.
/// </summary>
internal sealed class ShowUtterance(RecordingProgress progress) : IDomainEventSubscriber<UtteranceRecorded>
{
    public Task Handle(UtteranceRecorded domainEvent, CancellationToken cancellationToken)
    {
        progress.AddUtterance(domainEvent.Utterance);
        return Task.CompletedTask;
    }
}
