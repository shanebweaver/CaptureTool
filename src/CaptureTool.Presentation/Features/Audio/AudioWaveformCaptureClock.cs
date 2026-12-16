namespace CaptureTool.Presentation.Features.Audio;

/// <summary>
/// Presentation-only clock. Motion is capped by accepted audio, with a short
/// buffer for callback jitter. It never changes the recording's frame clock.
/// Timestamps are monotonic elapsed time supplied by the host.
/// </summary>
public sealed class AudioWaveformCaptureClock
{
    public static readonly TimeSpan BufferDuration = TimeSpan.FromMilliseconds(100);
    private Guid _source;
    private TimeSpan _anchorTimestamp;
    public TimeSpan ConfirmedPosition { get; private set; }
    public double AnchorSeconds { get; private set; }
    public TimeSpan Delay { get; private set; }
    public double Rate { get; private set; } = 1;
    public bool IsRunning { get; private set; }
    public long Revision { get; private set; }

    public double GetSeconds(TimeSpan timestamp) => IsRunning
        ? Math.Min(ConfirmedPosition.TotalSeconds, UnboundedSeconds(timestamp)) : ConfirmedPosition.TotalSeconds;

    public TimeSpan GetRemainingDelay(TimeSpan timestamp)
        => TimeSpan.FromTicks(Math.Max(0, (_anchorTimestamp + Delay - timestamp).Ticks));

    private double UnboundedSeconds(TimeSpan timestamp)
        => AnchorSeconds + Math.Max(0, (timestamp - _anchorTimestamp - Delay).TotalSeconds) * Rate;

    public void Update(Guid source, TimeSpan confirmed, bool recording, TimeSpan timestamp)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(confirmed, TimeSpan.Zero);
        double position = GetSeconds(timestamp);
        if (source != _source || confirmed < ConfirmedPosition || recording != IsRunning)
        {
            _source = source;
            IsRunning = recording;
            Anchor(confirmed.TotalSeconds, timestamp, recording ? BufferDuration : TimeSpan.Zero, 1);
        }
        else if (!recording)
        {
            if (confirmed != ConfirmedPosition) Anchor(confirmed.TotalSeconds, timestamp, TimeSpan.Zero, 1);
        }
        else if (confirmed.TotalSeconds - position > 1)
        {
            // After a long suspension, use recent audio rather than spending
            // minutes catching up. Ordinary callback jitter remains continuous.
            Anchor(Math.Max(0, confirmed.TotalSeconds - BufferDuration.TotalSeconds), timestamp, TimeSpan.Zero, 1);
        }
        else if (UnboundedSeconds(timestamp) > ConfirmedPosition.TotalSeconds && confirmed > ConfirmedPosition)
        {
            // A starved display stays at the last accepted frame. Rebuffer there
            // when samples return instead of jumping across the missing updates.
            Anchor(position, timestamp, BufferDuration, 1);
        }
        else
        {
            double lag = confirmed.TotalSeconds - position;
            double rate = lag > .25 ? 1.25 : lag <= .1 ? 1 : Rate;
            if (rate != Rate || timestamp - _anchorTimestamp > TimeSpan.FromMinutes(1))
                Anchor(position, timestamp, TimeSpan.Zero, rate);
        }
        ConfirmedPosition = confirmed;
    }

    private void Anchor(double seconds, TimeSpan timestamp, TimeSpan delay, double rate)
    {
        AnchorSeconds = seconds;
        _anchorTimestamp = timestamp;
        Delay = delay;
        Rate = rate;
        Revision++;
    }
}
