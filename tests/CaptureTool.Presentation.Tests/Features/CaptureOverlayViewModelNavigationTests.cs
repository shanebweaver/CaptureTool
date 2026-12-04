using CaptureTool.Application.Abstractions.Capture.Overlay.CloseCaptureOverlay;
using CaptureTool.Application.Abstractions.Capture.Overlay.GoBackFromCaptureOverlay;
using CaptureTool.Application.Abstractions.Navigation;
using CaptureTool.Infrastructure.Navigation;
using Moq;

namespace CaptureTool.Presentation.Tests.Features;

public sealed partial class CaptureOverlayViewModelAudioInputTests
{
    [TestMethod]
    public async Task ToolbarLoadedBeforeNavigationCommits_RefreshesBackAndCloseAfterCommit()
    {
        var navigation = new NavigationService();
        var handler = new Mock<INavigationHandler>();
        handler.Setup(x => x.HandleNavigationRequestAsync(It.IsAny<INavigationRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(NavigationResult.Accepted);
        navigation.SetNavigationHandler(handler.Object);
        await navigation.NavigateAsync(NavigationRoute.SelectionOverlay);
        var back = new Mock<IGoBackFromCaptureOverlayUseCase>();
        var close = new Mock<ICloseCaptureOverlayUseCase>();
        back.Setup(x => x.CanExecute(It.IsAny<GoBackFromCaptureOverlayRequest>()))
            .Returns(() => Equals(navigation.CurrentRequest?.Route, NavigationRoute.CaptureOverlay));
        close.Setup(x => x.CanExecute(It.IsAny<CloseCaptureOverlayRequest>()))
            .Returns(() => Equals(navigation.CurrentRequest?.Route, NavigationRoute.CaptureOverlay));
        var context = CreateViewModel([], navigationService: navigation, closeOverlay: close.Object, goBack: back.Object);
        context.ViewModel.Load(CreateOptions());
        bool backEnabled = context.ViewModel.GoBackCommand.CanExecute(null);
        bool closeEnabled = context.ViewModel.CloseOverlayCommand.CanExecute(null);
        int notifications = 0;
        context.ViewModel.GoBackCommand.CanExecuteChanged += (_, _) =>
        {
            backEnabled = context.ViewModel.GoBackCommand.CanExecute(null);
            notifications++;
        };
        context.ViewModel.CloseOverlayCommand.CanExecuteChanged += (_, _) =>
        {
            closeEnabled = context.ViewModel.CloseOverlayCommand.CanExecute(null);
            notifications++;
        };
        Assert.IsFalse(backEnabled);
        Assert.IsFalse(closeEnabled);

        await navigation.NavigateAsync(NavigationRoute.CaptureOverlay);

        Assert.IsTrue(backEnabled);
        Assert.IsTrue(closeEnabled);
        Assert.AreEqual(2, notifications);
        context.ViewModel.Dispose();
        await navigation.NavigateAsync(NavigationRoute.Home);
        Assert.AreEqual(2, notifications, "Disposed toolbars must detach navigation subscriptions.");
    }
}
