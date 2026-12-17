using CaptureTool.Application.Abstractions.Capture;
using CaptureTool.Application.Abstractions.Capture.Audio.OpenAudioCapturePage;
using CaptureTool.Application.Abstractions.Capture.Overlay.OpenSelectionOverlay;
using CaptureTool.Application.Abstractions.Feedback;
using CaptureTool.Application.Abstractions.Library.RecentCaptures;
using CaptureTool.Application.Abstractions.Library.RecentCaptures.ClearRecentCaptures;
using CaptureTool.Application.Abstractions.Library.RecentCaptures.GetRecentCaptures;
using CaptureTool.Application.Abstractions.Library.RecentCaptures.OpenRecentCapture;
using CaptureTool.Application.Abstractions.Library.RecentCaptures.RemoveRecentCapture;
using CaptureTool.Application.Abstractions.Localization;
using CaptureTool.Application.Abstractions.Metrics;
using CaptureTool.Application.Abstractions.Shell.About.LeaveAboutPage;
using CaptureTool.Application.Abstractions.Store;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Domain.Capture;
using CaptureTool.Presentation.Factories;
using CaptureTool.Presentation.Features.About;
using CaptureTool.Presentation.Features.Home;
using CaptureTool.Presentation.Features.RecentCaptures;
using Moq;

namespace CaptureTool.Presentation.Tests.Features;

[TestClass]
public sealed class ViewModelContractTests
{
    [TestMethod]
    public void AboutPageViewModel_ShouldRaiseDialogRequest_WithLocalizedContent()
    {
        var goBack = Mock.Of<ILeaveAboutPageUseCase>();
        var localization = new Mock<ILocalizationService>();
        localization.Setup(service => service.GetString("About_ThirdParty_DialogTitle")).Returns("Third-party");
        localization.Setup(service => service.GetString("About_ThirdParty_DialogContent")).Returns("Notices");

        var viewModel = new AboutPageViewModel(goBack, Mock.Of<IFeedbackHubService>(), localization.Object);

        (string title, string content)? dialog = null;
        viewModel.ShowDialogRequested += (_, args) => dialog = args;

        viewModel.ShowThirdPartyCommand.Execute(null);

        Assert.IsNotNull(dialog);
        Assert.AreEqual("Third-party", dialog.Value.title);
        StringAssert.StartsWith(dialog.Value.content, "Notices\n\n");
        StringAssert.Contains(dialog.Value.content, "MIT License");
        StringAssert.Contains(dialog.Value.content, "ZXing.Net");
        StringAssert.Contains(dialog.Value.content, "Apache License");
        StringAssert.Contains(dialog.Value.content, "END OF TERMS AND CONDITIONS");
    }

