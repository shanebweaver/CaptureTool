using CaptureTool.Application.Abstractions.Audio;
using CaptureTool.Application.Abstractions.Capture;
using CaptureTool.Application.Abstractions.Capture.Audio.CancelAudioCapture;
using CaptureTool.Application.Abstractions.Capture.Audio.MuteAudioCapture;
using CaptureTool.Application.Abstractions.Capture.Audio.PauseAudioCapture;
using CaptureTool.Application.Abstractions.Capture.Audio.SelectAudioCaptureInputSource;
using CaptureTool.Application.Abstractions.Capture.Audio.StartAudioCapture;
using CaptureTool.Application.Abstractions.Capture.Audio.StopAudioCapture;
using CaptureTool.Application.Abstractions.Capture.Audio.ToggleLocalAudioCapture;
using CaptureTool.Application.Abstractions.Localization;
using CaptureTool.Application.Abstractions.TaskEnvironment;
using CaptureTool.Domain.Capture;
using CaptureTool.Domain.FileSystem;
using CaptureTool.Presentation.Features.Audio;
using CaptureTool.Presentation.Features.AudioCapture;
using FluentAssertions;
using Moq;

namespace CaptureTool.Presentation.Tests.Features;

[TestClass]
public sealed class AudioCapturePageViewModelWaveformTests
{
    [TestMethod]
    public void StatusAndResumeActionFollowLifecycleWithoutChangingOnEveryFrame()
    {
        var state = new TestAudioCaptureState();
        using var viewModel = CreateViewModel(state);
        viewModel.CaptureStatusText.Should().Be("Ready to record");
        viewModel.HasWaveformNotice.Should().BeFalse();
        state.Raise(new(AudioCaptureState.Recording));
        viewModel.CaptureStatusText.Should().Be("Recording");
        viewModel.WaveformNoticeText.Should().Be("Preparing waveform…");
        int statusChanges = 0;
        viewModel.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(viewModel.CaptureStatusText)) statusChanges++; };
        for (int frame = 0; frame < 1000; frame += 50)
        {
            state.Emit(new(state.SessionId!.Value, new(frame, 50, 1000, 0)));
            viewModel.Waveform.RequestPublication(state.SessionId.Value);
        }
        viewModel.HasWaveformNotice.Should().BeFalse("verified silence is available waveform data");
        statusChanges.Should().Be(0);
        state.Raise(new(AudioCaptureState.Paused));
        viewModel.CaptureStatusText.Should().Be("Recording paused");
        viewModel.PauseResumeLabel.Should().Be("Resume");
        viewModel.PauseResumeHelpText.Should().Be("Resume recording");
        state.Raise(new(AudioCaptureState.Recording));
        viewModel.PauseResumeLabel.Should().Be("Pause");
        state.Raise(new(AudioCaptureState.Finalizing));
        viewModel.CaptureStatusText.Should().Be("Finalizing recording…");
        viewModel.CaptureTime.Should().Be(TimeSpan.FromSeconds(1));
        state.Raise(new(AudioCaptureState.Stopped));
        viewModel.CaptureStatusText.Should().Be("Ready to record");
    }

    [TestMethod]
    public void MissingWaveformExplainsVisualizationWithoutReportingRecordingFailure()
    {
        var state = new TestAudioCaptureState();
        using var viewModel = CreateViewModel(state);
        state.Raise(new(AudioCaptureState.Recording));
        Guid id = state.SessionId!.Value;
        state.Emit(new(id, new(0, 50, 1000, null)));
        viewModel.Waveform.RequestPublication(id);
        viewModel.WaveformNoticeText.Should().Be("The waveform is unavailable. Recorded audio is unaffected.");
        state.Emit(new(id, new(50, 50, 1000, .2)));
        viewModel.Waveform.RequestPublication(id);
        viewModel.WaveformNoticeText.Should().StartWith("Some waveform data is unavailable.");
        viewModel.HasCaptureError.Should().BeFalse();
        viewModel.CanControlRecording.Should().BeTrue();
        viewModel.CaptureTime.Should().Be(TimeSpan.FromMilliseconds(100));
        viewModel.Waveform.FailVisualization(id);
        viewModel.WaveformNoticeText.Should().StartWith("The waveform is unavailable.");
        state.Raise(new(AudioCaptureState.Stopped));
        state.Raise(new(AudioCaptureState.Recording));
        state.Emit(new(state.SessionId!.Value, new(0, 50, 1000, 0)));
        viewModel.Waveform.RequestPublication(state.SessionId.Value);
        viewModel.HasWaveformNotice.Should().BeFalse("a new recording cannot inherit old missing-data warnings");
    }

    [TestMethod]
    public void ExpiredDisplayHistoryIsNotReportedAsMissingAudio()
    {
        var state = new TestAudioCaptureState();
        using var viewModel = CreateViewModel(state);
        state.Raise(new(AudioCaptureState.Recording));
        state.Emit(new(state.SessionId!.Value, new(0, 360000, 1000, .2)));
        viewModel.Waveform.RequestPublication(state.SessionId.Value);
        viewModel.Waveform.State.Availability.Should().Be(AudioWaveformAvailability.Partial);
        viewModel.HasWaveformNotice.Should().BeFalse();
        viewModel.Waveform.HasMissingWaveformData.Should().BeFalse();
    }

    [TestMethod]
    public void CaptureStatusAndResumeActionUseLocalizedStrings()
    {
        var state = new TestAudioCaptureState();
        var localization = new Mock<ILocalizationService>();
        localization.Setup(service => service.GetString("AudioCapture_StatusPaused")).Returns("Aufnahme pausiert");
        localization.Setup(service => service.GetString("AudioCapture_ResumeAction")).Returns("Fortsetzen");
        using var viewModel = CreateViewModel(state, localization.Object);
        state.Raise(new(AudioCaptureState.Recording));
        state.Raise(new(AudioCaptureState.Paused));
        viewModel.CaptureStatusText.Should().Be("Aufnahme pausiert");
        viewModel.PauseResumeLabel.Should().Be("Fortsetzen");
    }

    [TestMethod]
    public void AcceptedFramesBeforeUiRefresh_PreservePeaksAndDriveTheCaptureClock()
    {
        var state = new TestAudioCaptureState();
        using var viewModel = CreateViewModel(state);
        state.Raise(new(AudioCaptureState.Recording));
        for (int frame = 0; frame < 100; frame++)
            state.Emit(new(state.SessionId!.Value, new(frame, 1, 1000, frame == 17 ? .75 : 0)));
        viewModel.Waveform.RequestPublication(state.SessionId!.Value);
        viewModel.CaptureTime.Should().Be(TimeSpan.FromMilliseconds(100));
        viewModel.Waveform.State.Envelope![0].Peak.Should().Be(.75);
        viewModel.Waveform.State.CanSeek.Should().BeFalse();
        state.Raise(new(AudioCaptureState.Finalizing));
        viewModel.CanStartRecording.Should().BeFalse();
        viewModel.CanControlRecording.Should().BeFalse();
        viewModel.CaptureTime.Should().Be(TimeSpan.FromMilliseconds(100));
    }

    [TestMethod]
    public void CaptureStateChanged_WhenStopFails_ResetsPageAndShowsRecoverableError()
    {
        var audioCaptureState = new TestAudioCaptureState();
        var localizationService = new Mock<ILocalizationService>();
        localizationService
            .Setup(service => service.GetString("AudioCapture_StopCaptureFailedMessage"))
            .Returns("The recording could not be finalized.");
        AudioCapturePageViewModel viewModel = CreateViewModel(audioCaptureState, localizationService.Object);
        audioCaptureState.Raise(new AudioCaptureStateChange(AudioCaptureState.Recording));
        audioCaptureState.Emit(new(audioCaptureState.SessionId!.Value, new(0, 50, 1000, .75)));

        audioCaptureState.Raise(new AudioCaptureStateChange(
            AudioCaptureState.Stopped,
            new AudioCaptureFailure(AudioCaptureFailureStage.RecorderStop, "Platform error")));

        viewModel.IsRecording.Should().BeFalse();
        viewModel.IsPaused.Should().BeFalse();
        viewModel.CanStartRecording.Should().BeTrue();
        viewModel.CaptureTime.Should().Be(TimeSpan.Zero);
        viewModel.Waveform.State.Envelope.Should().BeNull();
        viewModel.HasCaptureError.Should().BeTrue();
        viewModel.CaptureErrorMessage.Should().Be("The recording could not be finalized.");

        viewModel.DismissCaptureErrorCommand.Execute(null);

        viewModel.HasCaptureError.Should().BeFalse();
        viewModel.Dispose();
    }

    [TestMethod]
    public void CaptureStateChanged_WhenRecordingRestarts_ClearsPreviousFailure()
    {
        var audioCaptureState = new TestAudioCaptureState();
        AudioCapturePageViewModel viewModel = CreateViewModel(audioCaptureState);
        audioCaptureState.Raise(new(AudioCaptureState.Recording));
        audioCaptureState.Raise(new AudioCaptureStateChange(
            AudioCaptureState.Stopped,
            new AudioCaptureFailure(AudioCaptureFailureStage.PostProcessing, "Completion error")));

        audioCaptureState.Raise(new AudioCaptureStateChange(AudioCaptureState.Recording));

        viewModel.IsRecording.Should().BeTrue();
        viewModel.CanStartRecording.Should().BeFalse();
        viewModel.HasCaptureError.Should().BeFalse();
        viewModel.Dispose();
    }

    private static AudioCapturePageViewModel CreateViewModel(
        IAudioCaptureState? audioCaptureState = null,
        ILocalizationService? localizationService = null)
    {
        Mock<IAudioInputDetectionService> audioInputDetectionService = new();
        audioInputDetectionService
            .Setup(service => service.GetAudioInputSourcesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        Mock<ITaskEnvironment> taskEnvironment = new();
        taskEnvironment
            .Setup(environment => environment.TryExecute(It.IsAny<Action>()))
            .Callback<Action>(action => action())
            .Returns(true);

        return new AudioCapturePageViewModel(
            audioCaptureState ?? new TestAudioCaptureState(),
            audioInputDetectionService.Object,
            Mock.Of<IStartAudioCaptureUseCase>(),
            Mock.Of<IStopAudioCaptureUseCase>(),
            Mock.Of<ICancelAudioCaptureUseCase>(),
            Mock.Of<IPauseAudioCaptureUseCase>(),
            Mock.Of<IMuteAudioCaptureUseCase>(),
            Mock.Of<ISelectAudioCaptureInputSourceUseCase>(),
            Mock.Of<IToggleLocalAudioCaptureUseCase>(),
            taskEnvironment.Object,
            localizationService ?? Mock.Of<ILocalizationService>());
    }

    private sealed class TestAudioCaptureState : IAudioCaptureState
    {
        public Task PendingAutoSaves => Task.CompletedTask;
        public event EventHandler<AudioCaptureStateChange>? CaptureStateChanged;
        public event EventHandler<bool>? MutedStateChanged
        {
            add { }
            remove { }
        }

        public event EventHandler<bool>? DesktopAudioStateChanged
        {
            add { }
            remove { }
        }

        public event EventHandler<string?>? AudioInputSourceChanged
        {
            add { }
            remove { }
        }

        public event EventHandler<AudioFile>? NewAudioCaptured
        {
            add { }
            remove { }
        }

        public event EventHandler<AudioCaptureFrameBlock>? AudioFramesCaptured;
        public Guid? SessionId { get; private set; }
        public void Emit(AudioCaptureFrameBlock block) => AudioFramesCaptured?.Invoke(this, block);

        public bool IsRecording { get; private set; }
        public bool IsPaused { get; private set; }
        public bool IsMuted { get; set; }
        public bool IsDesktopAudioEnabled { get; set; } = true;
        public string? SelectedAudioInputSourceId { get; set; }
        public AudioCaptureState CaptureState { get; private set; }

        public void Raise(AudioCaptureStateChange change)
        {
            Guid id = SessionId ?? Guid.NewGuid();
            SessionId = change.State == AudioCaptureState.Stopped ? null : id;
            CaptureState = change.State;
            IsRecording = change.State is AudioCaptureState.Recording or AudioCaptureState.Paused or AudioCaptureState.Finalizing;
            IsPaused = change.State == AudioCaptureState.Paused;
            CaptureStateChanged?.Invoke(this, change with { SessionId = id });
        }
    }
}
