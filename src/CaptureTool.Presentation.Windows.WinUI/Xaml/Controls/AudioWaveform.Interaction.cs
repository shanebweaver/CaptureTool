using CaptureTool.Presentation.Features.Audio;
using CaptureTool.Presentation.Windows.WinUI.Utils;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Windows.ApplicationModel.Resources;
using System.Globalization;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Controls;

public sealed partial class AudioWaveform
{
    public static readonly DependencyProperty PositionTextProperty = DependencyProperty.Register(
        nameof(PositionText), typeof(string), typeof(AudioWaveform), new PropertyMetadata("0:00"));
    public static readonly DependencyProperty DurationTextProperty = DependencyProperty.Register(
        nameof(DurationText), typeof(string), typeof(AudioWaveform), new PropertyMetadata("0:00"));
    public string PositionText { get => (string)GetValue(PositionTextProperty); private set => SetValue(PositionTextProperty, value); }
    public string DurationText { get => (string)GetValue(DurationTextProperty); private set => SetValue(DurationTextProperty, value); }

    private AudioWaveformInteraction? _interaction;
    private uint? _pointerId;
    private double? _lastPointerScreenX;
    private bool _announceSeek;
    private ResourceLoader? _accessibilityResources;

    public event EventHandler<AudioWaveformNavigationIntent>? NavigationRequested;

    private void InitializeInteraction()
    {
        PointerPressed += PointerDown;
        PointerMoved += PointerMove;
        PointerReleased += PointerUp;
        PointerCanceled += PointerCancel;
        PointerCaptureLost += PointerCancel;
        PointerExited += (_, _) => { _interaction?.Hover(null); RefreshPreview(); };
        LostFocus += (_, _) => CancelInteraction();
        ManipulationMode = ManipulationModes.None;
    }

    private void UpdateInteraction(AudioWaveformState? previous, AudioWaveformState? current)
    {
        if (current is null)
        {
            AbandonInteraction();
            _interaction = null;
        }
        else
        {
            if (_interaction is null) _interaction = new(current);
            else _interaction.Update(current);
            if (previous?.SourceId != current.SourceId || !current.CanSeek)
            {
                _announceSeek = false;
                _pointerId = null;
                _lastPointerScreenX = null;
                ReleasePointerCaptures();
            }
            else if (_announceSeek && previous.Position != current.Position)
            {
                _announceSeek = false;
                (FrameworkElementAutomationPeer.FromElement(this) as WaveformPeer)?.NotifySeek(previous.Position, current.Position);
            }
        }
        IsTabStop = current?.CanSeek == true;
        RefreshPreview();
        if (previous is not null && current is not null && previous.MediaState != current.MediaState)
            (FrameworkElementAutomationPeer.FromElement(this) as WaveformPeer)?.NotifyState(previous, current);
    }

