using CaptureTool.Application.Abstractions.Edit.Audio.SaveAudioFile;
using CaptureTool.Application.Abstractions.Edit.Video.ExportVideoAudio;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Application.Edit.Video.ExportVideoAudio;
using CaptureTool.Application.UseCases;
using CaptureTool.Domain.Capture;
using Moq;

namespace CaptureTool.Application.Tests.Edit;

[TestClass]
public sealed class ExportVideoAudioUseCaseTests
{
    private readonly Mock<IAudioSavePicker> _picker = new();
    private readonly Mock<IVideoAudioExporter> _exporter = new();
    private readonly ExportVideoAudioUseCase _useCase;
    public TestContext TestContext { get; set; } = null!;

    public ExportVideoAudioUseCaseTests()
    {
        _exporter.Setup(x => x.HasAudioAsync("working.mp4", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _useCase = new(_picker.Object, _exporter.Object, Mock.Of<IFileSystem>(x => x.FileExists("working.mp4")),
            new UseCaseExecutor(Mock.Of<ILogService>(), Mock.Of<ITelemetryService>()));
    }

    [TestMethod]
    [DataRow("recordings/Démo.v2.mov", "Démo.v2.wav", "renamed.MP3", AudioFileFormat.Mp3)]
    [DataRow(null, "working.wav", "audio.wav", AudioFileFormat.Wav)]
    public async Task SuggestsSourceNameAndExportsWorkingVideoToChosenTarget(string? original, string suggestion,
        string destination, AudioFileFormat format)
    {
        var request = new ExportVideoAudioRequest("working.mp4", TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(7), original);
        var target = new AudioSaveTarget(destination, format, new AudioFileVersion(1, 2, 3, 4));
        _picker.Setup(x => x.Pick(AudioFileFormat.Wav, suggestion)).Returns(target);

        var response = await _useCase.ExecuteAsync(request, TestContext.CancellationToken);
        Assert.AreEqual(ExportVideoAudioResponse.Exported, response.Value);
        _exporter.Verify(x => x.ExportAsync(request, target, TestContext.CancellationToken), Times.Once);
    }

    [TestMethod]
    public async Task SkipsPickerForNoTrackMissingFileAndInvalidRange()
    {
        var token = TestContext.CancellationToken;
        _exporter.Setup(x => x.HasAudioAsync("working.mp4", token)).ReturnsAsync(false);
        var noTrack = await _useCase.ExecuteAsync(new("working.mp4"), token);
        Assert.AreEqual(UseCaseResult.Succeeded, noTrack.Result);
        Assert.AreEqual(ExportVideoAudioResponse.NoAudioTrack, noTrack.Value);
        var missing = await _useCase.ExecuteAsync(new("missing.mp4"), token);
        Assert.AreEqual(TelemetryFailureReasons.FileMissing, missing.OutputFailure?.Reason);
        var empty = await _useCase.ExecuteAsync(new("working.mp4", TimeSpan.Zero, TimeSpan.Zero), token);
        Assert.AreEqual(UseCaseResult.Failed, empty.Result);
        _picker.VerifyNoOtherCalls();
        _exporter.Verify(x => x.HasAudioAsync("working.mp4", token), Times.Once);
        _exporter.VerifyNoOtherCalls();
    }

    [TestMethod]
    [DataRow(null, UseCaseResult.Cancelled)]
    [DataRow("wrong.wav", UseCaseResult.Failed)]
    [DataRow("unsupported.aac", UseCaseResult.Failed)]
    public async Task DismissalOrInvalidTargetNeverStartsEncoding(string? destination, UseCaseResult expected)
    {
        _picker.Setup(x => x.Pick(AudioFileFormat.Wav, "working.wav"))
            .Returns(destination == null ? null : new AudioSaveTarget(destination, AudioFileFormat.Mp3));
        var response = await _useCase.ExecuteAsync(new("working.mp4"), TestContext.CancellationToken);
        Assert.AreEqual(expected, response.Result);
        _exporter.Verify(x => x.ExportAsync(It.IsAny<ExportVideoAudioRequest>(), It.IsAny<AudioSaveTarget>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }
}
