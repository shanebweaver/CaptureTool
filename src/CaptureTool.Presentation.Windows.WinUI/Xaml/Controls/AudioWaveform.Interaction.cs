using CaptureTool.Presentation.Features.Audio;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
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
    private bool _announceSeek;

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
    }

    private void PointerDown(object sender, PointerRoutedEventArgs args)
    {
        if (State?.CanSeek != true || _viewport is null || _pointerId is not null) return;
        var point = args.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) return;
        Focus(FocusState.Pointer);
        if (!CapturePointer(args.Pointer)) return;
        _pointerId = args.Pointer.PointerId;
        Emit(_interaction?.BeginDrag(_viewport.GetTime(point.Position.X)));
        RefreshPreview();
        args.Handled = true;
    }

    private void PointerMove(object sender, PointerRoutedEventArgs args)
    {
        if (_viewport is null) return;
        TimeSpan target = _viewport.GetTime(args.GetCurrentPoint(this).Position.X);

        if (_pointerId == args.Pointer.PointerId)
        {
            _interaction?.MoveDrag(target);
            args.Handled = true;
        }
        else if (_pointerId is null && args.Pointer.PointerDeviceType != PointerDeviceType.Touch)
            _interaction?.Hover(target);
        RefreshPreview();
    }

    private void PointerUp(object sender, PointerRoutedEventArgs args)
    {
        if (_pointerId != args.Pointer.PointerId || _viewport is null) return;
        _interaction?.MoveDrag(_viewport.GetTime(args.GetCurrentPoint(this).Position.X));
        var intent = _interaction?.CommitDrag();
        _pointerId = null;
        ReleasePointerCapture(args.Pointer);
        Emit(intent);
        RefreshPreview();
        args.Handled = true;
    }

    private void PointerCancel(object sender, PointerRoutedEventArgs args)
    {
        if (_pointerId == args.Pointer.PointerId) CancelInteraction();
    }

    private void CancelInteraction()
    {
        var intent = _interaction?.CancelDrag();
        _pointerId = null;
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

    private sealed partial class WaveformPeer(AudioWaveform owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider
    {
        protected override string GetClassNameCore() => nameof(AudioWaveform);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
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
            => patternInterface == PatternInterface.RangeValue ? this : base.GetPatternCore(patternInterface);
        protected override IList<AutomationPeer> GetChildrenCore() => [];
        protected override bool IsEnabledCore() => owner.IsEnabled && owner.State?.CanSeek == true;
        public bool IsReadOnly => !IsEnabled();
        public double Minimum => 0;
        public double Maximum => owner.State?.Duration?.TotalSeconds ?? 0;
        public double SmallChange => 1;
        public double LargeChange => 10;
        public double Value => owner.State?.Position.TotalSeconds ?? 0;
        public void SetValue(double value)
        {
            if (!double.IsFinite(value) || value < Minimum || value > Maximum) throw new ArgumentOutOfRangeException(nameof(value));
            if (IsReadOnly) throw new InvalidOperationException("The media timeline is unavailable.");
            owner.Emit(owner._interaction?.Seek(TimeSpan.FromSeconds(value)));
        }
        // Playback ticks remain queryable but do not produce repeated announcements.
        public void NotifySeek(TimeSpan previous, TimeSpan current)
            => RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, previous.TotalSeconds, current.TotalSeconds);
    }
}
