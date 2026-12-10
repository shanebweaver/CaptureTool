using CaptureTool.Application.Abstractions.Capture.Image.CaptureImage;
using CaptureTool.Application.Abstractions.Capture.Overlay.OpenCaptureOverlay;
using CaptureTool.Application.Abstractions.Edit.Image.OpenImageEditPage;
using CaptureTool.Application.Abstractions.Localization;
using CaptureTool.Application.Abstractions.Settings;
using CaptureTool.Application.Abstractions.Shutdown;
using CaptureTool.Application.Abstractions.Themes;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Application.Abstractions.Windowing.ShowMainWindow;
using CaptureTool.Domain.Capture;
using CaptureTool.Presentation.Features.SelectionOverlay;
using CaptureTool.Presentation.Features.SelectionOverlay.Factories;
using Moq;
using System.Drawing;

namespace CaptureTool.Presentation.Tests.Features;

[TestClass]
public sealed class SelectionOverlayWindowViewModelTests
{
    [TestMethod]
    public void Load_WithImageCapture_ShouldDefaultToRectangle()
    {
        SelectionOverlayWindowViewModel viewModel = CreateViewModel();

        viewModel.Load(CreateOptions(CaptureOptions.ImageDefault));

        Assert.AreEqual(CaptureMode.Image, viewModel.GetSelectedCaptureMode());
        Assert.AreEqual(CaptureType.Rectangle, viewModel.GetSelectedCaptureType());
        Assert.IsTrue(viewModel.UsesCrosshairCursor);
    }

    [TestMethod]
    public void Load_WithVideoCapture_ShouldDefaultToRectangle()
    {
        SelectionOverlayWindowViewModel viewModel = CreateViewModel();

        viewModel.Load(CreateOptions(CaptureOptions.VideoDefault));

        Assert.AreEqual(CaptureMode.Video, viewModel.GetSelectedCaptureMode());
        Assert.AreEqual(CaptureType.Rectangle, viewModel.GetSelectedCaptureType());
        Assert.IsTrue(viewModel.UsesCrosshairCursor);
    }

    [TestMethod]
    public void UpdateSelectedCaptureModeCommand_WhenSwitchingCaptureModes_ShouldKeepCommonSelection()
    {
        SelectionOverlayWindowViewModel viewModel = CreateViewModel();
        viewModel.Load(CreateOptions(CaptureOptions.ImageDefault));

        viewModel.UpdateSelectedCaptureModeCommand.Execute((1, SelectionUpdateSource.UserInteraction));

        Assert.AreEqual(CaptureMode.Video, viewModel.GetSelectedCaptureMode());
        Assert.AreEqual(CaptureType.Rectangle, viewModel.GetSelectedCaptureType());
        Assert.IsTrue(viewModel.UsesCrosshairCursor);

        viewModel.UpdateSelectedCaptureModeCommand.Execute((0, SelectionUpdateSource.UserInteraction));

        Assert.AreEqual(CaptureMode.Image, viewModel.GetSelectedCaptureMode());
        Assert.AreEqual(CaptureType.Rectangle, viewModel.GetSelectedCaptureType());
        Assert.IsTrue(viewModel.UsesCrosshairCursor);
    }

