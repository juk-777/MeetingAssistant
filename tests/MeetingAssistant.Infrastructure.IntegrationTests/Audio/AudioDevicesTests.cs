using System.Diagnostics.CodeAnalysis;
using MeetingAssistant.Infrastructure.Audio;
using MeetingAssistant.SharedKernel;
using Shouldly;

namespace MeetingAssistant.Infrastructure.IntegrationTests.Audio;

public sealed class AudioDevicesTests
{
    private const string NotLinux = "Список сервера звука Linux; WASAPI проверяется живым проходом.";

    private static readonly PulseServer Server = new(
        "alsa_input.usb-headset",
        "alsa_output.pci-speakers",
        [
            new PulseSource("alsa_input.usb-headset", "Гарнитура USB"),
            new PulseSource("alsa_output.usb-headset.monitor", "Monitor of Гарнитура USB"),
            new PulseSource("alsa_input.pci-mic", "Встроенный микрофон"),
            new PulseSource("alsa_output.pci-speakers.monitor", "Monitor of Встроенные динамики"),
        ]);

    [Fact]
    public void List_OnLinux_SplitsMonitorsFromMicrophonesBySuffix()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), NotLinux);

        AudioDeviceList devices = new AudioDevices(new FakePulseSources(Server)).List().Value;

        devices.Microphones.Select(device => device.Id).ShouldBe(["alsa_input.usb-headset", "alsa_input.pci-mic"]);
        devices.SystemSounds.Select(device => device.Id)
            .ShouldBe(["alsa_output.usb-headset.monitor", "alsa_output.pci-speakers.monitor"]);
        devices.Microphones[0].Name.ShouldBe("Гарнитура USB");
    }

    [Fact]
    public void List_OnLinux_MarksDefaultSourceAndMonitorOfDefaultSink()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), NotLinux);

        AudioDeviceList devices = new AudioDevices(new FakePulseSources(Server)).List().Value;

        devices.Microphones.Where(device => device.IsDefault).Select(device => device.Id).ShouldBe(["alsa_input.usb-headset"]);
        devices.SystemSounds.Where(device => device.IsDefault).Select(device => device.Id)
            .ShouldBe(["alsa_output.pci-speakers.monitor"]);
    }

    [Fact]
    public void List_OnLinux_WhenServerUnavailable_FailsWithServerReason()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), NotLinux);

        Result<AudioDeviceList> devices = new AudioDevices(new FakePulseSources(null)).List();

        devices.Error.Code.ShouldBe(AudioErrors.NoSoundLibraryCode);
        devices.Error.Description.ShouldContain(FakePulseSources.Refusal);
    }

    private sealed class FakePulseSources(PulseServer? server) : IPulseSources
    {
        public const string Refusal = "Connection refused";

        public bool TryList([NotNullWhen(true)] out PulseServer? found, out string error)
        {
            found = server;
            error = server is null ? Refusal : string.Empty;
            return server is not null;
        }
    }
}
