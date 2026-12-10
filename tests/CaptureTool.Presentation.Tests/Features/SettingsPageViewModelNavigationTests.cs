using CaptureTool.Application.Abstractions.Analysis;
using CaptureTool.Application.Abstractions.Localization;
using CaptureTool.Application.Abstractions.Settings;
using CaptureTool.Application.Abstractions.Settings.LeaveSettingsPage;
using CaptureTool.Application.Abstractions.Settings.RestoreDefaults;
using CaptureTool.Application.Abstractions.TaskEnvironment;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Abstractions.Themes;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Domain.Analysis;
using CaptureTool.Presentation.Features.Settings;
using CaptureTool.Presentation.Loading;
using CaptureTool.Presentation.Notifications;
using Moq;

namespace CaptureTool.Presentation.Tests.Features;

public sealed partial class SettingsPageViewModelTests
{
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RestoreDefaults_RefreshesEverySectionOnlyAfterSuccess(bool succeeds)
    {
        bool restored = false;
        var settings = new Mock<ISettingsService>();
        var themes = new Mock<IThemeService>();
        themes.SetupGet(service => service.CurrentTheme).Returns(() => restored ? AppTheme.SystemDefault : AppTheme.Dark);
        var restore = new Mock<IRestoreDefaultsUseCase>();
        restore.Setup(action => action.ExecuteAsync(It.IsAny<RestoreDefaultsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                restored = succeeds;
                return UseCaseResponse<RestoreDefaultsResponse>.Success(new(succeeds));
            });
        using var viewModel = CreateViewModel(settingsMock: settings, restoreDefaultsUseCase: restore.Object,
            includeCursor: () => !restored, captureTypePreference: () => restored ? CaptureTypeSettingValues.Remember : CaptureTypeSettingValues.Window,
            themeService: themes.Object);
        settings.Setup(service => service.Get(It.IsAny<ISettingDefinitionWithValue<bool>>()))
            .Returns<ISettingDefinitionWithValue<bool>>(definition => restored ? definition.Value : !definition.Value);
        settings.Setup(service => service.Get(It.IsAny<ISettingDefinitionWithValue<string>>()))
            .Returns<ISettingDefinitionWithValue<string>>(definition => restored ? definition.Value : @"C:\Custom");
        settings.Setup(service => service.Get(CaptureToolSettings.Settings_TelemetryConsent))
            .Returns(() => restored ? TelemetryConsentSettingValues.Unknown : TelemetryConsentSettingValues.Granted);
        settings.Setup(service => service.Get(CaptureToolSettings.Settings_Capture_DefaultType))
            .Returns(() => restored ? CaptureTypeSettingValues.Remember : CaptureTypeSettingValues.Window);
        await viewModel.LoadAsync(TestContext.CancellationToken);
        viewModel.SelectedSection = SettingsSection.Advanced;
        var languageOption = viewModel.Appearance.AppLanguages[0];
        var themeOption = viewModel.Appearance.AppThemes[0];

        await viewModel.Advanced.RestoreDefaultSettingsCommand.ExecuteAsync(null);

        Assert.AreEqual(SettingsSection.Advanced, viewModel.SelectedSection);
        Assert.AreEqual(succeeds ? 0 : 2, viewModel.General.SelectedCaptureTypePreferenceIndex);
        Assert.AreEqual(succeeds, viewModel.General.CaptureWarnBeforeDiscard);
        Assert.AreEqual(succeeds, viewModel.General.EditWarnBeforeDiscard);
        Assert.AreEqual(!succeeds, viewModel.Screenshots.ImageCaptureIncludeCursor);
        Assert.AreEqual(succeeds, viewModel.Screenshots.ImageCaptureAutoCopy);
        Assert.AreEqual(succeeds, viewModel.Screenshots.ImageCaptureAutoSave);
        Assert.AreEqual(succeeds ? CaptureToolSettings.Settings_VideoCapture_AutoCopy.Value : !CaptureToolSettings.Settings_VideoCapture_AutoCopy.Value, viewModel.Video.VideoCaptureAutoCopy);
        Assert.AreEqual(succeeds ? CaptureToolSettings.Settings_AudioCapture_AutoCopy.Value : !CaptureToolSettings.Settings_AudioCapture_AutoCopy.Value, viewModel.Audio.AudioCaptureAutoCopy);
        Assert.AreEqual(succeeds ? CaptureToolSettings.Settings_VideoCapture_DefaultLocalAudioEnabled.Value : !CaptureToolSettings.Settings_VideoCapture_DefaultLocalAudioEnabled.Value, viewModel.Video.VideoCaptureDefaultLocalAudio);
        Assert.AreEqual(succeeds ? CaptureToolSettings.Settings_AudioCapture_DefaultLocalAudioEnabled.Value : !CaptureToolSettings.Settings_AudioCapture_DefaultLocalAudioEnabled.Value, viewModel.Audio.AudioCaptureDefaultLocalAudio);
        Assert.AreEqual(succeeds ? @"C:\Screenshots" : @"C:\Custom", viewModel.Screenshots.ScreenshotsFolderPath);
        Assert.AreEqual(succeeds ? @"C:\Videos" : @"C:\Custom", viewModel.Video.VideosFolderPath);
        Assert.AreEqual(succeeds ? @"C:\Music" : @"C:\Custom", viewModel.Audio.AudioFolderPath);
        Assert.AreEqual(!succeeds, viewModel.Privacy.OptionalUsageDataEnabled);
        Assert.AreEqual(succeeds ? 2 : 1, viewModel.Appearance.SelectedAppThemeIndex);
        Assert.AreEqual(@"C:\Temp", viewModel.Advanced.TemporaryFilesFolderPath);
        Assert.AreSame(languageOption, viewModel.Appearance.AppLanguages[0]);
        Assert.AreSame(themeOption, viewModel.Appearance.AppThemes[0]);
        Assert.HasCount(1, viewModel.Appearance.AppLanguages);
        Assert.HasCount(3, viewModel.Appearance.AppThemes);
    }

