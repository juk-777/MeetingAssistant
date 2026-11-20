using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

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
            desktop.MainWindow = new Avalonia.Controls.Window { Title = "Запись встречи" };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
