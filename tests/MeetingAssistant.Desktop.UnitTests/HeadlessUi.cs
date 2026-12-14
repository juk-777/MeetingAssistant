using Avalonia;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;

namespace MeetingAssistant.Desktop.UnitTests;

/// <summary>
/// Avalonia без экрана для тестов вида. Поток сессии один на процесс; приложение, тема и диспетчер у каждого теста
/// свои (изоляция PerTest по умолчанию), общее между тестами — только статическое состояние <c>Ui</c> (кисти, тема).
/// Отрисовка — Skia со шрифтом Inter, как в окне: перенос строк и высота текста настоящие, а с ними и прокрутка.
/// </summary>
internal static class HeadlessUi
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(HeadlessUi));

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<TestApp>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont();

    /// <summary>
    /// Действие — в потоке интерфейса сессии.
    /// </summary>
    public static Task Run(Action action) => Session.Dispatch(action, TestContext.Current.CancellationToken);

    /// <summary>
    /// Действие с ожиданием - в потоке интерфейса сессии.
    /// </summary>
    public static Task Run(Func<Task> action) => Session.Dispatch(action, TestContext.Current.CancellationToken);

    private sealed class TestApp : Avalonia.Application
    {
        public override void Initialize() => Styles.Add(new FluentTheme());
    }
}
