using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MeetingAssistant.Application.Meetings.Interview;
using MeetingAssistant.Desktop.Views;
using Shouldly;

namespace MeetingAssistant.Desktop.UnitTests;

public sealed class HintPanelViewTests
{
    [Fact]
    public Task Open_ThenAppend_ShowsHeaderAndGrowingText() => InWindow((window, panel, _) =>
    {
        IHintBlock block = panel.Open("▶ [00:00:01] Расскажите о себе");
        block.Append("Суть ");
        block.Append("ответа");
        panel.Open("▷ экран [00:00:02]: описание обновлено");
        Settle(window);

        string[] shown = ShownTexts(window);
        shown.ShouldContain("▶ [00:00:01] Расскажите о себе");
        shown.ShouldContain("Суть ответа");
        shown.ShouldContain("▷ экран [00:00:02]: описание обновлено");
        shown.ShouldNotContain("Подсказок пока нет");
    });

    [Fact]
    public Task Open_FromBackgroundThread_ShowsBlockAfterPosts() => InWindow((window, panel, _) =>
    {
        Task.Run(() =>
        {
            IHintBlock block = panel.Open("▶ [00:00:03] конец ответа");
            block.Append("верно - всё");
        }).Wait(TestContext.Current.CancellationToken);
        Settle(window);

        ShownTexts(window).ShouldContain("верно - всё");
    });

    [Fact]
    public Task Append_WhenAtEnd_KeepsNewestInView() => InWindow((window, panel, scroll) =>
    {
        for (int i = 0; i < 12; i++)
        {
            panel.Open($"▶ блок {i}").Append(string.Join(' ', Enumerable.Repeat("слово", 40)));
        }

        Settle(window);

        scroll.Offset.Y.ShouldBeGreaterThan(0);
        scroll.Offset.Y.ShouldBe(scroll.Extent.Height - scroll.Viewport.Height, 1);
    });

    [Fact]
    public Task Append_WhenScrolledUp_KeepsPosition() => InWindow((window, panel, scroll) =>
    {
        for (int i = 0; i < 12; i++)
        {
            panel.Open($"▶ блок {i}").Append(string.Join(' ', Enumerable.Repeat("слово", 40)));
        }

        Settle(window);
        scroll.Offset = new Vector(0, 0);
        Settle(window);

        panel.Open("▶ новый").Append(string.Join(' ', Enumerable.Repeat("слово", 40)));
        Settle(window);

        scroll.Offset.Y.ShouldBe(0);
    });

    private static Task InWindow(Action<Window, HintPanelView, ScrollViewer> test) => HeadlessUi.Run(() =>
    {
        var panel = new HintPanelView("Подсказки кандидату");
        var window = new Window { Width = 540, Height = 400, Content = panel };
        window.Show();

        try
        {
            test(window, panel, window.GetVisualDescendants().OfType<ScrollViewer>().First());
        }
        finally
        {
            window.Close();
        }
    });

    private static string[] ShownTexts(Window window) =>
    [
        .. window.GetVisualDescendants()
            .OfType<TextBlock>()
            .Where(text => text.IsEffectivelyVisible)
            .Select(text => text.Text ?? string.Empty),
    ];

    private static void Settle(Window window)
    {
        for (int pass = 0; pass < 3; pass++)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }
}
