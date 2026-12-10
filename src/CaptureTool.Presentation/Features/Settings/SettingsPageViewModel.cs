using CaptureTool.Application.Abstractions.Settings.LeaveSettingsPage;
using CaptureTool.Presentation.ViewModels;
using CommunityToolkit.Mvvm.Input;

namespace CaptureTool.Presentation.Features.Settings;

public sealed class SettingsPageViewModel : AsyncLoadableViewModelBase
{
    private readonly SettingsSectionViewModel[] _sections;

    public GeneralSettingsViewModel General { get; }
    public ScreenshotSettingsViewModel Screenshots { get; }
    public VideoSettingsViewModel Video { get; }
    public AudioSettingsViewModel Audio { get; }
    public AppearanceSettingsViewModel Appearance { get; }
    public PrivacySettingsViewModel Privacy { get; }
    public AdvancedSettingsViewModel Advanced { get; }
    public IAsyncRelayCommand GoBackCommand { get; }

    public SettingsSection SelectedSection
    {
        get;
        set => Set(ref field, value);
    } = SettingsSection.General;

    public SettingsPageViewModel(
        ILeaveSettingsPageUseCase goBackAction,
        GeneralSettingsViewModel general,
        ScreenshotSettingsViewModel screenshots,
        VideoSettingsViewModel video,
        AudioSettingsViewModel audio,
        AppearanceSettingsViewModel appearance,
        PrivacySettingsViewModel privacy,
        AdvancedSettingsViewModel advanced)
    {
        General = general;
        Screenshots = screenshots;
        Video = video;
        Audio = audio;
        Appearance = appearance;
        Privacy = privacy;
        Advanced = advanced;
        _sections = [General, Screenshots, Video, Audio, Appearance, Privacy, Advanced];
        Advanced.DefaultsRestored += OnDefaultsRestored;
        GoBackCommand = new AsyncRelayCommand(
            () => goBackAction.ExecuteAsync(new LeaveSettingsPageRequest(), CancellationToken.None),
            AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
    }

    public override async Task LoadAsync(CancellationToken cancellationToken)
    {
        ThrowIfNotReadyToLoad();
        StartLoading();
        RefreshSections();
        await base.LoadAsync(cancellationToken);
    }

    private void OnDefaultsRestored(object? sender, EventArgs e) => RefreshSections();

    private void RefreshSections()
    {
        foreach (SettingsSectionViewModel section in _sections)
        {
            section.Refresh();
        }
    }

    public override void Dispose()
    {
        Advanced.DefaultsRestored -= OnDefaultsRestored;
        foreach (SettingsSectionViewModel section in _sections)
        {
            section.Dispose();
        }

        // Privacy observes the application-owned CaptureMemoryViewModel; it must outlive this page.
        base.Dispose();
    }
}
