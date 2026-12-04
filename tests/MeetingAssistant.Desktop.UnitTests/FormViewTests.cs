using Avalonia.Controls;
using MeetingAssistant.Application.Meetings.Interview;
using MeetingAssistant.Desktop.Form;
using MeetingAssistant.Desktop.Views;
using MeetingAssistant.Infrastructure.Audio;
using Shouldly;

namespace MeetingAssistant.Desktop.UnitTests;

public sealed class FormViewTests
{
    [Fact]
    public Task Mode_WhenWorkingMeeting_DisablesInterviewFieldsUntilRoleChosen() => HeadlessUi.Run(() =>
    {
        RecordingForm form = Form(new WindowArguments("встреча", null, null));
        var view = new FormView(form, null, null, new Button());

        view.InterviewFields.IsEnabled.ShouldBeFalse();
        view.ModeList.SelectedIndex = 1;

        form.Mode.ShouldBe(InterviewRole.Candidate);
        view.InterviewFields.IsEnabled.ShouldBeTrue();

        view.ModeList.SelectedIndex = 0;
        form.Mode.ShouldBeNull();
        view.InterviewFields.IsEnabled.ShouldBeFalse();
    });

    [Fact]
    public Task Mode_WhenGivenByNextMeeting_ShowsItAndEnablesFields() => HeadlessUi.Run(() =>
    {
        RecordingForm form = Form(new WindowArguments("встреча", null, null) { Mode = InterviewRole.Interviewer });

        var view = new FormView(form, null, null, new Button());

        view.ModeList.SelectedIndex.ShouldBe(2);
        view.InterviewFields.IsEnabled.ShouldBeTrue();
    });

    private static RecordingForm Form(WindowArguments arguments) =>
        new(arguments, WindowSettings.Defaults, new AudioDeviceList([], []));
}
