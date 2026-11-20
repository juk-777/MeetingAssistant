using System.Runtime.Versioning;
using MeetingAssistant.Application.Meetings.Recording;
using MeetingAssistant.Domain.Meetings;
using MeetingAssistant.Infrastructure.Storage;
using MeetingAssistant.SharedKernel;
using Microsoft.Extensions.Options;
using NAudio.CoreAudioApi;

namespace MeetingAssistant.Infrastructure.Audio;

/// <summary>
/// Живой захват встречи: микрофон — «Я», системный звук — «Собеседники», запись звука в каталог встречи.
/// </summary>
public interface ILiveCapture
{
    /// <summary>
    /// Открывает выбранные устройства. Отказ — до начала встречи: корень встреч не абсолютный, ОС не Windows и не
    /// Linux, нет устройства или клиента сервера звука, формат устройства не принят.
    /// </summary>
    Result<OpenedCapture> Open(DeviceChoice choice);

    /// <summary>
    /// WAV встречи в каталоге текущей встречи.
    /// </summary>
    string AudioFile { get; }

    /// <summary>
    /// Источник, звук которого пишется в <see cref="AudioFile"/>.
    /// </summary>
    IAudioSource RecordToMeeting(IAudioSource source);
}

/// <summary>
/// Открытый захват.
/// </summary>
/// <param name="Source">Звук обоих каналов.</param>
/// <param name="Microphone">Имя устройства записи («Я»).</param>
/// <param name="SystemSound">Имя устройства вывода, чей звук снимается («Собеседники»).</param>
public sealed record OpenedCapture(IAudioSource Source, string Microphone, string SystemSound);

/// <summary>
/// Захват на выбранных устройствах: в Windows — WASAPI, в Linux — сервер звука через <c>libpulse-simple</c>.
/// </summary>
internal sealed class LiveCapture(
    IOptions<StorageOptions> storageOptions,
    MeetingDirectory meetingDirectory,
    IPulseSimple pulse,
    TimeProvider timeProvider) : ILiveCapture
{
    public const string AudioFileName = "audio.wav";

    public Result<OpenedCapture> Open(DeviceChoice choice)
    {
        // Скилл ищет current.json в своём корне: корень от текущего каталога дал бы встречу, которую он не найдёт.
        string root = storageOptions.Value.MeetingsRoot;

        if (!Path.IsPathFullyQualified(root))
        {
            return Result.Failure<OpenedCapture>(StorageErrors.MeetingsRootNotAbsolute(root));
        }

        if (OperatingSystem.IsWindows())
        {
            return OpenWasapi(choice);
        }

        return OperatingSystem.IsLinux()
            ? OpenSoundServer(choice)
            : Result.Failure<OpenedCapture>(AudioErrors.CaptureUnsupported);
    }

    public string AudioFile => Path.Combine(meetingDirectory.Path, AudioFileName);

    public IAudioSource RecordToMeeting(IAudioSource source) => new WavRecordingAudioSource(source, AudioFile);

    [SupportedOSPlatform("windows")]
    private Result<OpenedCapture> OpenWasapi(DeviceChoice choice)
    {
        using var enumerator = new MMDeviceEnumerator();

        Result<MMDevice> microphone = Endpoint(enumerator, DataFlow.Capture, choice.Microphone, "записи (микрофона)");

        if (microphone.IsFailure)
        {
            return Result.Failure<OpenedCapture>(microphone.Error);
        }

        Result<MMDevice> speakers = Endpoint(enumerator, DataFlow.Render, choice.SystemSound, "вывода (динамиков или наушников)");

        if (speakers.IsFailure)
        {
            microphone.Value.Dispose();
            return Result.Failure<OpenedCapture>(speakers.Error);
        }

        return OpenWasapi(microphone.Value, speakers.Value);
    }

    [SupportedOSPlatform("windows")]
    private Result<OpenedCapture> OpenWasapi(MMDevice microphone, MMDevice speakers)
    {
        var me = new WasapiDeviceStream(Channel.Me, microphone, loopback: false);
        var others = new WasapiDeviceStream(Channel.Others, speakers, loopback: true);
        Result<LiveAudioSource> source = LiveAudioSource.Open([me, others], timeProvider);

        if (source.IsFailure)
        {
            microphone.Dispose();
            speakers.Dispose();
            return Result.Failure<OpenedCapture>(source.Error);
        }

        return Result.Success(new OpenedCapture(source.Value, me.DeviceName, others.DeviceName));
    }

    /// <summary>
    /// Конечная точка по ID или по умолчанию (роль Console); выключенная или отключённая — отказ, как отсутствующая.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static Result<MMDevice> Endpoint(MMDeviceEnumerator enumerator, DataFlow flow, string? id, string kind)
    {
        if (id is null)
        {
            return enumerator.TryGetDefaultAudioEndpoint(flow, Role.Console, out MMDevice? found)
                ? Result.Success(found)
                : Result.Failure<MMDevice>(AudioErrors.NoDevice(kind));
        }

        MMDevice? chosen = null;

        foreach (MMDevice active in enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
        {
            if (chosen is null && active.ID == id)
            {
                chosen = active;
            }
            else
            {
                active.Dispose();
            }
        }

        return chosen is null ? Result.Failure<MMDevice>(AudioErrors.NoDevice(kind, id)) : Result.Success(chosen);
    }

    private Result<OpenedCapture> OpenSoundServer(DeviceChoice choice)
    {
        if (!pulse.Load())
        {
            return Result.Failure<OpenedCapture>(AudioErrors.NoSoundLibrary);
        }

        Result<PulseDeviceStream> me = PulseDeviceStream.Open(Channel.Me, choice.Microphone, pulse, timeProvider);

        if (me.IsFailure)
        {
            return Result.Failure<OpenedCapture>(me.Error);
        }

        Result<PulseDeviceStream> others = PulseDeviceStream.Open(Channel.Others, choice.SystemSound, pulse, timeProvider);

        if (others.IsFailure)
        {
            me.Value.Dispose();
            return Result.Failure<OpenedCapture>(others.Error);
        }

        Result<LiveAudioSource> source = LiveAudioSource.Open([me.Value, others.Value], timeProvider);

        if (source.IsFailure)
        {
            me.Value.Dispose();
            others.Value.Dispose();
            return Result.Failure<OpenedCapture>(source.Error);
        }

        return Result.Success(new OpenedCapture(source.Value, me.Value.DeviceName, others.Value.DeviceName));
    }
}
