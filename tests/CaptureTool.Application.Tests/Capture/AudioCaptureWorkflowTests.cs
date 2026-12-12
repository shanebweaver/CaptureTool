using CaptureTool.Application.Abstractions.Capture;
using CaptureTool.Application.Abstractions.Clipboard;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Library.RecentCaptures;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Settings;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.TaskEnvironment;
using CaptureTool.Application.Capture;
using CaptureTool.Application.Capture.Audio;
using CaptureTool.Domain.Capture;
using CaptureTool.Domain.FileSystem;
using FluentAssertions;
using Moq;

namespace CaptureTool.Application.Tests.Capture;

[TestClass]
public sealed class AudioCaptureWorkflowTests
{
    [TestMethod]
    public void AudioCaptureSession_WhenMicrophoneIsMuted_OmitsActiveInputFromRecordingOptions()
    {
        AudioCaptureSettings settings = AudioCaptureSettings.Default
            .WithAudioInputSource("microphone-id")
            .WithMuted(true);
        var session = new AudioCaptureSession(@"C:\Temp\capture.wav", settings);

        AudioCaptureRecordingOptions options = session.CreateRecordingOptions();

        options.AudioInputSourceId.Should().BeNull();
    }

    [TestMethod]
    public void StartCapture_WhenStopped_StartsRecorderAndRaisesStateChanged()
    {
        var recorder = new Mock<IAudioRecorder>();
        AudioCaptureWorkflow workflow = CreateWorkflow(recorder);
        AudioCaptureStateChange? raisedState = null;
        workflow.CaptureStateChanged += (_, state) => raisedState = state;

        workflow.StartCapture();

        workflow.IsRecording.Should().BeTrue();
        workflow.CaptureState.Should().Be(AudioCaptureState.Recording);
        raisedState!.State.Should().Be(AudioCaptureState.Recording);
        raisedState.SessionId.Should().Be(workflow.SessionId!.Value);
        recorder.Verify(service => service.StartCapture(It.Is<AudioCaptureRecordingOptions>(options =>
            options.OutputPath.EndsWith(".wav") &&
            options.CaptureDesktopAudio)), Times.Once);
    }

    [TestMethod]
    public void StartCapture_WhenAlreadyRecording_Throws()
    {
        AudioCaptureWorkflow workflow = CreateWorkflow(new Mock<IAudioRecorder>());

        workflow.StartCapture();

        workflow.Invoking(service => service.StartCapture()).Should().Throw<InvalidOperationException>();
    }

    [TestMethod]
    public void StartCapture_WhenRecorderFails_ClearsSession()
    {
        var recorder = new Mock<IAudioRecorder>();
        recorder
            .Setup(service => service.StartCapture(It.IsAny<AudioCaptureRecordingOptions>()))
            .Throws(new InvalidOperationException("failed"));
        var fileSystem = new Mock<IFileSystem>();
        AudioCaptureWorkflow workflow = CreateWorkflow(recorder, fileSystem: fileSystem);

        workflow.Invoking(service => service.StartCapture()).Should().Throw<InvalidOperationException>();

        workflow.IsRecording.Should().BeFalse();
        workflow.CaptureState.Should().Be(AudioCaptureState.Stopped);
        fileSystem.Verify(
            service => service.DeleteFile(It.Is<string>(path => path.EndsWith(".wav", StringComparison.Ordinal))),
            Times.Once);
    }

    [TestMethod]
    public void StartCapture_AppliesDefaultDesktopAudioSetting()
    {
        var recorder = new Mock<IAudioRecorder>();
        Mock<ISettingsService> settings = CreateSettings(defaultDesktopAudioEnabled: false);
        AudioCaptureWorkflow workflow = CreateWorkflow(recorder, settings: settings);

        workflow.StartCapture();

        workflow.IsDesktopAudioEnabled.Should().BeFalse();
        recorder.Verify(service => service.StartCapture(It.Is<AudioCaptureRecordingOptions>(options =>
            !options.CaptureDesktopAudio)), Times.Once);
    }

