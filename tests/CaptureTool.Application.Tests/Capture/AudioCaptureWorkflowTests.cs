using CaptureTool.Application.Abstractions.Analysis;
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
        var session = new AudioCaptureSession(@"C:\Temp\capture.wav", settings, AudioFileFormat.Wav);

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
    public void CancelCapture_WhenRecording_CancelsRecorderDeletesReservedWavAndDoesNotRaiseCapturedEvent()
    {
        var recorder = new Mock<IAudioRecorder>();
        string? reserved = null;
        var fileSystem = new Mock<IFileSystem>();
        fileSystem.Setup(f => f.CreateEmptyFile(It.IsAny<string>())).Callback<string>(p => reserved = p);
        fileSystem.Setup(service => service.FileExists(It.IsAny<string>())).Returns(true);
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
        recorder.Verify(service => service.CancelCapture(), Times.Once);
        recorder.Verify(service => service.StopCapture(), Times.Never);
        fileSystem.Verify(service => service.DeleteFile(reserved!), Times.Once);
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
        await workflow.PendingAutoSaves;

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
            catalog => catalog.UpdateAutoSavePath(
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

    [TestMethod]
    [DataRow(".mp3", AudioFileFormat.Mp3, true)]
    [DataRow(".MP3", AudioFileFormat.Mp3, false)]
    [DataRow(".wav", AudioFileFormat.Wav, true)]
    [DataRow(".wav", AudioFileFormat.Wav, false)]
    [DataRow("invalid", AudioFileFormat.Wav, true)]
    [DataRow(null, AudioFileFormat.Wav, false)]
    public async Task Recording_UsesStartFormatThroughFinalizationAndAllOutputs(
        string? stored, AudioFileFormat expected, bool autoSave)
    {
        var recorder = new Mock<IAudioRecorder>();
        var fileSystem = new Mock<IFileSystem>();
        var clipboard = new Mock<IClipboardService>();
        var catalog = new Mock<IRecentCaptureCatalog>();
        var memory = new Mock<ICaptureMemoryService>();
        var settings = CreateSettings(autoSave: autoSave, autoCopy: true);
        settings.Setup(s => s.Get(CaptureToolSettings.Settings_AudioCapture_DefaultSaveFormat)).Returns(() => stored!);
        var workflow = CreateWorkflow(recorder, settings, fileSystem: fileSystem,
            clipboard: clipboard, recentCaptureCatalog: catalog, memory: memory);
        AudioCaptureRecordingOptions started = default;
        recorder.Setup(r => r.StartCapture(It.IsAny<AudioCaptureRecordingOptions>()))
            .Callback<AudioCaptureRecordingOptions>(options => started = options);
        var order = new List<string>();
        recorder.Setup(r => r.StopCapture()).Returns(() =>
        {
            workflow.CaptureState.Should().Be(AudioCaptureState.Finalizing);
            order.Add("finalized");
            return new AudioFile(started.OutputPath);
        });
        workflow.NewAudioCaptured += (_, file) =>
        {
            file.FilePath.Should().Be(started.OutputPath);
            order.Add("published");
        };
        memory.Setup(m => m.RegisterCaptureAsync(It.IsAny<CaptureAsset>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("analysis")).Returns(Task.CompletedTask);
        catalog.Setup(c => c.RecordCaptured(It.IsAny<string>(), CaptureFileType.Audio))
            .Callback(() => order.Add("recent"));

        workflow.StartCapture();
        string retained = started.OutputPath;
        started.Format.Should().Be(expected);
        retained.Should().StartWith(@"C:\Captures\").And.EndWith(expected.GetExtension());
        fileSystem.Verify(f => f.CreateEmptyFile(retained), expected == AudioFileFormat.Wav ? Times.Once() : Times.Never());
        var next = expected == AudioFileFormat.Mp3 ? AudioFileFormat.Wav : AudioFileFormat.Mp3;
        stored = next.GetExtension();
        workflow.PauseCapture();
        workflow.ToggleLocalAudio();
        workflow.PauseCapture();
        workflow.StopCapture().FilePath.Should().Be(retained);
        await workflow.PendingAutoSaves;

        order.Should().Equal("finalized", "published", "analysis", "recent");
        settings.Verify(s => s.Get(CaptureToolSettings.Settings_AudioCapture_DefaultSaveFormat), Times.Once);
        memory.Verify(m => m.RegisterCaptureAsync(It.Is<CaptureAsset>(a =>
            a.SourcePath == retained && a.MediaType == CaptureFileType.Audio &&
            a.SourceOwnership == CaptureSourceOwnership.Application), It.IsAny<CancellationToken>()), Times.Once);
        clipboard.Verify(c => c.CopyFileAsync(It.Is<ClipboardFile>(f => f.FilePath == retained)), Times.Once);
        catalog.Verify(c => c.RecordCaptured(retained, CaptureFileType.Audio), Times.Once);
        fileSystem.Verify(f => f.DeleteFile(It.IsAny<string>()), Times.Never);
        if (autoSave)
        {
            var copy = fileSystem.Invocations.Single(i => i.Method.Name == nameof(IFileSystem.CopyFile));
            var saved = (string)copy.Arguments[1]!;
            saved.Should().StartWith(@"C:\Music\").And.EndWith(expected.GetExtension());
            fileSystem.Verify(f => f.CopyFile(retained, saved, false), Times.Once);
            catalog.Verify(c => c.UpdateAutoSavePath(retained, saved), Times.Once);
            memory.Verify(m => m.SetPreferredPathAsync(retained, saved, It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            fileSystem.Verify(f => f.CopyFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
            catalog.Verify(c => c.UpdateAutoSavePath(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        workflow.StartCapture();
        started.Format.Should().Be(next);
        started.OutputPath.Should().NotBe(retained).And.EndWith(next.GetExtension());
        workflow.CancelCapture();
    }

    [TestMethod]
    [DataRow("start")]
    [DataRow("stop")]
    [DataRow("cancel")]
    [DataRow("cancelFailure")]
    public void Mp3FailureOrCancel_NeverPublishesOrDeletesAnUnownedTarget(string operation)
    {
        var recorder = new Mock<IAudioRecorder>();
        var settings = CreateSettings(autoSave: true, autoCopy: true);
        settings.Setup(s => s.Get(CaptureToolSettings.Settings_AudioCapture_DefaultSaveFormat)).Returns(".mp3");
        var files = new Mock<IFileSystem>();
        var clipboard = new Mock<IClipboardService>();
        var catalog = new Mock<IRecentCaptureCatalog>();
        var memory = new Mock<ICaptureMemoryService>();
        var workflow = CreateWorkflow(recorder, settings, fileSystem: files,
            clipboard: clipboard, recentCaptureCatalog: catalog, memory: memory);
        bool published = false;
        workflow.NewAudioCaptured += (_, _) => published = true;
        AudioCaptureStateChange? terminal = null;
        workflow.CaptureStateChanged += (_, change) => terminal = change;

        if (operation == "start")
        {
            recorder.Setup(r => r.StartCapture(It.IsAny<AudioCaptureRecordingOptions>())).Throws(new IOException());
            workflow.Invoking(w => w.StartCapture()).Should().Throw<IOException>();
            terminal!.Failure!.Stage.Should().Be(AudioCaptureFailureStage.RecorderStart);
        }
        else
        {
            workflow.StartCapture();
            files.Setup(f => f.FileExists(It.IsAny<string>())).Returns(true);
            if (operation == "stop")
            {
                recorder.Setup(r => r.StopCapture()).Throws(new IOException());
                workflow.Invoking(w => w.StopCapture()).Should().Throw<IOException>();
                terminal!.Failure!.Stage.Should().Be(AudioCaptureFailureStage.RecorderStop);
            }
            else
            {
                if (operation == "cancelFailure")
                {
                    recorder.Setup(r => r.CancelCapture()).Throws(new IOException());
                    workflow.Invoking(w => w.CancelCapture()).Should().Throw<IOException>();
                }
                else
                {
                    workflow.CancelCapture();
                }
                recorder.Verify(r => r.CancelCapture(), Times.Once);
                recorder.Verify(r => r.StopCapture(), Times.Never);
            }
        }
        terminal!.State.Should().Be(AudioCaptureState.Stopped);
        workflow.IsRecording.Should().BeFalse();
        published.Should().BeFalse();
        files.Verify(f => f.CreateEmptyFile(It.IsAny<string>()), Times.Never);
        files.Verify(f => f.DeleteFile(It.IsAny<string>()), Times.Never);
        files.Verify(f => f.CopyFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        catalog.VerifyNoOtherCalls();
        clipboard.VerifyNoOtherCalls();
        memory.VerifyNoOtherCalls();
    }

    [TestMethod]
    public void Finalizing_RejectsLateCancellationWithoutDiscardingTheRecording()
    {
        var recorder = new Mock<IAudioRecorder>();
        var workflow = CreateWorkflow(recorder);
        recorder.Setup(r => r.StopCapture()).Returns(new AudioFile("done.wav"));
        workflow.CaptureStateChanged += (_, update) =>
        {
            if (update.State == AudioCaptureState.Finalizing)
                workflow.CancelCapture();
        };

        workflow.StartCapture();
        workflow.StopCapture().FilePath.Should().Be("done.wav");

        recorder.Verify(r => r.StopCapture(), Times.Once);
        recorder.Verify(r => r.CancelCapture(), Times.Never);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void FailedWavStopOrCancel_CleansUpOnlyTheReservation(bool cancel)
    {
        var files = new Mock<IFileSystem>();
        string? reserved = null;
        files.Setup(f => f.CreateEmptyFile(It.IsAny<string>())).Callback<string>(p => reserved = p);
        var recorder = new Mock<IAudioRecorder>();
        recorder.Setup(r => r.CancelCapture()).Throws(new IOException("discard failed"));
        recorder.Setup(r => r.StopCapture()).Throws(new IOException("patch failed"));
        var workflow = CreateWorkflow(recorder, fileSystem: files);
        workflow.StartCapture();

        if (cancel) workflow.Invoking(w => w.CancelCapture()).Should().Throw<IOException>();
        else workflow.Invoking(w => w.StopCapture()).Should().Throw<IOException>();

        workflow.IsRecording.Should().BeFalse();
        reserved.Should().EndWith(".wav");
        files.Verify(f => f.DeleteFile(reserved!), Times.Once);
    }

    [TestMethod]
    public void MismatchedResult_FailsBeforePublishingAnyOutput()
    {
        var recorder = new Mock<IAudioRecorder>();
        recorder.Setup(r => r.StopCapture()).Returns(new AudioFile("wrong.wav"));
        var settings = CreateSettings();
        settings.Setup(s => s.Get(CaptureToolSettings.Settings_AudioCapture_DefaultSaveFormat)).Returns(".mp3");
        var catalog = new Mock<IRecentCaptureCatalog>();
        var workflow = CreateWorkflow(recorder, settings, recentCaptureCatalog: catalog);
        bool published = false;
        workflow.NewAudioCaptured += (_, _) => published = true;
        workflow.StartCapture();

        workflow.Invoking(w => w.StopCapture()).Should().Throw<InvalidDataException>();

        published.Should().BeFalse();
        workflow.IsRecording.Should().BeFalse();
        catalog.VerifyNoOtherCalls();
    }

    private static AudioCaptureWorkflow CreateWorkflow(
        Mock<IAudioRecorder> recorder,
        Mock<ISettingsService>? settings = null,
        Mock<IStorageService>? storage = null,
        Mock<IFileSystem>? fileSystem = null,
        Mock<IClipboardService>? clipboard = null,
        Mock<IRecentCaptureCatalog>? recentCaptureCatalog = null,
        Mock<ICaptureMemoryService>? memory = null)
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
            recentCaptureCatalog?.Object ?? Mock.Of<IRecentCaptureCatalog>(),
            analysis: memory is null ? null : new CaptureAnalysisIntake(memory.Object));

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
