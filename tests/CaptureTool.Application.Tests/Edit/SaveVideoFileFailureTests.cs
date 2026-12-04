using CaptureTool.Application.Abstractions.Edit.Video.SaveVideoFile;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Media;
using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Application.Edit.Video.SaveVideoFile;
using CaptureTool.Application.UseCases;
using CaptureTool.Domain.FileSystem;
using Moq;

namespace CaptureTool.Application.Tests.Edit;

[TestClass]
public sealed class SaveVideoFileFailureTests
{
    [TestMethod]
    public async Task DismissedPickerIsCanceledWithoutFailureDiagnostics()
    {
        var fixture = new Fixture();
        var response = await fixture.UseCase.ExecuteAsync(new("source.mp4"));
        Assert.AreEqual(UseCaseResult.Cancelled, response.Result);
        fixture.Writer.Verify(x => x.WriteAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()), Times.Never);
        fixture.Telemetry.Verify(x => x.TrackEvent(TelemetryEvents.UseCaseDiagnostic, It.IsAny<IReadOnlyDictionary<string, object?>?>()), Times.Never);
    }

    [TestMethod]
    public async Task WriteFailurePreservesStageAndReasonInResponseAndTelemetry()
    {
        var fixture = new Fixture();
        fixture.Picker.Setup(x => x.PickSaveFileAsync(FilePickerType.Video, UserFolder.Videos, null)).ReturnsAsync(new FileReference("destination.mp4"));
        fixture.Writer.Setup(x => x.WriteAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("private path", unchecked((int)0x80070070)));
        var response = await fixture.UseCase.ExecuteAsync(new("source.mp4"));
        Assert.AreEqual(UseCaseResult.Failed, response.Result);
        Assert.AreEqual(new OutputFailure(TelemetryFailureStages.Write, TelemetryFailureReasons.DiskFull), response.OutputFailure);
        fixture.FileSystem.Verify(x => x.CopyFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        fixture.Telemetry.Verify(x => x.TrackEvent(TelemetryEvents.UseCaseDiagnostic,
            It.Is<IReadOnlyDictionary<string, object?>?>(p => p != null && Equals(p[TelemetryProperties.FailureReason], TelemetryFailureReasons.DiskFull))), Times.Once);
    }

    [TestMethod]
    public async Task SavingUntrimmedVideoToItselfSucceedsWithoutOpeningOrOverwritingSource()
    {
        var fixture = new Fixture();
        fixture.Picker.Setup(x => x.PickSaveFileAsync(FilePickerType.Video, UserFolder.Videos, null)).ReturnsAsync(new FileReference("source.mp4"));
        var response = await fixture.UseCase.ExecuteAsync(new("source.mp4"));
        Assert.AreEqual(UseCaseResult.Succeeded, response.Result);
        Assert.IsTrue(response.Value!.Saved);
        fixture.FileSystem.Verify(x => x.OpenRead(It.IsAny<string>()), Times.Never);
        fixture.Writer.Verify(x => x.WriteAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private sealed class Fixture
    {
        public Mock<IFilePickerService> Picker { get; } = new();
        public Mock<IFileSystem> FileSystem { get; } = new();
        public Mock<IOutputFileWriter> Writer { get; } = new();
        public Mock<ITelemetryService> Telemetry { get; } = new();
        public SaveVideoFileUseCase UseCase { get; }

        public Fixture()
        {
            FileSystem.Setup(x => x.FileExists("source.mp4")).Returns(true);
            FileSystem.Setup(x => x.OpenRead("source.mp4")).Returns(() => new MemoryStream([1, 2, 3]));
            UseCase = new(Picker.Object, Mock.Of<IVideoFileTrimmer>(), FileSystem.Object,
                new UseCaseExecutor(Mock.Of<ILogService>(), Telemetry.Object), Writer.Object);
        }
    }
}
