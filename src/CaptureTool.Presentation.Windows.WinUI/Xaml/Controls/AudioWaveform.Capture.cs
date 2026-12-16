using CaptureTool.Presentation.Features.Audio;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using System.Diagnostics;
using System.Numerics;
using Windows.Foundation;
using Windows.UI;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Controls;

public sealed partial class AudioWaveform
{
    // Five seconds = 240 DIPs: a multiple of both capture bar pitches and the
    // dotted baseline pitch. Completed tiles are never repainted on clock ticks.
    private const double CaptureTileSeconds = 5;
    private const double CaptureTileWidth = CaptureTileSeconds * AudioWaveformViewport.CapturePixelsPerSecond;
    private readonly Stopwatch _captureTime = Stopwatch.StartNew();
    private AudioWaveformCaptureClock _captureClock = new();
    private readonly Dictionary<long, CaptureTile> _captureTiles = [];
    private readonly Dictionary<long, TextBlock> _captureLabels = [];
    private Grid? _captureClip;
    private Canvas? _captureTrack;
    private CompositionPropertySet? _captureMotion;
    private Guid _captureSource;
    private long _captureRevision = -1;
    private long _captureRulerPage = long.MinValue;
    private bool _captureHasEnvelope;
    private double _captureOrigin;

    private void UpdateCaptureVisuals(bool rebuild = false)
    {
        if (_canvas is null || State is not { Mode: AudioWaveformMode.Capture } state || ActualWidth <= 0) return;
        if (_captureTrack is null)
        {
            _captureTrack = new Canvas { IsHitTestVisible = false };
            _captureClip = new Grid { IsHitTestVisible = false };
            _captureClip.Children.Add(_captureTrack);
            Surface.Children.Insert(0, _captureClip);
            Ruler.Children.Clear();
            var compositor = ElementCompositionPreview.GetElementVisual(_captureTrack).Compositor;
            _captureMotion = compositor.CreatePropertySet();
            _captureMotion.InsertScalar("Position", 0);
            _captureMotion.InsertScalar("Confirmed", 0);
            using var scroll = compositor.CreateExpressionAnimation("-Min(clock.Position, clock.Confirmed) * 48");
            scroll.SetReferenceParameter("clock", _captureMotion);
            foreach (var element in new UIElement[] { _captureTrack, Ruler })
            {
                ElementCompositionPreview.SetIsTranslationEnabled(element, true);
                ElementCompositionPreview.GetElementVisual(element).StartAnimation("Translation.X", scroll);
            }
            rebuild = true;
        }

        bool hasEnvelope = state.Envelope is not null;
        bool reset = _captureSource != state.SourceId || !_captureClock.IsRunning || state.Position < _captureClock.ConfirmedPosition;
        TimeSpan previousPosition = _captureClock.ConfirmedPosition;
        rebuild |= _captureSource != state.SourceId || hasEnvelope != _captureHasEnvelope;
        _captureSource = state.SourceId;
        _captureHasEnvelope = hasEnvelope;
        TimeSpan now = _captureTime.Elapsed;
        _captureClock.Update(state.SourceId, state.Position, state.MediaState == AudioWaveformMediaState.Recording, now);
        reset |= !_captureClock.IsRunning || state.Position.TotalSeconds - previousPosition.TotalSeconds > 1;
        bool reanchor = _captureRevision != _captureClock.Revision;
        double previousOrigin = _captureOrigin;
        if (reanchor)
        {
            _captureRevision = _captureClock.Revision;
            _captureOrigin = _captureClock.AnchorSeconds;
        }
        if (reset)
        {
            _captureMotion!.StopAnimation("Position");
            _captureMotion.InsertScalar("Position", (float)(_captureClock.GetSeconds(now) - _captureOrigin));
        }
        if (_captureClock.IsRunning && (reset || reanchor || state.Position != previousPosition))
        {
            // Retarget from the compositor's actual current value. Short segments
            // continually anchor motion to accepted audio instead of assuming a
            // long-running animation clock matches the hardware/monotonic clock.
            var compositor = _captureMotion!.Compositor;
            using var animation = compositor.CreateScalarKeyFrameAnimation();
            using var linear = compositor.CreateLinearEasingFunction();
            animation.SetScalarParameter("originShift", reset ? 0 : (float)(_captureOrigin - previousOrigin));
            animation.InsertExpressionKeyFrame(0, "this.StartingValue - originShift");
            animation.InsertKeyFrame(1, (float)(state.Position.TotalSeconds - _captureOrigin), linear);
            double remaining = state.Position.TotalSeconds - _captureClock.GetSeconds(now);
            animation.Duration = TimeSpan.FromSeconds(Math.Max(1d / 120, remaining / _captureClock.Rate));
            animation.DelayTime = _captureClock.GetRemainingDelay(now);
            animation.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
            _captureMotion.StartAnimation("Position", animation);
        }
        _captureMotion!.InsertScalar("Confirmed", (float)(state.Position.TotalSeconds - _captureOrigin));
        _viewport = AudioWaveformViewport.Capture(ActualWidth, state.Position);
        _layout = null;

        if (rebuild)
        {
            ClearCaptureTiles();
            _captureRulerPage = long.MinValue;
        }
        double displayed = _captureClock.GetSeconds(_captureTime.Elapsed);
        UpdateCaptureRuler(displayed, reanchor);
        if (rebuild)
        {
            _captureClip!.Clip = new RectangleGeometry { Rect = new Rect(0, _rulerHeight, ActualWidth / 2, Math.Max(0, ActualHeight - _rulerHeight)) };
            RulerViewport.Clip = new RectangleGeometry { Rect = new Rect(0, 0, ActualWidth, ActualHeight) };
        }

        long first = (long)Math.Floor(Math.Max(0, displayed - ActualWidth / 2 / AudioWaveformViewport.CapturePixelsPerSecond) / CaptureTileSeconds);
        long last = (long)Math.Floor(state.Position.TotalSeconds / CaptureTileSeconds);
        // A delayed publication can span arbitrarily much time. Retain just the
        // visible history plus the head tile; catch-up brings later tiles in.
        last = Math.Min(last, (long)Math.Floor(displayed / CaptureTileSeconds) + 1);
        foreach (long key in _captureTiles.Keys.Where(key => key < first || key > last).ToArray()) RemoveCaptureTile(key);
        var style = AudioWaveformVisualStyle.ForWidth(ActualWidth);
        for (long key = first; key <= last; key++)
        {
            if (!_captureTiles.TryGetValue(key, out var tile))
            {
                tile = new CaptureTile(key, ActualHeight, _rulerHeight, ColorOf(Palette.BorderBrush),
                    IsHighContrast ? ColorOf(Foreground) : ColorOf(Palette.Background));
                _captureTiles.Add(key, tile);
                _captureTrack.Children.Add(tile.Canvas);
            }
            SetCaptureX(tile.Canvas, ActualWidth / 2 + (key * CaptureTileSeconds - _captureOrigin) * AudioWaveformViewport.CapturePixelsPerSecond);
            double through = Math.Min(state.Position.TotalSeconds, (key + 1) * CaptureTileSeconds);
            if (tile.Through != through)
            {
                tile.Through = through;
                tile.Bars = AudioWaveformLayout.CreateCaptureBars(key * CaptureTileSeconds, (key + 1) * CaptureTileSeconds,
                    state.Position, state.Envelope, style);
                tile.Canvas.Invalidate();
            }
        }
        if (rebuild) _canvas.Invalidate();
    }

