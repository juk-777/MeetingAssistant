using Avalonia;

namespace MeetingAssistant.Desktop;

internal static class Program
{
    private const int NoDisplay = 2;

    [STAThread]
    public static int Main(string[] args)
    {
        // Без дисплея Avalonia падает необработанным исключением X11; причина и обход — строкой.
        if (OperatingSystem.IsLinux()
            && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))
            && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            Console.Error.WriteLine("Нет графического дисплея (DISPLAY, WAYLAND_DISPLAY): окну записи негде открыться. " +
                "Без графики — meeting start в терминале.");
            return NoDisplay;
        }

        return AppBuilder.Configure<WindowApp>().UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime(args);
    }
}
