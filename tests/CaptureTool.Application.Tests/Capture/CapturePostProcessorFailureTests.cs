using CaptureTool.Application.Abstractions.Clipboard;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Library.RecentCaptures;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.Settings;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.TaskEnvironment;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Capture;
using CaptureTool.Application.Capture.Image;
using CaptureTool.Domain.FileSystem;
using Moq;

namespace CaptureTool.Application.Tests.Capture;

[TestClass]
public sealed class CapturePostProcessorFailureTests
{
    [TestMethod]
    public void FailedAutoSavePreservesCaptureAndDoesNotPreventAutoCopy()
    {
        var fixture = new Fixture();
        fixture.Files.Setup(x => x.CopyFile(It.IsAny<string>(), It.IsAny<string>(), false))
            .Throws(new IOException("disk full", unchecked((int)0x80070070)));
        fixture.Settings.Setup(x => x.Get(CaptureToolSettings.Settings_ImageCapture_AutoCopy)).Returns(true);
        var image = new ImageFile("retained.png");
        fixture.Processor.Process(image);
        Assert.IsNull(image.PersistentFilePath);
        fixture.Clipboard.Verify(x => x.CopyBitmapAsync(It.IsAny<ClipboardFile>()), Times.Once);
        fixture.Notifications.Verify(x => x.Notify(OutputOperation.AutoSave), Times.Once);
        fixture.Files.Verify(x => x.DeleteFile(It.IsAny<string>()), Times.Never);
        fixture.Catalog.Verify(x => x.ReplacePath(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        fixture.AssertOutcome("auto_save", TelemetryOutcomes.Failed);
        fixture.AssertOutcome("auto_copy", TelemetryOutcomes.Succeeded);
    }

    [TestMethod]
    public void FailedAutoCopyPreservesSuccessfulSaveAndShowsRecoveryMessage()
    {
        var fixture = new Fixture();
        fixture.Settings.Setup(x => x.Get(CaptureToolSettings.Settings_ImageCapture_AutoCopy)).Returns(true);
        fixture.Clipboard.Setup(x => x.CopyBitmapAsync(It.IsAny<ClipboardFile>()))
            .ThrowsAsync(new OutputOperationException(new(TelemetryFailureStages.ClipboardPublish, TelemetryFailureReasons.ClipboardBusy)));
        var image = new ImageFile("retained.png");
        fixture.Processor.Process(image);
        Assert.IsFalse(string.IsNullOrWhiteSpace(image.PersistentFilePath));
        fixture.Notifications.Verify(x => x.Notify(OutputOperation.AutoCopy), Times.Once);
        fixture.AssertOutcome("auto_save", TelemetryOutcomes.Succeeded);
        fixture.AssertOutcome("auto_copy", TelemetryOutcomes.Failed);
    }

    [TestMethod]
    public void MetadataFailureAfterCopyDoesNotCountAsFailedSave()
    {
        var fixture = new Fixture();
        fixture.Catalog.Setup(x => x.ReplacePath(It.IsAny<string>(), It.IsAny<string>())).Throws(new IOException("metadata"));
        fixture.Processor.Process(new ImageFile("retained.png"));
        fixture.AssertOutcome("auto_save", TelemetryOutcomes.Succeeded);
        fixture.Telemetry.Verify(x => x.TrackEvent(TelemetryEvents.OutputCompleted,
            It.Is<IReadOnlyDictionary<string, object?>?>(p => p != null && Equals(p[TelemetryProperties.Outcome], TelemetryOutcomes.Failed))), Times.Never);
        fixture.Notifications.Verify(x => x.Notify(It.IsAny<OutputOperation>()), Times.Never);
    }

    private sealed class Fixture
    {
        public Mock<ISettingsService> Settings { get; } = new();
        public Mock<IFileSystem> Files { get; } = new();
        public Mock<IClipboardService> Clipboard { get; } = new();
        public Mock<IRecentCaptureCatalog> Catalog { get; } = new();
        public Mock<IOutputFailureNotifier> Notifications { get; } = new();
        public Mock<ITelemetryService> Telemetry { get; } = new();
        public ImageCapturePostProcessor Processor { get; }
        public Fixture()
        {
            Settings.Setup(x => x.Get(CaptureToolSettings.Settings_ImageCapture_AutoSave)).Returns(true);
            Settings.Setup(x => x.Get(CaptureToolSettings.Settings_ImageCapture_AutoSaveFolder)).Returns("captures");
            var ui = new Mock<ITaskEnvironment>();
            ui.Setup(x => x.TryExecute(It.IsAny<Action>())).Returns((Action action) => { action(); return true; });
            Processor = new(Clipboard.Object, new CaptureFileAllocator(Files.Object), Settings.Object,
                Mock.Of<IStorageService>(), ui.Object, Mock.Of<ILogService>(), new ImageCaptureFileNameGenerator(TestClock.Instance),
                Catalog.Object, Telemetry.Object, outputFailures: Notifications.Object);
        }
        public void AssertOutcome(string operation, string outcome) => Telemetry.Verify(x => x.TrackEvent(TelemetryEvents.OutputCompleted,
            It.Is<IReadOnlyDictionary<string, object?>?>(p => p != null && Equals(p[TelemetryProperties.Operation], operation) &&
                Equals(p[TelemetryProperties.Outcome], outcome))), Times.Once);
    }
}