    private void UpdateCaptureRuler(double displayed, bool reanchor)
    {
        long page = (long)Math.Floor(displayed / CaptureTileSeconds);
        if (_captureRulerPage != page)
        {
            _captureRulerPage = page;
            var measure = new TextBlock { FontSize = 12, FontFamily = FontFamily };
            Dictionary<string, Size> sizes = [];
            double Measure(string text)
            {
                if (!sizes.TryGetValue(text, out var size))
                {
                    measure.Text = text;
                    measure.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    sizes[text] = size = measure.DesiredSize;
                }
                return size.Width;
            }
            // Overscan one tile on both sides. Labels enter and leave through the
            // clip, rather than sticking to an edge or being recreated each tick.
            var viewport = AudioWaveformViewport.Capture(ActualWidth + CaptureTileWidth * 2, TimeSpan.FromSeconds(page * CaptureTileSeconds));
            var ruler = AudioWaveformLayout.Create(viewport, null, Measure);
            _rulerHeight = sizes.Values.Max(size => size.Height) + 18;
            var times = ruler.Labels.Select(label => label.Time.Ticks).ToHashSet();
            foreach (long time in _captureLabels.Keys.Where(time => !times.Contains(time)).ToArray())
            {
                Ruler.Children.Remove(_captureLabels[time]);
                _captureLabels.Remove(time);
            }
            foreach (var label in ruler.Labels)
            {
                if (!_captureLabels.TryGetValue(label.Time.Ticks, out var text))
                {
                    text = new TextBlock { Text = label.Text, FontSize = 12, FontFamily = FontFamily };
                    _captureLabels.Add(label.Time.Ticks, text);
                    Ruler.Children.Add(text);
                }
                text.Foreground = Foreground;
                text.Width = label.Width;
            }
            reanchor = true;
        }
        foreach (var (ticks, text) in _captureLabels)
        {
            double seconds = TimeSpan.FromTicks(ticks).TotalSeconds;
            if (reanchor)
                SetCaptureX(text, ActualWidth / 2 + (seconds - _captureOrigin) * AudioWaveformViewport.CapturePixelsPerSecond - text.Width / 2);
            text.Opacity = !IsHighContrast && seconds > displayed ? .6 : 1;
        }
    }

