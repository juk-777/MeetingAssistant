using MeetingAssistant.Desktop.Form;
using Shouldly;

namespace MeetingAssistant.Desktop.UnitTests;

public sealed class WindowArgumentsTests
{
    [Fact]
    public void Parse_WhenAllGiven_FillsNameGlossaryAndMonitor()
    {
        WindowArguments arguments = WindowArguments.Parse(["--name", "ретро", "--glossary", "/tmp/t.txt", "--screen", "2"]).Value;

        arguments.ShouldBe(new WindowArguments("ретро", "/tmp/t.txt", new ScreenArgument(2)));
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
    [InlineData("--notify")]
    [InlineData("--name")]
    public void Parse_WhenUnknownOrIncomplete_Fails(string argument)
    {
        WindowArguments.Parse([argument]).Error.Code.ShouldBe(WindowArguments.InvalidCode);
    }
}
