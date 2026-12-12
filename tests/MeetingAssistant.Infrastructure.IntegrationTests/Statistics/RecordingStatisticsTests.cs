using MeetingAssistant.Application;
using MeetingAssistant.Application.Meetings;
using MeetingAssistant.Application.Meetings.Recording;
using MeetingAssistant.Infrastructure.Statistics;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace MeetingAssistant.Infrastructure.IntegrationTests.Statistics;

public sealed class RecordingStatisticsTests : IDisposable
{
    private const int Rate = SpeechAudio.SampleRate;

    // Окно «Собеседников» сверки: на 300 мс раньше фразы и на 50 мс позже.
    private const int Before = Rate * 300 / 1000;
    private const int After = Rate * 50 / 1000;

    private readonly ServiceProvider _provider;

    public RecordingStatisticsTests()
    {
        var services = new ServiceCollection();
        services.AddApplication();
        services.AddSingleton<ISpeechRecognizer, SilentRecognizer>();
        RecordingStatistics.Register(services);
        _provider = services.BuildServiceProvider();
    }

    [Fact]
    public void Summary_WhenPhrasesCheckedForEcho_CountsOnlyEcho()
    {
        var random = new Random(1);
        float[] phrase = [.. Enumerable.Range(0, Rate).Select(_ => (float)(random.NextDouble() - 0.5))];
        var echoOfOthers = new float[Before + phrase.Length + After];
        phrase.CopyTo(echoOfOthers, Before);
        IEchoCheck echoCheck = _provider.GetRequiredService<IEchoCheck>();

        echoCheck.IsEcho(phrase, echoOfOthers).ShouldBeTrue();
        echoCheck.IsEcho(phrase, new float[echoOfOthers.Length]).ShouldBeFalse();

        _provider.GetRequiredService<RecordingStatistics>().Summary(utterances: 1, TimeSpan.FromSeconds(1))
            .ShouldContain("эхо: фраз 1;");
    }

    public void Dispose() => _provider.Dispose();

    private sealed class SilentRecognizer : ISpeechRecognizer
    {
        public Task<string> Recognize(ReadOnlyMemory<float> samples, CancellationToken cancellationToken) =>
            Task.FromResult(string.Empty);
    }
}
