using MeetingAssistant.Application.Meetings.Recording;
using MeetingAssistant.Domain.Meetings;
using NSubstitute;
using Shouldly;
using static MeetingAssistant.Application.UnitTests.Meetings.SyntheticSound;

namespace MeetingAssistant.Application.UnitTests.Meetings;

/// <summary>
/// Эхо собеседника в канале «Я» в конвейере записи: сверка с настоящим расчётом на синтетическом звуке.
/// </summary>
public sealed class RecordEchoTests : IDisposable
{
    private const string Text = "Реплика";
    private const int Rate = SpeechAudio.SampleRate;
    private const float EchoGain = 0.005f;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private readonly ScenarioHarness _harness = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(12)]
    [InlineData(250)]
    public async Task Record_WhenOwnPhraseIsEchoOfOthers_DoesNotRecognizeIt(int delayMilliseconds)
    {
        float[] others = Noise(seed: 1, 3 * Rate);
        float[] me = Echo(others, delayMilliseconds, EchoGain);

        await Record(
            new AudioChunk(Channel.Others, others),
            new AudioChunk(Channel.Me, me.AsMemory(..(2 * Rate))),
            ScriptedSource.Pause(Channel.Me, 1));

        RecordedSpans().ShouldBe([(Channel.Others, Seconds(0), Seconds(3))]);
        await _harness.Recognizer.Received(1).Recognize(Arg.Any<ReadOnlyMemory<float>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Record_WhenOwnSpeechOverOtherSpeech_RecognizesIt()
    {
        float[] others = Noise(seed: 1, 3 * Rate);
        float[] me = Noise(seed: 2, 2 * Rate);

        await Record(
            new AudioChunk(Channel.Others, others),
            new AudioChunk(Channel.Me, me),
            ScriptedSource.Pause(Channel.Me, 1));

        RecordedSpans().ShouldBe(
            [(Channel.Me, Seconds(0), Seconds(2)), (Channel.Others, Seconds(0), Seconds(3))],
            ignoreOrder: true);
    }

    [Fact]
    public async Task Record_WhenOthersArriveAfterOwnPhrases_ChecksEachAndKeepsTheirOrder()
    {
        float[] others = Noise(seed: 1, 4 * Rate);
        float[] own = Noise(seed: 2, 4 * Rate);
        float[] echo = Echo(others, delayMilliseconds: 12, EchoGain);

        await Record(
            new AudioChunk(Channel.Me, own.AsMemory(..Rate)),
            new AudioChunk(Channel.Me, echo.AsMemory(Rate..(2 * Rate))),
            new AudioChunk(Channel.Me, own.AsMemory((2 * Rate)..(3 * Rate))),
            ScriptedSource.Pause(Channel.Me, 1),
            new AudioChunk(Channel.Others, others));

        RecordedSpans().Where(span => span.Channel == Channel.Me).ShouldBe(
            [(Channel.Me, Seconds(0), Seconds(1)), (Channel.Me, Seconds(2), Seconds(1))]);
    }

    [Fact]
    public async Task Record_WhenFeedEndsBeforeOthersCatchUp_ChecksPhraseAgainstWhatCame()
    {
        float[] others = Noise(seed: 1, 2 * Rate);
        float[] me = Echo(others, delayMilliseconds: 12, EchoGain);

        await Record(
            new AudioChunk(Channel.Me, me),
            ScriptedSource.Pause(Channel.Me, 1),
            new AudioChunk(Channel.Others, others.AsMemory(..Rate)));

        RecordedSpans().ShouldNotContain(span => span.Channel == Channel.Me);
    }

    // Фраза 40 мс опережает «Собеседников» на 45 мс: её звук у них - уже после её конца, в запасе окна сдвига.
    [Fact]
    public async Task Record_WhenOthersReachPhraseEndButNotShiftWindow_WaitsForThem()
    {
        const int phraseLength = Rate * 40 / 1000;
        float[] others = Noise(seed: 1, Rate);
        float[] me = Echo(others, delayMilliseconds: -45, EchoGain);

        await Record(
            new AudioChunk(Channel.Me, me.AsMemory(..phraseLength)),
            ScriptedSource.Pause(Channel.Me, 1),
            new AudioChunk(Channel.Others, others.AsMemory(..phraseLength)),
            new AudioChunk(Channel.Others, others.AsMemory(phraseLength..)));

        RecordedSpans().ShouldNotContain(span => span.Channel == Channel.Me);
    }

    [Fact]
    public async Task Record_WhenPhraseIsOlderThanKeptOthers_RecognizesIt()
    {
        // На 120-122 с - тот же звук, что на 0-2 с: в кольце 120 с он лёг на место начала, и сверка вместо проверки
        // возраста приняла бы фразу за эхо.
        float[] others = Noise(seed: 1, 125 * Rate);
        others.AsSpan(..(2 * Rate)).CopyTo(others.AsSpan(120 * Rate));
        float[] me = Echo(others, delayMilliseconds: 12, EchoGain);

        await Record(
            new AudioChunk(Channel.Others, others),
            new AudioChunk(Channel.Me, me.AsMemory(..(2 * Rate))),
            ScriptedSource.Pause(Channel.Me, 1));

        RecordedSpans().ShouldContain((Channel.Me, Seconds(0), Seconds(2)));
    }

    // Встреча дольше запаса: звук «Собеседников» на отрезке фразы лежит в кольце после переноса - и когда он шёл
    // кусками, и когда пришёл одним куском длиннее запаса.
    [Theory]
    [InlineData(25)]
    [InlineData(125)]
    public async Task Record_WhenMeetingLongerThanKeptOthers_ChecksPhraseAfterIt(int othersChunkSeconds)
    {
        float[] others = Noise(seed: 1, 125 * Rate);
        float[] own = Noise(seed: 2, 125 * Rate);
        float[] echo = Echo(others, delayMilliseconds: 12, EchoGain);

        await Record(
        [
            .. Enumerable.Range(0, 125 / othersChunkSeconds).Select(part => new AudioChunk(
                Channel.Others,
                others.AsMemory((part * othersChunkSeconds * Rate)..((part + 1) * othersChunkSeconds * Rate)))),
            ScriptedSource.Pause(Channel.Me, 120),
            new AudioChunk(Channel.Me, own.AsMemory((120 * Rate)..(122 * Rate))),
            new AudioChunk(Channel.Me, echo.AsMemory((122 * Rate)..(124 * Rate))),
            ScriptedSource.Pause(Channel.Me, 1),
        ]);

        RecordedSpans().Where(span => span.Channel == Channel.Me).ShouldBe([(Channel.Me, Seconds(120), Seconds(2))]);
    }

    // Кусок «Собеседников» и закрывает их фразу, и отпускает ждущую фразу «Я»: «Я» встаёт в очередь следом.
    [Fact]
    public async Task Record_WhenOthersChunkClosesTheirPhraseAndReleasesOwn_QueuesOwnAfterIt()
    {
        float[] others = Noise(seed: 1, 2 * Rate);
        float[] own = Noise(seed: 2, Rate);

        await Record(
            new AudioChunk(Channel.Others, others.AsMemory(..Rate)),
            new AudioChunk(Channel.Me, own),
            ScriptedSource.Pause(Channel.Me, 1),
            new AudioChunk(Channel.Others, others.AsMemory(Rate..)));

        RecordedSpans().ShouldBe(
            [
                (Channel.Others, Seconds(0), Seconds(1)),
                (Channel.Me, Seconds(0), Seconds(1)),
                (Channel.Others, Seconds(1), Seconds(1)),
            ]);
    }

    public void Dispose() => _harness.Dispose();

    private static TimeSpan Seconds(int seconds) => TimeSpan.FromSeconds(seconds);

    private async Task Record(params AudioChunk[] chunks)
    {
        _harness.RunningMeeting();
        _harness.RecognizerReturns(Text);

        (await _harness.Recorder().Record(new ScriptedSource(chunks), screen: null, Token).WaitAsync(Limit, Token))
            .IsSuccess.ShouldBeTrue();
    }

    private List<(Channel Channel, TimeSpan Start, TimeSpan Duration)> RecordedSpans() =>
    [
        .. _harness.Transcript.ReceivedCalls()
            .Select(call => (Utterance)call.GetArguments()[0]!)
            .Select(utterance => (utterance.Channel, utterance.Span.Start, utterance.Span.Duration)),
    ];
}
