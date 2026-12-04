using CaptureTool.Application.Abstractions.Capture.Assets;
using CaptureTool.Application.Abstractions.Library.RecentCaptures;
using CaptureTool.Application.Abstractions.Library.RecentCaptures.GetRecentCaptures;
using CaptureTool.Application.Library.RecentCaptures.GetRecentCaptures;
using CaptureTool.Domain;
using CaptureTool.Domain.Capture;
using Moq;

namespace CaptureTool.Application.Tests.Library;

[TestClass]
public sealed class GetRecentCapturesUseCaseTests
{
    [TestMethod]
    public async Task ChosenNamesUseProtectedIdentityAndAmbiguousPathsFallBackToFileNames()
    {
        string path = await CreateFileAsync("Pictures", "capture.png");
        var recents = new Mock<IRecentCaptureCatalog>();
        recents.Setup(value => value.GetEntries()).Returns([Entry(path, CaptureFileType.Image, RecentCaptureOrigin.Captured, 1)]);
        var assets = new Mock<ICaptureAssetCatalog>();
        var asset = new CaptureAsset(CaptureId.New(), CaptureFileType.Image, null, path, CaptureSourceOwnership.Application,
            name: new("Chosen capture name"));
        assets.Setup(value => value.ReadAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([asset]);
        var useCase = new GetRecentCapturesUseCase(recents.Object, TestFileSystem.Instance, TestUseCaseExecutor.Instance, assets.Object);
        var response = (await useCase.ExecuteAsync(new(), TestContext.CancellationToken)).Value!;
        Assert.AreEqual("Chosen capture name", response.Captures.Single().FileName);
        assets.Setup(value => value.ReadAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([asset.WithName(null)]);
        response = (await useCase.ExecuteAsync(new(), TestContext.CancellationToken)).Value!;
        Assert.AreEqual("capture.png", response.Captures.Single().FileName);
        assets.Setup(value => value.ReadAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([asset,
            new(CaptureId.New(), CaptureFileType.Image, null, path + ".other", CaptureSourceOwnership.External, path)]);
        response = (await useCase.ExecuteAsync(new(), TestContext.CancellationToken)).Value!;
        Assert.AreEqual("capture.png", response.Captures.Single().FileName);
        assets.Setup(value => value.ReadAllAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new IOException());
        response = (await useCase.ExecuteAsync(new(), TestContext.CancellationToken)).Value!;
        Assert.AreEqual("capture.png", response.Captures.Single().FileName);
    }

    [TestMethod]
    public async Task ExecuteAsync_ShouldCombineCapturedAndOpenedFilesAndSortByCatalogActivity()
    {
        string imagePath = await CreateFileAsync("Pictures", "capture.png");
        string videoPath = await CreateFileAsync("Videos", "capture.mp4");
        string audioPath = await CreateFileAsync("Music", "capture.wav");
        string openedPath = await CreateFileAsync("Documents", "opened.jpg");
        File.SetLastWriteTimeUtc(openedPath, new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        var entries = new[]
        {
            Entry(imagePath, CaptureFileType.Image, RecentCaptureOrigin.Captured, 1),
            Entry(videoPath, CaptureFileType.Video, RecentCaptureOrigin.Captured, 2),
            Entry(audioPath, CaptureFileType.Audio, RecentCaptureOrigin.Captured, 3),
            Entry(openedPath, CaptureFileType.Image, RecentCaptureOrigin.Opened, 4),
        };
        var catalog = new Mock<IRecentCaptureCatalog>();
        catalog.Setup(value => value.GetEntries()).Returns(entries);
        var useCase = new GetRecentCapturesUseCase(
            catalog.Object,
            TestFileSystem.Instance,
            TestUseCaseExecutor.Instance);

        GetRecentCapturesResponse response = (await useCase.ExecuteAsync(
            new GetRecentCapturesRequest(Take: 10),
            TestContext.CancellationToken)).Value!;

        CollectionAssert.AreEqual(
            new[] { openedPath, audioPath, videoPath, imagePath },
            response.Captures.Select(capture => capture.FilePath).ToArray());
        Assert.IsFalse(response.HasMore);
    }

    [TestMethod]
    public async Task ExecuteAsync_ShouldPageCatalogEntries()
    {
        string[] filePaths =
        [
            await CreateFileAsync("Pictures", "capture-1.png"),
            await CreateFileAsync("Pictures", "capture-2.png"),
            await CreateFileAsync("Pictures", "capture-3.png"),
            await CreateFileAsync("Pictures", "capture-4.png"),
            await CreateFileAsync("Pictures", "capture-5.png"),
        ];
        var entries = filePaths
            .Select((path, index) => Entry(path, CaptureFileType.Image, RecentCaptureOrigin.Captured, 5 - index))
            .ToArray();
        var catalog = new Mock<IRecentCaptureCatalog>();
        catalog.Setup(value => value.GetEntries()).Returns(entries);
        var useCase = new GetRecentCapturesUseCase(catalog.Object, TestFileSystem.Instance, TestUseCaseExecutor.Instance);

        GetRecentCapturesResponse response = (await useCase.ExecuteAsync(
            new GetRecentCapturesRequest(Skip: 2, Take: 2),
            TestContext.CancellationToken)).Value!;

        CollectionAssert.AreEqual(
            filePaths.Skip(2).Take(2).ToArray(),
            response.Captures.Select(capture => capture.FilePath).ToArray());
        Assert.IsTrue(response.HasMore);
    }

    [TestMethod]
    public async Task ExecuteAsync_ShouldPruneMissingCatalogEntries()
    {
        string existingPath = await CreateFileAsync("Pictures", "existing.png");
        string missingPath = Path.Combine(Path.GetDirectoryName(existingPath)!, "missing.png");
        var catalog = new Mock<IRecentCaptureCatalog>();
        catalog.Setup(value => value.GetEntries()).Returns(
        [
            Entry(missingPath, CaptureFileType.Image, RecentCaptureOrigin.Opened, 2),
            Entry(existingPath, CaptureFileType.Image, RecentCaptureOrigin.Captured, 1),
        ]);
        var useCase = new GetRecentCapturesUseCase(catalog.Object, TestFileSystem.Instance, TestUseCaseExecutor.Instance);

        GetRecentCapturesResponse response = (await useCase.ExecuteAsync(
            new GetRecentCapturesRequest(Take: 10),
            TestContext.CancellationToken)).Value!;

        Assert.HasCount(1, response.Captures);
        Assert.AreEqual(existingPath, response.Captures[0].FilePath);
        catalog.Verify(value => value.RemoveRange(
            It.Is<IEnumerable<string>>(paths => paths.SequenceEqual(new[] { missingPath }))), Times.Once);
    }

    [TestMethod]
    [DataRow(RecentCaptureSortOrder.FileNameAscending)]
    [DataRow(RecentCaptureSortOrder.FileNameDescending)]
    public async Task FileNameSort_FiltersAndSortsBeforePaging(RecentCaptureSortOrder sortOrder)
    {
        string[] paths =
        [
            await CreateFileAsync("Pictures", "zebra.png"),
            await CreateFileAsync("Pictures", "Apple.png"),
            await CreateFileAsync("Pictures", "banana.png"),
            await CreateFileAsync("Videos", "aardvark.mp4"),
            await CreateFileAsync("Music", "avocado.wav"),
        ];
        var catalog = new Mock<IRecentCaptureCatalog>();
        catalog.Setup(value => value.GetEntries()).Returns(paths.Select((path, index) =>
            Entry(path, CaptureFileTypeDetector.DetectFileType(path), RecentCaptureOrigin.Captured, index)).ToArray());
        var useCase = new GetRecentCapturesUseCase(catalog.Object, TestFileSystem.Instance, TestUseCaseExecutor.Instance);
        string[] expected = sortOrder == RecentCaptureSortOrder.FileNameAscending
            ? [paths[1], paths[2], paths[0]] : [paths[0], paths[2], paths[1]];

        for (int index = 0; index < expected.Length; index++)
        {
            var response = (await useCase.ExecuteAsync(new(Skip: index, Take: 1,
                SortOrder: sortOrder, MediaType: CaptureFileType.Image), TestContext.CancellationToken)).Value!;
            Assert.AreEqual(expected[index], response.Captures.Single().FilePath);
            Assert.AreEqual(index < expected.Length - 1, response.HasMore);
        }
    }

    [TestMethod]
    [DataRow(CaptureFileType.Image)]
    [DataRow(CaptureFileType.Video)]
    [DataRow(CaptureFileType.Audio)]
    public async Task MediaFilter_OnlyReturnsMatchingFiles(CaptureFileType mediaType)
    {
        string[] paths = [await CreateFileAsync("Media", "one.png"),
            await CreateFileAsync("Media", "two.mp4"), await CreateFileAsync("Media", "three.wav")];
        var catalog = new Mock<IRecentCaptureCatalog>();
        catalog.Setup(value => value.GetEntries()).Returns(paths.Select((path, index) =>
            Entry(path, CaptureFileTypeDetector.DetectFileType(path), RecentCaptureOrigin.Captured, index)).ToArray());
        var useCase = new GetRecentCapturesUseCase(catalog.Object, TestFileSystem.Instance, TestUseCaseExecutor.Instance);
        var response = (await useCase.ExecuteAsync(new(MediaType: mediaType), TestContext.CancellationToken)).Value!;
        Assert.AreEqual(mediaType, response.Captures.Single().CaptureFileType);
        Assert.IsFalse(response.HasMore);

        response = (await useCase.ExecuteAsync(new(Skip: 1, MediaType: mediaType), TestContext.CancellationToken)).Value!;
        Assert.IsEmpty(response.Captures);
        Assert.IsFalse(response.HasMore);
    }

    [TestMethod]
    [DataRow(RecentCaptureSortOrder.DateCapturedAscending)]
    [DataRow(RecentCaptureSortOrder.DateCapturedDescending)]
    public async Task CaptureDateSort_UsesCaptureIdentityAndKeepsUnknownDatesLast(RecentCaptureSortOrder sortOrder)
    {
        string older = await CreateFileAsync("Media", "older.png");
        string newer = await CreateFileAsync("Media", "newer.mp4");
        string unknown = await CreateFileAsync("Media", "unknown.wav");
        string ambiguous = await CreateFileAsync("Media", "ambiguous.png");
        var catalog = new Mock<IRecentCaptureCatalog>();
        catalog.Setup(value => value.GetEntries()).Returns([
            Entry(older, CaptureFileType.Image, RecentCaptureOrigin.Captured, 4),
            Entry(newer, CaptureFileType.Video, RecentCaptureOrigin.Captured, 1),
            Entry(unknown, CaptureFileType.Audio, RecentCaptureOrigin.Opened, 3),
            Entry(ambiguous, CaptureFileType.Image, RecentCaptureOrigin.Captured, 2),
        ]);
        var assets = new Mock<ICaptureAssetCatalog>();
        DateTimeOffset date = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        assets.Setup(value => value.ReadAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([
            new(CaptureId.New(), CaptureFileType.Image, date, older, CaptureSourceOwnership.Application),
            new(CaptureId.New(), CaptureFileType.Video, date.AddDays(1), newer + ".source", CaptureSourceOwnership.Application, newer),
            new(CaptureId.New(), CaptureFileType.Audio, null, unknown, CaptureSourceOwnership.External),
            new(CaptureId.New(), CaptureFileType.Image, date.AddDays(2), ambiguous, CaptureSourceOwnership.Application),
            new(CaptureId.New(), CaptureFileType.Image, date.AddDays(3), ambiguous + ".source", CaptureSourceOwnership.Application, ambiguous),
        ]);
        var useCase = new GetRecentCapturesUseCase(catalog.Object, TestFileSystem.Instance, TestUseCaseExecutor.Instance, assets.Object);
        var response = (await useCase.ExecuteAsync(new(SortOrder: sortOrder), TestContext.CancellationToken)).Value!;
        string[] expected = sortOrder == RecentCaptureSortOrder.DateCapturedAscending
            ? [older, newer, unknown, ambiguous] : [newer, older, unknown, ambiguous];
        CollectionAssert.AreEqual(expected, response.Captures.Select(item => item.FilePath).ToArray());
    }

    [TestMethod]
    public async Task EqualSortKeys_UseStablePathOrderAcrossPages()
    {
        string second = await CreateFileAsync("B", "same.png");
        string first = await CreateFileAsync("A", "same.png");
        string[] expected = new[] { first, second }.Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var catalog = new Mock<IRecentCaptureCatalog>();
        catalog.Setup(value => value.GetEntries()).Returns(expected.Reverse().Select(path =>
            Entry(path, CaptureFileType.Image, RecentCaptureOrigin.Captured, 1)).ToArray());
        var useCase = new GetRecentCapturesUseCase(catalog.Object, TestFileSystem.Instance, TestUseCaseExecutor.Instance);
        foreach (var sortOrder in Enum.GetValues<RecentCaptureSortOrder>())
        {
            var pageOne = (await useCase.ExecuteAsync(new(Take: 1, SortOrder: sortOrder), TestContext.CancellationToken)).Value!;
            var pageTwo = (await useCase.ExecuteAsync(new(Skip: 1, Take: 1, SortOrder: sortOrder), TestContext.CancellationToken)).Value!;
            CollectionAssert.AreEqual(expected, pageOne.Captures.Concat(pageTwo.Captures).Select(item => item.FilePath).ToArray());
            Assert.IsTrue(pageOne.HasMore);
            Assert.IsFalse(pageTwo.HasMore);
        }
    }

    private static RecentCaptureCatalogEntry Entry(
        string filePath,
        CaptureFileType fileType,
        RecentCaptureOrigin origin,
        int minute)
    {
        return new(filePath, fileType, origin, new DateTime(2026, 1, 1, 0, minute, 0, DateTimeKind.Utc));
    }

    private static async Task<string> CreateFileAsync(string folderName, string fileName)
    {
        string folderPath = Path.Combine(Path.GetTempPath(), "CaptureToolTests", Guid.NewGuid().ToString(), folderName);
        Directory.CreateDirectory(folderPath);
        string filePath = Path.Combine(folderPath, fileName);
        await File.WriteAllTextAsync(filePath, "capture");
        return filePath;
    }

    public TestContext TestContext { get; set; } = null!;
}
