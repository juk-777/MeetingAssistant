using MeetingAssistant.Application.Meetings.Interview;
using MeetingAssistant.Desktop.Form;
using MeetingAssistant.Infrastructure.Audio;
using Shouldly;

namespace MeetingAssistant.Desktop.UnitTests;

public sealed class WindowArgumentsTests
{
    [Fact]
    public void Parse_WhenAllGiven_FillsNameGlossaryAndMonitor()
    {
        WindowArguments arguments = WindowArguments.Parse(
            ["--name", "ретро", "--glossary", "/tmp/t.txt", "--screen", "2", "--session", "0123456789abcdef"]).Value;

        arguments.ShouldBe(new WindowArguments("ретро", "/tmp/t.txt", new ScreenArgument(2), "0123456789abcdef"));
    }

    [Fact]
    public void Parse_WhenScreenWithoutNumber_TakesPrimaryMonitor()
    {
        WindowArguments.Parse(["--screen", "--name", "x"]).Value.ShouldBe(new WindowArguments("x", null, new ScreenArgument(null)));
    }

    [Fact]
    public void Parse_WhenNothingGiven_LeavesFormEmpty()
    {
        WindowArguments.Parse([]).Value.ShouldBe(new WindowArguments(null, null, null));
    }

    [Theory]
    [InlineData(null, null, false, null, null)]
    [InlineData("ретро «x» -y", "/tmp/словарь с пробелом.txt", true, null, null)]
    [InlineData("x", null, true, 2, "0123456789abcdef")]
    public void Format_WhenParsedBack_GivesSameArguments(string? name, string? glossary, bool screen, int? monitor, string? session)
    {
        var arguments = new WindowArguments(name, glossary, screen ? new ScreenArgument(monitor) : null, session);

        WindowArguments.Parse(arguments.Format()).Value.ShouldBe(arguments);
    }

    [Fact]
    public void Parse_WhenInterviewKeysGiven_FillsModeNotesModelsAndClaude()
    {
        WindowArguments arguments = WindowArguments.Parse(
        [
            "--mode", "interviewer", "--context", "Senior .NET", "--notes", "/tmp/cv.md", "--notes", "/tmp/вакансия.md",
            "--model", "sonnet", "--screen-model", "opus", "--claude", "/home/u/.local/bin/claude", "--claude-wsl", "Ubuntu",
        ]).Value;

        arguments.ShouldBe(Interview);
    }

    [Fact]
    public void Format_WhenInterviewKeysParsedBack_GivesSameArguments()
    {
        WindowArgumentsParsedBack(Interview with { Screen = new ScreenArgument(2), Name = "собес" });
        WindowArgumentsParsedBack(new WindowArguments(null, null, null) { Mode = InterviewRole.Candidate, ClaudePath = @"C:\Users\u\.local\bin\claude.exe" });
    }

    [Fact]
    public void Next_KeepsEditedFormModeAndClaude()
    {
        var form = new RecordingForm(
            new WindowArguments("встреча", null, new ScreenArgument(2), "0123456789abcdef") { ClaudePath = "/opt/claude" },
            WindowSettings.Defaults,
            new AudioDeviceList([], []))
        {
            Name = "другая",
            Glossary = "/tmp/t.txt",
            Mode = InterviewRole.Candidate,
            Context = "Senior .NET",
            HintModel = "sonnet",
        };
        form.Notes.Add("/tmp/cv.md");

        form.Next().ShouldBe(new WindowArguments("другая", "/tmp/t.txt", new ScreenArgument(2), "0123456789abcdef")
        {
            Mode = InterviewRole.Candidate,
            Context = "Senior .NET",
            Notes = ["/tmp/cv.md"],
            HintModel = "sonnet",
            ScreenModel = "haiku",
            ClaudePath = "/opt/claude",
        });
    }

    [Fact]
    public void Next_WhenWslChosen_PassesWslClaude()
    {
        var form = new RecordingForm(
            new WindowArguments("встреча", null, null) { ClaudePath = "/home/u/claude", ClaudeWsl = "Ubuntu" },
            WindowSettings.Defaults with { ClaudePath = @"C:\claude.exe" },
            new AudioDeviceList([], []));

        WindowArguments next = form.Next();

        (next.ClaudePath, next.ClaudeWsl).ShouldBe(("/home/u/claude", "Ubuntu"));
    }

    [Theory]
    [InlineData("--notify")]
    [InlineData("--name")]
    [InlineData("--session")]
    [InlineData("--mode")]
    [InlineData("--claude-wsl")]
    [InlineData("--notes")]
    public void Parse_WhenUnknownOrIncomplete_Fails(string argument)
    {
        WindowArguments.Parse([argument]).Error.Code.ShouldBe(WindowArguments.InvalidCode);
    }

    [Fact]
    public void Parse_WhenModeUnknown_FailsNamingModes()
    {
        WindowArguments.Parse(["--mode", "work"]).Error.Description.ShouldContain("candidate и interviewer");
    }

    private static readonly WindowArguments Interview = new(null, null, null)
    {
        Mode = InterviewRole.Interviewer,
        Context = "Senior .NET",
        Notes = ["/tmp/cv.md", "/tmp/вакансия.md"],
        HintModel = "sonnet",
        ScreenModel = "opus",
        ClaudePath = "/home/u/.local/bin/claude",
        ClaudeWsl = "Ubuntu",
    };

    private static void WindowArgumentsParsedBack(WindowArguments arguments) =>
        WindowArguments.Parse(arguments.Format()).Value.ShouldBe(arguments);
}
