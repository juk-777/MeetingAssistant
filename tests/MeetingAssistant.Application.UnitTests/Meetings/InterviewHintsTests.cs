using System.Text;
using MeetingAssistant.Application.Meetings.Interview;
using MeetingAssistant.Domain.Meetings;
using Shouldly;
using Channel = MeetingAssistant.Domain.Meetings.Channel;

namespace MeetingAssistant.Application.UnitTests.Meetings;

public sealed class InterviewHintsTests : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private readonly ScriptedHintModel _model = new();
    private readonly RecordingPanel _panel = new();
    private readonly RecordingJournal _journal = new();
    private readonly RecordingNotifier _notifier = new();
    private InterviewHints? _hints;
    private int _number;

    public void Dispose() => _hints?.Dispose();

    [Fact]
    public async Task OnUtterance_WhenOthersSayThreeWords_AsksModelWithReplicaAndRoleRules()
    {
        InterviewHints hints = Hints(InterviewRole.Candidate);

        hints.OnUtterance(Others("Расскажите о себе"));

        ModelCall call = await _model.NextCall();
        call.Request.Model.ShouldBe("opus");
        call.Request.Rules.ShouldBe(InterviewRules.For(Settings(InterviewRole.Candidate)));
        call.Request.Prompt.ShouldEndWith("\n\nПоследняя реплика интервьюера: Расскажите о себе\n");
        call.Request.ImagePath.ShouldBeNull();
        _panel.Blocks.Single().Header.ShouldBe("▶ [00:00:01] Расскажите о себе");
    }

    [Fact]
    public async Task OnUtterance_WhenTwoWordsOrOwnSpeech_DoesNotAskModel()
    {
        InterviewHints hints = Hints(InterviewRole.Candidate);

        hints.OnUtterance(Others("Добрый день"));
        hints.OnUtterance(Me("Я расскажу о себе"));
        hints.OnUtterance(Others("Что такое индекс"));

        (await _model.NextCall()).Request.Prompt.ShouldEndWith("интервьюера: Что такое индекс\n");
        _model.HasCall.ShouldBeFalse();
    }

    [Fact]
    public async Task Prompt_WhenMoreThanContextLines_ContainsOnlyLastThirtyInOrder()
    {
        InterviewHints hints = Hints(InterviewRole.Candidate);

        for (int i = 1; i <= 34; i++)
        {
            hints.OnUtterance(Me($"реплика{i}"));
        }

        hints.OnUtterance(Others("Как устроен индекс"));

        string prompt = (await _model.NextCall()).Request.Prompt;
        prompt.ShouldStartWith("Последние реплики встречи:\n[00:00:06] Я: реплика6\n");
        prompt.ShouldContain("[00:00:34] Я: реплика34\n[00:00:35] Собеседники: Как устроен индекс\n");
        prompt.ShouldNotContain("реплика5\n");
    }

    [Fact]
    public async Task OnUtterance_WhenAnswerUnfinished_InterruptsItAndJournalsBothInOrder()
    {
        InterviewHints hints = Hints(InterviewRole.Candidate);
        hints.OnUtterance(Others("Расскажите о проекте"));
        ModelCall first = await _model.NextCall();
        first.Send("Первая строка");
        await WaitUntil(() => _panel.Blocks[0].Text == "Первая строка");

        hints.OnUtterance(Others("А что с базой"));
        ModelCall second = await _model.NextCall();
        second.Answer("Postgres\n- реплики");

        JournalEntry interrupted = await _journal.Next();
        JournalEntry finished = await _journal.Next();
        (interrupted.Stamp, interrupted.Reason, interrupted.Body).ShouldBe(("[00:00:01]", "Расскажите о проекте", "Первая строка … (прервано)"));
        (finished.Stamp, finished.Reason, finished.Body).ShouldBe(("[00:00:02]", "А что с базой", "Postgres\n- реплики"));
        _panel.Blocks[0].Text.ShouldBe("Первая строка … (прервано)");
        _panel.Blocks[1].Text.ShouldBe("Postgres\n- реплики");
    }

    [Fact]
    public async Task Journal_WhenCandidateAnswerIsDash_WritesNoAnswer()
    {
        InterviewHints hints = Hints(InterviewRole.Candidate);
        hints.OnUtterance(Others("Подождите минутку пожалуйста"));

        (await _model.NextCall()).Answer("-");

        (await _journal.Next()).Body.ShouldBe("(нет ответа)");
    }

    [Fact]
    public async Task Journal_WhenInterviewerFirstLineIsNotAssessment_WritesNoHint()
    {
        InterviewHints hints = Hints(InterviewRole.Interviewer);
        hints.OnUtterance(Others("Индекс ускоряет поиск"));
        hints.OnAnswerEnded(1);

        (await _model.NextCall()).Answer("Похоже, кандидат не закончил\n- вопрос");

        (await _journal.Next()).Body.ShouldBe("(нет подсказки)");
    }

    [Fact]
    public async Task Journal_WhenModelFails_WritesErrorToJournalAndPanel()
    {
        InterviewHints hints = Hints(InterviewRole.Candidate);
        hints.OnUtterance(Others("Расскажите о себе"));

        (await _model.NextCall()).Fail("лимит\nисчерпан");

        (await _journal.Next()).Body.ShouldBe("(модель не ответила: лимит исчерпан)");
        _panel.Blocks.Single().Text.ShouldBe("(модель не ответила: лимит исчерпан)");
    }

    [Fact]
    public async Task Notify_ShowsFirstLineOfHintOnly()
    {
        InterviewHints hints = Hints(InterviewRole.Candidate);
        hints.OnUtterance(Others("Расскажите о себе"));
        ModelCall call = await _model.NextCall();
        call.Send("Суть ");
        call.Send("ответа\n- тезис");
        await WaitUntil(() => _notifier.Texts.Count > 0);
        call.Complete();
        await _journal.Next();

        hints.OnUtterance(Others("Подождите минутку пожалуйста"));
        (await _model.NextCall()).Answer("-");
        await _journal.Next();

        _notifier.Texts.ShouldBe(["Суть ответа"]);
    }

    [Fact]
    public async Task Notify_WhenInterviewerFirstLineIsNotAssessment_ShowsNothing()
    {
        InterviewHints hints = Hints(InterviewRole.Interviewer);
        hints.OnUtterance(Others("Индекс ускоряет поиск"));
        hints.OnAnswerEnded(1);

        (await _model.NextCall()).Answer("Похоже, кандидат не закончил\n- вопрос");
        await _journal.Next();

        _notifier.Texts.ShouldBeEmpty();
    }

    [Fact]
    public async Task Journal_WhenWriteFails_ShowsItAndKeepsJournalingAndMovingAnswerStart()
    {
        _journal.Before = call => call == 1 ? Task.FromException(new IOException("файл занят")) : Task.CompletedTask;
        InterviewHints hints = Hints(InterviewRole.Interviewer);
        hints.OnUtterance(Others("Первый ответ кандидата"));
        hints.OnAnswerEnded(1);
        (await _model.NextCall()).Answer("верно - всё");
        await WaitUntil(() => _panel.Blocks.Any(block => block.Header.Contains("файл занят", StringComparison.Ordinal)));

        hints.OnUtterance(Others("Второй ответ кандидата"));
        hints.OnAnswerEnded(2);
        ModelCall second = await _model.NextCall();
        second.Request.Prompt.ShouldEndWith("\nОтвет кандидата:\nВторой ответ кандидата\n");
        second.Answer("неполно - мало");

        (await _journal.Next()).Body.ShouldBe("неполно - мало");
        await hints.Interrupt().WaitAsync(Limit, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task OnMark_WhileFinishedHintIsJournaled_DoesNotEvaluateSameAnswerAgain()
    {
        var journalEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var journalWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _journal.Before = _ =>
        {
            journalEntered.TrySetResult();
            return journalWrite.Task;
        };
        InterviewHints hints = Hints(InterviewRole.Interviewer);
        hints.OnUtterance(Others("Структура для поиска"));
        hints.OnAnswerEnded(1);
        (await _model.NextCall()).Answer("верно - всё");
        await journalEntered.Task.WaitAsync(Limit, TestContext.Current.CancellationToken);

        hints.OnMark();

        _panel.Blocks[^1].Header.ShouldBe("(оцени: нового ответа кандидата нет)");
        _model.HasCall.ShouldBeFalse();
        journalWrite.SetResult();
        await hints.Interrupt().WaitAsync(Limit, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Journal_WhenInterruptedEntryIsSlow_StillWritesItBeforeNextAnswer()
    {
        var firstWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _journal.Before = call => call == 1 ? firstWrite.Task : Task.CompletedTask;
        InterviewHints hints = Hints(InterviewRole.Candidate);
        hints.OnUtterance(Others("Расскажите о проекте"));
        await _model.NextCall();
        hints.OnUtterance(Others("А что с базой"));
        (await _model.NextCall()).Answer("Postgres");
        await Task.Delay(100, TestContext.Current.CancellationToken);

        firstWrite.SetResult();

        (await _journal.Next()).Reason.ShouldBe("Расскажите о проекте");
        (await _journal.Next()).Reason.ShouldBe("А что с базой");
    }

    [Fact]
    public async Task OnAnswerEnded_AfterFinishedHint_AsksOnlyAboutNewAnswer()
    {
        InterviewHints hints = Hints(InterviewRole.Interviewer);
        hints.OnUtterance(Me("Что такое индекс"));
        hints.OnUtterance(Others("Структура для поиска"));
        hints.OnUtterance(Others("Обычно дерево"));
        hints.OnAnswerEnded(3);
        ModelCall first = await _model.NextCall();
        first.Request.Prompt.ShouldEndWith("\nОтвет кандидата:\nСтруктура для поиска\nОбычно дерево\n");
        first.Answer("верно - всё сказал");
        await _journal.Next();

        hints.OnUtterance(Me("А минусы"));
        hints.OnUtterance(Others("Медленнее запись"));
        hints.OnAnswerEnded(5);

        ModelCall second = await _model.NextCall();
        second.Request.Prompt.ShouldEndWith("\nОтвет кандидата:\nМедленнее запись\n");
        _panel.Blocks[1].Header.ShouldBe("▶ [00:00:05] конец ответа");
    }

    [Fact]
    public async Task OnAnswerEnded_AfterInterruptedHint_KeepsStartOfAnswer()
    {
        InterviewHints hints = Hints(InterviewRole.Interviewer);
        hints.OnUtterance(Others("Структура для поиска"));
        hints.OnAnswerEnded(1);
        await _model.NextCall();

        hints.OnUtterance(Others("Обычно дерево"));
        hints.OnAnswerEnded(2);
        ModelCall second = await _model.NextCall();
        second.Request.Prompt.ShouldEndWith("\nОтвет кандидата:\nСтруктура для поиска\nОбычно дерево\n");
        (await _journal.Next()).Body.ShouldEndWith("(прервано)");

        // Отказ модели тоже не сдвигает начало: «оцени» после него видит ответ целиком.
        second.Fail("нет сети");
        await _journal.Next();
        hints.OnMark();

        (await _model.NextCall()).Request.Prompt.ShouldEndWith("\nОтвет кандидата:\nСтруктура для поиска\nОбычно дерево\n");
    }

    [Fact]
    public async Task OnAnswerEnded_ContextStopsAtAnswerEnd()
    {
        InterviewHints hints = Hints(InterviewRole.Interviewer);
        hints.OnUtterance(Others("Структура для поиска"));
        hints.OnUtterance(Me("Следующий вопрос"));
        hints.OnAnswerEnded(1);

        (await _model.NextCall()).Request.Prompt.ShouldNotContain("Следующий вопрос");
    }

    [Fact]
    public async Task OnMark_WithoutNewAnswer_ShowsLineWithoutAskingModel()
    {
        InterviewHints hints = Hints(InterviewRole.Interviewer);
        hints.OnUtterance(Me("Что такое индекс"));

        hints.OnMark();
        hints.OnUtterance(Others("Структура для поиска"));
        hints.OnMark();

        (await _model.NextCall()).Request.Prompt.ShouldEndWith("\nОтвет кандидата:\nСтруктура для поиска\n");
        _panel.Blocks[0].Header.ShouldBe("(оцени: нового ответа кандидата нет)");
        _panel.Blocks[1].Header.ShouldBe("▶ [00:00:02] оцени");
        _model.HasCall.ShouldBeFalse();
    }

    [Fact]
    public async Task OnMark_WhenCandidate_DoesNothing()
    {
        InterviewHints hints = Hints(InterviewRole.Candidate);
        hints.OnUtterance(Others("Да"));

        hints.OnMark();
        hints.OnAnswerEnded(1);
        hints.OnUtterance(Others("Расскажите о себе"));

        (await _model.NextCall()).Request.Prompt.ShouldEndWith("интервьюера: Расскажите о себе\n");
        _panel.Blocks.Count.ShouldBe(1);
    }

    [Fact]
    public async Task OnScreen_WhenChangesComeDuringDescription_DescribesOnlyLast()
    {
        InterviewHints hints = Hints(InterviewRole.Interviewer);
        hints.OnScreen(TimeSpan.FromSeconds(1), "a.png");
        ModelCall first = await _model.NextCall();
        first.Request.Model.ShouldBe("haiku");
        first.Request.Rules.ShouldBe(InterviewRules.Screen);
        first.Request.Prompt.ShouldBe("Снимок экрана встречи.");
        first.Request.ImagePath.ShouldBe("a.png");

        hints.OnScreen(TimeSpan.FromSeconds(2), "b.png");
        hints.OnScreen(TimeSpan.FromSeconds(3), "c.png");
        _model.HasCall.ShouldBeFalse();
        first.Answer("-");

        ModelCall second = await _model.NextCall();
        second.Request.ImagePath.ShouldBe("c.png");
        second.Answer("-");
        await WaitUntil(() => _panel.Blocks.Count == 2);
        _model.HasCall.ShouldBeFalse();
        _panel.Blocks.Select(block => block.Header).ShouldBe(["▷ экран [00:00:01]: описание обновлено", "▷ экран [00:00:03]: описание обновлено"]);
    }

    [Fact]
    public async Task OnScreen_WhenNewTask_HintsCandidateOnceForSameTask()
    {
        InterviewHints hints = Hints(InterviewRole.Candidate);
        hints.OnScreen(TimeSpan.FromSeconds(1), "a.png");
        (await _model.NextCall()).Answer("Задача:\nРазвернуть список.\n\nКод:\nclass A {}");

        ModelCall hint = await _model.NextCall();
        hint.Request.Prompt.ShouldContain("Экран встречи (описание снимка на [00:00:01]):\nЗадача:\nРазвернуть список.");
        hint.Request.Prompt.ShouldEndWith("\n\nПовод: на экране новая задача.\n");
        hint.Answer("Два указателя\n- O(n)");
        await _journal.Next();

        hints.OnScreen(TimeSpan.FromSeconds(2), "b.png");
        (await _model.NextCall()).Answer("Задача:\n  Развернуть\n список.\nКод:\nclass B {}");
        await WaitUntil(() => _panel.Blocks.Count == 3);
        hints.OnScreen(TimeSpan.FromSeconds(3), "c.png");
        (await _model.NextCall()).Answer("Задача:\nНайти цикл.");

        ModelCall next = await _model.NextCall();
        next.Request.Prompt.ShouldEndWith("Повод: на экране новая задача.\n");
        _panel.Blocks.Select(block => block.Header).ShouldContain("▶ [00:00:03] задача на экране");
        _panel.Blocks.Count(block => block.Header.EndsWith("задача на экране", StringComparison.Ordinal)).ShouldBe(2);
    }

    [Fact]
    public async Task OnScreen_WhenInterviewerSeesTask_DoesNotHint()
    {
        InterviewHints hints = Hints(InterviewRole.Interviewer);
        hints.OnScreen(TimeSpan.FromSeconds(1), "a.png");
        (await _model.NextCall()).Answer("Задача:\nРазвернуть список.");
        await WaitUntil(() => _panel.Blocks.Count == 1);

        hints.OnUtterance(Others("Сделаю двумя указателями"));
        hints.OnAnswerEnded(1);

        ModelCall call = await _model.NextCall();
        call.Request.Prompt.ShouldContain("Экран встречи (описание снимка на [00:00:01]):\nЗадача:\nРазвернуть список.\n");
        call.Request.Prompt.ShouldEndWith("Ответ кандидата:\nСделаю двумя указателями\n");
    }

    [Fact]
    public async Task OnScreen_WhenDescriptionIsDash_KeepsPreviousDescriptionInPrompt()
    {
        InterviewHints hints = Hints(InterviewRole.Interviewer);
        hints.OnScreen(TimeSpan.FromSeconds(1), "a.png");
        (await _model.NextCall()).Answer("Код:\nclass A {}");
        await WaitUntil(() => _panel.Blocks.Count == 1);
        hints.OnScreen(TimeSpan.FromSeconds(2), "b.png");
        (await _model.NextCall()).Answer("-");
        await WaitUntil(() => _panel.Blocks.Count == 2);

        hints.OnUtterance(Others("Тут цикл"));
        hints.OnAnswerEnded(1);

        (await _model.NextCall()).Request.Prompt.ShouldContain("(описание снимка на [00:00:01]):\nКод:\nclass A {}\n");
    }

    [Fact]
    public async Task OnScreen_WhenModelFails_ShowsErrorLine()
    {
        InterviewHints hints = Hints(InterviewRole.Candidate);
        hints.OnScreen(TimeSpan.FromSeconds(4), "a.png");

        (await _model.NextCall()).Fail("нет сети");

        await WaitUntil(() => _panel.Blocks.Count == 1);
        _panel.Blocks[0].Header.ShouldBe("(экран [00:00:04]: модель не ответила: нет сети)");
    }

    [Fact]
    public async Task OnStopped_StartedHintFinishesAndNewReasonsAreIgnored()
    {
        InterviewHints hints = Hints(InterviewRole.Candidate);
        hints.OnUtterance(Others("Расскажите о себе"));
        ModelCall call = await _model.NextCall();

        hints.OnStopped();
        hints.OnUtterance(Others("Ещё один вопрос"));
        hints.OnScreen(TimeSpan.FromSeconds(5), "a.png");
        call.Answer("Суть\n- тезис");

        (await _journal.Next()).Body.ShouldBe("Суть\n- тезис");
        _model.HasCall.ShouldBeFalse();
        _panel.Blocks.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Interrupt_WhenAnswerRunning_JournalsInterruptedAndCompletes()
    {
        InterviewHints hints = Hints(InterviewRole.Candidate);
        hints.OnUtterance(Others("Расскажите о себе"));
        ModelCall call = await _model.NextCall();
        call.Send("Начало");
        await WaitUntil(() => _panel.Blocks[0].Text == "Начало");

        await hints.Interrupt().WaitAsync(Limit, TestContext.Current.CancellationToken);

        (await _journal.Next()).Body.ShouldBe("Начало … (прервано)");
    }

    [Fact]
    public void Rules_WhenNotesExceedLimit_CutsAtLimitWithoutSplittingCharacter()
    {
        string notes = new('ж', 20000);

        string rules = InterviewRules.For(Settings(InterviewRole.Candidate) with { Notes = notes, Context = "Senior .NET" });

        rules.ShouldContain("Контекст собеседования: Senior .NET\n");
        rules.ShouldContain($"\n{new string('ж', 15000)}\n");
        rules.ShouldNotContain(new string('ж', 15001));
        InterviewRules.Truncate(notes, 29999).Length.ShouldBe(14999);
        Encoding.UTF8.GetByteCount(InterviewRules.Truncate("aж", 2)).ShouldBe(1);
    }

    [Fact]
    public void ScreenTask_IgnoresWhitespaceAndStopsAtCode()
    {
        InterviewHints.ScreenTask("Задача:\n Найти  цикл.\n\nКод:\nclass A {}").ShouldBe("Задача:Найтицикл.");
        InterviewHints.ScreenTask("Код:\nclass A {}").ShouldBeEmpty();
        InterviewHints.ScreenTask("Задача:\nСпроектировать кэш.\nСхема:\nAPI -> Redis").ShouldBe("Задача:Спроектироватькэш.");
    }

    [Fact]
    public async Task OnStopped_InterviewerReasonsAreIgnored()
    {
        InterviewHints hints = Hints(InterviewRole.Interviewer);
        hints.OnUtterance(Others("Структура для поиска"));

        hints.OnStopped();
        hints.OnAnswerEnded(1);
        hints.OnMark();
        await Task.Delay(100, TestContext.Current.CancellationToken);

        _model.HasCall.ShouldBeFalse();
        _panel.Blocks.ShouldBeEmpty();
    }

    [Fact]
    public async Task OnStopped_DuringDescription_TaskOnScreenGivesNoHint()
    {
        InterviewHints hints = Hints(InterviewRole.Candidate);
        hints.OnScreen(TimeSpan.FromSeconds(1), "a.png");
        ModelCall description = await _model.NextCall();

        hints.OnStopped();
        description.Answer("Задача:\nРазвернуть список.");
        await WaitUntil(() => _panel.Blocks.Count == 1);
        await Task.Delay(100, TestContext.Current.CancellationToken);

        _model.HasCall.ShouldBeFalse();
        _panel.Blocks.Single().Header.ShouldBe("▷ экран [00:00:01]: описание обновлено");
    }

    [Fact]
    public async Task Interrupt_WhenDescriptionRunning_StopsItAndCompletes()
    {
        InterviewHints hints = Hints(InterviewRole.Candidate);
        hints.OnScreen(TimeSpan.FromSeconds(1), "a.png");
        await _model.NextCall();

        await hints.Interrupt().WaitAsync(Limit, TestContext.Current.CancellationToken);

        _panel.Blocks.ShouldBeEmpty();
    }

    [Fact]
    public async Task Journal_WhenModelErrorIsLong_KeepsFirst200Characters()
    {
        InterviewHints hints = Hints(InterviewRole.Candidate);
        hints.OnUtterance(Others("Расскажите о себе"));

        (await _model.NextCall()).Fail(new string('x', 300));

        (await _journal.Next()).Body.ShouldBe($"(модель не ответила: {new string('x', 200)})");
    }

    private static InterviewSettings Settings(InterviewRole role) =>
        new(role, string.Empty, string.Empty, "opus", "haiku");

    private InterviewHints Hints(InterviewRole role)
    {
        _hints = new InterviewHints(Settings(role), _model, _panel, _journal, _notifier);
        return _hints;
    }

    private Utterance Others(string text) => Line(Channel.Others, text);

    private Utterance Me(string text) => Line(Channel.Me, text);

    private Utterance Line(Channel channel, string text)
    {
        _number++;
        return new Utterance(_number, channel, new SpeechSpan(TimeSpan.FromSeconds(_number), TimeSpan.FromSeconds(1)), text, ScenarioHarness.Now);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        using var deadline = new CancellationTokenSource(Limit);

        while (!condition())
        {
            await Task.Delay(10, deadline.Token);
        }
    }
}