    [TestMethod]
    public void StartCapture_AppliesSelectedAudioInputSource()
    {
        var recorder = new Mock<IAudioRecorder>();
        AudioCaptureWorkflow workflow = CreateWorkflow(recorder);
        workflow.SelectAudioInputSource("microphone-id");

        workflow.StartCapture();

        recorder.Verify(service => service.StartCapture(It.Is<AudioCaptureRecordingOptions>(options =>
            options.AudioInputSourceId == "microphone-id")), Times.Once);
    }

    [TestMethod]
    public void PauseCapture_WhenRecording_TogglesPauseAndResume()
    {
        var recorder = new Mock<IAudioRecorder>();
        AudioCaptureWorkflow workflow = CreateWorkflow(recorder);
        List<AudioCaptureStateChange> raisedStates = [];
        workflow.CaptureStateChanged += (_, state) => raisedStates.Add(state);

        workflow.StartCapture();
        workflow.PauseCapture();
        workflow.PauseCapture();

        workflow.IsPaused.Should().BeFalse();
        raisedStates.Select(change => change.State).Should().Equal(
            AudioCaptureState.Recording,
            AudioCaptureState.Paused,
            AudioCaptureState.Recording);
        recorder.Verify(service => service.Pause(), Times.Once);
        recorder.Verify(service => service.Resume(), Times.Once);
    }

    [TestMethod]
    public void PauseCapture_WhenNotRecording_Throws()
    {
        AudioCaptureWorkflow workflow = CreateWorkflow(new Mock<IAudioRecorder>());

        workflow.Invoking(service => service.PauseCapture()).Should().Throw<InvalidOperationException>();
    }

    [TestMethod]
    public void StopCapture_WhenRecording_StopsRecorderReturnsFileAndRaisesCapturedEvent()
    {
        var recorder = new Mock<IAudioRecorder>();
        var audioFile = new AudioFile(@"C:\Temp\capture.wav");
        recorder.Setup(service => service.StopCapture()).Returns(audioFile);
        AudioCaptureWorkflow workflow = CreateWorkflow(recorder);
        AudioFile? raisedFile = null;
        AudioCaptureStateChange? terminalState = null;
        bool? wasRecordingWhenStoppedWasRaised = null;
        int terminalStateCount = 0;
        workflow.NewAudioCaptured += (_, file) => raisedFile = file;
        workflow.StartCapture();
        workflow.CaptureStateChanged += (_, change) =>
        {
            if (change.State != AudioCaptureState.Stopped) return;
            terminalStateCount++;
            terminalState = change;
            wasRecordingWhenStoppedWasRaised = workflow.IsRecording;
        };

        AudioFile stoppedFile = workflow.StopCapture();

        workflow.CaptureState.Should().Be(AudioCaptureState.Stopped);
        terminalState!.State.Should().Be(AudioCaptureState.Stopped);
        terminalState.Failure.Should().BeNull();
        terminalStateCount.Should().Be(1);
        wasRecordingWhenStoppedWasRaised.Should().BeFalse();
        stoppedFile.Should().BeSameAs(audioFile);
        raisedFile.Should().BeSameAs(audioFile);
        recorder.Verify(service => service.StopCapture(), Times.Once);
    }

    [TestMethod]
    public void StopCapture_WhenRecorderFails_PublishesTerminalFailureAfterClearingSession()
    {
        var stopException = new InvalidOperationException("Recorder finalization failed.");
        var recorder = new Mock<IAudioRecorder>();
        recorder.Setup(service => service.StopCapture()).Throws(stopException);
        AudioCaptureWorkflow workflow = CreateWorkflow(recorder);
        AudioCaptureStateChange? terminalState = null;
        bool? wasRecordingWhenStoppedWasRaised = null;
        bool capturedFileRaised = false;
        int terminalStateCount = 0;
        workflow.NewAudioCaptured += (_, _) => capturedFileRaised = true;
        workflow.StartCapture();
        workflow.CaptureStateChanged += (_, change) =>
        {
            if (change.State != AudioCaptureState.Stopped) return;
            terminalStateCount++;
            terminalState = change;
            wasRecordingWhenStoppedWasRaised = workflow.IsRecording;
        };

        workflow.Invoking(service => service.StopCapture()).Should().Throw<InvalidOperationException>()
            .Which.Should().BeSameAs(stopException);

        workflow.CaptureState.Should().Be(AudioCaptureState.Stopped);
        workflow.IsRecording.Should().BeFalse();
        terminalState.Should().NotBeNull();
        terminalState!.State.Should().Be(AudioCaptureState.Stopped);
        terminalStateCount.Should().Be(1);
        terminalState.Failure.Should().Be(new AudioCaptureFailure(
            AudioCaptureFailureStage.RecorderStop,
            stopException.Message));
        wasRecordingWhenStoppedWasRaised.Should().BeFalse();
        capturedFileRaised.Should().BeFalse();
    }

