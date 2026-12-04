namespace CaptureTool.Presentation.Features.SelectionOverlay;

internal enum OverlayFocusChange { None, AcquisitionFailed, Lost }

/// <summary>Only dismisses an overlay after established focus has left it for a sustained interval.</summary>
internal sealed class SelectionOverlayFocusTracker(TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private long _started;
    private long? _externalSince;
    private bool _acquired;
    private bool _reportedAcquisitionFailure;
    private bool _lost;

    public void Reset()
    {
        _started = _time.GetTimestamp();
        _externalSince = null;
        _acquired = _reportedAcquisitionFailure = _lost = false;
    }

    public OverlayFocusChange Observe(bool isOverlayWindow, bool isNoWindow)
    {
        if (_lost) return OverlayFocusChange.None;
        long now = _time.GetTimestamp();
        if (isOverlayWindow)
        {
            _acquired = true;
            _externalSince = null;
            return OverlayFocusChange.None;
        }

        if (!_acquired)
        {
            if (!_reportedAcquisitionFailure && _time.GetElapsedTime(_started, now) >= TimeSpan.FromSeconds(2))
            {
                _reportedAcquisitionFailure = true;
                return OverlayFocusChange.AcquisitionFailed;
            }
            return OverlayFocusChange.None;
        }

        // NULL is an activation transition, not evidence that another app owns focus.
        if (isNoWindow)
        {
            _externalSince = null;
            return OverlayFocusChange.None;
        }

        _externalSince ??= now;
        if (_time.GetElapsedTime(_externalSince.Value, now) < TimeSpan.FromMilliseconds(400))
            return OverlayFocusChange.None;

        _lost = true;
        return OverlayFocusChange.Lost;
    }
}