    [TestMethod]
    public async Task AboutPageViewModel_SendFeedbackCommand_ShouldLaunchFeedbackHub()
    {
        var feedbackHub = new Mock<IFeedbackHubService>();
        feedbackHub
            .Setup(service => service.LaunchAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var viewModel = new AboutPageViewModel(
            Mock.Of<ILeaveAboutPageUseCase>(),
            feedbackHub.Object,
            Mock.Of<ILocalizationService>());

        await viewModel.SendFeedbackCommand.ExecuteAsync(null);

        feedbackHub.Verify(
            service => service.LaunchAsync(It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [TestMethod]
    public async Task HomePageViewModel_NewImageCaptureCommand_ShouldExecuteSelectionOverlayUseCase()
    {
        var openSelectionOverlay = new Mock<IOpenSelectionOverlayUseCase>();
        var openAudioCapturePage = Mock.Of<IOpenAudioCapturePageUseCase>();

        var viewModel = CreateHomePageViewModel(
            openSelectionOverlayUseCase: openSelectionOverlay.Object,
            openAudioCapturePageUseCase: openAudioCapturePage);

        viewModel.NewImageCaptureCommand.Execute(null);

        await Task.Yield();

        openSelectionOverlay.Verify(
            useCase => useCase.ExecuteAsync(
                It.Is<OpenSelectionOverlayRequest>(request => request.CaptureOptions.CaptureMode == CaptureMode.Image),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [TestMethod]
    public async Task HomePageViewModel_LoadAsync_WhenStoreReviewEligible_ShouldRequestPrompt()
    {
        var appMetrics = new Mock<IAppMetricsService>();
        appMetrics
            .Setup(service => service.ShouldShowStoreReviewReminder())
            .Returns(true);
        var viewModel = CreateHomePageViewModel(appMetricsService: appMetrics.Object);
        int requestCount = 0;
        viewModel.StoreReviewPromptRequested += (_, _) => requestCount++;

        await viewModel.LoadAsync(TestContext.CancellationToken);

        Assert.AreEqual(1, requestCount);
    }

    [TestMethod]
    public async Task HomePageViewModel_LeaveStoreReviewCommand_WhenStoreLaunchSucceeds_ShouldDisableReminders()
    {
        var appMetrics = new Mock<IAppMetricsService>();
        var storeService = new Mock<IStoreService>();
        storeService
            .Setup(service => service.LaunchAppReviewAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var viewModel = CreateHomePageViewModel(
            appMetricsService: appMetrics.Object,
            storeService: storeService.Object);

        await viewModel.LeaveStoreReviewCommand.ExecuteAsync(null);

        appMetrics.Verify(
            service => service.SetStoreReviewRemindersEnabledAsync(false, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [TestMethod]
    public async Task HomePageViewModel_RemindStoreReviewLaterCommand_ShouldResetReminderCriteria()
    {
        var appMetrics = new Mock<IAppMetricsService>();
        var viewModel = CreateHomePageViewModel(appMetricsService: appMetrics.Object);

        await viewModel.RemindStoreReviewLaterCommand.ExecuteAsync(null);

        appMetrics.Verify(
            service => service.RemindAboutStoreReviewLaterAsync(It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [TestMethod]
    public async Task HomePageViewModel_LoadMoreRecentCapturesCommand_ShouldAppendNextPage()
    {
        var getRecentCapturesUseCase = new Mock<IGetRecentCapturesUseCase>();
        RecentCapture[] firstPage = Enumerable.Range(0, 24)
            .Select(index => new RecentCapture($@"C:\Temp\capture-{index}.png", $"capture-{index}.png", CaptureFileType.Image))
            .ToArray();
        var secondPage = new RecentCapture(@"C:\Temp\capture-24.png", "capture-24.png", CaptureFileType.Image);

        getRecentCapturesUseCase
            .Setup(useCase => useCase.ExecuteAsync(
                It.Is<GetRecentCapturesRequest>(request => request.Skip == 0 && request.Take == 24),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<GetRecentCapturesResponse>.Success(new GetRecentCapturesResponse(firstPage, HasMore: true)));
        getRecentCapturesUseCase
            .Setup(useCase => useCase.ExecuteAsync(
                It.Is<GetRecentCapturesRequest>(request => request.Skip == 24 && request.Take == 24),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<GetRecentCapturesResponse>.Success(new GetRecentCapturesResponse([secondPage], HasMore: false)));

        var viewModel = CreateHomePageViewModel(getRecentCapturesUseCase: getRecentCapturesUseCase.Object);

        await viewModel.LoadAsync(TestContext.CancellationToken);
        await viewModel.LoadMoreRecentCapturesCommand.ExecuteAsync(null);

        Assert.HasCount(25, viewModel.RecentCaptures);
        Assert.AreEqual(secondPage.FilePath, viewModel.RecentCaptures[^1].FilePath);
        Assert.IsFalse(viewModel.HasMoreRecentCaptures);
    }

    [TestMethod]
    public async Task HomePageViewModel_RecentCapturesChangedDuringRefresh_ShouldCoalesceAndRerun()
    {
        var notifier = new Mock<IRecentCapturesChangeNotifier>();
        var getRecentCapturesUseCase = new Mock<IGetRecentCapturesUseCase>();
        var firstQueryStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstQueryCompletion = new TaskCompletionSource<UseCaseResponse<GetRecentCapturesResponse>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var staleCapture = new RecentCapture(@"C:\Temp\stale.png", "stale.png", CaptureFileType.Image);
        var currentCapture = new RecentCapture(@"C:\Temp\current.png", "current.png", CaptureFileType.Image);
        int queryCount = 0;
        getRecentCapturesUseCase
            .Setup(useCase => useCase.ExecuteAsync(
                It.IsAny<GetRecentCapturesRequest>(),
                It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                queryCount++;
                if (queryCount == 1)
                {
                    firstQueryStarted.SetResult();
                    return firstQueryCompletion.Task;
                }

                return Task.FromResult(UseCaseResponse<GetRecentCapturesResponse>.Success(
                    new GetRecentCapturesResponse([currentCapture])));
            });
        var viewModel = CreateHomePageViewModel(
            getRecentCapturesUseCase: getRecentCapturesUseCase.Object,
            recentCapturesChangeNotifier: notifier.Object);

        Task loadTask = viewModel.LoadAsync(TestContext.CancellationToken);
        await firstQueryStarted.Task;
        notifier.Raise(source => source.RecentCapturesChanged += null, EventArgs.Empty);
        notifier.Raise(source => source.RecentCapturesChanged += null, EventArgs.Empty);
        firstQueryCompletion.SetResult(UseCaseResponse<GetRecentCapturesResponse>.Success(
            new GetRecentCapturesResponse([staleCapture])));
        await loadTask;

        Assert.AreEqual(2, queryCount);
        Assert.HasCount(1, viewModel.RecentCaptures);
        Assert.AreEqual(currentCapture.FilePath, viewModel.RecentCaptures[0].FilePath);
    }

    [TestMethod]
    public async Task HomePageViewModel_RecentCapturesChangedDuringLoadMore_ShouldRerunFromFirstPage()
    {
        var notifier = new Mock<IRecentCapturesChangeNotifier>();
        var getRecentCapturesUseCase = new Mock<IGetRecentCapturesUseCase>();
        var loadMoreStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loadMoreCompletion = new TaskCompletionSource<UseCaseResponse<GetRecentCapturesResponse>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        RecentCapture[] firstPage = Enumerable.Range(0, 24)
            .Select(index => new RecentCapture(
                $@"C:\Temp\capture-{index}.png",
                $"capture-{index}.png",
                CaptureFileType.Image))
            .ToArray();
        var pagedCapture = new RecentCapture(@"C:\Temp\paged.png", "paged.png", CaptureFileType.Image);
        var refreshedCapture = new RecentCapture(@"C:\Temp\refreshed.png", "refreshed.png", CaptureFileType.Image);
        int queryCount = 0;
        getRecentCapturesUseCase
            .Setup(useCase => useCase.ExecuteAsync(
                It.IsAny<GetRecentCapturesRequest>(),
                It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                queryCount++;
                return queryCount switch
                {
                    1 => Task.FromResult(UseCaseResponse<GetRecentCapturesResponse>.Success(
                        new GetRecentCapturesResponse(firstPage, HasMore: true))),
                    2 => StartLoadMoreQuery(),
                    _ => Task.FromResult(UseCaseResponse<GetRecentCapturesResponse>.Success(
                        new GetRecentCapturesResponse([refreshedCapture]))),
                };
            });
        var viewModel = CreateHomePageViewModel(
            getRecentCapturesUseCase: getRecentCapturesUseCase.Object,
            recentCapturesChangeNotifier: notifier.Object);
        await viewModel.LoadAsync(TestContext.CancellationToken);

        Task loadMoreTask = viewModel.LoadMoreRecentCapturesCommand.ExecuteAsync(null);
        await loadMoreStarted.Task;
        notifier.Raise(source => source.RecentCapturesChanged += null, EventArgs.Empty);
        loadMoreCompletion.SetResult(UseCaseResponse<GetRecentCapturesResponse>.Success(
            new GetRecentCapturesResponse([pagedCapture])));
        await loadMoreTask;

        Assert.AreEqual(3, queryCount);
        Assert.HasCount(1, viewModel.RecentCaptures);
        Assert.AreEqual(refreshedCapture.FilePath, viewModel.RecentCaptures[0].FilePath);

        Task<UseCaseResponse<GetRecentCapturesResponse>> StartLoadMoreQuery()
        {
            loadMoreStarted.SetResult();
            return loadMoreCompletion.Task;
        }
    }

    [TestMethod]
    public async Task HomePageViewModel_ClearRecentCapturesCommand_ShouldClearCatalogAndRefresh()
    {
        var clearRecentCapturesUseCase = new Mock<IClearRecentCapturesUseCase>();
        var getRecentCapturesUseCase = new Mock<IGetRecentCapturesUseCase>();
        var recentCapture = new RecentCapture(@"C:\Temp\capture.png", "capture.png", CaptureFileType.Image);

        clearRecentCapturesUseCase
            .Setup(useCase => useCase.ExecuteAsync(
                It.IsAny<ClearRecentCapturesRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<ClearRecentCapturesResponse>.Success(new ClearRecentCapturesResponse()));
        getRecentCapturesUseCase
            .SetupSequence(useCase => useCase.ExecuteAsync(
                It.IsAny<GetRecentCapturesRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<GetRecentCapturesResponse>.Success(new GetRecentCapturesResponse([recentCapture])))
            .ReturnsAsync(UseCaseResponse<GetRecentCapturesResponse>.Success(new GetRecentCapturesResponse([])));

        var viewModel = CreateHomePageViewModel(
            clearRecentCapturesUseCase: clearRecentCapturesUseCase.Object,
            getRecentCapturesUseCase: getRecentCapturesUseCase.Object);

        await viewModel.LoadAsync(TestContext.CancellationToken);
        await viewModel.ClearRecentCapturesCommand.ExecuteAsync(null);

        clearRecentCapturesUseCase.Verify(
            useCase => useCase.ExecuteAsync(
                It.IsAny<ClearRecentCapturesRequest>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
        Assert.IsEmpty(viewModel.RecentCaptures);
    }

    [TestMethod]
    public async Task HomePageViewModel_RemoveRecentCaptureCommand_ShouldRemoveItemFromCatalog()
    {
        var removeRecentCaptureUseCase = new Mock<IRemoveRecentCaptureUseCase>();
        var getRecentCapturesUseCase = new Mock<IGetRecentCapturesUseCase>();
        var firstCapture = new RecentCapture(@"C:\Temp\capture-1.png", "capture-1.png", CaptureFileType.Image);
        var secondCapture = new RecentCapture(@"C:\Temp\capture-2.png", "capture-2.png", CaptureFileType.Image);

        removeRecentCaptureUseCase
            .Setup(useCase => useCase.ExecuteAsync(
                It.IsAny<RemoveRecentCaptureRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<RemoveRecentCaptureResponse>.Success(new RemoveRecentCaptureResponse()));
        getRecentCapturesUseCase
            .Setup(useCase => useCase.ExecuteAsync(
                It.IsAny<GetRecentCapturesRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<GetRecentCapturesResponse>.Success(
                new GetRecentCapturesResponse([firstCapture, secondCapture])));

        var viewModel = CreateHomePageViewModel(
            removeRecentCaptureUseCase: removeRecentCaptureUseCase.Object,
            getRecentCapturesUseCase: getRecentCapturesUseCase.Object);

        await viewModel.LoadAsync(TestContext.CancellationToken);
        RecentCaptureViewModel removedCapture = viewModel.RecentCaptures[0];
        await viewModel.RemoveRecentCaptureCommand.ExecuteAsync(removedCapture);

        removeRecentCaptureUseCase.Verify(
            useCase => useCase.ExecuteAsync(
                It.Is<RemoveRecentCaptureRequest>(request => request.FilePath == firstCapture.FilePath),
                It.IsAny<CancellationToken>()),
            Times.Once);
        Assert.HasCount(1, viewModel.RecentCaptures);
        Assert.AreEqual(secondCapture.FilePath, viewModel.RecentCaptures[0].FilePath);
    }

    [TestMethod]
    [DataRow(0, RecentCaptureSortOrder.DateCapturedDescending)]
    [DataRow(1, RecentCaptureSortOrder.DateCapturedAscending)]
    [DataRow(2, RecentCaptureSortOrder.FileNameAscending)]
    [DataRow(3, RecentCaptureSortOrder.FileNameDescending)]
    public async Task HomePageViewModel_SortSelection_ResetsPagingAndRetainsFilter(int index, RecentCaptureSortOrder expected)
    {
        var requests = new List<GetRecentCapturesRequest>();
        var query = new Mock<IGetRecentCapturesUseCase>();
        query.Setup(value => value.ExecuteAsync(It.IsAny<GetRecentCapturesRequest>(), It.IsAny<CancellationToken>()))
            .Callback<GetRecentCapturesRequest, CancellationToken>((request, _) => requests.Add(request))
            .ReturnsAsync(UseCaseResponse<GetRecentCapturesResponse>.Success(new([
                new(@"C:\Temp\capture.mp4", "capture.mp4", CaptureFileType.Video)], HasMore: true)));
        using var viewModel = CreateHomePageViewModel(getRecentCapturesUseCase: query.Object);
        viewModel.SelectedSortOrderIndex = (index + 1) % 4;
        viewModel.SelectedMediaTypeIndex = 2;
        Assert.IsEmpty(requests, "Selections before load must not start an extra request.");
        await viewModel.LoadAsync(TestContext.CancellationToken);
        await viewModel.LoadMoreRecentCapturesCommand.ExecuteAsync(null);
        Assert.HasCount(2, viewModel.RecentCaptures);

        viewModel.SelectedSortOrderIndex = index;

        Assert.AreEqual(new GetRecentCapturesRequest(0, 24, expected, CaptureFileType.Video), requests[^1]);
        Assert.HasCount(1, viewModel.RecentCaptures);
        await viewModel.LoadMoreRecentCapturesCommand.ExecuteAsync(null);
        Assert.AreEqual(new GetRecentCapturesRequest(1, 24, expected, CaptureFileType.Video), requests[^1]);
    }

    [TestMethod]
    [DataRow(0, null)]
    [DataRow(1, CaptureFileType.Image)]
    [DataRow(2, CaptureFileType.Video)]
    [DataRow(3, CaptureFileType.Audio)]
    public async Task HomePageViewModel_FilterSelection_ResetsPagingAndUpdatesEmptyState(int index, CaptureFileType? expected)
    {
        var requests = new List<GetRecentCapturesRequest>();
        var query = new Mock<IGetRecentCapturesUseCase>();
        query.Setup(value => value.ExecuteAsync(It.IsAny<GetRecentCapturesRequest>(), It.IsAny<CancellationToken>()))
            .Callback<GetRecentCapturesRequest, CancellationToken>((request, _) => requests.Add(request))
            .ReturnsAsync(UseCaseResponse<GetRecentCapturesResponse>.Success(new([])));
        using var viewModel = CreateHomePageViewModel(getRecentCapturesUseCase: query.Object);
        viewModel.SelectedMediaTypeIndex = (index + 1) % 4;
        await viewModel.LoadAsync(TestContext.CancellationToken);

        viewModel.SelectedMediaTypeIndex = index;

        Assert.AreEqual(new GetRecentCapturesRequest(0, 24, RecentCaptureSortOrder.DateCapturedDescending, expected), requests[^1]);
        Assert.IsTrue(viewModel.IsRecentCapturesEmpty);
        Assert.AreEqual(index == 0, viewModel.IsUnfilteredRecentCapturesEmpty);
        Assert.AreEqual(index != 0, viewModel.IsFilteredRecentCapturesEmpty);
        Assert.IsFalse(viewModel.LoadMoreRecentCapturesCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task HomePageViewModel_OptionsChangeDuringLoadMore_DiscardsStalePageAndUsesLatestSelection()
    {
        var completion = new TaskCompletionSource<UseCaseResponse<GetRecentCapturesResponse>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<GetRecentCapturesRequest>();
        var query = new Mock<IGetRecentCapturesUseCase>();
        var image = new RecentCapture(@"C:\Temp\image.png", "image.png", CaptureFileType.Image);
        var audio = new RecentCapture(@"C:\Temp\audio.wav", "audio.wav", CaptureFileType.Audio);
        query.Setup(value => value.ExecuteAsync(It.IsAny<GetRecentCapturesRequest>(), It.IsAny<CancellationToken>()))
            .Returns<GetRecentCapturesRequest, CancellationToken>((request, _) =>
            {
                requests.Add(request);
                return requests.Count == 2 ? completion.Task : Task.FromResult(
                    UseCaseResponse<GetRecentCapturesResponse>.Success(new(
                        requests.Count == 1 ? [image] : [audio], HasMore: requests.Count == 1)));
            });
        using var viewModel = CreateHomePageViewModel(getRecentCapturesUseCase: query.Object);
        await viewModel.LoadAsync(TestContext.CancellationToken);
        var addedPaths = new List<string>();
        viewModel.RecentCaptures.CollectionChanged += (_, args) =>
        {
            if (args.NewItems != null)
                addedPaths.AddRange(args.NewItems.Cast<RecentCaptureViewModel>().Select(item => item.FilePath));
        };
        Task loadMore = viewModel.LoadMoreRecentCapturesCommand.ExecuteAsync(null);
        viewModel.SelectedSortOrderIndex = 2;
        viewModel.SelectedMediaTypeIndex = 1;
        viewModel.SelectedMediaTypeIndex = 3;
        completion.SetResult(UseCaseResponse<GetRecentCapturesResponse>.Success(new([image])));
        await loadMore;

        Assert.HasCount(3, requests);
        Assert.AreEqual(new GetRecentCapturesRequest(0, 24, RecentCaptureSortOrder.FileNameAscending, CaptureFileType.Audio), requests[^1]);
        CollectionAssert.AreEqual(new[] { audio.FilePath }, addedPaths);
        Assert.AreEqual(audio.FilePath, viewModel.RecentCaptures.Single().FilePath);
        Assert.IsFalse(viewModel.IsLoadingRecentCaptures);
    }

    private static HomePageViewModel CreateHomePageViewModel(
        IOpenSelectionOverlayUseCase? openSelectionOverlayUseCase = null,
        IOpenAudioCapturePageUseCase? openAudioCapturePageUseCase = null,
        IAppMetricsService? appMetricsService = null,
        IStoreService? storeService = null,
        IClearRecentCapturesUseCase? clearRecentCapturesUseCase = null,
        IRemoveRecentCaptureUseCase? removeRecentCaptureUseCase = null,
        IGetRecentCapturesUseCase? getRecentCapturesUseCase = null,
        IOpenRecentCaptureUseCase? openRecentCaptureUseCase = null,
        IRecentCapturesChangeNotifier? recentCapturesChangeNotifier = null,
        IImageCaptureState? imageCaptureState = null,
        IVideoCaptureState? videoCaptureState = null,
        IAudioCaptureState? audioCaptureState = null,
        IFactoryServiceWithArgs<RecentCaptureViewModel, string>? recentCaptureViewModelFactory = null)
    {
        var fallbackGetRecentCapturesUseCase = new Mock<IGetRecentCapturesUseCase>();
        fallbackGetRecentCapturesUseCase
            .Setup(useCase => useCase.ExecuteAsync(It.IsAny<GetRecentCapturesRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<GetRecentCapturesResponse>.Success(new GetRecentCapturesResponse([])));

        var fallbackRecentCaptureViewModelFactory = new Mock<IFactoryServiceWithArgs<RecentCaptureViewModel, string>>();
        fallbackRecentCaptureViewModelFactory
            .Setup(factory => factory.Create(It.IsAny<string>()))
            .Returns<string>(filePath => new RecentCaptureViewModel(filePath, Mock.Of<ILocalizationService>()));

        return new HomePageViewModel(
            openSelectionOverlayUseCase ?? Mock.Of<IOpenSelectionOverlayUseCase>(),
            openAudioCapturePageUseCase ?? Mock.Of<IOpenAudioCapturePageUseCase>(),
            appMetricsService ?? Mock.Of<IAppMetricsService>(),
            storeService ?? Mock.Of<IStoreService>(),
            clearRecentCapturesUseCase ?? Mock.Of<IClearRecentCapturesUseCase>(),
            removeRecentCaptureUseCase ?? Mock.Of<IRemoveRecentCaptureUseCase>(),
            getRecentCapturesUseCase ?? fallbackGetRecentCapturesUseCase.Object,
            openRecentCaptureUseCase ?? Mock.Of<IOpenRecentCaptureUseCase>(),
            recentCapturesChangeNotifier ?? Mock.Of<IRecentCapturesChangeNotifier>(),
            imageCaptureState ?? Mock.Of<IImageCaptureState>(),
            videoCaptureState ?? Mock.Of<IVideoCaptureState>(),
            audioCaptureState ?? Mock.Of<IAudioCaptureState>(),
            recentCaptureViewModelFactory ?? fallbackRecentCaptureViewModelFactory.Object);
    }

    public TestContext TestContext { get; set; } = null!;
}
