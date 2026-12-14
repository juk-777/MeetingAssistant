using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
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
        Show(window, view, 1, 10);

        transcript.Offset.Y.ShouldBeGreaterThan(0);
        transcript.Offset.Y.ShouldBe(MaxOffset(transcript), 1);
    });

    [Fact]
    public Task Update_KeepsWholeTranscriptToScrollBack() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 1, 30);

        Show(window, view, 31, 31);

        Blocks(transcript).Sum(block => block.Inlines!.OfType<Run>().Count(run => run.Text!.StartsWith(':'))).ShouldBe(31);
        ScrollTo(window, transcript, 0);
        transcript.Offset.Y.ShouldBe(0);
    });

    // Прокрутку, возвращённую вниз рукой, Avalonia сама за концом не ведёт, в отличие от прокрутки к концу из кода.
    [Fact]
    public Task Update_AfterHandScrollToEnd_KeepsNewestInView() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 1, 8);
        double before = MaxOffset(transcript);
        ScrollTo(window, transcript, 0);
        ScrollTo(window, transcript, before);

        Show(window, view, 9, 9);

        MaxOffset(transcript).ShouldBeGreaterThan(before);
        transcript.Offset.Y.ShouldBe(MaxOffset(transcript), 1);
    });

    [Fact]
    public Task Update_WhenScrolledUp_KeepsPosition() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 1, 8);
        ScrollTo(window, transcript, 0);

        Show(window, view, 9, 9);

        transcript.Offset.Y.ShouldBe(0);
    });

    [Fact]
    public Task ShowFinished_WhenAtEnd_KeepsNewestInView() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 1, 10);
        double before = MaxOffset(transcript);

        view.ShowFinished("Строк: 10\nСобытий: 3", null);
        Settle(window);

        MaxOffset(transcript).ShouldBeGreaterThan(before);
        transcript.Offset.Y.ShouldBe(MaxOffset(transcript), 1);
    });

    [Fact]
    public Task ShowFinished_WhenScrolledUp_KeepsPosition() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 1, 10);
        ScrollTo(window, transcript, 100);

        view.ShowFinished("Строк: 10\nСобытий: 3", null);
        Settle(window);

        transcript.Offset.Y.ShouldBe(100);
    });

    [Fact]
    public Task WindowShrink_AfterHandScrollToEnd_KeepsNewestInView() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 1, 10);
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

            string[] shown = ShownTexts(window);
            shown.ShouldContain("предупреждение старта");
            shown.ShouldContain("Новое окно не открылось");
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task ShowPaused_SwitchesButtonAndStateBackAndForth() => InWindow((window, view, _) =>
    {
        view.ShowPaused(true);
        Settle(window);
        string pausedButton = (string)view.Pause.Content!;
        bool pausedStateShown = ShownTexts(window).Contains("Пауза: звук и экран не пишутся");

        view.ShowPaused(false);
        Settle(window);

        pausedButton.ShouldBe("Продолжить");
        pausedStateShown.ShouldBeTrue();
        view.Pause.Content.ShouldBe("Пауза");
        ShownTexts(window).ShouldContain("Идёт запись");
        ShownTexts(window).ShouldNotContain("Пауза: звук и экран не пишутся");
    });

    [Fact]
    public Task ShowStopping_WhenPaused_DisablesPauseAndKeepsStoppingState() => InWindow((window, view, _) =>
    {
        view.ShowPaused(true);

        view.ShowStopping("Останавливаю запись");
        Settle(window);

        view.Pause.IsEnabled.ShouldBeFalse();
        ShownTexts(window).ShouldContain("Останавливаю запись");
    });

    [Fact]
    public Task ShowMicrophoneOff_SwitchesButtonAndStateBackAndForth() => InWindow((window, view, _) =>
    {
        view.ShowMicrophoneOff(true);
        Settle(window);
        string offButton = (string)view.Microphone.Content!;
        bool offStateShown = ShownTexts(window).Contains("Микрофон выключен");

        view.ShowMicrophoneOff(false);
        Settle(window);

        offButton.ShouldBe("Включить микрофон");
        offStateShown.ShouldBeTrue();
        view.Microphone.Content.ShouldBe("Выключить микрофон");
        ShownTexts(window).ShouldContain("Идёт запись");
        ShownTexts(window).ShouldNotContain("Микрофон выключен");
    });

    [Fact]
    public Task ShowPaused_OverMicrophoneOff_ShowsPauseThenMicrophoneOffAfterResume() => InWindow((window, view, _) =>
    {
        view.ShowMicrophoneOff(true);
        view.ShowPaused(true);
        Settle(window);
        string[] paused = ShownTexts(window);

        view.ShowPaused(false);
        Settle(window);
        string[] resumed = ShownTexts(window);

        paused.ShouldContain("Пауза: звук и экран не пишутся");
        paused.ShouldNotContain("Микрофон выключен");
        resumed.ShouldContain("Микрофон выключен");
        resumed.ShouldNotContain("Пауза: звук и экран не пишутся");
    });

    [Fact]
    public Task ShowMicrophoneOff_WhenPaused_KeepsPauseState() => InWindow((window, view, _) =>
    {
        view.ShowPaused(true);

        view.ShowMicrophoneOff(true);
        Settle(window);

        ShownTexts(window).ShouldContain("Пауза: звук и экран не пишутся");
        ShownTexts(window).ShouldNotContain("Микрофон выключен");
    });

    [Fact]
    public Task ShowStopping_DisablesMicrophone() => InWindow((window, view, _) =>
    {
        view.ShowMicrophoneOff(true);

        view.ShowStopping("Останавливаю запись");
        Settle(window);

        view.Microphone.IsEnabled.ShouldBeFalse();
        ShownTexts(window).ShouldContain("Останавливаю запись");
    });

    [Fact]
    public Task ShowFinished_HidesMicrophone() => InWindow((window, view, _) =>
    {
        view.ShowFinished("Строк: 0", null);
        Settle(window);

        view.Microphone.IsEffectivelyVisible.ShouldBeFalse();
        // Строка кнопок прячется целиком: пустая занимала бы отступ в нижней панели.
        ((Control)view.Microphone.Parent!).IsVisible.ShouldBeFalse();
    });

    [Fact]
    public Task ShowFinished_HidesPause() => InWindow((window, view, _) =>
    {
        view.ShowFinished("Строк: 0", null);
        Settle(window);

        view.Pause.IsEffectivelyVisible.ShouldBeFalse();
    });

    [Fact]
    public Task Constructor_WithHints_ShowsPanelUnderTranscript() => HeadlessUi.Run(() =>
    {
        var view = new RecordingView("/tmp/meeting", "Микрофон", "Динамики", null, new Button(), new HintPanelView("Подсказки интервьюеру"));
        var window = new Window { Width = 540, Height = WindowHeight, Content = view };
        window.Show();

        try
        {
            Settle(window);

            ShownTexts(window).ShouldContain("Подсказок пока нет");
            window.GetVisualDescendants().OfType<ScrollViewer>().Count().ShouldBe(2);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task Constructor_WithoutHints_HasNoPanel() => InWindow((window, _, _) =>
    {
        Settle(window);

        ShownTexts(window).ShouldNotContain("Подсказок пока нет");
        window.GetVisualDescendants().OfType<ScrollViewer>().Count().ShouldBe(1);
    });

    [Fact]
    public Task Update_SplitsTranscriptIntoBlocksOfLimitedSize() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 1, RecordingView.LinesPerBlock * 2 + 1);

        Blocks(transcript).Select(LinesIn).ShouldBe([RecordingView.LinesPerBlock, RecordingView.LinesPerBlock, 1]);
    });

    [Fact]
    public Task Update_ShowsOthersAsShortSpeakerAndMeAsIs() => InWindow((window, view, transcript) =>
    {
        view.Update(TimeSpan.Zero, new ProgressSnapshot(0.5f, 0.5f, 2, ["Собеседники: добрый день", "Я: здравствуйте"]));
        Settle(window);

        BlockText(Blocks(transcript).Single()).ShouldBe("С: добрый день\nЯ: здравствуйте");
    });

    [Fact]
    public Task Update_ColorsSpeakers() => InWindow((window, view, transcript) =>
    {
        view.Update(TimeSpan.Zero, new ProgressSnapshot(0.5f, 0.5f, 2, ["Собеседники: добрый день", "Я: здравствуйте"]));
        Settle(window);

        List<Run> runs = [.. Blocks(transcript).Single().Inlines!.OfType<Run>()];
        runs[0].Foreground.ShouldBe(Ui.AccentBrush);
        runs[2].Foreground.ShouldBe(Ui.Green);
    });

    [Fact]
    public Task Selection_AcrossLines_CopiesShortSpeakerAndLineBreaks() => InWindow((window, view, transcript) =>
    {
        view.Update(TimeSpan.Zero, new ProgressSnapshot(0.5f, 0.5f, 3, ["Собеседники: раз", "Я: два", "Собеседники: три"]));
        Settle(window);
        SelectableTextBlock block = Blocks(transcript).Single();

        block.SelectAll();
        block.Copy();

        string expected = "С: раз\nЯ: два\nС: три";
        block.SelectedText.Replace("\r", string.Empty, StringComparison.Ordinal).ShouldBe(expected);
        ClipboardText(block).ShouldBe(expected);
    });

    [Fact]
    public Task ContextMenu_OffersCopyInRussian() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 1, 1);

        var menu = Blocks(transcript).Single().ContextMenu!;

        menu.Items.OfType<MenuItem>().Select(item => item.Header).ShouldBe(["Копировать"]);
    });

    // Блоки из дерева, а не прежние ссылки: отсоединённый блок хранит выделение и пересоздание не выдал бы.
    [Fact]
    public Task Update_KeepsSelectionInBothBlocksWhenNewBlockOpens() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 1, RecordingView.LinesPerBlock * 2);
        SelectableTextBlock first = Blocks(transcript)[0];
        SelectableTextBlock second = Blocks(transcript)[1];
        first.SelectionStart = 2;
        first.SelectionEnd = 30;
        second.SelectionStart = 1;
        second.SelectionEnd = 20;
        string firstSelected = first.SelectedText;
        string secondSelected = second.SelectedText;

        Show(window, view, RecordingView.LinesPerBlock * 2 + 1, RecordingView.LinesPerBlock * 2 + 1);

        firstSelected.ShouldNotBeEmpty();
        secondSelected.ShouldNotBeEmpty();
        Blocks(transcript).Count.ShouldBe(3);
        Blocks(transcript)[0].ShouldBeSameAs(first);
        Blocks(transcript)[1].ShouldBeSameAs(second);
        Blocks(transcript)[0].SelectedText.ShouldBe(firstSelected);
        Blocks(transcript)[1].SelectedText.ShouldBe(secondSelected);
    });

    [Fact]
    public Task Update_KeepsSelectionInLastBlockWhenLineIsAppended() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 1, RecordingView.LinesPerBlock + 3);
        SelectableTextBlock last = Blocks(transcript)[1];
        last.SelectionStart = 1;
        last.SelectionEnd = 20;
        string selected = last.SelectedText;

        Show(window, view, RecordingView.LinesPerBlock + 4, RecordingView.LinesPerBlock + 4);

        selected.ShouldNotBeEmpty();
        Blocks(transcript)[1].ShouldBeSameAs(last);
        Blocks(transcript)[1].SelectedText.ShouldBe(selected);
    });

    [Fact]
    public Task ContextMenu_AfterSelectionCleared_DisablesCopy() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 1, 1);
        SelectableTextBlock block = Blocks(transcript).Single();
        MenuItem copy = block.ContextMenu!.Items.OfType<MenuItem>().Single();
        block.SelectAll();
        bool enabledWithSelection = copy.IsEnabled;

        block.ClearSelection();

        enabledWithSelection.ShouldBeTrue();
        copy.IsEnabled.ShouldBeFalse();
    });

    [Fact]
    public Task ContextMenuCopy_PutsSelectionToClipboard() => InWindow((window, view, transcript) =>
    {
        view.Update(TimeSpan.Zero, new ProgressSnapshot(0.5f, 0.5f, 2, ["Собеседники: раз", "Я: два"]));
        Settle(window);
        SelectableTextBlock block = Blocks(transcript).Single();
        MenuItem copy = block.ContextMenu!.Items.OfType<MenuItem>().Single();
        block.SelectAll();

        copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

        ClipboardText(block).ShouldBe("С: раз\nЯ: два");
    });

    [Fact]
    public Task ContextMenu_WithoutSelection_DisablesCopy() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 1, 1);
        SelectableTextBlock block = Blocks(transcript).Single();
        MenuItem copy = block.ContextMenu!.Items.OfType<MenuItem>().Single();

        copy.IsEnabled.ShouldBeFalse();
    });

    [Fact]
    public Task ContextMenu_WithSelection_EnablesCopy() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 1, 1);
        SelectableTextBlock block = Blocks(transcript).Single();
        MenuItem copy = block.ContextMenu!.Items.OfType<MenuItem>().Single();
        block.SelectAll();

        copy.IsEnabled.ShouldBeTrue();
    });

    [Fact]
    public Task CtrlC_InFocusedBlock_CopiesSelection() => InWindow((window, view, transcript) =>
    {
        view.Update(TimeSpan.Zero, new ProgressSnapshot(0.5f, 0.5f, 2, ["Собеседники: раз", "Я: два"]));
        Settle(window);
        SelectableTextBlock block = Blocks(transcript).Single();
        block.Focus();
        block.SelectAll();

        window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.Control);

        ClipboardText(block).ShouldBe("С: раз\nЯ: два");
    });

    [Fact]
    public Task Blocks_AreNotTabStops() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 1, RecordingView.LinesPerBlock + 1);

        Blocks(transcript).ShouldAllBe(block => !block.IsTabStop && block.Focusable);
    });

    [Fact]
    public Task Update_WhenNewLineOpensBlock_KeepsNewestInView() => InWindow((window, view, transcript) =>
    {
        Show(window, view, 1, RecordingView.LinesPerBlock);
        transcript.Offset.Y.ShouldBe(MaxOffset(transcript), 1);

        Show(window, view, RecordingView.LinesPerBlock + 1, RecordingView.LinesPerBlock + 1);

        Blocks(transcript).Count.ShouldBe(2);
        transcript.Offset.Y.ShouldBe(MaxOffset(transcript), 1);
    });

    private static string ClipboardText(Control control)
    {
        Task<string?> read = TopLevel.GetTopLevel(control)!.Clipboard!.TryGetTextAsync();
        Dispatcher.UIThread.RunJobs();
        read.IsCompletedSuccessfully.ShouldBeTrue();
        return read.Result!.Replace("\r", string.Empty, StringComparison.Ordinal);
    }

    private static List<SelectableTextBlock> Blocks(ScrollViewer transcript) =>
        [.. ((StackPanel)transcript.Content!).Children.OfType<SelectableTextBlock>()];

    private static int LinesIn(SelectableTextBlock block) => block.Inlines!.OfType<LineBreak>().Count() + 1;

    private static string BlockText(SelectableTextBlock block) => string.Concat(
        block.Inlines!.Select(inline => inline is Run run ? run.Text : "\n"));

    private static string[] ShownTexts(Window window) =>
    [
        .. window.GetVisualDescendants()
            .OfType<TextBlock>()
            .Where(text => text.IsEffectivelyVisible)
            .Select(text => text.Text ?? string.Empty),
    ];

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
    /// Снимок с новыми фразами от <paramref name="first"/> до <paramref name="last"/>, такими длинными, что все строки
    /// в область не помещаются.
    /// </summary>
    private static void Show(Window window, RecordingView view, int first, int last)
    {
        List<string> lines = [.. Enumerable.Range(first, last - first + 1)
            .Select(number => $"Я: {string.Join(' ', Enumerable.Repeat("слово", 40))} {number}")];
        view.Update(TimeSpan.FromSeconds(last), new ProgressSnapshot(0.5f, 0.5f, last, lines));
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