    [TestMethod]
    public void StopCapture_WhenPostProcessingFails_PublishesTerminalPostProcessingFailure()
    {
        var postProcessingException = new InvalidOperationException("Recent capture catalog failed.");
        var recorder = new Mock<IAudioRecorder>();
        var audioFile = new AudioFile(@"C:\Temp\capture.wav");
        recorder.Setup(service => service.StopCapture()).Returns(audioFile);
        var recentCaptureCatalog = new Mock<IRecentCaptureCatalog>();
        recentCaptureCatalog
            .Setup(catalog => catalog.RecordCaptured(audioFile.FilePath, CaptureFileType.Audio))
            .Throws(postProcessingException);
        AudioCaptureWorkflow workflow = CreateWorkflow(
            recorder,
            recentCaptureCatalog: recentCaptureCatalog);
        AudioCaptureStateChange? terminalState = null;
        AudioFile? raisedFile = null;
        int terminalStateCount = 0;
        workflow.NewAudioCaptured += (_, file) => raisedFile = file;
        workflow.StartCapture();
        workflow.CaptureStateChanged += (_, change) =>
        {
            if (change.State != AudioCaptureState.Stopped) return;
            terminalStateCount++;
            terminalState = change;
        };

        workflow.Invoking(service => service.StopCapture()).Should().Throw<InvalidOperationException>()
            .Which.Should().BeSameAs(postProcessingException);

        workflow.CaptureState.Should().Be(AudioCaptureState.Stopped);
        workflow.IsRecording.Should().BeFalse();
        raisedFile.Should().BeSameAs(audioFile);
        terminalState.Should().NotBeNull();
        terminalState!.State.Should().Be(AudioCaptureState.Stopped);
        terminalStateCount.Should().Be(1);
        terminalState.Failure.Should().Be(new AudioCaptureFailure(
            AudioCaptureFailureStage.PostProcessing,
            postProcessingException.Message));
    }

    [TestMethod]
    public void CancelCapture_WhenRecording_StopsRecorderDeletesTempFileAndDoesNotRaiseCapturedEvent()
    {
        var recorder = new Mock<IAudioRecorder>();
        var audioFile = new AudioFile(@"C:\Temp\CaptureTool_AudioCapture_2026-01-02_030405.wav");
        recorder.Setup(service => service.StopCapture()).Returns(audioFile);
        var fileSystem = new Mock<IFileSystem>();
        fileSystem.Setup(service => service.FileExists(audioFile.FilePath)).Returns(true);
        AudioCaptureWorkflow workflow = CreateWorkflow(recorder, fileSystem: fileSystem);
        AudioFile? raisedFile = null;
        AudioCaptureStateChange? raisedState = null;
        workflow.NewAudioCaptured += (_, file) => raisedFile = file;
        workflow.CaptureStateChanged += (_, state) => raisedState = state;
        workflow.StartCapture();

        workflow.CancelCapture();

        workflow.CaptureState.Should().Be(AudioCaptureState.Stopped);
        raisedState!.State.Should().Be(AudioCaptureState.Stopped);
        raisedState.Failure.Should().BeNull();
        raisedFile.Should().BeNull();
        recorder.Verify(service => service.StopCapture(), Times.Once);
        fileSystem.Verify(service => service.DeleteFile(audioFile.FilePath), Times.Once);
    }

