namespace MeetingAssistant.Application.Meetings.Interview;

/// <summary>
/// Модель быстрой подсказки: один вызов без сессии, ответ потоком.
/// </summary>
public interface IHintModel
{
    /// <summary>
    /// Текст ответа кусками по мере прихода.
    /// </summary>
    /// <exception cref="HintModelException">Модель не ответила: вызов не запустился, упал или ответ пуст.</exception>
    IAsyncEnumerable<string> Stream(HintRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Запрос к модели подсказки.
/// </summary>
/// <param name="Model">Имя модели.</param>
/// <param name="Rules">Системный промпт: правила роли.</param>
/// <param name="Prompt">Текст запроса.</param>
/// <param name="ImagePath">PNG снимка экрана к запросу; <see langword="null"/> - без картинки.</param>
public sealed record HintRequest(string Model, string Rules, string Prompt, string? ImagePath = null);

/// <summary>
/// Модель не ответила; текст - начало её ошибки.
/// </summary>
public sealed class HintModelException : Exception
{
    public HintModelException()
    {
    }

    public HintModelException(string message)
        : base(message)
    {
    }

    public HintModelException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Панель подсказок в окне записи: блоки в порядке прихода.
/// </summary>
public interface IHintPanel
{
    /// <summary>
    /// Новый блок с заголовком в конце панели.
    /// </summary>
    IHintBlock Open(string header);
}

/// <summary>
/// Блок панели: текст под заголовком растёт по мере прихода.
/// </summary>
public interface IHintBlock
{
    void Append(string text);
}

/// <summary>
/// Журнал подсказок роли в каталоге встречи (<c>candidate.md</c> или <c>interviewer.md</c>): его читает протокол.
/// </summary>
public interface IInterviewJournal
{
    /// <param name="stamp">Время повода: <c>[чч:мм:сс]</c>.</param>
    /// <param name="reason">Реплика или повод.</param>
    /// <param name="body">Ответ.</param>
    /// <param name="cancellationToken">Отмена записи.</param>
    Task Append(string stamp, string reason, string body, CancellationToken cancellationToken);
}

/// <summary>
/// Всплывающее уведомление ОС с первой строкой подсказки.
/// </summary>
public interface IHintNotifier
{
    /// <summary>
    /// Показывает уведомление и не ждёт его; уведомления встречи выключены или нечем показать - ничего не делает.
    /// </summary>
    void Notify(string text);
}
