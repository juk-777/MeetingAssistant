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
    public void Next_KeepsEditedNameGlossaryScreenAndSession()
    {
        var form = new RecordingForm(
            new WindowArguments("встреча", null, new ScreenArgument(2), "0123456789abcdef"),
            WindowSettings.Defaults,
            new AudioDeviceList([], []))
        {
            Name = "другая",
            Glossary = "/tmp/t.txt",
        };

        form.Next().ShouldBe(new WindowArguments("другая", "/tmp/t.txt", new ScreenArgument(2), "0123456789abcdef"));
    }

    [Theory]
    [InlineData("--notify")]
    [InlineData("--name")]
    [InlineData("--session")]
    public void Parse_WhenUnknownOrIncomplete_Fails(string argument)
    {
        WindowArguments.Parse([argument]).Error.Code.ShouldBe(WindowArguments.InvalidCode);
    }
}
