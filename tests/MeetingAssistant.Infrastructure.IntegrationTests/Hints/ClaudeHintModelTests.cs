using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MeetingAssistant.Application.Meetings.Interview;
using MeetingAssistant.Infrastructure.Hints;
using Shouldly;

namespace MeetingAssistant.Infrastructure.IntegrationTests.Hints;

public sealed class ClaudeHintModelTests : IDisposable
{
    private const string NotLinux = "Заглушка claude - скрипт bash.";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    private readonly string _directory = Directory.CreateTempSubdirectory("ma-claude-").FullName;

    public ClaudeHintModelTests()
    {
        if (!OperatingSystem.IsWindows())
        {
            WriteScript("claude", """
                #!/usr/bin/env bash
                dir=$(dirname "$0")
                printf '%s\n' "$@" > "$dir/args"
                echo $$ > "$dir/pid"
                cat > "$dir/stdin"
                previous=""
                for argument in "$@"; do
                    [ "$previous" != --system-prompt-file ] || cp "$argument" "$dir/rules" 2> /dev/null
                    previous=$argument
                done
                case $(cat "$dir/mode" 2> /dev/null) in
                    empty) echo "нет входа" >&2; exit 1 ;;
                    hang)
                        echo '{"type":"stream_event","event":{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Начало"}}}'
                        exec sleep 30
                        ;;
                esac
                echo '{"type":"system","subtype":"init"}'
                echo '{"type":"stream_event","event":{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Пер"}}}'
                echo '{"type":"stream_event","event":{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"вая\n- тезис"}}}'
                echo '{"type":"result","result":"Первая\n- тезис"}'
                """);
            WriteScript("wsl", """
                #!/usr/bin/env bash
                dir=$(dirname "$0")
                if [ "$4" = wslpath ]; then
                    [ ! -e "$dir/wslpath-slow" ] || sleep 2
                    printf '%s\n' "$6" > "$dir/translated"
                    echo /mnt/wsl-temp
                    exit 0
                fi
                printf '%s\n' "$2" > "$dir/distro"
                program=$4
                shift 4
                exec "$program" "$@"
                """);
        }
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Build_WhenDirect_PassesFastHintKeysAsList()
    {
        ProcessStartInfo start = ClaudeCommand.Build(new ClaudeLocation("/opt/claude", null), Request(), "/tmp/rules.md");

        start.FileName.ShouldBe("/opt/claude");
        start.ArgumentList.ShouldBe([
            "-p", "--model", "opus", "--effort", "low", "--tools", "", "--strict-mcp-config", "--setting-sources", "",
            "--disable-slash-commands", "--no-session-persistence", "--system-prompt-file", "/tmp/rules.md",
            "--output-format", "stream-json", "--verbose", "--include-partial-messages",
        ]);
    }

    [Fact]
    public void Build_WhenWsl_RunsClaudeInsideDistributionAndTakesImageAsStreamJson()
    {
        ProcessStartInfo start = ClaudeCommand.Build(
            new ClaudeLocation("/home/u/.local/bin/claude", "Ubuntu"),
            Request() with { ImagePath = "a.png" },
            "/mnt/c/tmp/rules.md");

        start.FileName.ShouldBe("wsl.exe");
        start.ArgumentList.Take(4).ShouldBe(["-d", "Ubuntu", "-e", "/home/u/.local/bin/claude"]);
        start.ArgumentList.Skip(4).ShouldContain("--input-format");
        start.ArgumentList[start.ArgumentList.IndexOf("--input-format") + 1].ShouldBe("stream-json");
        start.ArgumentList[start.ArgumentList.IndexOf("--system-prompt-file") + 1].ShouldBe("/mnt/c/tmp/rules.md");
    }

    [Fact]
    public void Build_WhenPathUnknown_RunsClaudeFromPath()
    {
        ClaudeCommand.Build(new ClaudeLocation(null, null), Request(), "r").FileName.ShouldBe("claude");
        ClaudeCommand.Build(new ClaudeLocation(null, "Ubuntu"), Request(), "r").ArgumentList[3].ShouldBe("claude");
    }

    [Fact]
    public async Task Stream_WithStub_GivesDeltasPassesPromptAndRulesAndRemovesRulesFile()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NotLinux);
        var model = new ClaudeHintModel(new ClaudeLocation(Stub("claude"), null));

        IReadOnlyList<string> deltas = await ReadAll(model.Stream(Request(), Token));

