using MeetingAssistant.Desktop.Form;
using MeetingAssistant.Infrastructure.Audio;
using Shouldly;

namespace MeetingAssistant.Desktop.UnitTests;

public sealed class WindowFilesTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("ma-window-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void SettingsFile_WhenWrittenThenRead_ReturnsSameSettings()
    {
        var file = new WindowSettingsFile(Path.Combine(_directory, "nested", WindowSettingsFile.FileName));
        var settings = new WindowSettings(new RememberedDevice("mic", "Гарнитура"), new RememberedDevice("out", "Динамики"), true, Dark: true);

        file.Write(settings);

        file.Read().ShouldBe(settings);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void RememberTheme_KeepsSavedDevicesAndWritesTheme(bool savedDark, bool dark)
    {
        var file = new WindowSettingsFile(Path.Combine(_directory, WindowSettingsFile.FileName));
        var saved = new WindowSettings(new RememberedDevice("mic", "Гарнитура"), null, true, savedDark);
        file.Write(saved);

        file.RememberTheme(dark);

        file.Read().ShouldBe(saved with { Dark = dark });
    }

    [Fact]
    public void SettingsFile_WhenMissing_ReadsDefaults()
    {
        new WindowSettingsFile(Path.Combine(_directory, WindowSettingsFile.FileName)).Read().ShouldBe(WindowSettings.Defaults);
    }

    [Fact]
    public void SettingsFile_WhenUnreadable_ReadsDefaults()
    {
        string path = Path.Combine(_directory, WindowSettingsFile.FileName);
        File.WriteAllText(path, "{ не json");

        new WindowSettingsFile(path).Read().ShouldBe(WindowSettings.Defaults);
    }

    [Fact]
    public void SettingsFile_WhenFieldMissing_ReadsItAsDefault()
    {
        string path = Path.Combine(_directory, WindowSettingsFile.FileName);
        File.WriteAllText(path, """{ "notify": true }""");

        new WindowSettingsFile(path).Read().ShouldBe(new WindowSettings(null, null, true));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void MarkNotify_WritesMarkOnlyWhenEnabled(bool enabled, bool expected)
    {
        MeetingMarkers.MarkNotify(_directory, enabled);

        File.Exists(Path.Combine(_directory, MeetingMarkers.Notify)).ShouldBe(expected);
    }

    [Fact]
    public void MarkClosed_WhenNotStarted_WritesMark()
    {
        MeetingMarkers.MarkClosed(_directory, Form().Started);

        File.Exists(Path.Combine(_directory, MeetingMarkers.WindowClosed)).ShouldBeTrue();
    }

    [Fact]
    public void MarkClosed_WhenRootUnknown_DoesNotFail()
    {
        Should.NotThrow(() => MeetingMarkers.MarkClosed(null, started: false));
    }

    [Fact]
    public void SettingsFile_ForUser_LivesOutsideInstallDirectory()
    {
        string path = WindowSettingsFile.ForUser().Path;

        Path.IsPathFullyQualified(path).ShouldBeTrue();
        path.ShouldNotStartWith(AppContext.BaseDirectory);
        Path.GetFileName(path).ShouldBe(WindowSettingsFile.FileName);
    }

    [Fact]
    public void MarkClosed_WhenStarted_WritesNothing()
    {
        RecordingForm form = Form();
        form.MarkStarted();

        MeetingMarkers.MarkClosed(_directory, form.Started);

        File.Exists(Path.Combine(_directory, MeetingMarkers.WindowClosed)).ShouldBeFalse();
    }

    private static RecordingForm Form() =>
        new(new WindowArguments("встреча", null, null), WindowSettings.Defaults, new AudioDeviceList([], []));
}
