using System.Runtime.Versioning;
using MeetingAssistant.SharedKernel;
using NAudio.CoreAudioApi;

namespace MeetingAssistant.Infrastructure.Audio;

/// <summary>
/// Устройство, которое можно выбрать для канала.
/// </summary>
/// <param name="Id">ID конечной точки WASAPI или имя источника сервера звука Linux: по нему устройство открывается.</param>
/// <param name="Name">Подпись для человека.</param>
/// <param name="IsDefault">Умолчание ОС: роль Console в Windows, источник по умолчанию сервера звука Linux.</param>
/// <param name="IsCommunicationsDefault">Устройство связи по умолчанию Windows: его берут программы звонков.</param>
public sealed record AudioDevice(string Id, string Name, bool IsDefault, bool IsCommunicationsDefault);

/// <summary>
/// Устройства, доступные для записи встречи.
/// </summary>
/// <param name="Microphones">Микрофоны — для «Я».</param>
/// <param name="SystemSounds">Устройства вывода, чей звук снимается, — для «Собеседников».</param>
public sealed record AudioDeviceList(IReadOnlyList<AudioDevice> Microphones, IReadOnlyList<AudioDevice> SystemSounds);

/// <summary>
/// Какие устройства открыть; <see langword="null"/> — устройство ОС по умолчанию на момент открытия.
/// </summary>
/// <param name="Microphone"><see cref="AudioDevice.Id"/> микрофона.</param>
/// <param name="SystemSound"><see cref="AudioDevice.Id"/> устройства вывода.</param>
public sealed record DeviceChoice(string? Microphone, string? SystemSound)
{
    /// <summary>
    /// Оба канала — с устройств по умолчанию.
    /// </summary>
    public static readonly DeviceChoice Defaults = new(null, null);
}

/// <summary>
/// Список устройств записи.
/// </summary>
public interface IAudioDevices
{
    /// <summary>
    /// Активные устройства. Отказ — ОС без захвата, нет клиента или сервера звука Linux.
    /// </summary>
    Result<AudioDeviceList> List();
}

/// <summary>
/// Устройства WASAPI в Windows и источники сервера звука в Linux.
/// </summary>
internal sealed class AudioDevices(IPulseSources pulse) : IAudioDevices
{
    /// <summary>
    /// Окончание имени источника-монитора: так называют мониторы PulseAudio и <c>pipewire-pulse</c>.
    /// </summary>
    public const string MonitorSuffix = ".monitor";

    public Result<AudioDeviceList> List()
    {
        if (OperatingSystem.IsWindows())
        {
            return Result.Success(ListWasapi());
        }

        return OperatingSystem.IsLinux() ? ListSoundServer() : Result.Failure<AudioDeviceList>(AudioErrors.CaptureUnsupported);
    }

    [SupportedOSPlatform("windows")]
    private static AudioDeviceList ListWasapi()
    {
        using var enumerator = new MMDeviceEnumerator();
        return new AudioDeviceList(ListWasapi(enumerator, DataFlow.Capture), ListWasapi(enumerator, DataFlow.Render));
    }

    [SupportedOSPlatform("windows")]
    private static List<AudioDevice> ListWasapi(MMDeviceEnumerator enumerator, DataFlow flow)
    {
        string? console = DefaultId(enumerator, flow, Role.Console);
        string? communications = DefaultId(enumerator, flow, Role.Communications);
        List<AudioDevice> devices = [];

        foreach (MMDevice device in enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
        {
            using (device)
            {
                devices.Add(new AudioDevice(device.ID, device.FriendlyName, device.ID == console, device.ID == communications));
            }
        }

        return devices;
    }

    [SupportedOSPlatform("windows")]
    private static string? DefaultId(MMDeviceEnumerator enumerator, DataFlow flow, Role role)
    {
        if (!enumerator.TryGetDefaultAudioEndpoint(flow, role, out MMDevice? device))
        {
            return null;
        }

        using (device)
        {
            return device.ID;
        }
    }

    private Result<AudioDeviceList> ListSoundServer()
    {
        if (!pulse.TryList(out PulseServer? server, out string error))
        {
            return Result.Failure<AudioDeviceList>(AudioErrors.SoundServerUnavailable(error));
        }

        string defaultMonitor = server.DefaultSink + MonitorSuffix;
        List<AudioDevice> microphones = [];
        List<AudioDevice> monitors = [];

        foreach (PulseSource source in server.Sources)
        {
            if (source.Name.EndsWith(MonitorSuffix, StringComparison.Ordinal))
            {
                monitors.Add(new AudioDevice(source.Name, source.Description, source.Name == defaultMonitor, false));
            }
            else
            {
                microphones.Add(new AudioDevice(source.Name, source.Description, source.Name == server.DefaultSource, false));
            }
        }

        return Result.Success(new AudioDeviceList(microphones, monitors));
    }
}
