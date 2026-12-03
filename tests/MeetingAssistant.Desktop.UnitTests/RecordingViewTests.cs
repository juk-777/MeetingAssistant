using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MeetingAssistant.Desktop.Recording;
using MeetingAssistant.Desktop.Views;
using Shouldly;

namespace MeetingAssistant.Desktop.UnitTests;

public sealed class RecordingViewTests
{
    private const double WindowHeight = 700;

    [Fact]
    public Task Update_FromStart_KeepsNewestInView() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 10);

        transcript.Offset.Y.ShouldBeGreaterThan(0);
        transcript.Offset.Y.ShouldBe(MaxOffset(transcript), 1);
    });

    // Прокрутку, возвращённую вниз рукой, Avalonia сама за концом не ведёт, в отличие от прокрутки к концу из кода.
    [Fact]
    public Task Update_AfterHandScrollToEnd_KeepsNewestInView() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 8);
        double before = MaxOffset(transcript);
        ScrollTo(window, transcript, 0);
        ScrollTo(window, transcript, before);

        Show(window, view, 9);

        MaxOffset(transcript).ShouldBeGreaterThan(before);
        transcript.Offset.Y.ShouldBe(MaxOffset(transcript), 1);
    });

    [Fact]
    public Task Update_WhenScrolledUp_KeepsPosition() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 10);
        ScrollTo(window, transcript, 0);

        Show(window, view, 11);

        transcript.Offset.Y.ShouldBe(0);
    });

    [Fact]
    public Task ShowFinished_WhenAtEnd_KeepsNewestInView() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 10);
        double before = MaxOffset(transcript);

        view.ShowFinished("Строк: 10\nСобытий: 3", null);
        Settle(window);

        MaxOffset(transcript).ShouldBeGreaterThan(before);
        transcript.Offset.Y.ShouldBe(MaxOffset(transcript), 1);
    });

    [Fact]
    public Task ShowFinished_WhenScrolledUp_KeepsPosition() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 10);
        ScrollTo(window, transcript, 100);

        view.ShowFinished("Строк: 10\nСобытий: 3", null);
        Settle(window);

        transcript.Offset.Y.ShouldBe(100);
    });

    [Fact]
    public Task WindowShrink_AfterHandScrollToEnd_KeepsNewestInView() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 10);
        double before = MaxOffset(transcript);
        ScrollTo(window, transcript, 0);
        ScrollTo(window, transcript, before);

        window.Height = WindowHeight - 100;
        Settle(window);

        MaxOffset(transcript).ShouldBeGreaterThan(before);
        transcript.Offset.Y.ShouldBe(MaxOffset(transcript), 1);
    });

    [Fact]
    public Task ShowProblem_KeepsStartWarningVisible() => HeadlessUi.Run(() =>
    {
        var view = new RecordingView("/tmp/meeting", "Микрофон", "Динамики", "предупреждение старта", new Button());
        var window = new Window { Width = 540, Height = WindowHeight, Content = view };
        window.Show();

        try
        {
            view.ShowProblem("Новое окно не открылось");
            Settle(window);

            string[] shown =
            [
                .. window.GetVisualDescendants()
                    .OfType<TextBlock>()
                    .Where(text => text.IsEffectivelyVisible)
                    .Select(text => text.Text ?? string.Empty),
            ];
            shown.ShouldContain("предупреждение старта");
            shown.ShouldContain("Новое окно не открылось");
        }
        finally
        {
            window.Close();
        }
    });

    private static Task InWindow(Action<Window, RecordingView, ScrollViewer> test) => HeadlessUi.Run(() =>
    {
        var view = new RecordingView("/tmp/meeting", "Микрофон", "Динамики", null, new Button());
        var window = new Window { Width = 540, Height = WindowHeight, Content = view };
        window.Show();

        try
        {
            test(window, view, window.GetVisualDescendants().OfType<ScrollViewer>().First());
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    /// Снимок с <paramref name="utterances"/> фразами, такими длинными, что все строки в область не помещаются.
    /// </summary>
    private static void Show(Window window, RecordingView view, int utterances)
    {
        List<string> lines = [.. Enumerable.Range(1, utterances)
            .TakeLast(RecordingProgress.ShownLines)
            .Select(number => $"Я: {string.Join(' ', Enumerable.Repeat("слово", 40))} {number}")];
        view.Update(TimeSpan.FromSeconds(utterances), new ProgressSnapshot(0.5f, 0.5f, utterances, lines));
        Settle(window);
    }

    private static void ScrollTo(Window window, ScrollViewer transcript, double offset)
    {
        transcript.Offset = new Vector(0, offset);
        Settle(window);
    }

    /// <summary>
    /// Раскладка и отложенные действия интерфейса дважды: прокрутка к концу идёт постом после раскладки.
    /// </summary>
    private static void Settle(Window window)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    private static double MaxOffset(ScrollViewer transcript) => transcript.Extent.Height - transcript.Viewport.Height;
}