    [TestMethod]
    public async Task StopCapture_WhenAutoSaveAndCopyEnabled_PostProcessesCompletedAudio()
    {
        var recorder = new Mock<IAudioRecorder>();
        var audioFile = new AudioFile(@"C:\Temp\capture.wav");
        recorder.Setup(service => service.StopCapture()).Returns(audioFile);
        Mock<ISettingsService> settings = CreateSettings(autoSave: true, autoCopy: true, audioFolder: @"C:\Audio");
        var fileSystem = new Mock<IFileSystem>();
        var clipboard = new Mock<IClipboardService>();
        var recentCaptureCatalog = new Mock<IRecentCaptureCatalog>();
        TaskCompletionSource<object?> copied = new(TaskCreationOptions.RunContinuationsAsynchronously);
        clipboard
            .Setup(service => service.CopyFileAsync(It.Is<ClipboardFile>(file => file.FilePath == audioFile.FilePath)))
            .Callback(() => copied.TrySetResult(null))
            .Returns(Task.CompletedTask);
        AudioCaptureWorkflow workflow = CreateWorkflow(
            recorder,
            settings: settings,
            fileSystem: fileSystem,
            clipboard: clipboard,
            recentCaptureCatalog: recentCaptureCatalog);

        workflow.StartCapture();
        workflow.StopCapture();

        fileSystem.Verify(
            service => service.CopyFile(
                audioFile.FilePath,
                It.Is<string>(path => path.StartsWith(@"C:\Audio", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".wav")),
                false),
            Times.Once);
        await copied.Task.WaitAsync(TimeSpan.FromSeconds(1), CancellationToken.None);
        recentCaptureCatalog.Verify(
            catalog => catalog.RecordCaptured(audioFile.FilePath, CaptureFileType.Audio),
            Times.Once);
        recentCaptureCatalog.Verify(
            catalog => catalog.ReplacePath(
                audioFile.FilePath,
                It.Is<string>(path => path.StartsWith(@"C:\Audio", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".wav"))),
            Times.Once);
    }

    [TestMethod]
    public void AcceptedFrames_AreForwardedDuringStartResumeAndStopWithTheSameIdentity()
    {
        var recorder = new Mock<IAudioRecorder>();
        AudioCaptureWorkflow workflow = CreateWorkflow(recorder);
        var received = new List<AudioCaptureFrameBlock>();
        Guid announced = Guid.Empty;
        workflow.CaptureStateChanged += (_, change) => announced = change.SessionId;
        workflow.AudioFramesCaptured += (_, block) => received.Add(block);
        void Emit(long frame) => recorder.Raise(service => service.AudioFramesCaptured += null,
            recorder.Object, new AudioCaptureFrameBlock(announced, new(frame, 10, 1000, .5)));
        recorder.Setup(service => service.StartCapture(It.IsAny<AudioCaptureRecordingOptions>()))
            .Callback<AudioCaptureRecordingOptions>(options =>
            {
                announced.Should().Be(options.SessionId).And.NotBeEmpty();
                Emit(0);
            });
        recorder.Setup(service => service.Resume()).Callback(() => Emit(10));
        recorder.Setup(service => service.StopCapture()).Callback(() =>
        {
            workflow.CaptureState.Should().Be(AudioCaptureState.Finalizing);
            Emit(20);
        }).Returns(new AudioFile(@"C:\Temp\capture.wav"));

        workflow.StartCapture();
        workflow.PauseCapture();
        workflow.PauseCapture();
        workflow.StopCapture();
        Emit(30);

        received.Select(block => block.Frames.FirstFrame).Should().Equal(0, 10, 20);
        received.Select(block => block.SessionId).Distinct().Should().ContainSingle();
    }

    [TestMethod]
    public void Restart_IgnoresFramesFromThePreviousRecording()
    {
        var recorder = new Mock<IAudioRecorder>();
        recorder.Setup(service => service.StopCapture()).Returns(new AudioFile(@"C:\Temp\capture.wav"));
        AudioCaptureWorkflow workflow = CreateWorkflow(recorder);
        var received = new List<AudioCaptureFrameBlock>();
        workflow.AudioFramesCaptured += (_, block) => received.Add(block);
        workflow.StartCapture();
        Guid oldId = workflow.SessionId!.Value;
        workflow.StopCapture();
        workflow.StartCapture();

        recorder.Raise(service => service.AudioFramesCaptured += null, recorder.Object,
            new AudioCaptureFrameBlock(oldId, new(0, 10, 1000, 1)));

        received.Should().BeEmpty();
        workflow.SessionId.Should().NotBe(oldId);
    }

