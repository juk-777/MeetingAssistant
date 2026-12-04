using System.ComponentModel;
using System.Diagnostics;
using MeetingAssistant.Application.Meetings.Interview;

namespace MeetingAssistant.Infrastructure.Hints;

/// <summary>
/// Всплывающее уведомление с подсказкой: на созвоне в фокусе приложение звонка, а не окно записи. Строки текста
/// склеиваются пробелом, показ длинный (около 25 с), пропущенное остаётся в центре уведомлений.
/// </summary>
/// <remarks>
/// Показывает, только если у встречи включены уведомления - в каталоге встречи есть отметка <c>notify</c>. Отметку
/// проверяет каждое уведомление, как <c>meeting-notify</c> сессии: её ставят и снимают и по ходу встречи.
/// В Windows - уведомление от имени PowerShell, как у <c>meeting-notify</c> скилла: своего ярлыка в меню «Пуск»,
/// от имени которого Windows показала бы уведомление, у приложения нет. На Linux - <c>notify-send</c>. Нечем показать -
/// ничего.
/// </remarks>
public sealed class HintNotifier : IHintNotifier
{
    private const string NotifySend = "notify-send";

    private readonly string _meetingDirectory;
    private readonly string _notifySend;

    public HintNotifier(string meetingDirectory)
        : this(meetingDirectory, NotifySend)
    {
    }

    /// <param name="meetingDirectory">Каталог встречи с отметкой <see cref="MarkerName"/>.</param>
    /// <param name="notifySend">Программа уведомлений Linux: в тестах - заглушка.</param>
    internal HintNotifier(string meetingDirectory, string notifySend)
    {
        _meetingDirectory = meetingDirectory;
        _notifySend = notifySend;
    }

    /// <summary>
    /// Отметка встречи: уведомления подсказок включены.
    /// </summary>
    public const string MarkerName = "notify";

    public const string TextVariable = "MEETING_NOTIFY_TEXT";

    private bool Enabled => File.Exists(Path.Combine(_meetingDirectory, MarkerName));

    // Текст - переменной окружения, а не в командной строке: кавычки подсказки не ломают команду.
    public const string WindowsScript = """
        $ErrorActionPreference = "Stop"
        $manager = [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
        $toast = $manager::GetTemplateContent([Windows.UI.Notifications.ToastTemplateType]::ToastText02)
        $toast.DocumentElement.SetAttribute("duration", "long")
        $texts = $toast.GetElementsByTagName("text")
        $texts.Item(0).AppendChild($toast.CreateTextNode("MeetingAssistant")) | Out-Null
        $texts.Item(1).AppendChild($toast.CreateTextNode($env:MEETING_NOTIFY_TEXT)) | Out-Null
        $app = "{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe"
        $manager::CreateToastNotifier($app).Show([Windows.UI.Notifications.ToastNotification]::new($toast))
        """;

    public void Notify(string text)
    {
        if (!Enabled || Command(text, OperatingSystem.IsWindows(), _notifySend) is not { } start)
        {
            return;
        }

        try
        {
            using Process? started = Process.Start(start);
        }
        catch (Win32Exception)
        {
            // Нет powershell.exe или notify-send: уведомление - удобство, подсказка и так в панели.
        }
    }

    /// <summary>
    /// Команда показа; <see langword="null"/> - ОС без уведомлений.
    /// </summary>
    public static ProcessStartInfo? Command(string text, bool windows, string notifySend = NotifySend)
    {
        string line = text.ReplaceLineEndings(" ");

        if (windows)
        {
            var powershell = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };

            foreach (string argument in (string[])["-NoProfile", "-NonInteractive", "-Command", WindowsScript])
            {
                powershell.ArgumentList.Add(argument);
            }

            powershell.Environment[TextVariable] = line;
            return powershell;
        }

        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        // Текст уведомления по спецификации freedesktop - разметка: «Task<T>» сервер счёл бы тегом и вырезал.
        string escaped = line.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);
        var linux = new ProcessStartInfo(notifySend) { UseShellExecute = false };

        // «--»: подсказка, начатая с «-», - текст, а не ключ.
        foreach (string argument in (string[])["--app-name=MeetingAssistant", "--expire-time=25000", "--", "MeetingAssistant", escaped])
        {
            linux.ArgumentList.Add(argument);
        }

        return linux;
    }
}
