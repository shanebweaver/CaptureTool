using CaptureTool.Presentation.Features.Audio;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.System;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Numerics;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Controls;

/// <summary>Draws timed audio; never owns a decoder, capture session, or player.</summary>
public sealed partial class AudioWaveform : UserControl
{
    private const float DrawingGutter = 6;

    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
        nameof(State), typeof(AudioWaveformState), typeof(AudioWaveform), new PropertyMetadata(null, OnStateChanged));

    private readonly UISettings _uiSettings = new();
    private ThemeSettings? _themeSettings;
    private AppWindow? _settingsWindow;
    private bool IsHighContrast => _themeSettings?.HighContrast == true;
    private CanvasControl? _canvas;
    private float _drawingGutter;
    private AudioWaveformViewport? _viewport;
    private AudioWaveformLayout? _layout;
    private double _rulerHeight;
    private XamlRoot? _observedRoot;

    public AudioWaveformState? State
    {
        get => (AudioWaveformState?)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public AudioWaveform()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        SizeChanged += (_, _) => RebuildLayout();
        ActualThemeChanged += (_, _) => RefreshAppearance();
        InitializeInteraction();
    }

    private static void OnStateChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var control = (AudioWaveform)sender;
        var previous = args.OldValue as AudioWaveformState;
        var current = args.NewValue as AudioWaveformState;
        control.UpdateInteraction(previous, current);
        if (current?.Mode == AudioWaveformMode.Capture)
        {
            control.UpdateCaptureVisuals();
            return;
        }
        if (previous?.Mode == AudioWaveformMode.Capture) control.ClearCaptureVisuals();
        // A playback tick only redraws the head/elapsed styling. Waveform queries
        // and text measurements run only when data or geometry changes.
        if (previous?.SourceId != current?.SourceId || previous?.Mode != current?.Mode ||
            previous?.Duration != current?.Duration || !ReferenceEquals(previous?.Envelope, current?.Envelope) ||
            current?.Mode == AudioWaveformMode.Capture && previous?.Position != current.Position)
            control.RebuildLayout();
        else control._canvas?.Invalidate();
    }

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        if (_canvas is not null) return;
        // Give the endpoint triangles raster space outside the timeline without
        // moving its time anchors or changing pointer-to-time mapping.
        _canvas = new CanvasControl { IsHitTestVisible = false };
        _canvas.Draw += Draw;
        Surface.Children.Insert(0, _canvas);
        _observedRoot = XamlRoot;
        if (_observedRoot is not null) _observedRoot.Changed += RootChanged;
        _uiSettings.TextScaleFactorChanged += TextScaleChanged;
        var windowId = XamlRoot.ContentIslandEnvironment.AppWindowId;
        _settingsWindow = AppWindow.GetFromWindowId(windowId);
        _themeSettings = ThemeSettings.CreateForWindowId(windowId);
        _themeSettings.Changed += ContrastChanged;
        _settingsWindow.Destroying += WindowDestroying;
        RebuildLayout();
    }

    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        AbandonInteraction();
        ClearCaptureVisuals();
        if (_observedRoot is not null) _observedRoot.Changed -= RootChanged;
        _observedRoot = null;
        _uiSettings.TextScaleFactorChanged -= TextScaleChanged;
        StopObservingTheme();
        if (_canvas is not null)
        {
            _canvas.Draw -= Draw;
            _canvas.RemoveFromVisualTree();
            _canvas = null;
        }
        _layout = null;
        _viewport = null;
        Ruler.Children.Clear();
    }

    private void RootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => RebuildLayout();
    private void TextScaleChanged(UISettings sender, object args) => DispatcherQueue.TryEnqueue(RebuildLayout);
    private void ContrastChanged(ThemeSettings sender, object args) => DispatcherQueue.TryEnqueue(RefreshAppearance);
    private void WindowDestroying(AppWindow sender, object args) => StopObservingTheme();
    private void StopObservingTheme()
    {
        if (_themeSettings is not null) _themeSettings.Changed -= ContrastChanged;
        if (_settingsWindow is not null) _settingsWindow.Destroying -= WindowDestroying;
        _themeSettings = null;
        _settingsWindow = null;
    }
    private void RefreshAppearance()
    {
        RebuildLayout();
        // Theme resources can settle after ActualThemeChanged.
        DispatcherQueue.TryEnqueue(() => _canvas?.Invalidate());
    }

    private void RebuildLayout()
    {
        if (_canvas is null || ActualWidth <= 0) return;
        // An integral physical-pixel margin preserves the canvas's original
        // raster alignment at fractional display scales.
        double scale = XamlRoot.RasterizationScale;
        _drawingGutter = (float)(Math.Ceiling(DrawingGutter * scale) / scale);
        _canvas.Margin = new Thickness(-_drawingGutter, 0, -_drawingGutter, 0);
        var state = State;
        if (state?.Mode == AudioWaveformMode.Capture)
        {
            UpdateCaptureVisuals(rebuild: true);
            return;
        }
        _viewport = state?.Mode == AudioWaveformMode.Capture
            ? AudioWaveformViewport.Capture(ActualWidth, state.Position)
            : AudioWaveformViewport.Playback(ActualWidth, state?.Duration ?? TimeSpan.Zero);
        var measure = new TextBlock { FontSize = 12, FontFamily = FontFamily };
        double rowHeight = 0;
        double Measure(string text)
        {
            measure.Text = text;
            measure.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            rowHeight = Math.Max(rowHeight, measure.DesiredSize.Height);
            return measure.DesiredSize.Width;
        }
        _layout = AudioWaveformLayout.Create(_viewport, state?.Envelope, Measure);
        Ruler.Children.Clear();
        int rows = 1;
        foreach (var label in _layout.Labels)
        {
            var text = new TextBlock { Text = label.Text, FontSize = 12, FontFamily = FontFamily,
                Foreground = Foreground, Opacity = label.IsFuture && !IsHighContrast ? .6 : 1 };
            Canvas.SetLeft(text, label.LabelLeft);
            Canvas.SetTop(text, label.Row * (rowHeight + 2));
            Ruler.Children.Add(text);
            rows = Math.Max(rows, label.Row + 1);
        }
        _rulerHeight = rows * (rowHeight + 2) + 16;
        RefreshPreview();
        _canvas.Invalidate();
    }

    private void Draw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (_viewport is not { HasTimeline: true } viewport || State is not { } state) return;
        var drawing = args.DrawingSession;
        drawing.Transform = Matrix3x2.CreateTranslation(_drawingGutter, 0);
        float top = (float)_rulerHeight;
        float bottom = (float)Math.Max(top + 1, ActualHeight - 4);
        float center = (top + bottom) / 2;
        float amplitude = Math.Max(0, (bottom - top) / 2 - 8);
        Color primary = ColorOf(Foreground);
        Color accent = ColorOf(Palette.Background);
        Color baseline = ColorOf(Palette.BorderBrush);
        bool contrast = IsHighContrast;
        if (state.Mode == AudioWaveformMode.Capture)
        {
            // The head is a stationary overlay. Cached history and ruler visuals
            // scroll together on the compositor, independently of XAML updates.
            drawing.DrawLine((float)viewport.HeadX, top, (float)viewport.HeadX, bottom,
                contrast ? primary : ColorOf(RecordingPalette.Background), 2);
            return;
        }
        if (_layout is null) return;
        double head = viewport.GetX(_interaction?.DisplayPosition ?? state.Position);
        float start = (float)viewport.GetX(state.Trim?.Start ?? TimeSpan.Zero);
        float end = (float)viewport.GetX(state.Trim?.End ?? viewport.Duration);
        if (state.Trim != null)
        {
            if (!contrast) drawing.FillRectangle(start, top, end - start, bottom - top, Fade(accent, .07));
            drawing.DrawRectangle(start, top, end - start, bottom - top, contrast ? primary : accent, 1);
        }
        double baselineStart = Math.Clamp(viewport.GetX(TimeSpan.Zero), 0, ActualWidth);
        double baselineEnd = state.Mode == AudioWaveformMode.Capture ? viewport.HeadX : ActualWidth;
        for (double x = baselineStart; x <= baselineEnd; x += 6)
            drawing.FillCircle((float)x, center, .7f, baseline);

        foreach (var bar in _layout.Bars)
        {
            if (!bar.Range.HasData || bar.Range.Peak <= 0) continue;
            double x = bar.X + bar.Width / 2;
            bool elapsed = x <= head;
            Color color = contrast ? primary : elapsed ? accent : Fade(accent, .5);
            if (x < start || x > end) color = contrast ? baseline : Fade(primary, .15);
            float height = (float)(bar.Range.Peak * amplitude * 2);
            float width = (float)(contrast && !elapsed ? 1 : bar.Width);
            drawing.FillRoundedRectangle((float)(bar.X + (bar.Width - width) / 2), center - height / 2,
                width, height, width / 2, width / 2, color);
        }

        Color headColor = state.Mode == AudioWaveformMode.Capture && !contrast ? ColorOf(RecordingPalette.Background) : primary;
        if (_interaction?.HoverPosition is { } hover)
        {
            float hoverX = (float)viewport.GetX(hover);
            for (float y = top; y < bottom; y += 6) drawing.DrawLine(hoverX, y, hoverX, Math.Min(y + 2, bottom), baseline, 1);
        }
        float headX = (float)head;
        drawing.DrawLine(headX, top, headX, bottom, headColor, 2);
        if (state.Mode == AudioWaveformMode.Playback)
        {
            using var path = new CanvasPathBuilder(sender);
            path.BeginFigure(headX - 5, top - 8);
            path.AddLine(headX + 5, top - 8);
            path.AddLine(headX, top);
            path.EndFigure(CanvasFigureLoop.Closed);
            using var triangle = CanvasGeometry.CreatePath(path);
            drawing.FillGeometry(triangle, headColor);
        }
    }

    private static Color ColorOf(Brush brush) => (brush as SolidColorBrush)?.Color ?? Microsoft.UI.Colors.Gray;
    private static Color Fade(Color color, double opacity) => Color.FromArgb((byte)(color.A * opacity), color.R, color.G, color.B);
}
