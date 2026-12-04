using System.Diagnostics;
using MeetingAssistant.Application;
using MeetingAssistant.Application.Abstractions.Messaging;
using MeetingAssistant.Application.Meetings;
using MeetingAssistant.Application.Meetings.Recording;
using MeetingAssistant.Application.Meetings.Screen;
using MeetingAssistant.Application.Meetings.Start;
using MeetingAssistant.Desktop.Form;
using MeetingAssistant.Domain.Meetings;
using MeetingAssistant.Infrastructure;
using MeetingAssistant.Infrastructure.Audio;
using MeetingAssistant.Infrastructure.Screen;
using MeetingAssistant.Infrastructure.Statistics;
using MeetingAssistant.Infrastructure.Storage;
using MeetingAssistant.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace MeetingAssistant.Desktop.Recording;

/// <summary>
/// Приложение записи внутри окна: тот же состав, что у <c>meeting start</c>, плюс ход записи для окна.
/// </summary>
internal sealed class RecordingSession : IDisposable
{
    public const string SettingsInvalidCode = "Settings.Invalid";
    public const string GlossaryNotFoundCode = "Glossary.NotFound";

    private readonly IHost _host;

    private RecordingSession(IHost host) => _host = host;

    /// <summary>
    /// Устройства открыты, а встреча не началась: их освобождает только чтение записи, поэтому старт в этом окне
    /// больше не повторить.
    /// </summary>
    public bool DevicesHeld { get; private set; }

    public RecordingProgress Progress => _host.Services.GetRequiredService<RecordingProgress>();

    public string MeetingsRoot => _host.Services.GetRequiredService<IOptions<StorageOptions>>().Value.MeetingsRoot;

    /// <summary>
    /// Собирает приложение и проверяет настройки; модель грузит <see cref="LoadModel"/>.
    /// </summary>
    public static Result<RecordingSession> Build()
    {
        // Настройки — рядом с исполняемым файлом, как у meeting: обе программы лежат в одном каталоге.
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(
            new HostApplicationBuilderSettings { Args = [], ContentRootPath = AppContext.BaseDirectory });
        builder.Services.AddApplication();
        builder.Services.AddInfrastructure(builder.Configuration);
        RecordingStatistics.Register(builder.Services);
        builder.Services.AddSingleton<RecordingProgress>();
        builder.Services.AddTransient<IDomainEventSubscriber<UtteranceRecorded>, ShowUtterance>();

        IHost host = builder.Build();

        try
        {
            host.Services.GetRequiredService<IStartupValidator>().Validate();
        }
        catch (OptionsValidationException exception)
        {
            host.Dispose();
            return Result.Failure<RecordingSession>(new Error(SettingsInvalidCode, string.Join(Environment.NewLine, exception.Failures)));
        }
        catch
        {
            host.Dispose();
            throw;
        }

        return Result.Success(new RecordingSession(host));
    }

    public Result<AudioDeviceList> Devices() => _host.Services.GetRequiredService<IAudioDevices>().List();

    /// <summary>
    /// Грузит модель живого распознавания — до старта, чтобы отказ не оставлял пустой встречи.
    /// </summary>
    public Task LoadModel() => Task.Run(() => _host.Services.GetRequiredService<ISpeechRecognizer>());

