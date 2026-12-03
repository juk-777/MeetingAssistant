using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Styling;
using MeetingAssistant.Desktop.Form;
using MeetingAssistant.Desktop.Views;
using MeetingAssistant.SharedKernel;

namespace MeetingAssistant.Desktop;

/// <summary>
/// Приложение окна записи: тема и главное окно.
/// </summary>
internal sealed class WindowApp : Avalonia.Application
{
    /// <summary>
    /// Тема окна — выбранная в нём и запомненная (по умолчанию светлая), а не тема системы; акцент — свой в обеих.
    /// </summary>
    public override void Initialize()
    {
        var theme = new FluentTheme();
        theme.Palettes[ThemeVariant.Light] = new ColorPaletteResources { Accent = Ui.LightAccent };
        theme.Palettes[ThemeVariant.Dark] = new ColorPaletteResources { Accent = Ui.DarkAccent };
        Styles.Add(theme);
        ApplyTheme(WindowSettingsFile.ForUser().Read().Dark);
    }

    /// <summary>
    /// Цвета окна и тема элементов Fluent — вместе.
    /// </summary>
    public void ApplyTheme(bool dark)
    {
        Ui.ApplyTheme(dark);
        RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
    }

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