    [TestMethod]
    public async Task SectionSelection_PreservesStateWithoutSavingAndBackLeavesSettings()
    {
        var settings = new Mock<ISettingsService>();
        var back = new Mock<ILeaveSettingsPageUseCase>();
        using var viewModel = CreateViewModel(settingsMock: settings, goBackAction: back.Object, includeCursor: () => true);
        await viewModel.LoadAsync(TestContext.CancellationToken);
        Assert.AreEqual(SettingsSection.General, viewModel.SelectedSection);
        settings.Invocations.Clear();

        foreach (SettingsSection section in Enum.GetValues<SettingsSection>())
        {
            viewModel.SelectedSection = section;
        }
        viewModel.SelectedSection = SettingsSection.Screenshots;
        await viewModel.GoBackCommand.ExecuteAsync(null);

        Assert.IsTrue(viewModel.Screenshots.ImageCaptureIncludeCursor);
        settings.VerifyNoOtherCalls();
        back.Verify(action => action.ExecuteAsync(It.IsAny<LeaveSettingsPageRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task DisposingSettings_ReleasesSectionsButKeepsSharedMemoryObserverAlive()
    {
        var memory = new Mock<ICaptureMemoryService>();
        CaptureMemoryState state = new(CaptureMemoryPolicy.Disabled(), true, new(false, true), new(AnalysisActivity.Idle));
        memory.SetupGet(service => service.State).Returns(() => state);
        var ui = new Mock<ITaskEnvironment>();
        ui.Setup(environment => environment.TryExecute(It.IsAny<Action>())).Callback<Action>(action => action()).Returns(true);
        using var shared = new CaptureMemoryViewModel(memory.Object, ui.Object,
            Mock.Of<ILocalizationService>(), Mock.Of<IAppNotificationService>());
        var viewModel = CreateViewModel(captureMemory: shared);
        await viewModel.LoadAsync(TestContext.CancellationToken);

        viewModel.Dispose();
        state = state with { Policy = new(true, Guid.NewGuid()) };
        memory.Raise(service => service.StateChanged += null);

        Assert.AreEqual(LoadState.Disposed, viewModel.General.LoadState);
        Assert.AreEqual(LoadState.Disposed, viewModel.Privacy.LoadState);
        Assert.AreSame(shared, viewModel.Privacy.CaptureMemory);
        Assert.AreNotEqual(LoadState.Disposed, shared.LoadState);
        Assert.IsTrue(shared.ConsentGranted);
        memory.VerifyRemove(service => service.StateChanged -= It.IsAny<Action>(), Times.Never);
    }
}
