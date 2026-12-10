namespace CaptureTool.Presentation.Features.Audio;

public enum AudioWaveformMode { Playback, Capture }

/// <summary>Time mapping for the control. It has no dependency on a player or a ViewModel.</summary>
public sealed class AudioWaveformViewport
{
    public const double CapturePixelsPerSecond = 48;

    public AudioWaveformMode Mode { get; }
    public double Width { get; }
    public double StartSeconds { get; }
    public double EndSeconds { get; }
    public TimeSpan Duration { get; }
    public double HeadX => Mode == AudioWaveformMode.Capture ? Width / 2 : 0;
    public bool HasTimeline => Width > 0 && EndSeconds > StartSeconds;

    private AudioWaveformViewport(AudioWaveformMode mode, double width, TimeSpan duration)
    {
        if (!double.IsFinite(width) || width < 0) throw new ArgumentOutOfRangeException(nameof(width));
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        Mode = mode;
        Width = width;
        Duration = duration;
        double halfWindowSeconds = width / CapturePixelsPerSecond / 2;
        StartSeconds = mode == AudioWaveformMode.Capture ? duration.TotalSeconds - halfWindowSeconds : 0;
        EndSeconds = mode == AudioWaveformMode.Capture ? duration.TotalSeconds + halfWindowSeconds : duration.TotalSeconds;
    }

    public static AudioWaveformViewport Playback(double width, TimeSpan duration) => new(AudioWaveformMode.Playback, width, duration);
    public static AudioWaveformViewport Capture(double width, TimeSpan recordedDuration) => new(AudioWaveformMode.Capture, width, recordedDuration);

    public double GetX(TimeSpan time) => HasTimeline ? (time.TotalSeconds - StartSeconds) / (EndSeconds - StartSeconds) * Width : 0;

    /// <summary>Maps the whole surface, including silence, to a bounded playback time.</summary>
    public TimeSpan GetTime(double x)
    {
        if (!double.IsFinite(x)) throw new ArgumentOutOfRangeException(nameof(x));
        if (!HasTimeline) return TimeSpan.Zero;
        return FromSeconds(Math.Clamp(StartSeconds + Math.Clamp(x / Width, 0, 1) * (EndSeconds - StartSeconds), 0, Duration.TotalSeconds));
    }

    internal static TimeSpan FromSeconds(double seconds)
    {
        double ticks = seconds * TimeSpan.TicksPerSecond;
        if (ticks >= long.MaxValue) return TimeSpan.MaxValue;
        return TimeSpan.FromTicks((long)Math.Max(0, Math.Round(ticks)));
    }
}
