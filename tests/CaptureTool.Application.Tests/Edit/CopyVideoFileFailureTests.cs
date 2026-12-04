using CaptureTool.Application.Abstractions.Clipboard;
using CaptureTool.Application.Abstractions.Edit.Video.CopyVideoFile;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Media;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Application.Edit.Video.CopyVideoFile;
using CaptureTool.Application.UseCases;
using Moq;

namespace CaptureTool.Application.Tests.Edit;

[TestClass]
public sealed class CopyVideoFileFailureTests
{
    [TestMethod]
    public async Task CancellationDuringPublicationCannotDeleteTheClipboardVideo()
    {
        var fixture = new Fixture();
        var accepted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Clipboard.Setup(x => x.CopyFileAsync(It.IsAny<ClipboardFile>())).Returns(accepted.Task);
        using var cancellation = new CancellationTokenSource();

        var copy = fixture.UseCase.ExecuteAsync(fixture.Request, cancellation.Token);
        cancellation.Cancel();
        Assert.IsFalse(copy.IsCompleted);
        fixture.Scratch.Verify(x => x.DeleteArtifact(It.IsAny<string>()), Times.Never);

        accepted.SetResult();
        Assert.AreEqual(UseCaseResult.Succeeded, (await copy).Result);
        fixture.Scratch.Verify(x => x.RelinquishArtifact("trim.mp4"), Times.Once);
        fixture.Scratch.Verify(x => x.DeleteArtifact(It.IsAny<string>()), Times.Never);
    }

    [TestMethod]
    public async Task LeaseFailureAfterPublicationKeepsFileAndReportsSuccessfulCopy()
    {
        var fixture = new Fixture();
        fixture.Scratch.Setup(x => x.RelinquishArtifact("trim.mp4")).Throws(new IOException("lease failure"));

        var response = await fixture.UseCase.ExecuteAsync(fixture.Request);

        Assert.AreEqual(UseCaseResult.Succeeded, response.Result);
        Assert.IsTrue(response.Value!.Copied);
        fixture.Scratch.Verify(x => x.DeleteArtifact(It.IsAny<string>()), Times.Never);
        fixture.Log.Verify(x => x.LogException(It.IsAny<IOException>(), It.IsAny<string>()), Times.Once);
    }

    [TestMethod]
    public async Task FailedPublicationCleansUpItsTrimmedFile()
    {
        var fixture = new Fixture();
        fixture.Clipboard.Setup(x => x.CopyFileAsync(It.IsAny<ClipboardFile>())).ThrowsAsync(new UnauthorizedAccessException());

        var response = await fixture.UseCase.ExecuteAsync(fixture.Request);

        Assert.AreEqual(UseCaseResult.Failed, response.Result);
        fixture.Scratch.Verify(x => x.DeleteArtifact("trim.mp4"), Times.Once);
        fixture.Scratch.Verify(x => x.RelinquishArtifact(It.IsAny<string>()), Times.Never);
    }

    private sealed class Fixture
    {
        public Mock<IClipboardService> Clipboard { get; } = new();
        public Mock<IScratchArtifactStore> Scratch { get; } = new();
        public Mock<ILogService> Log { get; } = new();
        public CopyVideoFileRequest Request { get; } = new("source.mp4", TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));
        public CopyVideoFileUseCase UseCase { get; }

        public Fixture()
        {
            var files = new Mock<IFileSystem>();
            files.Setup(x => x.FileExists("source.mp4")).Returns(true);
            Scratch.Setup(x => x.CreateLeasedArtifactPath("clipboard-video-trim", ".mp4")).Returns("trim.mp4");
            UseCase = new(Clipboard.Object, Scratch.Object, Mock.Of<IVideoFileTrimmer>(), files.Object,
                new UseCaseExecutor(Log.Object, Mock.Of<ITelemetryService>()), Log.Object);
        }
    }
}