    [TestMethod]
    public void StopCapture_WhenNotRecording_Throws()
    {
        AudioCaptureWorkflow workflow = CreateWorkflow(new Mock<IAudioRecorder>());

        workflow.Invoking(service => service.StopCapture()).Should().Throw<InvalidOperationException>();
    }

    [TestMethod]
    public void ToggleMute_TogglesMutedStateAndRaisesEvent()
    {
        var recorder = new Mock<IAudioRecorder>();
        AudioCaptureWorkflow workflow = CreateWorkflow(recorder);
        bool? raisedValue = null;
        workflow.MutedStateChanged += (_, value) => raisedValue = value;
        workflow.StartCapture();

        workflow.ToggleMute();

        workflow.IsMuted.Should().BeTrue();
        raisedValue.Should().BeTrue();
        recorder.Verify(service => service.SetAudioInputSource(null), Times.Once);
    }

    [TestMethod]
    public void ToggleLocalAudio_TogglesDesktopAudioStateAndRaisesEvent()
    {
        var recorder = new Mock<IAudioRecorder>();
        AudioCaptureWorkflow workflow = CreateWorkflow(recorder);
        recorder
            .Setup(service => service.SetDesktopAudioEnabled(false))
            .Callback(() => workflow.IsDesktopAudioEnabled.Should().BeTrue());
        bool? raisedValue = null;
        workflow.DesktopAudioStateChanged += (_, value) => raisedValue = value;
        workflow.StartCapture();

        workflow.IsDesktopAudioEnabled.Should().BeTrue();

        workflow.ToggleLocalAudio();

        workflow.IsDesktopAudioEnabled.Should().BeFalse();
        raisedValue.Should().BeFalse();
        recorder.Verify(service => service.SetDesktopAudioEnabled(false), Times.Once);
    }

    [TestMethod]
    public void SelectAudioInputSource_ShouldNormalizeSourceAndUpdateRecorder()
    {
        var recorder = new Mock<IAudioRecorder>();
        AudioCaptureWorkflow workflow = CreateWorkflow(recorder);
        workflow.StartCapture();
        List<string?> raisedSources = [];
        workflow.AudioInputSourceChanged += (_, sourceId) => raisedSources.Add(sourceId);

        workflow.SelectAudioInputSource("microphone");
        workflow.SelectAudioInputSource(" ");

        workflow.SelectedAudioInputSourceId.Should().BeNull();
        raisedSources.Should().Equal("microphone", null);
        recorder.Verify(service => service.SetAudioInputSource("microphone"), Times.Once);
        recorder.Verify(service => service.SetAudioInputSource(null), Times.Once);
    }

    [TestMethod]
    public void AudioRoutingChanges_WhenIdle_DoNotCallRecorder()
    {
        var recorder = new Mock<IAudioRecorder>();
        AudioCaptureWorkflow workflow = CreateWorkflow(recorder);

        workflow.ToggleLocalAudio();
        workflow.SelectAudioInputSource("microphone");
        workflow.ToggleMute();

        recorder.Verify(service => service.SetDesktopAudioEnabled(It.IsAny<bool>()), Times.Never);
        recorder.Verify(service => service.SetAudioInputSource(It.IsAny<string?>()), Times.Never);
    }

    [TestMethod]
    public void ToggleLocalAudio_WhenRecorderRejectsChange_PreservesStateAndDoesNotRaiseEvent()
    {
        var recorder = new Mock<IAudioRecorder>();
        recorder
            .Setup(service => service.SetDesktopAudioEnabled(false))
            .Throws(new InvalidOperationException("Platform rejected desktop audio change."));
        AudioCaptureWorkflow workflow = CreateWorkflow(recorder);
        workflow.StartCapture();
        bool eventRaised = false;
        workflow.DesktopAudioStateChanged += (_, _) => eventRaised = true;

        workflow.Invoking(service => service.ToggleLocalAudio()).Should().Throw<InvalidOperationException>();

        workflow.IsDesktopAudioEnabled.Should().BeTrue();
        eventRaised.Should().BeFalse();
    }

