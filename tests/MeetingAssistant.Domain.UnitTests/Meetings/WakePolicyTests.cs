using MeetingAssistant.Domain.Meetings;
using Shouldly;

namespace MeetingAssistant.Domain.UnitTests.Meetings;

public sealed class WakePolicyTests
{
    private static readonly TimeSpan NoSpeech = TimeSpan.Zero;

    [Fact]
    public void Evaluate_WhenPlainStatement_ReturnsNoReasons()
    {
        WakePolicy.Evaluate("Сегодня обсуждаем план работ", Glossary.Empty, NoSpeech).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Агент, подскажи, где это решение")]
    [InlineData("пусть скажет агент")]
    [InlineData("слушай, агент, где это решение")]
    [InlineData("АГЕНТ, проверь")]
    public void Evaluate_WhenAddressWordPresent_ReturnsAddress(string text)
    {
        WakePolicy.Evaluate(text, Glossary.Empty, NoSpeech).ShouldBe([WakeReason.Address]);
    }

    [Theory]
    [InlineData("спроси агента, где это решение")]
    [InlineData("передай Агенту задачу")]
    [InlineData("сверимся с агентом")]
    [InlineData("думаю об агенте")]
    public void Evaluate_WhenAddressWordInSingularCase_ReturnsAddress(string text)
    {
        WakePolicy.Evaluate(text, Glossary.Empty, NoSpeech).ShouldBe([WakeReason.Address]);
    }

    [Fact]
    public void Evaluate_WhenClaudeNamed_ReturnsNoReasons()
    {
        WakePolicy.Evaluate("Клод, подскажи", Glossary.Empty, NoSpeech).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("агентство уже ответило")]
    [InlineData("тут нужен субагент")]
    [InlineData("агентский договор подписан")]
    [InlineData("платёжные агенты подключены")]
    [InlineData("список агентов готов")]
    public void Evaluate_WhenAddressWordIsDerivedOrPlural_ReturnsNoReasons(string text)
    {
        WakePolicy.Evaluate(text, Glossary.Empty, NoSpeech).ShouldBeEmpty();
    }

    [Fact]
    public void Evaluate_WhenQuestionHasMinimumWords_ReturnsQuestion()
    {
        WakePolicy.Evaluate(Question(WakePolicy.MinQuestionWords), Glossary.Empty, NoSpeech)
            .ShouldBe([WakeReason.Question]);
    }

    [Fact]
    public void Evaluate_WhenQuestionIsOneWordShort_ReturnsNoReasons()
    {
        WakePolicy.Evaluate(Question(WakePolicy.MinQuestionWords - 1), Glossary.Empty, NoSpeech).ShouldBeEmpty();
    }

    [Fact]
    public void Evaluate_WhenLongPhraseHasNoQuestionMark_ReturnsNoReasons()
    {
        string statement = string.Join(' ', Enumerable.Repeat("слово", WakePolicy.MinQuestionWords + 1));

        WakePolicy.Evaluate(statement, Glossary.Empty, NoSpeech).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Каковы плюсы и минусы этого подхода")]
    [InlineData("Какая погода будет в выходные")]
    [InlineData("Почему чайник долго закипает")]
    [InlineData("Сколько стоит билет до моря")]
    [InlineData("Кто испёк этот пирог")]
    [InlineData("О ком написана эта книга")]
    [InlineData("Чьё это пальто в прихожей")]
    [InlineData("Что такое бинарный поиск")]
    [InlineData("Назови три вида облаков")]
    [InlineData("Объясните разницу между стеком и очередью")]
    [InlineData("Расскажите о своём любимом хобби")]
    public void Evaluate_WhenSentenceStartsWithQuestionWordWithoutMark_ReturnsQuestion(string text)
    {
        WakePolicy.Evaluate(text, Glossary.Empty, NoSpeech).ShouldBe([WakeReason.Question]);
    }

    [Theory]
    [InlineData("Второе задание. Опишите устройство велосипеда")]
    [InlineData("Второе задание: опишите устройство велосипеда")]
    [InlineData("Это сложно… Почему трава зелёная")]
    [InlineData("Отлично! Сколько весит слон")]
    public void Evaluate_WhenQuestionSentenceIsNotFirst_ReturnsQuestion(string text)
    {
        WakePolicy.Evaluate(text, Glossary.Empty, NoSpeech).ShouldBe([WakeReason.Question]);
    }

    [Theory]
    [InlineData("А как варить гречку")]
    [InlineData("Хорошо, какой фильм посмотрим")]
    [InlineData("Ну и сколько ехать до озера")]
    [InlineData("Слушайте, а когда откроется библиотека")]
    [InlineData("Так, что приготовим на ужин")]
    [InlineData("Так, как собрать этот шкаф")]
    public void Evaluate_WhenQuestionWordFollowsLeadingWord_ReturnsQuestion(string text)
    {
        WakePolicy.Evaluate(text, Glossary.Empty, NoSpeech).ShouldBe([WakeReason.Question]);
    }

    [Theory]
    [InlineData("Для чего нужен зонтик")]
    [InlineData("На основании каких данных составлен прогноз")]
    [InlineData("В каком году построили мост")]
    [InlineData("В итоге, какой фильм выбрали")]
    public void Evaluate_WhenQuestionWordFollowsPreposition_ReturnsQuestion(string text)
    {
        WakePolicy.Evaluate(text, Glossary.Empty, NoSpeech).ShouldBe([WakeReason.Question]);
    }

    [Theory]
    [InlineData("Можно ли взять собаку в поезд")]
    [InlineData("Есть ли в парке фонтан")]
    public void Evaluate_WhenSecondWordIsLi_ReturnsQuestion(string text)
    {
        WakePolicy.Evaluate(text, Glossary.Empty, NoSpeech).ShouldBe([WakeReason.Question]);
    }

    [Theory]
    [InlineData("Я знаю, как это сделать")]
    [InlineData("Лёд тает, когда становится тепло")]
    [InlineData("Мы обсудили, почему это важно")]
    public void Evaluate_WhenQuestionWordIsNotAtSentenceStart_ReturnsNoReasons(string text)
    {
        WakePolicy.Evaluate(text, Glossary.Empty, NoSpeech).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Что-то пошло не так")]
    [InlineData("Как-то это странно выглядит")]
    [InlineData("Где-то тут была ошибка")]
    public void Evaluate_WhenFirstWordIsHyphenatedQuestionWord_ReturnsNoReasons(string text)
    {
        WakePolicy.Evaluate(text, Glossary.Empty, NoSpeech).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Как дела")]
    [InlineData("А почему")]
    [InlineData("Назови его")]
    public void Evaluate_WhenQuestionSentenceIsShort_ReturnsNoReasons(string text)
    {
        WakePolicy.Evaluate(text, Glossary.Empty, NoSpeech).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Так что пикник переносится")]
    [InlineData("Так как идёт дождь, сидим дома")]
    [InlineData("Вот что значит хороший отдых")]
    [InlineData("Как бы это сказать помягче")]
    [InlineData("Как раз успели к ужину")]
    [InlineData("Ну, как я и говорил, всё получилось")]
    [InlineData("Как мы и договаривались, встречаемся в парке")]
    [InlineData("Когда я пришёл, все уже ушли")]
    [InlineData("Когда ты позвонил, я спал")]
    [InlineData("И когда он вернулся, начался дождь")]
    [InlineData("И так что пикник переносится")]
    [InlineData("Готово. , как бы это сказать помягче")]
    [InlineData("В том, что это работает, сомнений нет")]
    public void Evaluate_WhenSentenceStartsAsStatement_ReturnsNoReasons(string text)
    {
        WakePolicy.Evaluate(text, Glossary.Empty, NoSpeech).ShouldBeEmpty();
    }

    [Fact]
    public void Evaluate_WhenQuestionWordWithMark_ReturnsQuestionOnce()
    {
        WakePolicy.Evaluate("Как это будет работать?", Glossary.Empty, NoSpeech).ShouldBe([WakeReason.Question]);
    }

    [Fact]
    public void Evaluate_WhenQuestionWordsAreSeparatedByPunctuation_CountsOnlyWords()
    {
        string question = string.Join(" - ", Enumerable.Repeat("слово", WakePolicy.MinQuestionWords - 1)) + " ?!";

        WakePolicy.Evaluate(question, Glossary.Empty, NoSpeech).ShouldBeEmpty();
    }

    [Fact]
    public void Evaluate_WhenTermInDifferentCase_ReturnsTerm()
    {
        Glossary glossary = Glossary.Create(["outbox"]).Value;

        WakePolicy.Evaluate("Тут нужен OutBox для событий", glossary, NoSpeech).ShouldBe([WakeReason.Term]);
    }

    [Fact]
    public void Evaluate_WhenSeveralReasons_ReturnsThemInFixedOrder()
    {
        Glossary glossary = Glossary.Create(["outbox"]).Value;
        string text = "Агент, " + Question(WakePolicy.MinQuestionWords) + " outbox";

        WakePolicy.Evaluate(text, glossary, WakePolicy.AccumulatedSpeechLimit)
            .ShouldBe([WakeReason.Address, WakeReason.Question, WakeReason.Term]);
    }

    [Fact]
    public void Evaluate_WhenAccumulatedSpeechReachesLimit_ReturnsAccumulatedSpeech()
    {
        WakePolicy.Evaluate("Продолжаем обсуждение", Glossary.Empty, WakePolicy.AccumulatedSpeechLimit)
            .ShouldBe([WakeReason.AccumulatedSpeech]);
    }

    [Fact]
    public void Evaluate_WhenAccumulatedSpeechBelowLimit_ReturnsNoReasons()
    {
        TimeSpan belowLimit = WakePolicy.AccumulatedSpeechLimit - TimeSpan.FromMilliseconds(1);

        WakePolicy.Evaluate("Продолжаем обсуждение", Glossary.Empty, belowLimit).ShouldBeEmpty();
    }

    private static string Question(int words) =>
        string.Join(' ', Enumerable.Repeat("слово", words)) + "?";
}
