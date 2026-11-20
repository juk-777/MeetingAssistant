using MeetingAssistant.Application.Meetings.Recording;
using MeetingAssistant.Desktop.Recording;
using MeetingAssistant.Domain.Meetings;
using Shouldly;

namespace MeetingAssistant.Desktop.UnitTests;

public sealed class RecordingProgressTests
{
    [Fact]
    public void Take_ReturnsPeakSinceLastTakeAndResetsIt()
    {
        var progress = new RecordingProgress();
        progress.AddPeak(Channel.Me, 0.3f);
        progress.AddPeak(Channel.Me, 0.7f);
        progress.AddPeak(Channel.Others, 0.2f);

        ProgressSnapshot first = progress.Take();
        ProgressSnapshot second = progress.Take();

        (first.MePeak, first.OthersPeak).ShouldBe((0.7f, 0.2f));
        (second.MePeak, second.OthersPeak).ShouldBe((0f, 0f));
    }

    [Fact]
    public void AddUtterance_KeepsOnlyLastShownLinesButCountsAll()
    {
        var progress = new RecordingProgress();

        for (int number = 1; number <= RecordingProgress.ShownLines + 2; number++)
        {
            progress.AddUtterance(new Utterance(number, Channel.Others, new SpeechSpan(TimeSpan.Zero, TimeSpan.FromSeconds(1)), $"фраза {number}", DateTimeOffset.UnixEpoch));
        }

        ProgressSnapshot snapshot = progress.Take();
        snapshot.Utterances.ShouldBe(RecordingProgress.ShownLines + 2);
        snapshot.Lines.Count.ShouldBe(RecordingProgress.ShownLines);
        snapshot.Lines[^1].ShouldBe($"Собеседники: фраза {RecordingProgress.ShownLines + 2}");
    }

    [Fact]
    public async Task LevelMeter_PassesChunksUnchangedAndReportsAbsolutePeak()
    {
        var progress = new RecordingProgress();
        AudioChunk chunk = new(Channel.Me, new float[] { 0.1f, -0.6f, 0.4f });
        var meter = new LevelMeterAudioSource(new OneChunk(chunk), progress);

        List<AudioChunk> read = [];
        await foreach (AudioChunk passed in meter.Read(TestContext.Current.CancellationToken))
        {
            read.Add(passed);
        }

        read.ShouldBe([chunk]);
        progress.Take().MePeak.ShouldBe(0.6f);
    }

    private sealed class OneChunk(AudioChunk chunk) : IAudioSource
    {
        public async IAsyncEnumerable<AudioChunk> Read([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.Yield();
            yield return chunk;
        }
    }
}