    private static void SetCaptureX(UIElement element, double x)
    {
        // Keep tile and label anchors in the compositor too. Canvas.Left goes
        // through XAML layout rounding, independently snapping their positions
        // when the local clock origin changes at fractional display scales.
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        ElementCompositionPreview.GetElementVisual(element).Properties.InsertVector3("Translation", new Vector3((float)x, 0, 0));
    }

    private void RemoveCaptureTile(long key)
    {
        var tile = _captureTiles[key];
        _captureTrack?.Children.Remove(tile.Canvas);
        tile.Dispose();
        _captureTiles.Remove(key);
    }

    private void ClearCaptureTiles()
    {
        foreach (long key in _captureTiles.Keys.ToArray()) RemoveCaptureTile(key);
    }

    private void ClearCaptureVisuals()
    {
        ClearCaptureTiles();
        _captureMotion?.StopAnimation("Position");
        _captureMotion?.Dispose();
        _captureMotion = null;
        if (_captureTrack is not null)
        {
            foreach (var element in new UIElement[] { _captureTrack, Ruler })
            {
                var visual = ElementCompositionPreview.GetElementVisual(element);
                visual.StopAnimation("Translation.X");
                visual.Properties.InsertVector3("Translation", Vector3.Zero);
            }
        }
        if (_captureClip is not null) Surface.Children.Remove(_captureClip);
        _captureClip = null;
        _captureTrack = null;
        _captureLabels.Clear();
        Ruler.Children.Clear();
        RulerViewport.Clip = null;
        _captureRulerPage = long.MinValue;
        _captureRevision = -1;
        _captureSource = Guid.Empty;
        _captureClock = new();
    }

    private sealed class CaptureTile : IDisposable
    {
        private readonly long _key;
        private readonly float _center;
        private readonly float _amplitude;
        private readonly Color _baseline;
        private readonly Color _accent;
        public CanvasControl Canvas { get; }
        public double Through { get; set; } = -1;
        public IReadOnlyList<AudioWaveformDisplayBar> Bars { get; set; } = [];

        public CaptureTile(long key, double height, double rulerHeight, Color baseline, Color accent)
        {
            _key = key;
            float top = (float)rulerHeight;
            float bottom = (float)Math.Max(top + 1, height - 4);
            _center = (top + bottom) / 2;
            _amplitude = Math.Max(0, (bottom - top) / 2 - 8);
            _baseline = baseline;
            _accent = accent;
            Canvas = new CanvasControl { Width = CaptureTileWidth, Height = height, IsHitTestVisible = false };
            Canvas.Draw += DrawTile;
        }

        private void DrawTile(CanvasControl sender, CanvasDrawEventArgs args)
        {
            var drawing = args.DrawingSession;
            double end = (Through - _key * CaptureTileSeconds) * AudioWaveformViewport.CapturePixelsPerSecond;
            for (double x = 0; x <= end; x += 6) drawing.FillCircle((float)x, _center, .7f, _baseline);
            foreach (var bar in Bars)
            {
                if (!bar.Range.HasData || bar.Range.Peak <= 0) continue;
                float height = (float)(bar.Range.Peak * _amplitude * 2);
                float width = (float)bar.Width;
                drawing.FillRoundedRectangle((float)bar.X, _center - height / 2, width, height, width / 2, width / 2, _accent);
            }
        }

        public void Dispose()
        {
            Canvas.Draw -= DrawTile;
            Canvas.RemoveFromVisualTree();
        }
    }
}
