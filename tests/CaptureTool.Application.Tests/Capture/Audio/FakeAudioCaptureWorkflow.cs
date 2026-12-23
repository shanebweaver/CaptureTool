using CaptureTool.Application.Abstractions.Capture;
using CaptureTool.Application.Capture.Audio;
using CaptureTool.Domain.Capture;
using CaptureTool.Domain.FileSystem;

namespace CaptureTool.Application.Tests.Capture.Audio;

internal sealed class FakeAudioCaptureWorkflow : IAudioCaptureWorkflow
{
    public event EventHandler<AudioCaptureStateChange>? CaptureStateChanged;
    public event EventHandler<bool>? MutedStateChanged;
    public event EventHandler<bool>? DesktopAudioStateChanged;
    public event EventHandler<string?>? AudioInputSourceChanged;
    public event EventHandler<AudioFile>? NewAudioCaptured;
    public event EventHandler<AudioCaptureFrameBlock>? AudioFramesCaptured
    {
        add { }
        remove { }
    }

    public Guid? SessionId { get; set; }

    public bool IsRecording { get; set; }
    public bool IsPaused { get; set; }
    public bool IsMuted { get; set; }
    public bool IsDesktopAudioEnabled { get; set; } = true;
    public string? SelectedAudioInputSourceId { get; set; }
    public AudioCaptureState CaptureState { get; set; }
    public Task PendingAutoSaves => Task.CompletedTask;

    public int StartCallCount { get; private set; }
    public int StopCallCount { get; private set; }
    public int CancelCallCount { get; private set; }
    public int PauseCallCount { get; private set; }
    public int ToggleMuteCallCount { get; private set; }
    public int ToggleLocalAudioCallCount { get; private set; }
    public int SelectAudioInputSourceCallCount { get; private set; }
    public AudioFile AudioFile { get; set; } = new("capture.wav");
    public Exception? StopException { get; set; }

    public void StartCapture()
    {
        StartCallCount++;
        IsRecording = true;
        CaptureState = AudioCaptureState.Recording;
        CaptureStateChanged?.Invoke(this, new AudioCaptureStateChange(CaptureState));
    }

    public AudioFile StopCapture()
    {
        StopCallCount++;
        IsRecording = false;
        IsPaused = false;
        CaptureState = AudioCaptureState.Stopped;
        AudioCaptureFailure? failure = StopException is null
            ? null
            : AudioCaptureFailure.FromException(AudioCaptureFailureStage.RecorderStop, StopException);
        CaptureStateChanged?.Invoke(this, new AudioCaptureStateChange(CaptureState, failure));
        if (StopException is not null)
        {
            throw StopException;
        }

        NewAudioCaptured?.Invoke(this, AudioFile);
        return AudioFile;
    }

    public void CancelCapture()
    {
        CancelCallCount++;
        IsRecording = false;
        IsPaused = false;
        CaptureState = AudioCaptureState.Stopped;
        CaptureStateChanged?.Invoke(this, new AudioCaptureStateChange(CaptureState));
    }

    public void PauseCapture()
    {
        PauseCallCount++;
        IsPaused = !IsPaused;
        CaptureState = IsPaused ? AudioCaptureState.Paused : AudioCaptureState.Recording;
        CaptureStateChanged?.Invoke(this, new AudioCaptureStateChange(CaptureState));
    }

    public void SelectAudioInputSource(string? sourceId)
    {
        SelectAudioInputSourceCallCount++;
        SelectedAudioInputSourceId = sourceId;
        AudioInputSourceChanged?.Invoke(this, sourceId);
    }

    public void ToggleLocalAudio()
    {
        ToggleLocalAudioCallCount++;
        IsDesktopAudioEnabled = !IsDesktopAudioEnabled;
        DesktopAudioStateChanged?.Invoke(this, IsDesktopAudioEnabled);
    }

    public void ToggleMute()
    {
        ToggleMuteCallCount++;
        IsMuted = !IsMuted;
        MutedStateChanged?.Invoke(this, IsMuted);
    }
}
