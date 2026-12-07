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
    public void Take_ReturnsEveryLineOnceAndCountsAll()
    {
        var progress = new RecordingProgress();

        for (int number = 1; number <= 30; number++)
        {
            Add(progress, number);
        }

        ProgressSnapshot first = progress.Take();
        Add(progress, 31);
        ProgressSnapshot second = progress.Take();

        first.NewLines.Count.ShouldBe(30);
        (first.NewLines[0], first.NewLines[^1]).ShouldBe(("Собеседники: фраза 1", "Собеседники: фраза 30"));
        second.NewLines.ShouldBe(["Собеседники: фраза 31"]);
        second.Utterances.ShouldBe(31);
    }

    [Fact]
    public async Task LevelMeter_PassesChunksUnchangedAndReportsAbsolutePeak()
    {
        var progress = new RecordingProgress();
        AudioChunk chunk = new(Channel.Me, new[] { 0.1f, -0.6f, 0.4f });
        var meter = new LevelMeterAudioSource(new OneChunk(chunk), progress);

        List<AudioChunk> read = [];
        await foreach (AudioChunk passed in meter.Read(TestContext.Current.CancellationToken))
        {
            read.Add(passed);
        }

        read.ShouldBe([chunk]);
        progress.Take().MePeak.ShouldBe(0.6f);
    }

    private static void Add(RecordingProgress progress, int number) =>
        progress.AddUtterance(new Utterance(number, Channel.Others, new SpeechSpan(TimeSpan.Zero, TimeSpan.FromSeconds(1)), $"фраза {number}", DateTimeOffset.UnixEpoch));

    private sealed class OneChunk(AudioChunk chunk) : IAudioSource
    {
        public async IAsyncEnumerable<AudioChunk> Read([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.Yield();
            yield return chunk;
        }
    }
}
