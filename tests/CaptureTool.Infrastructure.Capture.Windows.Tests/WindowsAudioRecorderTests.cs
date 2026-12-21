using CaptureKit.Abstractions;
using CaptureTool.Application.Abstractions.Capture;
using CaptureTool.Domain.Capture;
using FluentAssertions;
using Moq;

namespace CaptureTool.Infrastructure.Capture.Windows.Tests;

[TestClass]
public sealed class WindowsAudioRecorderTests
{
    [TestMethod]
    public void RecordedCallbacks_KeepSessionIdentityIncludeFinalFramesAndIgnoreRetiredRegistrations()
    {
        var session = new Mock<IRecordedAudioCaptureSession>();
        EventHandler<AudioSampleRecordedEventArgs>? handler = null;
        session.SetupAdd(s => s.SampleRecorded += It.IsAny<EventHandler<AudioSampleRecordedEventArgs>>())
            .Callback<EventHandler<AudioSampleRecordedEventArgs>>(value => handler = value);
        var service = new Mock<IAudioCaptureService>();
        service.Setup(s => s.CreateSession(It.IsAny<AudioCaptureOptions>())).Returns(session.Object);
        var recorder = new WindowsAudioRecorder(service.Object);
        var received = new List<AudioCaptureFrameBlock>();
        recorder.AudioFramesCaptured += (_, value) => received.Add(value);
        Guid id = Guid.NewGuid();
        var sample = new RecordedAudioSampleData { SampleRate = 1000, NumFrames = 20 };
        session.Setup(s => s.Start()).Callback(() => handler!(session.Object, new(sample)));
        session.Setup(s => s.Stop()).Callback(() =>
        {
            sample.FirstFrame = 20;
            handler!(session.Object, new(sample));
        }).Returns(new AudioCaptureResult("capture.wav"));

        recorder.StartCapture(new("capture.wav", true, SessionId: id));
        recorder.StopCapture();
        handler!(session.Object, new(sample));

        received.Should().HaveCount(2).And.OnlyContain(block => block.SessionId == id);
        received.Select(block => block.Frames.FirstFrame).Should().Equal(0, 20);
        session.Verify(s => s.Dispose(), Times.Once);
    }

    [TestMethod]
    public void FailedStop_DisposesSessionAndDoesNotReturnAnAudioFile()
    {
        var session = new Mock<IRecordedAudioCaptureSession>();
        session.Setup(s => s.Stop()).Throws(new IOException("write failed"));
        var service = new Mock<IAudioCaptureService>();
        service.Setup(s => s.CreateSession(It.IsAny<AudioCaptureOptions>())).Returns(session.Object);
        var recorder = new WindowsAudioRecorder(service.Object);
        recorder.StartCapture(new("capture.wav", true));
        recorder.Invoking(value => value.StopCapture()).Should().Throw<IOException>();
        session.Verify(s => s.Dispose(), Times.Once);
        recorder.Invoking(value => value.StopCapture()).Should().Throw<InvalidOperationException>();
    }

    [TestMethod]
    [DataRow(AudioFileFormat.Wav, AudioRecordingFormat.Wav, "capture.wav")]
    [DataRow(AudioFileFormat.Mp3, AudioRecordingFormat.Mp3, "capture.MP3")]
    public void StartCapture_MapsTheRequestedFormatAndReturnsTheFinalizedResult(
        AudioFileFormat format, AudioRecordingFormat expected, string path)
    {
        var session = new Mock<IRecordedAudioCaptureSession>();
        var service = new Mock<IAudioCaptureService>();
        service.Setup(s => s.CreateSession(It.IsAny<AudioCaptureOptions>())).Returns(session.Object);
        var recorder = new WindowsAudioRecorder(service.Object);
        string completed = Path.GetFullPath(path);
        session.Setup(s => s.Stop()).Returns(new AudioCaptureResult(completed));

        recorder.StartCapture(new(path, false, "mic", 36, Format: format));

        service.Verify(s => s.CreateSession(It.Is<AudioCaptureOptions>(o =>
            o.Format == expected && o.OutputPath == path && !o.CaptureAudio &&
            o.AudioInputSourceId == "mic" && o.AudioInputVolumePercentage == 36)), Times.Once);
        recorder.StopCapture().FilePath.Should().Be(completed);
        session.Verify(s => s.Dispose(), Times.Once);
    }

