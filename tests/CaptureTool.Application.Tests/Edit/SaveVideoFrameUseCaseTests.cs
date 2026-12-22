using CaptureTool.Application.Abstractions.Edit.Video.SaveVideoFrame;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Application.Edit.Video.SaveVideoFrame;
using CaptureTool.Application.UseCases;
using CaptureTool.Domain.FileSystem;
using FluentAssertions;
using Moq;

namespace CaptureTool.Application.Tests.Edit;

[TestClass]
public sealed class SaveVideoFrameUseCaseTests
{
    private readonly Mock<IVideoFrameReader> _reader = new();
    private readonly Mock<IVideoFrame> _frame = new();
    private readonly Mock<IFilePickerService> _picker = new();
    private readonly Mock<IOutputFileWriter> _writer = new();
    private readonly SaveVideoFrameUseCase _useCase;
    public TestContext TestContext { get; set; } = null!;

    public SaveVideoFrameUseCaseTests()
    {
        _reader.Setup(x => x.ReadAsync("working.mp4", It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(_frame.Object);
        _useCase = new(_reader.Object, _picker.Object, _writer.Object,
            Mock.Of<IFileSystem>(x => x.FileExists("working.mp4")),
            new UseCaseExecutor(Mock.Of<ILogService>(), Mock.Of<ITelemetryService>()));
    }

    [TestMethod]
    [DataRow("videos/Démo.v2.mov", "Démo.v2 - 01-02-03-125", "picked.PNG", VideoFrameImageFormat.Png)]
    [DataRow(null, "working - 01-02-03-125", "other.jpg", VideoFrameImageFormat.Jpeg)]
    public async Task UsesWorkingFrameSourceNameAndChosenFormat(string? source, string suggestion,
        string destination, VideoFrameImageFormat format)
    {
        var token = TestContext.CancellationToken;
        var position = new TimeSpan(0, 1, 2, 3, 125);
        using var image = new MemoryStream([1, 2, 3]);
        _picker.Setup(x => x.PickSaveFileAsync(FilePickerType.Image, UserFolder.Pictures, suggestion))
            .ReturnsAsync(new FileReference(destination));
        _frame.Setup(x => x.EncodeAsync(format, token)).ReturnsAsync(image);
        _writer.Setup(x => x.WriteAsync(destination, image, token)).ReturnsAsync("provider/" + destination);

        var response = await _useCase.ExecuteAsync(new("working.mp4", position, source), token);

        response.Should().BeEquivalentTo(UseCaseResponse<SaveVideoFrameResponse>.Success(new("provider/" + destination)));
        _reader.Verify(x => x.ReadAsync("working.mp4", position, token), Times.Once);
        _writer.Verify(x => x.WriteAsync(destination, image, token), Times.Once);
        _frame.Verify(x => x.Dispose(), Times.Once);
    }

    [TestMethod]
    [DataRow(null, UseCaseResult.Cancelled)]
    [DataRow("working.mp4", UseCaseResult.Failed)]
    public async Task DismissalOrInvalidTargetReleasesFrameWithoutWriting(string? destination, UseCaseResult expected)
    {
        _picker.Setup(x => x.PickSaveFileAsync(FilePickerType.Image, UserFolder.Pictures, "working - 00-00-00-000"))
            .ReturnsAsync(destination == null ? null : new FileReference(destination));

        var response = await _useCase.ExecuteAsync(new("working.mp4", TimeSpan.Zero), TestContext.CancellationToken);

        response.Result.Should().Be(expected);
        _frame.Verify(x => x.Dispose(), Times.Once);
        _frame.VerifyNoOtherCalls();
        _writer.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task UnavailableVideoOrDecodeFailureSkipsPicker()
    {
        var token = TestContext.CancellationToken;
        _reader.Setup(x => x.ReadAsync("working.mp4", TimeSpan.Zero, token)).ThrowsAsync(new InvalidDataException());
        var missing = await _useCase.ExecuteAsync(new("missing.mp4", TimeSpan.Zero), token);
        (missing.OutputFailure?.Reason).Should().Be(TelemetryFailureReasons.FileMissing);
        var failed = await _useCase.ExecuteAsync(new("working.mp4", TimeSpan.Zero), token);
        (failed.OutputFailure?.Stage).Should().Be(TelemetryFailureStages.Render);
        _picker.VerifyNoOtherCalls();
        _writer.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task FailedEncodeNeverOpensWriterAndDeniedWriteReleasesImage()
    {
        var token = TestContext.CancellationToken;
        _picker.Setup(x => x.PickSaveFileAsync(FilePickerType.Image, UserFolder.Pictures, It.IsAny<string>()))
            .ReturnsAsync(new FileReference("image.png"));
        var request = new SaveVideoFrameRequest("working.mp4", TimeSpan.Zero);
        using var image = new MemoryStream([1, 2, 3]);
        _frame.SetupSequence(x => x.EncodeAsync(VideoFrameImageFormat.Png, token))
            .ThrowsAsync(new InvalidDataException()).ReturnsAsync(image);
        _writer.Setup(x => x.WriteAsync("image.png", image, token)).ThrowsAsync(new UnauthorizedAccessException());

        var failed = await _useCase.ExecuteAsync(request, token);
        (failed.OutputFailure?.Stage).Should().Be(TelemetryFailureStages.Render);
        _writer.VerifyNoOtherCalls();

        var denied = await _useCase.ExecuteAsync(request, token);
        denied.OutputFailure.Should().BeEquivalentTo(new
        {
            Stage = TelemetryFailureStages.Write,
            Reason = TelemetryFailureReasons.AccessDenied
        });
        image.CanRead.Should().BeFalse("the encoder's stream should be disposed even when a write fails");
    }

    [TestMethod]
    public async Task CancellationWhilePickingSkipsEncodingAndWrite()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        _picker.Setup(x => x.PickSaveFileAsync(FilePickerType.Image, UserFolder.Pictures, It.IsAny<string>()))
            .Callback(cancel.Cancel).ReturnsAsync(new FileReference("image.png"));

        var response = await _useCase.ExecuteAsync(new("working.mp4", TimeSpan.Zero), cancel.Token);

        response.Result.Should().Be(UseCaseResult.Cancelled);
        _frame.Verify(x => x.Dispose(), Times.Once);
        _frame.VerifyNoOtherCalls();
        _writer.VerifyNoOtherCalls();
    }
}