    /// <summary>
    /// Открывает экран и устройства и начинает встречу. Отказ до начала встречи — форма остаётся для повтора, кроме
    /// отказа после открытия устройств (<see cref="DevicesHeld"/>).
    /// </summary>
    public async Task<Result<StartedRecording>> Start(RecordingForm form, CancellationToken cancellationToken)
    {
        string[] glossary = [];

        if (!string.IsNullOrWhiteSpace(form.Glossary))
        {
            if (!File.Exists(form.Glossary))
            {
                return Result.Failure<StartedRecording>(new Error(GlossaryNotFoundCode, $"Нет файла словаря: {form.Glossary}"));
            }

            glossary = await File.ReadAllLinesAsync(form.Glossary, cancellationToken);
        }

        var pause = new RecordingPause();
        IScreenSource? screen = null;

        if (form.RecordedScreen is { } recordedScreen)
        {
            Result<IScreenSource> monitor = _host.Services.GetRequiredService<IScreenCapture>().Open(recordedScreen.Monitor);

            if (monitor.IsFailure)
            {
                return Result.Failure<StartedRecording>(monitor.Error);
            }

            screen = new PausableScreenSource(monitor.Value, pause);
        }

        ILiveCapture capture = _host.Services.GetRequiredService<ILiveCapture>();
        Result<OpenedCapture> devices = capture.Open(form.Choice);

        if (devices.IsFailure)
        {
            return Result.Failure<StartedRecording>(devices.Error);
        }

        Result<Guid> started = await _host.Services.GetRequiredService<ICommandHandler<StartMeeting, Guid>>()
            .Handle(new StartMeeting(form.Name.Trim(), glossary), cancellationToken);

        if (started.IsFailure)
        {
            DevicesHeld = true;
            return Result.Failure<StartedRecording>(started.Error);
        }

        string meetingDirectory = Path.GetDirectoryName(capture.AudioFile) ?? MeetingsRoot;
        string? warning = null;

        try
        {
            MeetingMarkers.MarkNotify(meetingDirectory, form.Notify);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Встреча уже идёт: без отметки она записывается, только без уведомлений.
            warning = $"Уведомления не включились: {exception.Message}";
        }

        try
        {
            MeetingMarkers.MarkSession(meetingDirectory, form.Session);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Без отметки встреча записывается, только сессия не подключится к следующей встрече окна сама.
            string problem = $"Сессия не подключится к следующей встрече сама: {exception.Message}";
            warning = warning is null ? problem : $"{warning}\n{problem}";
        }

        form.MarkStarted();

        // Пауза - под всеми потребителями звука: пики окна и WAV встречи видят ту же тишину, что детектор речи.
        IAudioSource source = capture.RecordToMeeting(
            new LevelMeterAudioSource(new PausableAudioSource(devices.Value.Source, pause), Progress));
        return Result.Success(
            new StartedRecording(source, screen, devices.Value.Microphone, devices.Value.SystemSound, meetingDirectory, warning, pause));
    }

    /// <summary>
    /// Записывает до отмены или потери устройства; итог — тот же текст, что печатает <c>meeting start</c>.
    /// </summary>
    public async Task<(Result Result, string Summary)> Record(IAudioSource source, IScreenSource? screen, CancellationToken cancellationToken)
    {
        var elapsed = Stopwatch.StartNew();
        Result recorded = await _host.Services.GetRequiredService<IMeetingRecorder>().Record(source, screen, cancellationToken);
        int utterances = _host.Services.GetRequiredService<ICurrentMeeting>().Meeting?.LastUtteranceNumber ?? 0;
        return (recorded, _host.Services.GetRequiredService<RecordingStatistics>().Summary(utterances, elapsed.Elapsed));
    }

    public void Dispose() => _host.Dispose();
}

/// <summary>
/// Начатая встреча: что записывать и что показать.
/// </summary>
/// <param name="Source">Звук обоих каналов с пиками для окна и записью в WAV встречи.</param>
/// <param name="Screen">Монитор; <see langword="null"/> — экран не снимается.</param>
/// <param name="Microphone">Устройство «Я».</param>
/// <param name="SystemSound">Устройство «Собеседников».</param>
/// <param name="Directory">Каталог встречи.</param>
/// <param name="Warning">Что не удалось, хотя запись идёт; <see langword="null"/> — всё удалось.</param>
/// <param name="Pause">Пауза этой записи: включает окно, слушают звук и экран.</param>
internal sealed record StartedRecording(
    IAudioSource Source,
    IScreenSource? Screen,
    string Microphone,
    string SystemSound,
    string Directory,
    string? Warning,
    RecordingPause Pause);
