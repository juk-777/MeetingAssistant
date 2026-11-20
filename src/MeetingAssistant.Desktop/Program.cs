using Avalonia;

namespace MeetingAssistant.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args) =>
        AppBuilder.Configure<WindowApp>().UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime(args);
}