    [TestMethod]
    public void ToggleMute_WhenRecorderRejectsChange_PreservesStateAndDoesNotRaiseEvent()
    {
        var recorder = new Mock<IAudioRecorder>();
        recorder
            .Setup(service => service.SetAudioInputSource(null))
            .Throws(new InvalidOperationException("Platform rejected mute change."));
        AudioCaptureWorkflow workflow = CreateWorkflow(recorder);
        workflow.SelectAudioInputSource("microphone");
        workflow.StartCapture();
        bool eventRaised = false;
        workflow.MutedStateChanged += (_, _) => eventRaised = true;

        workflow.Invoking(service => service.ToggleMute()).Should().Throw<InvalidOperationException>();

        workflow.IsMuted.Should().BeFalse();
        workflow.SelectedAudioInputSourceId.Should().Be("microphone");
        eventRaised.Should().BeFalse();
    }

    [TestMethod]
    public void SelectAudioInputSource_WhenRecorderRejectsChange_PreservesStateAndDoesNotRaiseEvent()
    {
        var recorder = new Mock<IAudioRecorder>();
        recorder
            .Setup(service => service.SetAudioInputSource("new-microphone"))
            .Throws(new InvalidOperationException("Platform rejected source change."));
        AudioCaptureWorkflow workflow = CreateWorkflow(recorder);
        workflow.SelectAudioInputSource("original-microphone");
        workflow.StartCapture();
        bool eventRaised = false;
        workflow.AudioInputSourceChanged += (_, _) => eventRaised = true;

        workflow.Invoking(service => service.SelectAudioInputSource("new-microphone"))
            .Should().Throw<InvalidOperationException>();

        workflow.SelectedAudioInputSourceId.Should().Be("original-microphone");
        eventRaised.Should().BeFalse();
    }

    private static AudioCaptureWorkflow CreateWorkflow(
        Mock<IAudioRecorder> recorder,
        Mock<ISettingsService>? settings = null,
        Mock<IStorageService>? storage = null,
        Mock<IFileSystem>? fileSystem = null,
        Mock<IClipboardService>? clipboard = null,
        Mock<IRecentCaptureCatalog>? recentCaptureCatalog = null)
    {
        settings ??= CreateSettings();
        fileSystem ??= new Mock<IFileSystem>();

        storage ??= new Mock<IStorageService>();
        storage.Setup(service => service.GetApplicationRetainedCaptureFolderPath()).Returns(@"C:\Captures");
        storage.Setup(service => service.GetSystemDefaultMusicFolderPath()).Returns(@"C:\Music");

        var taskEnvironment = new Mock<ITaskEnvironment>();
        taskEnvironment
            .Setup(environment => environment.TryExecute(It.IsAny<Action>()))
            .Callback<Action>(action => action())
            .Returns(true);

        AudioCaptureFileNameGenerator fileNameGenerator = new(TestClock.Instance);
        var fileAllocator = new CaptureFileAllocator(fileSystem.Object);
        AudioCapturePostProcessor postProcessor = new(
            clipboard?.Object ?? Mock.Of<IClipboardService>(),
            fileAllocator,
            settings.Object,
            storage.Object,
            taskEnvironment.Object,
            Mock.Of<ILogService>(),
            fileNameGenerator,
            recentCaptureCatalog?.Object ?? Mock.Of<IRecentCaptureCatalog>());

        return new AudioCaptureWorkflow(
            recorder.Object,
            fileSystem.Object,
            settings.Object,
            storage.Object,
            fileAllocator,
            new AudioCaptureStateStore(),
            postProcessor,
            fileNameGenerator);
    }

    private static Mock<ISettingsService> CreateSettings(
        bool defaultDesktopAudioEnabled = true,
        bool autoSave = false,
        bool autoCopy = false,
        string audioFolder = "")
    {
        var settings = new Mock<ISettingsService>();
        settings
            .Setup(service => service.Get(CaptureToolSettings.Settings_AudioCapture_DefaultLocalAudioEnabled))
            .Returns(defaultDesktopAudioEnabled);
        settings
            .Setup(service => service.Get(CaptureToolSettings.Settings_AudioCapture_AutoSave))
            .Returns(autoSave);
        settings
            .Setup(service => service.Get(CaptureToolSettings.Settings_AudioCapture_AutoCopy))
            .Returns(autoCopy);
        settings
            .Setup(service => service.Get(CaptureToolSettings.Settings_AudioCapture_AutoSaveFolder))
            .Returns(audioFolder);
        return settings;
    }
}