    private void PointerDown(object sender, PointerRoutedEventArgs args)
    {
        if (State?.CanSeek != true || _viewport is null) return;
        if (_pointerId is not null) { args.Handled = true; return; }
        var point = args.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) return;
        Focus(FocusState.Pointer);
        if (!CapturePointer(args.Pointer)) return;
        _pointerId = args.Pointer.PointerId;
        _lastPointerScreenX = PointerScreenX(args);
        Emit(_interaction?.BeginDrag(_viewport.GetTime(point.Position.X)));
        RefreshPreview();
        args.Handled = true;
    }

    private void PointerMove(object sender, PointerRoutedEventArgs args)
    {
        if (_viewport is null) return;
        if (IgnoreOtherPointer(args)) return;
        TimeSpan target = _viewport.GetTime(args.GetCurrentPoint(this).Position.X);

        if (_pointerId == args.Pointer.PointerId)
        {
            UpdateDragPosition(args);
            args.Handled = true;
        }
        else if (_pointerId is null && args.Pointer.PointerDeviceType != PointerDeviceType.Touch)
            _interaction?.Hover(target);
        RefreshPreview();
    }

    private void PointerUp(object sender, PointerRoutedEventArgs args)
    {
        if (IgnoreOtherPointer(args) || _pointerId != args.Pointer.PointerId || _viewport is null) return;
        UpdateDragPosition(args);
        var intent = _interaction?.CommitDrag();
        _pointerId = null;
        _lastPointerScreenX = null;
        ReleasePointerCapture(args.Pointer);
        Emit(intent);
        RefreshPreview();
        args.Handled = true;
    }

    private void PointerCancel(object sender, PointerRoutedEventArgs args)
    {
        if (_pointerId == args.Pointer.PointerId) CancelInteraction();
    }

    private bool IgnoreOtherPointer(PointerRoutedEventArgs args)
    {
        if (_pointerId is not { } active || active == args.Pointer.PointerId) return false;
        // Extra contacts belong to the existing gesture, not to parent/default
        // pointer handling that could steal focus or activate another action.
        args.Handled = true;
        return true;
    }

    private double PointerScreenX(PointerRoutedEventArgs args)
        => args.GetCurrentPoint(null).Position.X * XamlRoot.RasterizationScale + (_settingsWindow?.Position.X ?? 0);

    private void UpdateDragPosition(PointerRoutedEventArgs args)
    {
        double x = PointerScreenX(args);
        // Stationary touch frames and pointer-up can arrive after reflow. Only
        // physical horizontal motion should map through the new viewport; lifting
        // a stationary finger commits the preview time the user already chose.
        if (_lastPointerScreenX is { } previous && Math.Abs(previous - x) < .1) return;
        _lastPointerScreenX = x;
        if (_viewport is not null) _interaction?.MoveDrag(_viewport.GetTime(args.GetCurrentPoint(this).Position.X));
    }

    private void CancelInteraction()
    {
        var intent = _interaction?.CancelDrag();
        _pointerId = null;
        _lastPointerScreenX = null;
        ReleasePointerCaptures();
        Emit(intent);
        RefreshPreview();
    }

    /// <summary>Source replacement, external navigation, and unload never resume abandoned audio.</summary>
    public void AbandonInteraction()
    {
        _interaction?.CancelDrag();
        _interaction?.Hover(null);
        _pointerId = null;
        _lastPointerScreenX = null;
        _announceSeek = false;
        ReleasePointerCaptures();
        RefreshPreview();
    }

    protected override void OnKeyDown(KeyRoutedEventArgs args)
    {
        base.OnKeyDown(args);
        if (args.Key == VirtualKey.Escape && _interaction?.IsDragging == true)
        {
            CancelInteraction();
            args.Handled = true;
            return;
        }
        AudioWaveformNavigationKey? key = args.Key switch
        {
            VirtualKey.Left => AudioWaveformNavigationKey.Left,
            VirtualKey.Right => AudioWaveformNavigationKey.Right,
            VirtualKey.Home => AudioWaveformNavigationKey.Home,
            VirtualKey.End => AudioWaveformNavigationKey.End,
            _ => null
        };
        if (key is null || State?.CanSeek != true) return;
        bool shift = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift) & CoreVirtualKeyStates.Down) != 0;
        Emit(_interaction?.Navigate(key.Value, shift));
        args.Handled = true;
    }

    private void Emit(AudioWaveformNavigationIntent? intent)
    {
        if (intent is not { } request) return;
        if (request.Kind != AudioWaveformNavigationKind.BeginPreview) _announceSeek = true;
        NavigationRequested?.Invoke(this, request);
    }

    private void RefreshPreview()
    {
        if (PreviewBadge is null) return;
        PositionText = AudioWaveformLayout.FormatTime(_interaction?.DisplayPosition ?? State?.Position ?? TimeSpan.Zero);
        DurationText = AudioWaveformLayout.FormatTime(State?.Duration ?? TimeSpan.Zero);
        TimeSpan? target = _interaction?.PreviewPosition ?? _interaction?.HoverPosition;
        PreviewBadge.Visibility = target.HasValue ? Visibility.Visible : Visibility.Collapsed;
        if (target is { } time && _viewport is not null)
        {
            PreviewText.Text = AudioWaveformLayout.FormatTime(time);
            PreviewBadge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(PreviewBadge, Math.Clamp(_viewport.GetX(time) - PreviewBadge.DesiredSize.Width / 2,
                0, Math.Max(0, ActualWidth - PreviewBadge.DesiredSize.Width)));
            Canvas.SetTop(PreviewBadge, _rulerHeight + 4);
        }
        _canvas?.Invalidate();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new WaveformPeer(this);

    private string AccessibleStatus(AudioWaveformState? state)
    {
        if (state is null) return Resource("AudioWaveform_StatusUnavailable", "Audio unavailable");
        var (key, fallback) = (state.Mode, state.MediaState) switch
        {
            (AudioWaveformMode.Capture, AudioWaveformMediaState.Recording) => ("AudioCapture_StatusRecording", "Recording"),
            (AudioWaveformMode.Capture, AudioWaveformMediaState.Paused) => ("AudioCapture_StatusPaused", "Recording paused"),
            (AudioWaveformMode.Capture, AudioWaveformMediaState.Finalizing) => ("AudioCapture_StatusFinalizing", "Finalizing recording…"),
            (AudioWaveformMode.Capture, AudioWaveformMediaState.Failed) => ("AudioCapture_StatusFailed", "Recording failed"),
            (AudioWaveformMode.Capture, _) => ("AudioCapture_StatusReady", "Ready to record"),
            (_, AudioWaveformMediaState.Playing) => ("AudioWaveform_StatusPlaying", "Playing"),
            (_, AudioWaveformMediaState.Paused) => ("AudioWaveform_StatusPaused", "Paused"),
            (_, AudioWaveformMediaState.Ready) => ("AudioWaveform_StatusReady", "Ready"),
            (_, AudioWaveformMediaState.Loading) => ("AudioWaveform_StatusLoading", "Loading audio…"),
            (_, AudioWaveformMediaState.Failed) => ("AudioWaveform_StatusFailed", "Playback failed"),
            _ => ("AudioWaveform_StatusUnavailable", "Audio unavailable")
        };
        return Resource(key, fallback);
    }

    private string AccessibleTime(TimeSpan? position = null)
    {
        var state = State;
        string time = AudioWaveformLayout.FormatTime(position ?? state?.Position ?? TimeSpan.Zero);
        return state?.Mode == AudioWaveformMode.Capture
            ? string.Format(CultureInfo.CurrentCulture, Resource("AudioWaveform_RecordedTime", "Recorded {0}"), time)
            : string.Format(CultureInfo.CurrentCulture, Resource("AudioWaveform_PositionOfDuration", "{0} of {1}"), time,
                state?.Duration is { } duration ? AudioWaveformLayout.FormatTime(duration)
                    : Resource("AudioWaveform_UnknownDuration", "unknown duration"));
    }

    private string Resource(string key, string fallback) => WinUIResourceLoader.GetString(ref _accessibilityResources, key, fallback);

    private sealed partial class WaveformPeer(AudioWaveform owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider, IValueProvider
    {
        protected override string GetClassNameCore() => nameof(AudioWaveform);
        protected override AutomationControlType GetAutomationControlTypeCore()
            => owner.State?.Mode == AudioWaveformMode.Capture ? AutomationControlType.Text : AutomationControlType.Slider;
        protected override string GetItemStatusCore() => owner.AccessibleStatus(owner.State);
        protected override Rect GetBoundingRectangleCore()
        {
            Rect bounds = base.GetBoundingRectangleCore();
            if (owner._canvas is null || bounds.IsEmpty) return bounds;
            // The drawing overhang is decorative. Keep the accessible range's
            // bounds aligned with the same timeline used for pointer navigation.
            double gutter = owner._drawingGutter * owner.XamlRoot.RasterizationScale;
            return new Rect(bounds.X + gutter, bounds.Y, Math.Max(0, bounds.Width - 2 * gutter), bounds.Height);
        }
        protected override object GetPatternCore(PatternInterface patternInterface)
            => patternInterface is PatternInterface.RangeValue or PatternInterface.Value ? this : base.GetPatternCore(patternInterface);
        protected override IList<AutomationPeer> GetChildrenCore() => [];
        protected override bool IsEnabledCore()
            => owner.IsEnabled && (owner.State?.Mode == AudioWaveformMode.Capture || owner.State?.CanSeek == true);
        public bool IsReadOnly => !owner.IsEnabled || owner.State?.CanSeek != true;
        public double Minimum => owner.State?.Trim?.Start.TotalSeconds ?? 0;
        public double Maximum => owner.State?.Trim?.End.TotalSeconds ?? owner.State?.Duration?.TotalSeconds ?? 0;
        public double SmallChange => 1;
        public double LargeChange => 10;
        public double Value => owner.State?.Position.TotalSeconds ?? 0;
        // ItemStatus is cached/diffed by WinUI and must not include a running clock.
        // This read-only formatted companion to RangeValue remains queryable without
        // automatic tick announcements. Seeking uses the numeric range provider.
        string IValueProvider.Value => owner.AccessibleTime();
        bool IValueProvider.IsReadOnly => true;
        void IValueProvider.SetValue(string value) => throw new InvalidOperationException("Use the numeric time range to seek.");
        public void SetValue(double value)
        {
            if (!double.IsFinite(value) || value < Minimum || value > Maximum) throw new ArgumentOutOfRangeException(nameof(value));
            if (IsReadOnly) throw new InvalidOperationException("The media timeline is unavailable.");
            owner.Emit(owner._interaction?.Seek(TimeSpan.FromSeconds(value)));
        }
        // Playback ticks remain queryable but do not produce repeated announcements.
        public void NotifySeek(TimeSpan previous, TimeSpan current)
        {
            RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, previous.TotalSeconds, current.TotalSeconds);
            RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, owner.AccessibleTime(previous), owner.AccessibleTime(current));
        }
        public void NotifyState(AudioWaveformState previous, AudioWaveformState current)
            => RaisePropertyChangedEvent(AutomationElementIdentifiers.ItemStatusProperty,
                owner.AccessibleStatus(previous), owner.AccessibleStatus(current));
    }
}
