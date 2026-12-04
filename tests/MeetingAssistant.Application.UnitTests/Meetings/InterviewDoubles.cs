using System.Runtime.CompilerServices;
using System.Threading.Channels;
using MeetingAssistant.Application.Meetings.Interview;

namespace MeetingAssistant.Application.UnitTests.Meetings;

/// <summary>
/// Модель подсказки, ответ которой ведёт тест: каждый вызов приходит в <see cref="NextCall"/>, текст идёт по
/// <see cref="ModelCall.Send"/>.
/// </summary>
internal sealed class ScriptedHintModel : IHintModel
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private readonly Channel<ModelCall> _calls = Channel.CreateUnbounded<ModelCall>();

    public async IAsyncEnumerable<string> Stream(HintRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var call = new ModelCall(request);
        await _calls.Writer.WriteAsync(call, cancellationToken);

        await foreach (string delta in call.Deltas.ReadAllAsync(cancellationToken))
        {
            yield return delta;
        }

        if (call.Failure is { } failure)
        {
            throw new HintModelException(failure);
        }
    }

    public async Task<ModelCall> NextCall() => await _calls.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(Limit);

    public bool HasCall => _calls.Reader.TryPeek(out _);
}

internal sealed class ModelCall(HintRequest request)
{
    private readonly Channel<string> _deltas = Channel.CreateUnbounded<string>();

    public HintRequest Request { get; } = request;

    public ChannelReader<string> Deltas => _deltas.Reader;

    public string? Failure { get; private set; }

    public void Send(string text) => _deltas.Writer.TryWrite(text);

    public void Complete() => _deltas.Writer.TryComplete();

    public void Answer(string text)
    {
        Send(text);
        Complete();
    }

    public void Fail(string message)
    {
        Failure = message;
        Complete();
    }
}

internal sealed class RecordingPanel : IHintPanel
{
    private readonly Lock _gate = new();
    private readonly List<RecordedBlock> _blocks = [];

    public IReadOnlyList<RecordedBlock> Blocks
    {
        get
        {
            lock (_gate)
            {
                return [.. _blocks];
            }
        }
    }

    public IHintBlock Open(string header)
    {
        var block = new RecordedBlock(header);

        lock (_gate)
        {
            _blocks.Add(block);
        }

        return block;
    }
}

internal sealed class RecordedBlock(string header) : IHintBlock
{
    private readonly Lock _gate = new();
    private string _text = string.Empty;

    public string Header { get; } = header;

    public string Text
    {
        get
        {
            lock (_gate)
            {
                return _text;
            }
        }
    }

    public void Append(string text)
    {
        lock (_gate)
        {
            _text += text;
        }
    }
}

internal sealed record JournalEntry(string Stamp, string Reason, string Body);

internal sealed class RecordingJournal : IInterviewJournal
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private readonly Channel<JournalEntry> _entries = Channel.CreateUnbounded<JournalEntry>();
    private int _calls;

    /// <summary>
    /// Перед записью: номер вызова с 1 - задача, которую запись ждёт (или отказ записи).
    /// </summary>
    public Func<int, Task>? Before { get; set; }

    public async Task Append(string stamp, string reason, string body, CancellationToken cancellationToken)
    {
        int call = Interlocked.Increment(ref _calls);

        if (Before is { } before)
        {
            await before(call);
        }

        await _entries.Writer.WriteAsync(new JournalEntry(stamp, reason, body), cancellationToken);
    }

    public async Task<JournalEntry> Next() => await _entries.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(Limit);
}

internal sealed class RecordingNotifier : IHintNotifier
{
    private readonly Lock _gate = new();
    private readonly List<string> _texts = [];

    public IReadOnlyList<string> Texts
    {
        get
        {
            lock (_gate)
            {
                return [.. _texts];
            }
        }
    }

    public void Notify(string text)
    {
        lock (_gate)
        {
            _texts.Add(text);
        }
    }
}
