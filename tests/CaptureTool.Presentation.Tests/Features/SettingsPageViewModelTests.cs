using CaptureTool.Application.Abstractions.Analysis;
using CaptureTool.Application.Abstractions.TaskEnvironment;
using CaptureTool.Domain.Capture;
using CaptureTool.Domain.Analysis;
using CaptureTool.Presentation.Notifications;
using CaptureTool.Application.Abstractions.Localization;
using CaptureTool.Application.Abstractions.Metrics;
using CaptureTool.Application.Abstractions.Settings;
using CaptureTool.Application.Abstractions.Settings.ChangeAudioFolder;
using CaptureTool.Application.Abstractions.Settings.ChangeScreenshotsFolder;
using CaptureTool.Application.Abstractions.Settings.ChangeVideosFolder;
using CaptureTool.Application.Abstractions.Settings.ClearTempFiles;
using CaptureTool.Application.Abstractions.Settings.LeaveSettingsPage;
using CaptureTool.Application.Abstractions.Settings.OpenAudioFolder;
using CaptureTool.Application.Abstractions.Settings.OpenScreenshotsFolder;
using CaptureTool.Application.Abstractions.Settings.OpenTempFolder;
using CaptureTool.Application.Abstractions.Settings.OpenVideosFolder;
using CaptureTool.Application.Abstractions.Settings.RestartSettingsApplication;
using CaptureTool.Application.Abstractions.Settings.RestoreDefaults;
using CaptureTool.Application.Abstractions.Settings.UpdateAppLanguage;
using CaptureTool.Application.Abstractions.Settings.UpdateAppTheme;
using CaptureTool.Application.Abstractions.Settings.UpdateAudioCaptureAutoCopy;
using CaptureTool.Application.Abstractions.Settings.UpdateAudioCaptureAutoSave;
using CaptureTool.Application.Abstractions.Settings.UpdateAudioCaptureDefaultFormat;
using CaptureTool.Application.Abstractions.Settings.UpdateAudioCaptureDefaultLocalAudio;
using CaptureTool.Application.Abstractions.Settings.UpdateCaptureWarnBeforeDiscard;
using CaptureTool.Application.Abstractions.Settings.UpdateEditWarnBeforeDiscard;
using CaptureTool.Application.Abstractions.Settings.UpdateImageAutoCopy;
using CaptureTool.Application.Abstractions.Settings.UpdateImageAutoSave;
using CaptureTool.Application.Abstractions.Settings.UpdateImageCaptureCursor;
using CaptureTool.Application.Abstractions.Settings.UpdateVideoCaptureAutoCopy;
using CaptureTool.Application.Abstractions.Settings.UpdateVideoCaptureAutoSave;
using CaptureTool.Application.Abstractions.Settings.UpdateVideoCaptureDefaultLocalAudio;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.Store;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Abstractions.Themes;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Presentation.Factories;
using CaptureTool.Presentation.Features.Settings;
using FluentAssertions;
using Moq;

namespace CaptureTool.Presentation.Tests.Features;

[TestClass]
public sealed partial class SettingsPageViewModelTests
{
    [TestMethod]
    public async Task LoadAsync_WithTelemetryConsent_ShouldEnableOptionalUsageData()
    {
        SettingsPageViewModel viewModel = CreateViewModel(
            telemetryConsentValue: TelemetryConsentSettingValues.Granted);

        await viewModel.LoadAsync(TestContext.CancellationToken);

        viewModel.Privacy.OptionalUsageDataEnabled.Should().BeTrue();
    }

    [TestMethod]
    public async Task UpdateOptionalUsageDataEnabledCommand_ShouldUpdateConsentGate()
    {
        var telemetryConsent = new Mock<ITelemetryConsentService>();
        SettingsPageViewModel viewModel = CreateViewModel(
            telemetryConsentService: telemetryConsent.Object);
        await viewModel.LoadAsync(TestContext.CancellationToken);

        await viewModel.Privacy.UpdateOptionalUsageDataEnabledCommand.ExecuteAsync(true);

        viewModel.Privacy.OptionalUsageDataEnabled.Should().BeTrue();
        telemetryConsent.Verify(
            service => service.SetState(TelemetryConsentState.Granted),
            Times.Once);
    }

