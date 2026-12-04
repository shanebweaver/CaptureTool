using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Infrastructure.Storage;
using Moq;

namespace CaptureTool.Infrastructure.Tests.Storage;

[TestClass]
public sealed class StagedFileWriterTests
{
    [TestMethod]
    public async Task RenderFailureNeverOpensDestinationAndCleansOnlyOwnedArtifact()
    {
        var scratch = new Mock<IScratchArtifactStore>();
        var writer = new Mock<IOutputFileWriter>();
        string artifact = Path.GetTempFileName();
        scratch.Setup(x => x.CreateLeasedArtifactPath("video-export", ".mp4")).Returns(artifact);
        scratch.Setup(x => x.DeleteArtifact(artifact)).Callback(() => File.Delete(artifact));
        var exporter = new StagedFileWriter(scratch.Object, writer.Object);
        var original = new IOException("codec failed");
        var error = await Assert.ThrowsExactlyAsync<OutputOperationException>(() => exporter.WriteAsync("existing-video.mp4", async (path, _) =>
        {
            Assert.AreEqual(artifact, path);
            await File.WriteAllTextAsync(path, "incomplete render");
            throw original;
        }, CancellationToken.None));
        Assert.AreSame(original, error.InnerException);
        Assert.AreEqual(TelemetryFailureStages.Render, error.Failure.Stage);
        writer.Verify(x => x.WriteAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()), Times.Never);
        scratch.Verify(x => x.DeleteArtifact(artifact), Times.Once);
        Assert.IsFalse(File.Exists(artifact));
    }

    [TestMethod]
    public async Task CommitFailureIsClassifiedAndScratchIsReleased()
    {
        var scratch = new Mock<IScratchArtifactStore>();
        var writer = new Mock<IOutputFileWriter>();
        string artifact = Path.GetTempFileName();
        scratch.Setup(x => x.CreateLeasedArtifactPath("video-export", ".mp4")).Returns(artifact);
        scratch.Setup(x => x.DeleteArtifact(artifact)).Callback(() => File.Delete(artifact));
        writer.Setup(x => x.WriteAsync("existing.mp4", It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UnauthorizedAccessException());
        var error = await Assert.ThrowsExactlyAsync<OutputOperationException>(() => new StagedFileWriter(scratch.Object, writer.Object)
            .WriteAsync("existing.mp4", (path, token) => File.WriteAllTextAsync(path, "complete render", token), CancellationToken.None));
        Assert.AreEqual(new OutputFailure(TelemetryFailureStages.Write, TelemetryFailureReasons.AccessDenied), error.Failure);
        Assert.IsFalse(File.Exists(artifact));
    }
}
