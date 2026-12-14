using MeetingAssistant.Application.Meetings.Recording;
using MeetingAssistant.Application.Meetings.Screen;
using MeetingAssistant.Desktop.Recording;
using MeetingAssistant.Domain.Meetings;
using MeetingAssistant.Infrastructure.Audio;
using NAudio.Wave;
using Shouldly;

namespace MeetingAssistant.Desktop.UnitTests;

public sealed class RecordingPauseTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("ma-pause-").FullName;
    private readonly RecordingPause _pause = new();

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task Audio_WhenNotPaused_PassesChunksUnchanged()
    {
        AudioChunk me = Chunk(Channel.Me, 0.5f, -0.5f);
        AudioChunk others = Chunk(Channel.Others, 0.25f);

        IReadOnlyList<AudioChunk> read = await ReadAll(new PausableAudioSource(Steps(() => me, () => others), _pause));

        read.ShouldBe([me, others]);
    }

    [Fact]
    public async Task Audio_WhenPausedThenResumed_GivesSilenceOfSameChannelAndLengthOnlyDuringPause()
    {
        AudioChunk before = Chunk(Channel.Me, 0.5f);
        AudioChunk paused = Chunk(Channel.Others, 0.3f, -0.7f, 0.9f);
        AudioChunk after = Chunk(Channel.Me, -0.5f);

        IReadOnlyList<AudioChunk> read = await ReadAll(new PausableAudioSource(
            Steps(
                () => before,
                () =>
                {
                    _pause.Paused = true;
                    return paused;
                },
                () =>
                {
                    _pause.Paused = false;
                    return after;
                }),
            _pause));

        read.Count.ShouldBe(3);
        read[0].ShouldBe(before);
        read[1].Channel.ShouldBe(Channel.Others);
        read[1].Samples.ToArray().ShouldBe([0f, 0f, 0f]);
        read[2].ShouldBe(after);
    }

    [Fact]
    public async Task Audio_WhenRecordedToWavDuringPause_WritesSilenceInBothChannelsAtPause()
    {
        string path = Path.Combine(_directory, "audio.wav");
        float[] sound = [0.5f, 0.5f];
        var recording = new WavRecordingAudioSource(
            new PausableAudioSource(
                Steps(
                    () => new AudioChunk(Channel.Me, sound),
                    () => new AudioChunk(Channel.Others, sound),
                    () =>
                    {
                        _pause.Paused = true;
                        return new AudioChunk(Channel.Me, sound);
                    },
                    () => new AudioChunk(Channel.Others, sound),
                    () =>
                    {
                        _pause.Paused = false;
                        return new AudioChunk(Channel.Me, sound);
                    },
                    () => new AudioChunk(Channel.Others, sound)),
                _pause),
            path);

        _ = await ReadAll(recording);

        float[][] frames = ReadFrames(path);
        frames.Length.ShouldBe(6);
        frames.Select(frame => frame[0] > 0.4f && frame[1] > 0.4f).ShouldBe([true, true, false, false, true, true]);
        frames[2..4].SelectMany(frame => frame).ShouldAllBe(sample => sample == 0f);
    }

    [Fact]
    public async Task Audio_WhenMicrophoneOffThenOn_GivesSilenceOnlyForMeChannelWhileOff()
    {
        AudioChunk before = Chunk(Channel.Me, 0.5f);
        AudioChunk muted = Chunk(Channel.Me, 0.3f, -0.7f, 0.9f);
        AudioChunk others = Chunk(Channel.Others, 0.25f, 0.5f);
        AudioChunk after = Chunk(Channel.Me, -0.5f);

        IReadOnlyList<AudioChunk> read = await ReadAll(new PausableAudioSource(
            Steps(
                () => before,
                () =>
                {
                    _pause.MicrophoneOff = true;
                    return muted;
                },
                () => others,
                () =>
                {
                    _pause.MicrophoneOff = false;
                    return after;
                }),
            _pause));

        read.Count.ShouldBe(4);
        read[0].ShouldBe(before);
        read[1].Channel.ShouldBe(Channel.Me);
        read[1].Samples.ToArray().ShouldBe([0f, 0f, 0f]);
        read[2].ShouldBe(others);
        read[3].ShouldBe(after);
    }

    [Fact]
    public async Task Audio_WhenPausedOverMicrophoneOff_KeepsMeSilentAfterResume()
    {
        _pause.MicrophoneOff = true;
        AudioChunk pausedOthers = Chunk(Channel.Others, 0.4f);
        AudioChunk me = Chunk(Channel.Me, 0.5f);
        AudioChunk others = Chunk(Channel.Others, 0.25f);

        IReadOnlyList<AudioChunk> read = await ReadAll(new PausableAudioSource(
            Steps(
                () =>
                {
                    _pause.Paused = true;
                    return pausedOthers;
                },
                () =>
                {
                    _pause.Paused = false;
                    return me;
                },
                () => others),
            _pause));

        read[0].Samples.ToArray().ShouldBe([0f]);
        read[1].Channel.ShouldBe(Channel.Me);
        read[1].Samples.ToArray().ShouldBe([0f]);
        read[2].ShouldBe(others);
    }

    [Fact]
    public async Task Audio_WhenRecordedToWavWithMicrophoneOff_WritesSilenceOnlyInMeChannel()
    {
        string path = Path.Combine(_directory, "audio.wav");
        float[] sound = [0.5f, 0.5f];
        var recording = new WavRecordingAudioSource(
            new PausableAudioSource(
                Steps(
                    () => new AudioChunk(Channel.Me, sound),
                    () => new AudioChunk(Channel.Others, sound),
                    () =>
                    {
                        _pause.MicrophoneOff = true;
                        return new AudioChunk(Channel.Me, sound);
                    },
                    () => new AudioChunk(Channel.Others, sound),
                    () =>
                    {
                        _pause.MicrophoneOff = false;
                        return new AudioChunk(Channel.Me, sound);
                    },
                    () => new AudioChunk(Channel.Others, sound)),
                _pause),
            path);

        _ = await ReadAll(recording);

        float[][] frames = ReadFrames(path);
        frames.Length.ShouldBe(6);
        frames.Select(frame => frame[0] > 0.4f).ShouldBe([true, true, false, false, true, true]);
        frames.Select(frame => frame[1] > 0.4f).ShouldAllBe(audible => audible);
        frames[2..4].Select(frame => frame[0]).ShouldAllBe(sample => sample == 0f);
    }

    [Fact]
    public void Screen_WhenPausedThenResumed_GivesLastFrameWithoutCapturingAndCapturesAfter()
    {
        var monitor = new CountingScreen();
        var screen = new PausableScreenSource(monitor, _pause);
        ScreenFrame beforePause = screen.Capture();

        _pause.Paused = true;
        ScreenFrame duringPause = screen.Capture();
        int capturesDuringPause = monitor.Captures;
        _pause.Paused = false;
        ScreenFrame afterPause = screen.Capture();

        duringPause.ShouldBeSameAs(beforePause);
        capturesDuringPause.ShouldBe(1);
        afterPause.ShouldNotBeSameAs(beforePause);
        monitor.Captures.ShouldBe(2);
    }

    [Fact]
    public void Screen_WhenPausedBeforeAnyFrame_FailsWithoutCapturing()
    {
        var monitor = new CountingScreen();
        var screen = new PausableScreenSource(monitor, _pause);
        _pause.Paused = true;

        Should.Throw<InvalidOperationException>(screen.Capture);

        monitor.Captures.ShouldBe(0);
    }

    [Fact]
    public void Screen_WhenPausedAfterFailedCapture_FailsInsteadOfGivingFrameFromBeforeFailure()
    {
        var monitor = new CountingScreen();
        var screen = new PausableScreenSource(monitor, _pause);
        _ = screen.Capture();
        monitor.Failing = true;
        _ = Should.Throw<InvalidOperationException>(screen.Capture);

        _pause.Paused = true;

        _ = Should.Throw<InvalidOperationException>(screen.Capture);
        monitor.Captures.ShouldBe(2);
    }

    private static AudioChunk Chunk(Channel channel, params float[] samples) => new(channel, samples);

    private static async Task<IReadOnlyList<AudioChunk>> ReadAll(IAudioSource source)
    {
        List<AudioChunk> read = [];

        await foreach (AudioChunk chunk in source.Read(TestContext.Current.CancellationToken))
        {
            read.Add(chunk);
        }

        return read;
    }

    private static float[][] ReadFrames(string path)
    {
        using var reader = new WaveFileReader(path);
        ISampleProvider samples = reader.ToSampleProvider();
        var buffer = new float[(int)(reader.SampleCount * reader.WaveFormat.Channels)];
        int read = samples.Read(buffer);
        return [.. buffer[..read].Chunk(reader.WaveFormat.Channels)];
    }

    /// <summary>
    /// Источник, каждый кусок которого готовит шаг теста: шаг может переключить паузу перед своим куском.
    /// </summary>
    private static Scripted Steps(params Func<AudioChunk>[] steps) => new(steps);

    private sealed class Scripted(IReadOnlyList<Func<AudioChunk>> steps) : IAudioSource
    {
        public async IAsyncEnumerable<AudioChunk> Read([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (Func<AudioChunk> step in steps)
            {
                await Task.Yield();
                yield return step();
            }
        }
    }

    private sealed class CountingScreen : IScreenSource
    {
        public int Captures { get; private set; }

        public bool Failing { get; set; }

        public ScreenFrame Capture()
        {
            Captures++;
            return Failing ? throw new InvalidOperationException("экран заблокирован") : new ScreenFrame(1, 1, new byte[3]);
        }
    }
}
