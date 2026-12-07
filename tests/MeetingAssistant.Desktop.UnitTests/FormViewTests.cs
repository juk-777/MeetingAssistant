using Avalonia.Controls;
using Avalonia.LogicalTree;
using MeetingAssistant.Application.Meetings.Interview;
using MeetingAssistant.Desktop.Form;
using MeetingAssistant.Desktop.Views;
using MeetingAssistant.Infrastructure.Audio;
using MeetingAssistant.Infrastructure.Hints;
using MeetingAssistant.SharedKernel;
using Shouldly;

namespace MeetingAssistant.Desktop.UnitTests;

public sealed class FormViewTests
{
    [Fact]
    public Task Mode_WhenWorkingMeeting_HidesInterviewFieldsUntilRoleChosen() => HeadlessUi.Run(() =>
    {
        RecordingForm form = Form(new WindowArguments("встреча", null, null));
        var view = new FormView(form, null, null, new Button());

        view.InterviewFields.IsVisible.ShouldBeFalse();
        view.ModeList.SelectedIndex = 1;

        form.Mode.ShouldBe(InterviewRole.Candidate);
        view.InterviewFields.IsVisible.ShouldBeTrue();

        view.ModeList.SelectedIndex = 0;
        form.Mode.ShouldBeNull();
        view.InterviewFields.IsVisible.ShouldBeFalse();
    });

    [Fact]
    public Task Mode_WhenGivenByNextMeeting_ShowsItAndFields() => HeadlessUi.Run(() =>
    {
        RecordingForm form = Form(new WindowArguments("встреча", null, null) { Mode = InterviewRole.Interviewer });

        var view = new FormView(form, null, null, new Button());

        view.ModeList.SelectedIndex.ShouldBe(2);
        view.InterviewFields.IsVisible.ShouldBeTrue();
    });

    [Fact]
    public Task Models_OfferOnlyKnownAndChoiceGoesToForm() => HeadlessUi.Run(() =>
    {
        RecordingForm form = Form(new WindowArguments("встреча", null, null) { Mode = InterviewRole.Candidate });
        var view = new FormView(form, null, null, new Button());
        ComboBox[] models = [.. view.InterviewFields.GetLogicalDescendants().OfType<ComboBox>().Take(2)];

        models.Select(list => list.SelectedItem).ShouldBe(["opus", "haiku"]);
        models[0].ItemsSource!.Cast<string>().ShouldBe(["fable", "opus", "sonnet", "haiku"]);

        models[0].SelectedItem = "fable";
        form.HintModel.ShouldBe("fable");
    });

    [Fact]
    public Task ShowWsl_WhenFound_OffersWslAndKeepsChosenPlace() => HeadlessUi.Run(() =>
    {
        RecordingForm form = Form(new WindowArguments("встреча", null, null));
        var view = new FormView(form, null, null, new Button(), windows: true);
        ComboBox claude = ClaudeList(view);
        claude.IsEnabled.ShouldBeFalse();

        view.ShowWsl(Result.Success(new ClaudeLocation("/home/u/.local/bin/claude", "Ubuntu")));

        claude.ItemsSource!.Cast<string>().ShouldBe(["Windows", "WSL (Ubuntu)"]);
        claude.IsEnabled.ShouldBeTrue();
        (claude.SelectedIndex, form.ClaudePlace).ShouldBe((0, ClaudePlace.Os));

        claude.SelectedIndex = 1;

        form.Claude.ShouldBe(new ClaudeLocation("/home/u/.local/bin/claude", "Ubuntu"));
    });

    [Fact]
    public Task ShowWsl_WhenNotFound_KeepsWindowsAndShowsReason() => HeadlessUi.Run(() =>
    {
        RecordingForm form = Form(new WindowArguments("встреча", null, null));
        var view = new FormView(form, null, null, new Button(), windows: true);
        view.SearchingWsl();

        view.ShowWsl(Result.Failure<ClaudeLocation>(new Error(WslClaudeLookup.NotFoundCode, "в Ubuntu нет claude в PATH.")));

        ClaudeList(view).ItemsSource!.Cast<string>().ShouldBe(["Windows"]);
        form.ClaudeWsl.ShouldBeNull();
        view.InterviewFields.GetLogicalDescendants()
            .OfType<TextBlock>()
            .Where(text => text.IsVisible)
            .Select(text => text.Text)
            .ShouldContain("claude в WSL не найден: в Ubuntu нет claude в PATH.");
    });

    private static ComboBox ClaudeList(FormView view) =>
        view.InterviewFields.GetLogicalDescendants()
            .OfType<ComboBox>()
            .Single(list => list.ItemsSource is IEnumerable<string> items && items.Contains("Windows"));

    private static RecordingForm Form(WindowArguments arguments) =>
        new(arguments, WindowSettings.Defaults, new AudioDeviceList([], []));
}
