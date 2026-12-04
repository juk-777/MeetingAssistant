using MeetingAssistant.Application.Meetings.Recording;
using MeetingAssistant.Application.Meetings.Screen;

namespace MeetingAssistant.Desktop.Recording;

/// <summary>
/// Пауза одной записи окна: меняет окно, читают обёртки звука и экрана из потоков записи и снимков.
/// </summary>
/// <remarks>
/// Встреча о паузе не знает: для неё пауза - тишина в обоих каналах, без снимков экрана (<c>docs/decisions.md</c>,
/// «Пауза записи - тишина»).
/// </remarks>
internal sealed class RecordingPause
{
    private bool _paused;

    public bool Paused
    {
        get => Volatile.Read(ref _paused);
        set => Volatile.Write(ref _paused, value);
    }
}

/// <summary>
/// На паузе - тишина вместо звука: кусок того же канала и той же длины из нулей. Стоит под всеми потребителями звука,
/// чтобы пики окна, WAV встречи и детектор речи видели одно и то же.
/// </summary>
internal sealed class PausableAudioSource(IAudioSource source, RecordingPause pause) : IAudioSource
{
    public async IAsyncEnumerable<AudioChunk> Read([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (AudioChunk chunk in source.Read(cancellationToken))
        {
            yield return pause.Paused ? new AudioChunk(chunk.Channel, new float[chunk.Samples.Length]) : chunk;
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