    [TestMethod]
    public async Task CloseOverlayCommand_WhenMainWindowExists_ShouldReturnToIt()
    {
        var showMainWindow = new Mock<IShowMainWindowUseCase>();
        showMainWindow
            .Setup(useCase => useCase.ExecuteAsync(
                It.Is<ShowMainWindowRequest>(request => !request.CreateIfUnavailable),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<ShowMainWindowResponse>.Success(new ShowMainWindowResponse()));
        var shutdownHandler = new Mock<IShutdownHandler>();
        SelectionOverlayWindowViewModel viewModel = CreateViewModel(showMainWindow, shutdownHandler);

        await viewModel.CloseOverlayCommand.ExecuteAsync(null);

        showMainWindow.VerifyAll();
        shutdownHandler.Verify(handler => handler.Shutdown(), Times.Never);
    }

    [TestMethod]
    public async Task CloseOverlayCommand_WhenNoMainWindowExists_ShouldShutDown()
    {
        var showMainWindow = new Mock<IShowMainWindowUseCase>();
        showMainWindow
            .Setup(useCase => useCase.ExecuteAsync(
                It.Is<ShowMainWindowRequest>(request => !request.CreateIfUnavailable),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<ShowMainWindowResponse>.Success(new ShowMainWindowResponse(false)));
        var shutdownHandler = new Mock<IShutdownHandler>();
        SelectionOverlayWindowViewModel viewModel = CreateViewModel(showMainWindow, shutdownHandler);

        await viewModel.CloseOverlayCommand.ExecuteAsync(null);

        showMainWindow.VerifyAll();
        shutdownHandler.Verify(handler => handler.Shutdown(), Times.Once);
    }

    [TestMethod]
    public async Task RequestCaptureCommand_WindowSelection_UsesExplicitWindowHandle()
    {
        var openCaptureOverlay = new Mock<IOpenCaptureOverlayUseCase>();
        OpenCaptureOverlayRequest? capturedRequest = null;
        openCaptureOverlay
            .Setup(useCase => useCase.ExecuteAsync(
                It.IsAny<OpenCaptureOverlayRequest>(),
                It.IsAny<CancellationToken>()))
            .Callback<OpenCaptureOverlayRequest, CancellationToken>((request, _) => capturedRequest = request)
            .ReturnsAsync(UseCaseResponse<OpenCaptureOverlayResponse>.Success(new OpenCaptureOverlayResponse()));
        Rectangle duplicateArea = new(20, 30, 400, 300);
        WindowInfo[] windows =
        [
            new WindowInfo(111, "first", duplicateArea),
            new WindowInfo(222, "second", duplicateArea),
        ];
        SelectionOverlayWindowViewModel viewModel = CreateViewModel(openCaptureOverlay: openCaptureOverlay);
        viewModel.Load(CreateOptions(CaptureOptions.VideoDefault, windows));
        viewModel.UpdateSelectedCaptureTypeCommand.Execute((1, SelectionUpdateSource.UserInteraction));
        viewModel.UpdateSelectionCommand.Execute(new SelectionOverlaySelection(duplicateArea, 222));

        await viewModel.RequestCaptureCommand.ExecuteAsync(null);

        Assert.IsNotNull(capturedRequest);
        Assert.AreEqual(CaptureType.Window, capturedRequest.CaptureArgs.CaptureType);
        Assert.AreEqual(duplicateArea, capturedRequest.CaptureArgs.Area);
        Assert.AreEqual((nint)222, capturedRequest.CaptureArgs.WindowHandle);
    }

    [TestMethod]
    public async Task RequestCaptureCommand_NonWindowSelection_DoesNotReuseWindowHandle()
    {
        var openCaptureOverlay = new Mock<IOpenCaptureOverlayUseCase>();
        OpenCaptureOverlayRequest? capturedRequest = null;
        openCaptureOverlay
            .Setup(useCase => useCase.ExecuteAsync(
                It.IsAny<OpenCaptureOverlayRequest>(),
                It.IsAny<CancellationToken>()))
            .Callback<OpenCaptureOverlayRequest, CancellationToken>((request, _) => capturedRequest = request)
            .ReturnsAsync(UseCaseResponse<OpenCaptureOverlayResponse>.Success(new OpenCaptureOverlayResponse()));
        SelectionOverlayWindowViewModel viewModel = CreateViewModel(openCaptureOverlay: openCaptureOverlay);
        viewModel.Load(CreateOptions(CaptureOptions.VideoDefault));
        viewModel.UpdateSelectionCommand.Execute(new SelectionOverlaySelection(new Rectangle(20, 30, 400, 300), 222));

        await viewModel.RequestCaptureCommand.ExecuteAsync(null);

        Assert.IsNotNull(capturedRequest);
        Assert.AreEqual(CaptureType.Rectangle, capturedRequest.CaptureArgs.CaptureType);
        Assert.AreEqual(nint.Zero, capturedRequest.CaptureArgs.WindowHandle);
    }

    [TestMethod]
    public void UpdateSelectionCommand_ClearingOrReplacingSelection_ClearsWindowHandle()
    {
        SelectionOverlayWindowViewModel viewModel = CreateViewModel();
        viewModel.Load(CreateOptions(CaptureOptions.VideoDefault));
        viewModel.UpdateSelectionCommand.Execute(new SelectionOverlaySelection(new Rectangle(20, 30, 400, 300), 222));

        viewModel.UpdateSelectionCommand.Execute(SelectionOverlaySelection.Empty);

        Assert.AreEqual(Rectangle.Empty, viewModel.CaptureArea);
        Assert.AreEqual(nint.Zero, viewModel.SelectedWindowHandle);

        viewModel.UpdateSelectionCommand.Execute(new SelectionOverlaySelection(new Rectangle(40, 50, 500, 400)));

        Assert.AreEqual(new Rectangle(40, 50, 500, 400), viewModel.CaptureArea);
        Assert.AreEqual(nint.Zero, viewModel.SelectedWindowHandle);
    }

    [TestMethod]
    [DataRow(CaptureTypeSettingValues.Remember, CaptureTypeSettingValues.Window, CaptureType.Window)]
    [DataRow(CaptureTypeSettingValues.Remember, CaptureTypeSettingValues.Monitor, CaptureType.FullScreen)]
    [DataRow(CaptureTypeSettingValues.Remember, "all_screens", CaptureType.Rectangle)]
    [DataRow("unknown", "unknown", CaptureType.Rectangle)]
    [DataRow(CaptureTypeSettingValues.Rectangle, CaptureTypeSettingValues.Window, CaptureType.Rectangle)]
    [DataRow(CaptureTypeSettingValues.Window, CaptureTypeSettingValues.Monitor, CaptureType.Window)]
    [DataRow(CaptureTypeSettingValues.Monitor, CaptureTypeSettingValues.Window, CaptureType.FullScreen)]
    public void Load_AppliesSamePreferenceToImagesAndVideos(string preference, string lastType, CaptureType expected)
    {
        var settings = CreateSettings(preference, lastType);
        foreach (CaptureOptions options in new[] { CaptureOptions.ImageDefault, CaptureOptions.VideoDefault })
        {
            using var viewModel = CreateViewModel(settings: settings);
            viewModel.Load(CreateOptions(options));

            Assert.AreEqual(expected, viewModel.GetSelectedCaptureType());
            Assert.AreEqual(expected == CaptureType.Rectangle, viewModel.UsesCrosshairCursor);
        }

        settings.Verify(service => service.TrySetAndSaveAsync(It.IsAny<IStringSettingDefinition>(),
            It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    [DataRow(CaptureMode.Image, CaptureMode.Video)]
    [DataRow(CaptureMode.Video, CaptureMode.Image)]
    public async Task UserSelection_IsRememberedAcrossOverlaysAndCaptureModes(CaptureMode firstMode, CaptureMode nextMode)
    {
        var settings = CreateSettings();
        using (var first = CreateViewModel(settings: settings))
        {
            first.Load(CreateOptions(new CaptureOptions(firstMode, CaptureType.Rectangle)));
            await first.UpdateSelectedCaptureTypeCommand.ExecuteAsync((1, SelectionUpdateSource.UserInteraction));
        }

        using var next = CreateViewModel(settings: settings);
        next.Load(CreateOptions(new CaptureOptions(nextMode, CaptureType.Rectangle)));

        Assert.AreEqual(CaptureType.Window, next.GetSelectedCaptureType());
        settings.Verify(service => service.TrySetAndSaveAsync(CaptureToolSettings.Settings_Capture_LastType,
            CaptureTypeSettingValues.Window, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    [DataRow(0, CaptureTypeSettingValues.Rectangle)]
    [DataRow(1, CaptureTypeSettingValues.Window)]
    [DataRow(2, CaptureTypeSettingValues.Monitor)]
    public async Task AllScreens_PreservesLastCommonSelection(int index, string expected)
    {
        var settings = CreateSettings(lastType: CaptureTypeSettingValues.Monitor);
        using var viewModel = CreateViewModel(settings: settings);
        viewModel.Load(CreateOptions(CaptureOptions.ImageDefault));
        await viewModel.UpdateSelectedCaptureTypeCommand.ExecuteAsync((index, SelectionUpdateSource.UserInteraction));
        await viewModel.UpdateSelectedCaptureTypeCommand.ExecuteAsync((3, SelectionUpdateSource.UserInteraction));

        Assert.AreEqual(CaptureType.AllScreens, viewModel.GetSelectedCaptureType());
        Assert.AreEqual(expected, settings.Object.Get(CaptureToolSettings.Settings_Capture_LastType));

        viewModel.UpdateSelectedCaptureModeCommand.Execute((1, SelectionUpdateSource.UserInteraction));
        Assert.AreEqual(CaptureTypeSettingValues.Parse(expected), viewModel.GetSelectedCaptureType());
        Assert.IsFalse(viewModel.SupportedCaptureTypes.Any(type => type.CaptureType == CaptureType.AllScreens));
    }

    [TestMethod]
    [DataRow(SelectionUpdateSource.Programmatic)]
    [DataRow(SelectionUpdateSource.Propagation)]
    public async Task NonUserSelection_DoesNotChangeRememberedType(SelectionUpdateSource source)
    {
        var settings = CreateSettings();
        using var viewModel = CreateViewModel(settings: settings);
        viewModel.Load(CreateOptions(CaptureOptions.ImageDefault));
        await viewModel.UpdateSelectedCaptureTypeCommand.ExecuteAsync((1, source));

        Assert.AreEqual(CaptureType.Window, viewModel.GetSelectedCaptureType());
        settings.Verify(service => service.TrySetAndSaveAsync(It.IsAny<IStringSettingDefinition>(),
            It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task FixedDefault_IsReappliedWithoutReplacingRememberedType()
    {
        var settings = CreateSettings(CaptureTypeSettingValues.Monitor, CaptureTypeSettingValues.Window);
        using var viewModel = CreateViewModel(settings: settings);
        viewModel.Load(CreateOptions(CaptureOptions.ImageDefault));
        await viewModel.UpdateSelectedCaptureTypeCommand.ExecuteAsync((0, SelectionUpdateSource.UserInteraction));

        CaptureOptions? updatedOptions = null;
        viewModel.CaptureOptionsUpdated += (_, options) => updatedOptions = options;
        viewModel.UpdateCaptureOptionsCommand.Execute(CaptureOptions.VideoDefault);

        Assert.AreEqual(CaptureType.FullScreen, viewModel.GetSelectedCaptureType());
        Assert.AreEqual(CaptureType.FullScreen, updatedOptions?.CaptureType);
        Assert.AreEqual(CaptureTypeSettingValues.Window, settings.Object.Get(CaptureToolSettings.Settings_Capture_LastType));
        settings.Verify(service => service.TrySetAndSaveAsync(It.IsAny<IStringSettingDefinition>(),
            It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task ModeSwitch_CollectionBindingEventsDoNotOverwriteSelection()
    {
        var settings = CreateSettings(lastType: CaptureTypeSettingValues.Window);
        using var viewModel = CreateViewModel(settings: settings);
        viewModel.Load(CreateOptions(CaptureOptions.ImageDefault));
        viewModel.SupportedCaptureTypes.CollectionChanged += (_, _) =>
            viewModel.UpdateSelectedCaptureTypeCommand.Execute((0, SelectionUpdateSource.UserInteraction));

        viewModel.UpdateSelectedCaptureModeCommand.Execute((1, SelectionUpdateSource.UserInteraction));
        await viewModel.UpdateSelectedCaptureTypeCommand.ExecuteAsync((-1, SelectionUpdateSource.UserInteraction));
        await viewModel.UpdateSelectedCaptureTypeCommand.ExecuteAsync((99, SelectionUpdateSource.UserInteraction));

        Assert.AreEqual(CaptureType.Window, viewModel.GetSelectedCaptureType());
        settings.Verify(service => service.TrySetAndSaveAsync(It.IsAny<IStringSettingDefinition>(),
            It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static Mock<ISettingsService> CreateSettings(
        string preference = CaptureTypeSettingValues.Remember,
        string lastType = CaptureTypeSettingValues.Rectangle)
    {
        var settings = new Mock<ISettingsService>();
        settings.Setup(service => service.Get(CaptureToolSettings.Settings_Capture_DefaultType)).Returns(preference);
        settings.Setup(service => service.Get(CaptureToolSettings.Settings_Capture_LastType)).Returns(() => lastType);
        settings.Setup(service => service.TrySetAndSaveAsync(CaptureToolSettings.Settings_Capture_LastType,
                It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<IStringSettingDefinition, string, CancellationToken>((_, value, _) => lastType = value)
            .ReturnsAsync(SettingsMutationResult.Saved);
        return settings;
    }

    private static SelectionOverlayWindowViewModel CreateViewModel(
        Mock<IShowMainWindowUseCase>? showMainWindow = null,
        Mock<IShutdownHandler>? shutdownHandler = null,
        Mock<IOpenCaptureOverlayUseCase>? openCaptureOverlay = null,
        Mock<ISettingsService>? settings = null)
    {
        Mock<ILocalizationService> localizationService = new();
        localizationService
            .Setup(service => service.GetString(It.IsAny<string>()))
            .Returns((string key) => key);

        Mock<IThemeService> themeService = new();
        themeService.Setup(service => service.DefaultTheme).Returns(AppTheme.Light);
        themeService.Setup(service => service.CurrentTheme).Returns(AppTheme.Light);

        return new SelectionOverlayWindowViewModel(
            Mock.Of<IOpenImageEditPageUseCase>(),
            openCaptureOverlay?.Object ?? Mock.Of<IOpenCaptureOverlayUseCase>(),
            showMainWindow?.Object ?? Mock.Of<IShowMainWindowUseCase>(),
            Mock.Of<ICaptureImageUseCase>(),
            themeService.Object,
            shutdownHandler?.Object ?? Mock.Of<IShutdownHandler>(),
            new CaptureModeViewModelFactory(localizationService.Object),
            new CaptureTypeViewModelFactory(localizationService.Object),
            (settings ?? CreateSettings()).Object);
    }

    private static SelectionOverlayWindowOptions CreateOptions(
        CaptureOptions captureOptions,
        IEnumerable<WindowInfo>? windows = null)
    {
        MonitorCaptureResult monitor = new(
            IntPtr.Zero,
            [],
            96,
            new Rectangle(0, 0, 1920, 1080),
            new Rectangle(0, 0, 1920, 1080),
            true);

        return new SelectionOverlayWindowOptions(monitor, windows ?? [], captureOptions);
    }
}
