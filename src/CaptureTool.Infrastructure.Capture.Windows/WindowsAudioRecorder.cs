using CaptureKit.Abstractions;
using CaptureTool.Application.Abstractions.Capture;
using CaptureTool.Domain.Audio;
using CaptureTool.Domain.FileSystem;

namespace CaptureTool.Infrastructure.Capture.Windows;

public class WindowsAudioRecorder(IAudioCaptureService audioCaptureService) : IAudioRecorder
{
    private IRecordedAudioCaptureSession? _session;
    private EventHandler<AudioSampleRecordedEventArgs>? _sampleHandler;
    private string? _outputPath;

    public event EventHandler<AudioCaptureFrameBlock>? AudioFramesCaptured;

    public void Pause() => GetActiveSession().Pause();
    public void Resume() => GetActiveSession().Resume();

    public void StartCapture(AudioCaptureRecordingOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.OutputPath))
            throw new ArgumentException("Audio output path is required.", nameof(options));
        if (_session is not null)
            throw new InvalidOperationException("Audio capture is already recording.");

        _outputPath = options.OutputPath;
        try
        {
            var created = audioCaptureService.CreateSession(new AudioCaptureOptions(
                options.OutputPath, options.CaptureDesktopAudio,
                options.AudioInputSourceId, options.AudioInputVolumePercentage));
            if (created is not IRecordedAudioCaptureSession session)
            {
                created.Dispose();
                throw new NotSupportedException("The audio recorder must provide recorded sample metadata.");
            }

            Guid sessionId = options.SessionId == Guid.Empty ? Guid.NewGuid() : options.SessionId;
            Volatile.Write(ref _session, session);
            // Capture identity in the registration, never infer it from whichever
            // recording happens to be current when a delayed callback arrives.
            Action<AudioWaveformFrameBlock> accept = block =>
            {
                if (ReferenceEquals(Volatile.Read(ref _session), session))
                    AudioFramesCaptured?.Invoke(this, new(sessionId, block));
            };
            _sampleHandler = (_, args) =>
            {
                if (ReferenceEquals(Volatile.Read(ref _session), session))
                    RecordedAudioWaveformAdapter.Visit(args.SampleData, accept);
            };
            session.SampleRecorded += _sampleHandler;
            session.Start();
        }
        catch
        {
            _outputPath = null;
            DisposeSession();
            throw;
        }
    }

    public AudioFile StopCapture()
    {
        if (string.IsNullOrWhiteSpace(_outputPath))
            throw new InvalidOperationException("Cannot stop, no audio is recording.");
        try
        {
            GetActiveSession().Stop();
            return new AudioFile(_outputPath);
        }
        finally
        {
            _outputPath = null;
            DisposeSession();
        }
    }

    public void SetDesktopAudioEnabled(bool enabled) => GetActiveSession().SetAudioCaptureEnabled(enabled);
    public void SetAudioInputSource(string? sourceId)
        => GetActiveSession().SetAudioInputSource(string.IsNullOrWhiteSpace(sourceId) ? null : sourceId);

    private IRecordedAudioCaptureSession GetActiveSession()
        => _session ?? throw new InvalidOperationException("No audio capture session is active.");

    private void DisposeSession()
    {
        var session = Interlocked.Exchange(ref _session, null);
        if (session is null) return;
        session.SampleRecorded -= _sampleHandler;
        _sampleHandler = null;
        session.Dispose();
    }
}
