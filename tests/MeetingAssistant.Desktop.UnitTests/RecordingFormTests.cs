using MeetingAssistant.Application.Meetings.Interview;
using MeetingAssistant.Desktop.Form;
using MeetingAssistant.Infrastructure.Audio;
using MeetingAssistant.Infrastructure.Hints;
using Shouldly;

namespace MeetingAssistant.Desktop.UnitTests;

public sealed class RecordingFormTests
{
    private static readonly AudioDevice Headset = new("headset-id", "Гарнитура", false, true);
    private static readonly AudioDevice Builtin = new("builtin-id", "Встроенный микрофон", true, false);
    private static readonly AudioDevice Speakers = new("speakers-id", "Динамики", true, true);

    private static readonly AudioDeviceList Devices = new([Builtin, Headset], [Speakers]);

    private static readonly WindowArguments NoArguments = new(null, null, null);

    private static readonly WslClaude UbuntuClaude = new("Ubuntu", "/home/u/.local/bin/claude");

    [Fact]
    public void Constructor_WhenRememberedDeviceActive_SelectsIt()
    {
        var settings = new WindowSettings(new RememberedDevice("headset-id", "Гарнитура"), null, false);

        var form = new RecordingForm(NoArguments, settings, Devices);

        form.Microphone.Id.ShouldBe("headset-id");
        form.Microphones.Missing.ShouldBeNull();
    }

    [Fact]
    public void Constructor_WhenRememberedDeviceGone_SelectsDefaultAndNamesMissing()
    {
        var settings = new WindowSettings(new RememberedDevice("gone-id", "Старая гарнитура"), null, false);

        var form = new RecordingForm(NoArguments, settings, Devices);

        form.Microphone.Id.ShouldBeNull();
        form.Microphones.Missing.ShouldNotBeNull().ShouldContain("Старая гарнитура");
    }

    [Fact]
    public void Constructor_WhenNothingRemembered_SelectsDefaultNamingCurrentDevice()
    {
        var form = new RecordingForm(NoArguments, WindowSettings.Defaults, Devices);

        form.Microphone.Id.ShouldBeNull();
        form.Microphone.Label.ShouldContain("Встроенный микрофон");
        form.Microphones.Options.Select(option => option.Id).ShouldBe([null, "builtin-id", "headset-id"]);
    }

    [Fact]
    public void Options_MarkBothWindowsDefaults()
    {
        var form = new RecordingForm(NoArguments, WindowSettings.Defaults, Devices);

        DeviceOption speakers = form.SystemSounds.Options.Single(option => option.Id == "speakers-id");
        speakers.Label.ShouldContain("по умолчанию");
        speakers.Label.ShouldContain("связь по умолчанию");
    }

    [Fact]
    public void Choice_WhenDefaultSelected_PassesNoIdRatherThanCurrentDevice()
    {
        var form = new RecordingForm(NoArguments, WindowSettings.Defaults, Devices);

        form.Choice.ShouldBe(DeviceChoice.Defaults);
        form.Remembered.Microphone.ShouldBeNull();
    }

    [Fact]
    public void Choice_WhenDeviceSelected_PassesItsIdAndRemembersIt()
    {
        var form = new RecordingForm(NoArguments, WindowSettings.Defaults, Devices);
        form.Microphone = form.Microphones.Options.Single(option => option.Id == "headset-id");
        form.Notify = true;

        form.Choice.ShouldBe(new DeviceChoice("headset-id", null));
        form.Remembered.ShouldBe(new WindowSettings(new RememberedDevice("headset-id", "Гарнитура"), null, true));
    }

    [Fact]
    public void Remembered_KeepsThemeFromSettingsAndSwitch()
    {
        var form = new RecordingForm(NoArguments, WindowSettings.Defaults with { Dark = true }, Devices);

        form.Remembered.Dark.ShouldBeTrue();
        form.Dark = false;
        form.Remembered.Dark.ShouldBeFalse();
    }

    [Fact]
    public void Glossary_ComesOnlyFromArguments()
    {
        new RecordingForm(NoArguments, WindowSettings.Defaults, Devices).Glossary.ShouldBeNull();
        new RecordingForm(new WindowArguments("встреча", "/tmp/terms.txt", null), WindowSettings.Defaults, Devices)
            .Glossary.ShouldBe("/tmp/terms.txt");
    }

    [Theory]
    [InlineData(false, "встреча", false)]
    [InlineData(true, "", false)]
    [InlineData(true, "  ", false)]
    [InlineData(true, "встреча", true)]
    public void CanStart_NeedsLoadedModelAndName(bool ready, string name, bool expected)
    {
        var form = new RecordingForm(NoArguments, WindowSettings.Defaults, Devices) { Ready = ready, Name = name };

        form.CanStart.ShouldBe(expected);
    }

    [Fact]
    public void Constructor_WhenOsClaudeGiven_KeepsRememberedWslAndChoosesOs()
    {
        var settings = WindowSettings.Defaults with { ClaudeWsl = UbuntuClaude, ClaudePlace = ClaudePlace.Wsl };

        var form = new RecordingForm(NoArguments with { ClaudePath = @"C:\claude.exe" }, settings, Devices);

        form.ClaudePlace.ShouldBe(ClaudePlace.Os);
        form.Claude.ShouldBe(new ClaudeLocation(@"C:\claude.exe", null));
        form.Remembered.ClaudeWsl.ShouldBe(UbuntuClaude);
        form.Remembered.ClaudePath.ShouldBe(@"C:\claude.exe");
    }

