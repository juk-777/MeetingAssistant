using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using MeetingAssistant.Desktop.Form;
using MeetingAssistant.SharedKernel;

namespace MeetingAssistant.Desktop;

/// <summary>
/// Приложение окна записи: тема и главное окно.
/// </summary>
internal sealed class WindowApp : Avalonia.Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Result<WindowArguments> arguments = WindowArguments.Parse(desktop.Args ?? []);
            desktop.MainWindow = new RecordingWindow(
                arguments.IsSuccess ? arguments.Value : new WindowArguments(null, null, null),
                arguments.IsFailure ? arguments.Error.Description : null);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