        deltas.ShouldBe(["Пер", "вая\n- тезис"]);
        File.ReadAllText(Stub("stdin")).ShouldBe("Последняя реплика: вопрос\n");
        File.ReadAllText(Stub("rules")).ShouldBe("Правила роли\n");
        string rulesPath = File.ReadAllLines(Stub("args")).SkipWhile(argument => argument != "--system-prompt-file").ElementAt(1);
        File.Exists(rulesPath).ShouldBeFalse();
    }

    [Fact]
    public async Task Stream_WhenWsl_TranslatesRulesPathThroughWslpath()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NotLinux);
        var model = new ClaudeHintModel(new ClaudeLocation(Stub("claude"), "Ubuntu"), Stub("wsl"));

        _ = await ReadAll(model.Stream(Request(), Token));

        File.ReadAllText(Stub("distro")).Trim().ShouldBe("Ubuntu");
        File.ReadAllText(Stub("translated")).Trim().ShouldBe(Path.GetTempPath().TrimEnd('/'));
        string rulesPath = File.ReadAllLines(Stub("args")).SkipWhile(argument => argument != "--system-prompt-file").ElementAt(1);
        rulesPath.ShouldStartWith("/mnt/wsl-temp/meeting-hint-");
    }

    [Fact]
    public async Task Stream_WhenCallThatStartedWslTranslationIsCancelled_OtherCallStillAnswers()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NotLinux);
        File.WriteAllText(Stub("wslpath-slow"), string.Empty);
        var model = new ClaudeHintModel(new ClaudeLocation(Stub("claude"), "Ubuntu"), Stub("wsl"));
        using var first = CancellationTokenSource.CreateLinkedTokenSource(Token);

        Task<IReadOnlyList<string>> cancelled = ReadAll(model.Stream(Request(), first.Token));
        await Task.Delay(300, Token);
        Task<IReadOnlyList<string>> other = ReadAll(model.Stream(Request(), Token));
        await first.CancelAsync();

        var waited = Stopwatch.StartNew();
        await Should.ThrowAsync<OperationCanceledException>(() => cancelled.WaitAsync(Limit, Token));
        // Оборванный вызов не ждёт конца общего перевода: заглушка wslpath спит ещё больше секунды.
        waited.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(1));
        (await other.WaitAsync(Limit, Token)).ShouldBe(["Пер", "вая\n- тезис"]);
    }

    [Fact]
    public async Task Notifier_ShowsOnlyWhileMeetingHasNotifyMarker()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "notify-send - только Linux.");
        WriteScript("notify-send", """
            #!/usr/bin/env bash
            printf '%s\n' "$@" >> "$(dirname "$0")/notified"
            """);
        var notifier = new HintNotifier(_directory, Stub("notify-send"));

        notifier.Notify("без отметки");
        await Task.Delay(300, Token);
        File.Exists(Stub("notified")).ShouldBeFalse();

        File.WriteAllText(Path.Combine(_directory, HintNotifier.MarkerName), string.Empty);
        notifier.Notify("с отметкой");
        await WaitUntil(() => File.Exists(Stub("notified")) && File.ReadAllText(Stub("notified")).Contains("с отметкой", StringComparison.Ordinal));
        File.ReadAllText(Stub("notified")).ShouldNotContain("без отметки");
    }

    [Fact]
    public async Task Stream_WhenNoAnswer_ThrowsWithErrorText()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NotLinux);
        File.WriteAllText(Stub("mode"), "empty");
        var model = new ClaudeHintModel(new ClaudeLocation(Stub("claude"), null));

        HintModelException exception = await Should.ThrowAsync<HintModelException>(() => ReadAll(model.Stream(Request(), Token)));

        exception.Message.ShouldBe("нет входа");
    }

    [Fact]
    public async Task Stream_WhenProgramMissing_ThrowsHintModelException()
    {
        var model = new ClaudeHintModel(new ClaudeLocation(Path.Combine(_directory, "нет-такого"), null));

        HintModelException exception = await Should.ThrowAsync<HintModelException>(() => ReadAll(model.Stream(Request(), Token)));

        exception.Message.ShouldContain("не запустился");
    }

    [Fact]
    public async Task Stream_WhenCancelled_KillsProcess()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NotLinux);
        File.WriteAllText(Stub("mode"), "hang");
        var model = new ClaudeHintModel(new ClaudeLocation(Stub("claude"), null));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);

        IAsyncEnumerator<string> answer = model.Stream(Request(), cancellation.Token).GetAsyncEnumerator(cancellation.Token);
        (await answer.MoveNextAsync().AsTask().WaitAsync(Limit, Token)).ShouldBeTrue();
        answer.Current.ShouldBe("Начало");
        int pid = int.Parse(File.ReadAllText(Stub("pid")).Trim(), System.Globalization.CultureInfo.InvariantCulture);
        await cancellation.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => answer.MoveNextAsync().AsTask().WaitAsync(Limit, Token));
        await answer.DisposeAsync();
        await WaitUntil(() => !Directory.Exists($"/proc/{pid}") || File.ReadAllText($"/proc/{pid}/stat").Split(' ')[2] == "Z");
    }

    [Fact]
    public void Input_WhenImage_SendsImageAndPromptAsStreamJsonLine()
    {
        string image = Path.Combine(_directory, "a.png");
        File.WriteAllBytes(image, [1, 2, 3, 250]);

        string input = ClaudeCommand.Input(Request() with { ImagePath = image, Prompt = "Снимок экрана встречи." });

        input.ShouldEndWith("}\n");
        using JsonDocument document = JsonDocument.Parse(input);
        JsonElement content = document.RootElement.GetProperty("message").GetProperty("content");
        content[0].GetProperty("source").GetProperty("data").GetString().ShouldBe(Convert.ToBase64String([1, 2, 3, 250]));
        content[0].GetProperty("source").GetProperty("media_type").GetString().ShouldBe("image/png");
        content[1].GetProperty("text").GetString().ShouldBe("Снимок экрана встречи.");
    }

    [Theory]
    [InlineData("""{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"Тест"}}}""", "Тест")]
    [InlineData("""{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"ж \"x\"\n- y"}}}""", "ж \"x\"\n- y")]
    [InlineData("""{"type":"result","result":"text_delta"}""", null)]
    [InlineData("""{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"input_json_delta","partial_json":"text_delta"}}}""", null)]
    [InlineData("не json text_delta", null)]
    public void Delta_GivesTextOfTextDeltaOnly(string line, string? expected) => StreamJsonText.Delta(line).ShouldBe(expected);

    [Fact]
    public async Task Journal_AppendsEntriesInFormatOfProtocol()
    {
        var journal = new InterviewJournalFile(_directory, InterviewRole.Interviewer);

        await journal.Append("[00:01:02]", "конец ответа", "верно - всё\n- вопрос", Token);
        await journal.Append("[00:02:03]", "оцени", "(нет подсказки)", Token);

        Path.GetFileName(journal.Path).ShouldBe("interviewer.md");
        File.ReadAllText(journal.Path).ShouldBe(
            "## [00:01:02] конец ответа\n\nверно - всё\n- вопрос\n\n## [00:02:03] оцени\n\n(нет подсказки)\n\n");
    }

    [Fact]
    public void Notifier_OnLinux_EscapesMarkupAndJoinsLines()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "notify-send - только Linux.");

        ProcessStartInfo start = HintNotifier.Command("- Task<T> & co\nвторая", windows: false)!;

        start.FileName.ShouldBe("notify-send");
        start.ArgumentList.ShouldBe(["--app-name=MeetingAssistant", "--expire-time=25000", "--", "MeetingAssistant", "- Task&lt;T&gt; &amp; co вторая"]);
    }

    [Fact]
    public void Notifier_OnWindows_PassesTextInEnvironment()
    {
        ProcessStartInfo start = HintNotifier.Command("Суть \"ответа\"\nдальше", windows: true)!;

        start.FileName.ShouldBe("powershell.exe");
        start.ArgumentList[^1].ShouldBe(HintNotifier.WindowsScript);
        start.Environment[HintNotifier.TextVariable].ShouldBe("Суть \"ответа\" дальше");
    }

    private static HintRequest Request() => new("opus", "Правила роли\n", "Последняя реплика: вопрос\n");

    private string Stub(string name) => Path.Combine(_directory, name);

    private void WriteScript(string name, string text)
    {
        File.WriteAllText(Stub(name), text.ReplaceLineEndings("\n") + "\n", new UTF8Encoding(false));

        if (OperatingSystem.IsWindows())
        {
            return;
        }

        File.SetUnixFileMode(Stub(name), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static async Task<IReadOnlyList<string>> ReadAll(IAsyncEnumerable<string> stream)
    {
        List<string> read = [];

        await foreach (string delta in stream)
        {
            read.Add(delta);
        }

        return read;
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        using var deadline = new CancellationTokenSource(Limit);

        while (!condition())
        {
            await Task.Delay(20, deadline.Token);
        }
    }
}