    [Fact]
    public void Constructor_WhenWslClaudeGiven_KeepsRememberedOsPathAndChoosesWsl()
    {
        var settings = WindowSettings.Defaults with { ClaudePath = @"C:\claude.exe" };

        var form = new RecordingForm(NoArguments with { ClaudePath = "/home/u/claude", ClaudeWsl = "Ubuntu" }, settings, Devices);

        form.Claude.ShouldBe(new ClaudeLocation("/home/u/claude", "Ubuntu"));
        form.Remembered.ClaudePath.ShouldBe(@"C:\claude.exe");
        form.Remembered.ClaudeWsl.ShouldBe(UbuntuClaude with { Path = "/home/u/claude" });
    }

    [Fact]
    public void Constructor_WhenNothingGiven_TakesRememberedChoice()
    {
        var settings = WindowSettings.Defaults with { ClaudeWsl = UbuntuClaude, ClaudePlace = ClaudePlace.Wsl };

        new RecordingForm(NoArguments, settings, Devices).Claude.ShouldBe(new ClaudeLocation(UbuntuClaude.Path, "Ubuntu"));
    }

    [Fact]
    public void Constructor_WhenWslUnknownOrWithoutPath_RunsClaudeOfOs()
    {
        var form = new RecordingForm(NoArguments with { ClaudeWsl = "Ubuntu" }, WindowSettings.Defaults with { ClaudePlace = ClaudePlace.Wsl }, Devices);

        form.ClaudePlace.ShouldBe(ClaudePlace.Os);
        form.ClaudeWsl.ShouldBeNull();
        form.Claude.ShouldBe(new ClaudeLocation(null, null));
    }

    [Fact]
    public void Constructor_WhenModelUnknown_TakesDefault()
    {
        var form = new RecordingForm(
            NoArguments with { ScreenModel = "чушь" },
            WindowSettings.Defaults with { HintModel = "gpt-5" },
            Devices);

        (form.HintModel, form.ScreenModel).ShouldBe(("opus", "haiku"));
        form.Remembered.HintModel.ShouldBe("opus");
    }

    [Fact]
    public void Constructor_WhenRememberedModelErasedToNull_TakesDefault()
    {
        // Так window.json с "hintModel": null читает System.Text.Json.
        var form = new RecordingForm(NoArguments, WindowSettings.Defaults with { HintModel = null! }, Devices);

        form.HintModel.ShouldBe("opus");
    }

    [Fact]
    public void FoundWsl_FillsOnlyUnknownWsl()
    {
        var unknown = new RecordingForm(NoArguments, WindowSettings.Defaults, Devices);
        var remembered = new RecordingForm(NoArguments, WindowSettings.Defaults with { ClaudeWsl = UbuntuClaude }, Devices);
        var found = new WslClaude("Debian", "/usr/local/bin/claude");

        unknown.FoundWsl(found);
        remembered.FoundWsl(found);

        unknown.ClaudeWsl.ShouldBe(found);
        unknown.Remembered.ClaudeWsl.ShouldBe(found);
        remembered.ClaudeWsl.ShouldBe(UbuntuClaude);
    }

    [Fact]
    public void Remembered_KeepsModelsAndClaudeButNotModeContextNotesOrScreen()
    {
        var form = new RecordingForm(NoArguments with { ClaudePath = "/opt/claude" }, WindowSettings.Defaults, Devices)
        {
            Mode = InterviewRole.Candidate,
            Context = "Senior .NET",
            HintModel = " sonnet ",
            ScreenModel = string.Empty,
            Screen = new ScreenArgument(2),
        };
        form.Notes.Add("/tmp/cv.md");

        form.Remembered.ShouldBe(WindowSettings.Defaults with { HintModel = "sonnet", ClaudePath = "/opt/claude" });
        new RecordingForm(NoArguments, form.Remembered, Devices).Mode.ShouldBeNull();
    }

    [Fact]
    public void Interview_WhenWorkingMeeting_IsNullAndScreenIsNotRecorded()
    {
        var form = new RecordingForm(NoArguments with { Screen = new ScreenArgument(null) }, WindowSettings.Defaults, Devices);

        form.InterviewEnabled.ShouldBeFalse();
        form.Interview("заметки").ShouldBeNull();
        form.RecordedScreen.ShouldBeNull();
    }

    [Fact]
    public void Interview_WhenModeSet_CarriesFormWithDefaultModelsForEmptyFields()
    {
        var form = new RecordingForm(NoArguments, WindowSettings.Defaults with { Notify = true }, Devices)
        {
            Mode = InterviewRole.Interviewer,
            Context = " Senior .NET ",
            HintModel = " ",
            ScreenModel = "sonnet",
            Screen = new ScreenArgument(2),
        };

        form.Interview("# cv.md\n\nопыт\n\n").ShouldBe(
            new InterviewSettings(InterviewRole.Interviewer, "Senior .NET", "# cv.md\n\nопыт\n\n", "opus", "sonnet"));
        form.RecordedScreen.ShouldBe(new ScreenArgument(2));
    }

    [Fact]
    public void CanStart_WhenAlreadyStarted_IsFalse()
    {
        var form = new RecordingForm(NoArguments, WindowSettings.Defaults, Devices) { Ready = true, Name = "встреча" };

        form.MarkStarted();

        form.CanStart.ShouldBeFalse();
    }
}
