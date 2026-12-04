using MeetingAssistant.Desktop.Form;
using MeetingAssistant.Infrastructure.Audio;
using Shouldly;

namespace MeetingAssistant.Desktop.UnitTests;

public sealed class WindowFilesTests : IDisposable
{
    private const string Session = "0123456789abcdef";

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

    [Theory]
    [InlineData(Session)]
    [InlineData(null)]
    public void MarkSession_WritesLabelOnlyWhenGiven(string? session)
    {
        MeetingMarkers.MarkSession(_directory, session);

        string path = Path.Combine(_directory, MeetingMarkers.Session);
        (File.Exists(path) ? File.ReadAllText(path) : null).ShouldBe(session);
    }

    [Fact]
    public void MarkClosed_WhenNotStarted_WritesEmptyMark()
    {
        MeetingMarkers.MarkClosed(_directory, Form().Started, session: null, handedOver: false);

        File.ReadAllText(Path.Combine(_directory, MeetingMarkers.WindowClosed)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MarkClosed_WhenSessionGiven_WritesLabelBeforeAndAfterStart(bool started)
    {
        MeetingMarkers.MarkClosed(_directory, started, Session, handedOver: false);

        File.ReadAllText(Path.Combine(_directory, MeetingMarkers.WindowClosed)).ShouldBe(Session);
    }

    [Theory]
    [InlineData(Session)]
    [InlineData(null)]
    public void MarkClosed_WhenHandedOverToNextWindow_WritesNothing(string? session)
    {
        MeetingMarkers.MarkClosed(_directory, started: true, session, handedOver: true);

        File.Exists(Path.Combine(_directory, MeetingMarkers.WindowClosed)).ShouldBeFalse();
    }

    [Fact]
    public void MarkClosed_WhenRootUnknown_DoesNotFail()
    {
        Should.NotThrow(() => MeetingMarkers.MarkClosed(null, started: false, Session, handedOver: false));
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
    public void MarkClosed_WhenStartedWithoutSession_WritesNothing()
    {
        RecordingForm form = Form();
        form.MarkStarted();

        MeetingMarkers.MarkClosed(_directory, form.Started, session: null, handedOver: false);

        File.Exists(Path.Combine(_directory, MeetingMarkers.WindowClosed)).ShouldBeFalse();
    }

    private static RecordingForm Form() =>
        new(new WindowArguments("встреча", null, null), WindowSettings.Defaults, new AudioDeviceList([], []));
}
