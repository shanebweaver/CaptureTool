namespace CaptureTool.Presentation.Features.Audio;

public enum AudioWaveformNavigationKind { BeginPreview, CommitPreview, CancelPreview, Seek }
public enum AudioWaveformNavigationKey { Left, Right, Home, End }

/// <summary>
/// An intent for the page/media adapter, not confirmation of a seek.
/// BeginPreview pauses without seeking; commit/cancel seek once, then restore ShouldPlay.
/// Ignore an intent if SourceId no longer matches the adapter's active media source.
/// </summary>
public readonly record struct AudioWaveformNavigationIntent(Guid SourceId, AudioWaveformNavigationKind Kind, TimeSpan Position, bool ShouldPlay);

/// <summary>Silent preview state shared by pointer, touch, keyboard and accessibility adapters.</summary>
public sealed class AudioWaveformInteraction
{
    private TimeSpan _originalPosition;
    private bool _wasPlaying;

    public AudioWaveformState State { get; private set; }
    public TimeSpan? PreviewPosition { get; private set; }
    public TimeSpan? HoverPosition { get; private set; }
    public bool IsDragging => PreviewPosition.HasValue;
    public TimeSpan DisplayPosition => PreviewPosition ?? State.Position;

    public AudioWaveformInteraction(AudioWaveformState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        State = state;
    }

    /// <summary>Called for confirmed media changes. A source switch abandons the old gesture.</summary>
    public void Update(AudioWaveformState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        bool abandon = state.SourceId != State.SourceId || !state.CanSeek;
        State = state;
        if (abandon)
        {
            ClearPreview();
            HoverPosition = null;
        }
        else
        {
            if (PreviewPosition is { } preview) PreviewPosition = Clamp(preview);
            if (HoverPosition is { } hover) HoverPosition = Clamp(hover);
        }
    }

    public void Hover(TimeSpan? target)
    {
        HoverPosition = State.CanSeek && !IsDragging && target is { } time ? Clamp(time) : null;
    }

    public AudioWaveformNavigationIntent? BeginDrag(TimeSpan target)
    {
        if (!State.CanSeek || IsDragging) return null;
        _originalPosition = State.Position;
        _wasPlaying = State.IsPlaying;
        PreviewPosition = Clamp(target);
        HoverPosition = null;
        return new(State.SourceId, AudioWaveformNavigationKind.BeginPreview, _originalPosition, false);
    }

    /// <summary>Changes only the visual preview; moving never produces a media command.</summary>
    public void MoveDrag(TimeSpan target)
    {
        if (IsDragging) PreviewPosition = Clamp(target);
    }

    public AudioWaveformNavigationIntent? CommitDrag()
    {
        if (PreviewPosition is not { } target) return null;
        var intent = new AudioWaveformNavigationIntent(State.SourceId, AudioWaveformNavigationKind.CommitPreview, Clamp(target), _wasPlaying);
        ClearPreview();
        return intent;
    }

    public AudioWaveformNavigationIntent? CancelDrag()
    {
        if (!IsDragging) return null;
        var intent = new AudioWaveformNavigationIntent(State.SourceId, AudioWaveformNavigationKind.CancelPreview, Clamp(_originalPosition), _wasPlaying);
        ClearPreview();
        return intent;
    }

    public AudioWaveformNavigationIntent? Seek(TimeSpan target)
        => State.CanSeek && !IsDragging
            ? new(State.SourceId, AudioWaveformNavigationKind.Seek, Clamp(target), State.IsPlaying)
            : null;

    public AudioWaveformNavigationIntent? Navigate(AudioWaveformNavigationKey key, bool shift = false)
    {
        if (!State.CanSeek || IsDragging) return null;
        long step = TimeSpan.FromSeconds(shift ? 10 : 1).Ticks;
        long duration = State.Duration!.Value.Ticks;
        long position = State.Position.Ticks;
        long target = key switch
        {
            AudioWaveformNavigationKey.Left => Math.Max(0, position - step),
            AudioWaveformNavigationKey.Right => position + Math.Min(step, duration - position),
            AudioWaveformNavigationKey.Home => 0,
            AudioWaveformNavigationKey.End => duration,
            _ => throw new ArgumentOutOfRangeException(nameof(key))
        };
        return Seek(TimeSpan.FromTicks(target));
    }

    private TimeSpan Clamp(TimeSpan time) => State.Trim?.Clamp(time) ??
        TimeSpan.FromTicks(Math.Clamp(time.Ticks, 0, State.Duration?.Ticks ?? 0));

    private void ClearPreview()
    {
        PreviewPosition = null;
        _originalPosition = TimeSpan.Zero;
        _wasPlaying = false;
    }
}
