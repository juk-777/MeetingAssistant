using MeetingAssistant.Infrastructure.Audio;
using MeetingAssistant.Infrastructure.Storage;
using MeetingAssistant.SharedKernel;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using Channel = MeetingAssistant.Domain.Meetings.Channel;

namespace MeetingAssistant.Infrastructure.IntegrationTests.Audio;

public sealed class LiveCaptureTests
{
    private const string NotLinux = "Захват Linux; на Windows захват проверяется живым проходом.";

    private readonly FakeTimeProvider _time = new();

    [Fact]
    public void Open_WhenMeetingsRootRelative_FailsBeforeTouchingDevices()
    {
        var pulse = new FakePulse(_time);

        Result<OpenedCapture> capture = Capture("meetings", pulse).Open(DeviceChoice.Defaults);

        capture.Error.Code.ShouldBe(StorageErrors.MeetingsRootNotAbsoluteCode);
        pulse.Opened.ShouldBeEmpty();
    }

    [Fact]
    public void Open_OnLinux_OpensDefaultSourceForMeAndDefaultMonitorForOthers()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), NotLinux);

        Result<OpenedCapture> capture = Capture(Path.GetTempPath(), new FakePulse(_time)).Open(DeviceChoice.Defaults);

        capture.IsSuccess.ShouldBeTrue();
        var source = capture.Value.Source.ShouldBeOfType<LiveAudioSource>();
        source.Devices.Cast<PulseDeviceStream>().ToDictionary(device => device.Channel, device => device.Device).ShouldBe(
            new Dictionary<Channel, string> { [Channel.Me] = "@DEFAULT_SOURCE@", [Channel.Others] = "@DEFAULT_MONITOR@" },
            ignoreOrder: true);
    }

    [Fact]
    public void Open_OnLinux_WhenDevicesChosen_OpensChosenSourcesByName()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), NotLinux);
        var pulse = new FakePulse(_time);

        Result<OpenedCapture> capture = Capture(Path.GetTempPath(), pulse)
            .Open(new DeviceChoice("alsa_input.usb-headset", "alsa_output.usb-headset.monitor"));

        capture.IsSuccess.ShouldBeTrue();
        pulse.Opened.ShouldBe(["alsa_input.usb-headset", "alsa_output.usb-headset.monitor"], ignoreOrder: true);
        capture.Value.Microphone.ShouldBe("alsa_input.usb-headset");
        capture.Value.SystemSound.ShouldBe("alsa_output.usb-headset.monitor");
    }

    [Fact]
    public void Open_OnLinux_WhenOnlyMicrophoneChosen_TakesDefaultMonitorForOthers()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), NotLinux);
        var pulse = new FakePulse(_time);

        Result<OpenedCapture> capture = Capture(Path.GetTempPath(), pulse).Open(new DeviceChoice("alsa_input.usb-headset", null));

        capture.IsSuccess.ShouldBeTrue();
        pulse.Opened.ShouldBe(["alsa_input.usb-headset", "@DEFAULT_MONITOR@"], ignoreOrder: true);
    }

    [Fact]
    public void Open_OnLinux_WhenChosenSourceRefused_FailsNamingIt()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), NotLinux);
        var pulse = new FakePulse(_time) { RefusedDevice = "alsa_input.gone" };

        Result<OpenedCapture> capture = Capture(Path.GetTempPath(), pulse).Open(new DeviceChoice("alsa_input.gone", null));

        capture.Error.Code.ShouldBe(AudioErrors.NoDeviceCode);
        capture.Error.Description.ShouldContain("alsa_input.gone");
    }

    [Fact]
    public void Open_OnLinux_WhenSoundLibraryMissing_FailsWithoutOpeningDevices()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), NotLinux);
        var pulse = new FakePulse(_time) { Available = false };

        Result<OpenedCapture> capture = Capture(Path.GetTempPath(), pulse).Open(DeviceChoice.Defaults);

        capture.Error.Code.ShouldBe(AudioErrors.NoSoundLibraryCode);
        pulse.Opened.ShouldBeEmpty();
    }

    [Fact]
    public void Open_OnLinux_WhenServerRefusesMonitor_FreesMicrophoneAndFailsWithServerReason()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), NotLinux);
        var pulse = new FakePulse(_time) { RefusedDevice = "@DEFAULT_MONITOR@" };

        Result<OpenedCapture> capture = Capture(Path.GetTempPath(), pulse).Open(DeviceChoice.Defaults);

        capture.Error.Code.ShouldBe(AudioErrors.NoDeviceCode);
        capture.Error.Description.ShouldContain(FakePulse.Refusal);
        pulse.Freed.Select(pulse.DeviceOf).ShouldBe(["@DEFAULT_SOURCE@"]);
    }

    [Fact]
    public void Open_WhenNeitherWindowsNorLinux_FailsWithCaptureUnsupported()
    {
        Assert.SkipWhen(
            OperatingSystem.IsWindows() || OperatingSystem.IsLinux(),
            "Свойство ОС без захвата; на Windows и Linux захват есть.");

        Result<OpenedCapture> capture = Capture(Path.GetTempPath(), new FakePulse(_time)).Open(DeviceChoice.Defaults);

        capture.Error.Code.ShouldBe(AudioErrors.CaptureUnsupportedCode);
    }

    private LiveCapture Capture(string root, FakePulse pulse) =>
        new(Options.Create(new StorageOptions { MeetingsRoot = root }), new MeetingDirectory(), pulse, _time);
}
