using System.Diagnostics.CodeAnalysis;

namespace MeetingAssistant.Infrastructure.Audio;

/// <summary>
/// Источник записи сервера звука Linux.
/// </summary>
/// <param name="Name">Имя, по которому источник открывается (<c>pa_simple_new</c>).</param>
/// <param name="Description">Описание от сервера — для человека.</param>
internal sealed record PulseSource(string Name, string Description);

/// <summary>
/// Что сервер звука знает об устройствах.
/// </summary>
/// <param name="DefaultSource">Имя источника по умолчанию; пусто — сервер его не назвал.</param>
/// <param name="DefaultSink">Имя устройства вывода по умолчанию; его монитор — имя с <c>.monitor</c>.</param>
/// <param name="Sources">Все источники, вместе с мониторами устройств вывода.</param>
internal sealed record PulseServer(string DefaultSource, string DefaultSink, IReadOnlyList<PulseSource> Sources);

/// <summary>
/// Список источников сервера звука через <c>libpulse</c>: PulseAudio или PipeWire с <c>pipewire-pulse</c>.
/// </summary>
/// <remarks>
/// Шов между библиотекой и разбором списка, как <see cref="IPulseSimple"/> у записи: разбор проверяется тестами на
/// двойнике, вызовы библиотеки — живым проходом.
/// </remarks>
internal interface IPulseSources
{
    /// <summary>
    /// Спрашивает сервер. <c>false</c> — нет библиотеки, ОС не Linux или сервер не ответил; причина — в
    /// <paramref name="error"/>.
    /// </summary>
    bool TryList([NotNullWhen(true)] out PulseServer? server, out string error);
}