    [TestMethod]
    [DataRow("capture.wav", AudioFileFormat.Mp3)]
    [DataRow("capture.mp3", AudioFileFormat.Wav)]
    [DataRow("capture.wav", (AudioFileFormat)42)]
    public void StartCapture_RejectsUnknownOrMismatchedFormats(string path, AudioFileFormat format)
    {
        var service = new Mock<IAudioCaptureService>();
        var recorder = new WindowsAudioRecorder(service.Object);
        recorder.Invoking(r => r.StartCapture(new(path, true, Format: format))).Should().Throw<ArgumentException>();
        service.Verify(s => s.CreateSession(It.IsAny<AudioCaptureOptions>()), Times.Never);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void CancelCapture_DiscardsWithoutStopAndReleasesTheSessionEvenOnFailure(bool fail)
    {
        var session = new Mock<IRecordedAudioCaptureSession>();
        if (fail) session.Setup(s => s.Cancel()).Throws(new IOException("cancel failed"));
        var service = new Mock<IAudioCaptureService>();
        service.Setup(s => s.CreateSession(It.IsAny<AudioCaptureOptions>())).Returns(session.Object);
        var recorder = new WindowsAudioRecorder(service.Object);
        recorder.StartCapture(new("capture.mp3", false, Format: AudioFileFormat.Mp3));

        if (fail) recorder.Invoking(r => r.CancelCapture()).Should().Throw<IOException>();
        else recorder.CancelCapture();

        session.Verify(s => s.Cancel(), Times.Once);
        session.Verify(s => s.Stop(), Times.Never);
        session.Verify(s => s.Dispose(), Times.Once);
        recorder.Invoking(r => r.StopCapture()).Should().Throw<InvalidOperationException>();
    }

    [TestMethod]
    public void StartCapture_ShouldPassDesktopAudioAndInputSourceSeparately()
    {
        AudioCaptureOptions? capturedOptions = null;
        Mock<IRecordedAudioCaptureSession> session = new();
        Mock<IAudioCaptureService> service = new();
        service
            .Setup(captureService => captureService.CreateSession(It.IsAny<AudioCaptureOptions>()))
            .Callback<AudioCaptureOptions>(options => capturedOptions = options)
            .Returns(session.Object);
        WindowsAudioRecorder recorder = new(service.Object);

        recorder.StartCapture(new AudioCaptureRecordingOptions(
            @"C:\Temp\capture.wav",
            CaptureDesktopAudio: false,
            AudioInputSourceId: "microphone",
            AudioInputVolumePercentage: 37));

        capturedOptions.Should().NotBeNull();
        capturedOptions!.CaptureAudio.Should().BeFalse();
        capturedOptions.AudioInputSourceId.Should().Be("microphone");
        capturedOptions.AudioInputVolumePercentage.Should().Be(37);
    }

    [TestMethod]
    public void MicrophoneChangesWhileRecording_ShouldNotToggleDesktopAudio()
    {
        Mock<IRecordedAudioCaptureSession> session = new();
        Mock<IAudioCaptureService> service = new();
        service
            .Setup(captureService => captureService.CreateSession(It.IsAny<AudioCaptureOptions>()))
            .Returns(session.Object);
        WindowsAudioRecorder recorder = new(service.Object);

        recorder.StartCapture(new AudioCaptureRecordingOptions(@"C:\Temp\capture.wav", true, "microphone"));
        recorder.SetAudioInputSource("microphone");
        recorder.SetAudioInputSource(null);

        session.Verify(captureSession => captureSession.SetAudioInputSource("microphone"), Times.Once);
        session.Verify(captureSession => captureSession.SetAudioInputSource(null), Times.Once);
        session.Verify(captureSession => captureSession.SetAudioCaptureEnabled(It.IsAny<bool>()), Times.Never);
    }

    [TestMethod]
    public void SetDesktopAudioWhileRecording_ShouldOnlyUpdateDesktopAudio()
    {
        Mock<IRecordedAudioCaptureSession> session = new();
        Mock<IAudioCaptureService> service = new();
        service
            .Setup(captureService => captureService.CreateSession(It.IsAny<AudioCaptureOptions>()))
            .Returns(session.Object);
        WindowsAudioRecorder recorder = new(service.Object);

        recorder.StartCapture(new AudioCaptureRecordingOptions(@"C:\Temp\capture.wav", true));
        recorder.SetDesktopAudioEnabled(false);

        session.Verify(captureSession => captureSession.SetAudioCaptureEnabled(false), Times.Once);
        session.Verify(captureSession => captureSession.SetAudioInputSource(It.IsAny<string?>()), Times.Never);
    }
}
