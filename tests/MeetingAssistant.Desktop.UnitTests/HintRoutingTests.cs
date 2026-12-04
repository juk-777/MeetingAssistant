using System.Runtime.CompilerServices;
using System.Threading.Channels;
using MeetingAssistant.Application.Meetings.Interview;
using MeetingAssistant.Application.Meetings.Screen;
using MeetingAssistant.Desktop.Form;
using MeetingAssistant.Desktop.Recording;
using Shouldly;

namespace MeetingAssistant.Desktop.UnitTests;

public sealed class HintRoutingTests : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(20);

    private readonly string _directory = Directory.CreateTempSubdirectory("ma-hints-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ScreenWriter_AfterInnerWrite_GivesWrittenImageToHints()
    {
        var model = new RequestModel();
        using var hints = new InterviewHints(
            new InterviewSettings(InterviewRole.Candidate, string.Empty, string.Empty, "opus", "haiku", false),
            model,
            new NoPanel(),
            new NoJournal(),
            new NoNotifier());
        var current = new CurrentHints();
        current.Use(hints, _directory);
        var inner = new OrderWriter(model);

        await new HintScreenWriter(inner, current).Write(new ScreenFrame(1, 1, new byte[3]), TimeSpan.FromSeconds(65), Token);

        HintRequest request = await model.Requests.Reader.ReadAsync(Token).AsTask().WaitAsync(Limit, Token);
        request.ImagePath.ShouldBe(Path.Combine(_directory, "screen", "00-01-05.png"));
        inner.RequestsBeforeWrite.ShouldBe(0);
    }

    [Fact]
    public async Task ScreenWriter_WithoutHints_OnlyWrites()
    {
        var inner = new OrderWriter(new RequestModel());

        await new HintScreenWriter(inner, new CurrentHints()).Write(new ScreenFrame(1, 1, new byte[3]), TimeSpan.Zero, Token);

        inner.Writes.ShouldBe(1);
    }

    [Fact]
    public async Task MarksLog_GivesOneMarkPerNewLinesAndIgnoresLinesBeforeStart()
    {
        string marks = Path.Combine(_directory, MarksLog.FileName);
        File.WriteAllText(marks, "1.0\n2.0\n");
        var seen = Channel.CreateUnbounded<int>();
        int count = 0;
        using var watching = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Task watch = MarksLog.Watch(_directory, () => seen.Writer.TryWrite(Interlocked.Increment(ref count)), Fast, watching.Token);

        await Task.Delay(Fast * 5, Token);
        count.ShouldBe(0);
        File.AppendAllText(marks, "3.0\n");
        (await seen.Reader.ReadAsync(Token).AsTask().WaitAsync(Limit, Token)).ShouldBe(1);
        File.AppendAllText(marks, "4.0\n5.0\n");
        (await seen.Reader.ReadAsync(Token).AsTask().WaitAsync(Limit, Token)).ShouldBe(2);

        await watching.CancelAsync();
        await watch.WaitAsync(Limit, Token);
        count.ShouldBe(2);
    }

    [Fact]
    public async Task MarksLog_WhenFileAppearsAfterStart_CountsItsLines()
    {
        var seen = Channel.CreateUnbounded<bool>();
        using var watching = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Task watch = MarksLog.Watch(_directory, () => seen.Writer.TryWrite(true), Fast, watching.Token);

        File.WriteAllText(Path.Combine(_directory, MarksLog.FileName), "1.0\n");

        (await seen.Reader.ReadAsync(Token).AsTask().WaitAsync(Limit, Token)).ShouldBeTrue();
        await watching.CancelAsync();
        await watch.WaitAsync(Limit, Token);
    }

    [Theory]
    [InlineData(InterviewRole.Candidate, "candidate")]
    [InlineData(InterviewRole.Interviewer, "interviewer")]
    public void MarkMode_WritesModeForSession(InterviewRole role, string mode)
    {
        MeetingMarkers.MarkMode(_directory, role);

        File.ReadAllText(Path.Combine(_directory, MeetingMarkers.Mode)).ShouldBe($"{{\"mode\": \"{mode}\"}}\n");
    }

    [Fact]
    public void MarkMode_WhenWorkingMeeting_WritesNothing()
    {
        MeetingMarkers.MarkMode(_directory, null);

        File.Exists(Path.Combine(_directory, MeetingMarkers.Mode)).ShouldBeFalse();
    }

    private sealed class RequestModel : IHintModel
    {
        public Channel<HintRequest> Requests { get; } = Channel.CreateUnbounded<HintRequest>();

        public async IAsyncEnumerable<string> Stream(HintRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Requests.Writer.WriteAsync(request, cancellationToken);
            yield return "-";
        }
    }

    private sealed class OrderWriter(RequestModel model) : IScreenWriter
    {
        public int Writes { get; private set; }

        public int RequestsBeforeWrite { get; private set; }

        public Task Write(ScreenFrame frame, TimeSpan at, CancellationToken cancellationToken)
        {
            Writes++;
            RequestsBeforeWrite = model.Requests.Reader.Count;
            return Task.CompletedTask;
        }
    }

    private sealed class NoPanel : IHintPanel
    {
        public IHintBlock Open(string header) => new NoBlock();
    }

    private sealed class NoBlock : IHintBlock
    {
        public void Append(string text)
        {
        }
    }

    private sealed class NoJournal : IInterviewJournal
    {
        public Task Append(string stamp, string reason, string body, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class NoNotifier : IHintNotifier
    {
        public void Notify(string text)
        {
        }
    }
}
