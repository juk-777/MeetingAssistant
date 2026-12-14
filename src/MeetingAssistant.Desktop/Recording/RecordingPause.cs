using MeetingAssistant.Application.Meetings.Recording;
using MeetingAssistant.Application.Meetings.Screen;
using MeetingAssistant.Domain.Meetings;

namespace MeetingAssistant.Desktop.Recording;

/// <summary>
/// Пауза и выключенный микрофон одной записи окна: меняет окно, читают обёртки звука и экрана из потоков записи и
/// снимков.
/// </summary>
/// <remarks>
/// Встреча о них не знает: для неё пауза - тишина в обоих каналах, без снимков экрана, выключенный микрофон - тишина
/// канала «Я» (<c>docs/decisions.md</c>, «Пауза записи - тишина», «Выключенный микрофон - тишина канала «Я»»).
/// </remarks>
internal sealed class RecordingPause
{
    private bool _paused;
    private bool _microphoneOff;

    public bool Paused
    {
        get => Volatile.Read(ref _paused);
        set => Volatile.Write(ref _paused, value);
    }

    /// <summary>
    /// Микрофон выключен только для записи: канал «Я» - тишина, остальное пишется. Не зависит от паузы.
    /// </summary>
    public bool MicrophoneOff
    {
        get => Volatile.Read(ref _microphoneOff);
        set => Volatile.Write(ref _microphoneOff, value);
    }
}

/// <summary>
/// На паузе - тишина вместо звука, при выключенном микрофоне - вместо звука канала «Я»: кусок того же канала и той же
/// длины из нулей. Стоит под всеми потребителями звука, чтобы пики окна, WAV встречи и детектор речи видели одно и то
/// же.
/// </summary>
internal sealed class PausableAudioSource(IAudioSource source, RecordingPause pause) : IAudioSource
{
    public async IAsyncEnumerable<AudioChunk> Read([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (AudioChunk chunk in source.Read(cancellationToken))
        {
            bool silence = pause.Paused || (pause.MicrophoneOff && chunk.Channel == Channel.Me);
            yield return silence ? new AudioChunk(chunk.Channel, new float[chunk.Samples.Length]) : chunk;
        }
    }
}

/// <summary>
/// На паузе экран не снимается: наблюдатель получает последний кадр до паузы, новых кадров нет.
/// </summary>
/// <remarks>
/// Кадр зовёт один поток наблюдателя экрана, поэтому последний кадр хранится без синхронизации. Упавший снимок
/// забывает кадр: пауза после сбоев отвечает отказом, и наблюдатель не пишет в лог ложный возврат снимков.
/// </remarks>
internal sealed class PausableScreenSource(IScreenSource source, RecordingPause pause) : IScreenSource
{
    private ScreenFrame? _last;

    public ScreenFrame Capture()
    {
        if (pause.Paused)
        {
            // Наблюдатель примет это за сбой снимка; снимки уже падали, так что новой строки в лог нет.
            return _last ?? throw new InvalidOperationException("Запись на паузе, снимка до паузы нет.");
        }

        try
        {
            _last = source.Capture();
            return _last;
        }
        catch
        {
            _last = null;
            throw;
        }
    }
}