    [TestMethod]
    public async Task UpdateOptionalUsageDataEnabledCommand_WhenPersistenceFails_RevertsConsentGate()
    {
        var telemetryConsent = new Mock<ITelemetryConsentService>();
        SettingsPageViewModel viewModel = CreateViewModel(
            telemetryConsentService: telemetryConsent.Object,
            settingsMutationStatus: SettingsMutationStatus.PersistenceFailed);
        await viewModel.LoadAsync(TestContext.CancellationToken);

        await viewModel.Privacy.UpdateOptionalUsageDataEnabledCommand.ExecuteAsync(true);

        viewModel.Privacy.OptionalUsageDataEnabled.Should().BeFalse();
        telemetryConsent.Verify(
            service => service.SetState(It.IsAny<TelemetryConsentState>()),
            Times.Never);
    }

    [TestMethod]
    public async Task UpdateImageCaptureAutoSaveCommand_WhenPersistenceFails_RevertsOptimisticValue()
    {
        var updateAction = new Mock<IUpdateImageAutoSaveUseCase>();
        updateAction
            .Setup(action => action.ExecuteAsync(
                new UpdateImageAutoSaveRequest(false),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<UpdateImageAutoSaveResponse>.Success(
                new UpdateImageAutoSaveResponse(false)));
        SettingsPageViewModel viewModel = CreateViewModel(
            updateImageAutoSaveAction: updateAction.Object);
        await viewModel.LoadAsync(TestContext.CancellationToken);

        await viewModel.Screenshots.UpdateImageCaptureAutoSaveCommand.ExecuteAsync(false);

        viewModel.Screenshots.ImageCaptureAutoSave.Should().BeTrue();
    }

    [TestMethod]
    public async Task RestoreDefaultSettingsCommand_WhenRestoreFails_ShouldKeepDisplayedTheme()
    {
        var restoreDefaults = new Mock<IRestoreDefaultsUseCase>();
        restoreDefaults
            .Setup(service => service.ExecuteAsync(It.IsAny<RestoreDefaultsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<RestoreDefaultsResponse>.Failure());
        SettingsPageViewModel viewModel = CreateViewModel(restoreDefaultsUseCase: restoreDefaults.Object);
        await viewModel.LoadAsync(TestContext.CancellationToken);
        int selectedThemeIndex = viewModel.Appearance.SelectedAppThemeIndex;

        await viewModel.Advanced.RestoreDefaultSettingsCommand.ExecuteAsync(null);

        viewModel.Appearance.SelectedAppThemeIndex.Should().Be(selectedThemeIndex);
    }

    [TestMethod]
    public async Task ScreenshotCursor_DefaultsToOff()
    {
        SettingsPageViewModel viewModel = CreateViewModel();
        await viewModel.LoadAsync(TestContext.CancellationToken);

        Assert.IsFalse(viewModel.Screenshots.ImageCaptureIncludeCursor);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ScreenshotCursor_LoadsPersistedPreference(bool enabled)
    {
        SettingsPageViewModel viewModel = CreateViewModel(includeCursor: () => enabled);
        await viewModel.LoadAsync(TestContext.CancellationToken);

        Assert.AreEqual(enabled, viewModel.Screenshots.ImageCaptureIncludeCursor);
    }

    [TestMethod]
    [DataRow(true, true)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(false, false)]
    public async Task ScreenshotCursor_ToggleReflectsPersistenceResult(bool enabled, bool saved)
    {
        var action = new Mock<IUpdateImageCaptureCursorUseCase>();
        action.Setup(value => value.ExecuteAsync(new UpdateImageCaptureCursorRequest(enabled), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<UpdateImageCaptureCursorResponse>.Success(new(saved)));
        SettingsPageViewModel viewModel = CreateViewModel(updateImageCaptureCursorAction: action.Object, includeCursor: () => !enabled);
        await viewModel.LoadAsync(TestContext.CancellationToken);

        await viewModel.Screenshots.UpdateImageCaptureCursorCommand.ExecuteAsync(enabled);

        Assert.AreEqual(saved ? enabled : !enabled, viewModel.Screenshots.ImageCaptureIncludeCursor);
        action.Verify(value => value.ExecuteAsync(new UpdateImageCaptureCursorRequest(enabled), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task ScreenshotCursor_RestoreDefaultsRefreshesDisplayedPreference()
    {
        bool enabled = true;
        var restore = new Mock<IRestoreDefaultsUseCase>();
        restore.Setup(value => value.ExecuteAsync(It.IsAny<RestoreDefaultsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                enabled = false;
                return UseCaseResponse<RestoreDefaultsResponse>.Success(new RestoreDefaultsResponse());
            });
        SettingsPageViewModel viewModel = CreateViewModel(restoreDefaultsUseCase: restore.Object, includeCursor: () => enabled);
        await viewModel.LoadAsync(TestContext.CancellationToken);

        await viewModel.Advanced.RestoreDefaultSettingsCommand.ExecuteAsync(null);

        Assert.IsFalse(viewModel.Screenshots.ImageCaptureIncludeCursor);
    }

    [TestMethod]
    [DataRow(CaptureTypeSettingValues.Remember, 0)]
    [DataRow(CaptureTypeSettingValues.Rectangle, 1)]
    [DataRow(CaptureTypeSettingValues.Window, 2)]
    [DataRow(CaptureTypeSettingValues.Monitor, 3)]
    [DataRow("unknown", 0)]
    public async Task CaptureTypePreference_LoadsPersistedChoice(string preference, int expectedIndex)
    {
        using var viewModel = CreateViewModel(captureTypePreference: () => preference);
        await viewModel.LoadAsync(TestContext.CancellationToken);

        Assert.AreEqual(expectedIndex, viewModel.General.SelectedCaptureTypePreferenceIndex);
        CollectionAssert.AreEqual(new[] { "Settings_CaptureType_Remember", "CaptureType_Rectangle", "CaptureType_Window", "Settings_CaptureType_Monitor" },
            viewModel.General.CaptureTypePreferenceLabels);
    }

    [TestMethod]
    [DataRow(0, CaptureTypeSettingValues.Remember)]
    [DataRow(1, CaptureTypeSettingValues.Rectangle)]
    [DataRow(2, CaptureTypeSettingValues.Window)]
    [DataRow(3, CaptureTypeSettingValues.Monitor)]
    public async Task CaptureTypePreference_SavesSelectedChoice(int index, string expected)
    {
        var settings = new Mock<ISettingsService>();
        using var viewModel = CreateViewModel(
            captureTypePreference: () => index == 0 ? CaptureTypeSettingValues.Monitor : CaptureTypeSettingValues.Remember,
            settingsMock: settings);
        await viewModel.LoadAsync(TestContext.CancellationToken);

        await viewModel.General.UpdateCaptureTypePreferenceCommand.ExecuteAsync(index);

        Assert.AreEqual(index, viewModel.General.SelectedCaptureTypePreferenceIndex);
        settings.Verify(service => service.TrySetAndSaveAsync(CaptureToolSettings.Settings_Capture_DefaultType,
            expected, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task CaptureTypePreference_FailedSaveKeepsCommittedChoice()
    {
        using var viewModel = CreateViewModel(
            captureTypePreference: () => CaptureTypeSettingValues.Window,
            settingsMutationStatus: SettingsMutationStatus.PersistenceFailed);
        await viewModel.LoadAsync(TestContext.CancellationToken);

        await viewModel.General.UpdateCaptureTypePreferenceCommand.ExecuteAsync(3);

        Assert.AreEqual(2, viewModel.General.SelectedCaptureTypePreferenceIndex);
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(4)]
    [DataRow(0)]
    public async Task CaptureTypePreference_InvalidOrUnchangedSelectionDoesNotSave(int index)
    {
        var settings = new Mock<ISettingsService>();
        using var viewModel = CreateViewModel(settingsMock: settings);
        await viewModel.LoadAsync(TestContext.CancellationToken);

        await viewModel.General.UpdateCaptureTypePreferenceCommand.ExecuteAsync(index);

        Assert.AreEqual(0, viewModel.General.SelectedCaptureTypePreferenceIndex);
        settings.Verify(service => service.TrySetAndSaveAsync(It.IsAny<IStringSettingDefinition>(),
            It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task CaptureTypePreference_RestoreDefaultsRefreshesDisplayedChoice()
    {
        string preference = CaptureTypeSettingValues.Monitor;
        var restore = new Mock<IRestoreDefaultsUseCase>();
        restore.Setup(value => value.ExecuteAsync(It.IsAny<RestoreDefaultsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                preference = CaptureTypeSettingValues.Remember;
                return UseCaseResponse<RestoreDefaultsResponse>.Success(new RestoreDefaultsResponse());
            });
        using var viewModel = CreateViewModel(restoreDefaultsUseCase: restore.Object, captureTypePreference: () => preference);
        await viewModel.LoadAsync(TestContext.CancellationToken);

        await viewModel.Advanced.RestoreDefaultSettingsCommand.ExecuteAsync(null);

        Assert.AreEqual(0, viewModel.General.SelectedCaptureTypePreferenceIndex);
    }

    [TestMethod]
    [DataRow(".wav", 1, AudioFileFormat.Mp3, true, 1)]
    [DataRow(".MP3", 0, AudioFileFormat.Wav, true, 0)]
    [DataRow(".mp3", 0, AudioFileFormat.Wav, false, 1)]
    [DataRow("unknown", 1, AudioFileFormat.Mp3, false, 0)]
    public async Task AudioFormatSelection_ReflectsOnlyCommittedValues(
        string stored, int selected, AudioFileFormat requested, bool saved, int expected)
    {
        var settings = new Mock<ISettingsService>();
        var update = new Mock<IUpdateAudioCaptureDefaultFormatUseCase>();
        var page = CreateViewModel(settingsMock: settings, updateAudioFormatAction: update.Object);
        settings.Setup(service => service.Get(CaptureToolSettings.Settings_AudioCapture_DefaultSaveFormat))
            .Returns(stored);
        update.Setup(action => action.ExecuteAsync(
            new UpdateAudioCaptureDefaultFormatRequest(requested), CancellationToken.None))
            .ReturnsAsync(UseCaseResponse<UpdateAudioCaptureDefaultFormatResponse>.Success(new(saved)));

        await page.LoadAsync(TestContext.CancellationToken);
        page.Audio.SelectedAudioFormatIndex.Should().Be(1 - selected);
        await page.Audio.UpdateAudioFormatCommand.ExecuteAsync(selected);

        page.Audio.SelectedAudioFormatIndex.Should().Be(expected);
        update.VerifyAll();
    }

    [TestMethod]
    public async Task AudioFormatSelection_RefreshInvalidAndUnchangedSelectionsNeverWrite()
    {
        var update = new Mock<IUpdateAudioCaptureDefaultFormatUseCase>(MockBehavior.Strict);
        var page = CreateViewModel(updateAudioFormatAction: update.Object);
        await page.LoadAsync(TestContext.CancellationToken);
        page.Audio.SelectedAudioFormatIndex.Should().Be(0);
        foreach (int index in new[] { -1, 0, 2 })
        {
            await page.Audio.UpdateAudioFormatCommand.ExecuteAsync(index);
        }
        update.VerifyNoOtherCalls();
    }

    private static SettingsPageViewModel CreateViewModel(
        string telemetryConsentValue = TelemetryConsentSettingValues.Unknown,
        ITelemetryConsentService? telemetryConsentService = null,
        SettingsMutationStatus settingsMutationStatus = SettingsMutationStatus.Saved,
        IUpdateAudioCaptureDefaultFormatUseCase? updateAudioFormatAction = null,
        IUpdateImageAutoSaveUseCase? updateImageAutoSaveAction = null,
        IRestoreDefaultsUseCase? restoreDefaultsUseCase = null,
        IUpdateImageCaptureCursorUseCase? updateImageCaptureCursorAction = null,
        Func<bool>? includeCursor = null,
        Func<string>? captureTypePreference = null,
        Mock<ISettingsService>? settingsMock = null,
        IThemeService? themeService = null,
        CaptureMemoryViewModel? captureMemory = null,
        ILeaveSettingsPageUseCase? goBackAction = null)
    {
        var localization = new Mock<ILocalizationService>();
        localization
            .Setup(service => service.SupportedLanguages)
            .Returns([]);
        localization
            .Setup(service => service.GetString(It.IsAny<string>()))
            .Returns<string>(resourceKey => resourceKey);

        var settings = settingsMock ?? new Mock<ISettingsService>();
        settings
            .Setup(service => service.Get(It.IsAny<ISettingDefinitionWithValue<bool>>()))
            .Returns<ISettingDefinitionWithValue<bool>>(definition => definition.Value);
        settings
            .Setup(service => service.Get(It.IsAny<ISettingDefinitionWithValue<string>>()))
            .Returns<ISettingDefinitionWithValue<string>>(definition => definition.Value);
        settings
            .Setup(service => service.Get(CaptureToolSettings.Settings_TelemetryConsent))
            .Returns(telemetryConsentValue);
        settings.Setup(service => service.Get(CaptureToolSettings.Settings_ImageCapture_IncludeCursor))
            .Returns(() => includeCursor?.Invoke() ?? CaptureToolSettings.Settings_ImageCapture_IncludeCursor.Value);
        settings.Setup(service => service.Get(CaptureToolSettings.Settings_Capture_DefaultType))
            .Returns(() => captureTypePreference?.Invoke() ?? CaptureTypeSettingValues.Remember);
        settings
            .Setup(service => service.TrySetAndSaveAsync(
                It.IsAny<IStringSettingDefinition>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SettingsMutationResult(settingsMutationStatus));

        var appLanguageViewModelFactory = new Mock<IFactoryServiceWithArgs<AppLanguageViewModel, IAppLanguage?>>();
        appLanguageViewModelFactory
            .Setup(factory => factory.Create(It.IsAny<IAppLanguage?>()))
            .Returns<IAppLanguage?>(language => new AppLanguageViewModel(language, localization.Object));

        var appThemeViewModelFactory = new Mock<IFactoryServiceWithArgs<AppThemeViewModel, AppTheme>>();
        appThemeViewModelFactory
            .Setup(factory => factory.Create(It.IsAny<AppTheme>()))
            .Returns<AppTheme>(theme => new AppThemeViewModel(theme, localization.Object));

        var storage = new Mock<IStorageService>();
        storage
            .Setup(service => service.GetSystemDefaultScreenshotsFolderPath())
            .Returns(@"C:\Screenshots");
        storage
            .Setup(service => service.GetSystemDefaultVideosFolderPath())
            .Returns(@"C:\Videos");
        storage
            .Setup(service => service.GetSystemDefaultMusicFolderPath())
            .Returns(@"C:\Music");
        storage
            .Setup(service => service.GetApplicationScratchFolderPath())
            .Returns(@"C:\Temp");

        var memory = new Mock<ICaptureMemoryService>();
        memory.SetupGet(service => service.State).Returns(
            new CaptureMemoryState(CaptureMemoryPolicy.Disabled(), true, new(false, true), new(AnalysisActivity.Idle)));
        captureMemory ??= new CaptureMemoryViewModel(memory.Object, Mock.Of<ITaskEnvironment>(),
            localization.Object, Mock.Of<IAppNotificationService>());

        return new SettingsPageViewModel(
            goBackAction ?? Mock.Of<ILeaveSettingsPageUseCase>(),
            new GeneralSettingsViewModel(
                Mock.Of<IUpdateCaptureWarnBeforeDiscardUseCase>(),
                Mock.Of<IUpdateEditWarnBeforeDiscardUseCase>(), settings.Object,
                Mock.Of<IAppMetricsService>(), Mock.Of<IStoreService>(), localization.Object),
            new ScreenshotSettingsViewModel(
                Mock.Of<IUpdateImageAutoCopyUseCase>(),
                updateImageAutoSaveAction ?? Mock.Of<IUpdateImageAutoSaveUseCase>(),
                updateImageCaptureCursorAction ?? Mock.Of<IUpdateImageCaptureCursorUseCase>(),
                Mock.Of<IChangeScreenshotsFolderUseCase>(), Mock.Of<IOpenScreenshotsFolderUseCase>(),
                settings.Object, storage.Object),
            new VideoSettingsViewModel(
                Mock.Of<IUpdateVideoCaptureAutoCopyUseCase>(), Mock.Of<IUpdateVideoCaptureAutoSaveUseCase>(),
                Mock.Of<IUpdateVideoCaptureDefaultLocalAudioUseCase>(), Mock.Of<IChangeVideosFolderUseCase>(),
                Mock.Of<IOpenVideosFolderUseCase>(), settings.Object, storage.Object),
            new AudioSettingsViewModel(
                Mock.Of<IUpdateAudioCaptureAutoCopyUseCase>(), Mock.Of<IUpdateAudioCaptureAutoSaveUseCase>(),
                updateAudioFormatAction ?? Mock.Of<IUpdateAudioCaptureDefaultFormatUseCase>(),
                Mock.Of<IUpdateAudioCaptureDefaultLocalAudioUseCase>(), Mock.Of<IChangeAudioFolderUseCase>(),
                Mock.Of<IOpenAudioFolderUseCase>(), settings.Object, storage.Object),
            new AppearanceSettingsViewModel(
                Mock.Of<IRestartSettingsApplicationUseCase>(), Mock.Of<IUpdateAppLanguageUseCase>(),
                Mock.Of<IUpdateAppThemeUseCase>(), localization.Object,
                themeService ?? Mock.Of<IThemeService>(service =>
                    service.DefaultTheme == AppTheme.Light && service.StartupTheme == AppTheme.Light &&
                    service.CurrentTheme == AppTheme.Light),
                appLanguageViewModelFactory.Object, appThemeViewModelFactory.Object),
            new PrivacySettingsViewModel(settings.Object, telemetryConsentService, captureMemory),
            new AdvancedSettingsViewModel(Mock.Of<IOpenTempFolderUseCase>(), Mock.Of<IClearTempFilesUseCase>(),
                restoreDefaultsUseCase ?? Mock.Of<IRestoreDefaultsUseCase>(), storage.Object));
    }

    public TestContext TestContext { get; set; } = null!;
}
