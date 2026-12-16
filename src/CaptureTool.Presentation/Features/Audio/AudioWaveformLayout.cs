using CaptureTool.Domain.Audio;
using System.Globalization;

namespace CaptureTool.Presentation.Features.Audio;

public enum AudioWaveformDensity { Compact, Standard, Spacious }

public readonly record struct AudioWaveformVisualStyle(AudioWaveformDensity Density, double BarWidth, double Spacing, double LabelGap)
{
    public static AudioWaveformVisualStyle ForWidth(double width) => width switch
    {
        < 480 => new(AudioWaveformDensity.Compact, 2, 4, 20),
        < 960 => new(AudioWaveformDensity.Standard, 3, 3, 28),
        _ => new(AudioWaveformDensity.Spacious, 3, 2, 36)
    };
}

public readonly record struct AudioWaveformDisplayBar(double X, double Width, TimeSpan Start, TimeSpan End, AudioWaveformRange Range);

/// <summary>X is the exact time anchor; LabelLeft and Row place measured text without moving that anchor.</summary>
public readonly record struct AudioWaveformRulerLabel(TimeSpan Time, string Text, double X, double LabelLeft, double Width, int Row, bool IsFuture);

/// <summary>Bounded display detail derived from timed data, never one UI element per source sample.</summary>
public sealed class AudioWaveformLayout
{
    public const int MaximumBarCount = 2048;
    public const int MaximumLabelCount = 64;
    private static readonly double[] RulerSteps = [.01, .02, .05, .1, .2, .5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600];

    public AudioWaveformVisualStyle Style { get; }
    public IReadOnlyList<AudioWaveformDisplayBar> Bars { get; }
    public IReadOnlyList<AudioWaveformRulerLabel> Labels { get; }

    private AudioWaveformLayout(AudioWaveformVisualStyle style, List<AudioWaveformDisplayBar> bars, List<AudioWaveformRulerLabel> labels)
    {
        Style = style;
        Bars = bars.AsReadOnly();
        Labels = labels.AsReadOnly();
    }

    public static AudioWaveformLayout Create(AudioWaveformViewport viewport, AudioWaveformEnvelope? envelope,
        Func<string, double> measureLabel, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(viewport);
        ArgumentNullException.ThrowIfNull(measureLabel);
        culture ??= CultureInfo.CurrentCulture;
        AudioWaveformVisualStyle style = AudioWaveformVisualStyle.ForWidth(viewport.Width);
        List<AudioWaveformDisplayBar> bars = [];
        List<AudioWaveformRulerLabel> labels = [];
        if (!viewport.HasTimeline) return new(style, bars, labels);

        int count = (int)Math.Clamp(Math.Floor(viewport.Width / (style.BarWidth + style.Spacing)), 1, MaximumBarCount);
        double stride = viewport.Width / count;
        double span = viewport.EndSeconds - viewport.StartSeconds;
        if (viewport.Mode == AudioWaveformMode.Capture)
            bars.AddRange(CreateCaptureBars(viewport.StartSeconds, viewport.EndSeconds, viewport.Duration, envelope, style));
        else for (int i = 0; i < count; i++)
        {
            double startSeconds = Math.Max(0, viewport.StartSeconds + span * i / count);
            double endSeconds = Math.Min(viewport.Duration.TotalSeconds, viewport.StartSeconds + span * (i + 1) / count);
            if (endSeconds <= startSeconds) continue; // No pre-recording or future bars.
            TimeSpan start = AudioWaveformViewport.FromSeconds(startSeconds);
            TimeSpan end = AudioWaveformViewport.FromSeconds(endSeconds);
            if (end <= start) continue;
            AudioWaveformRange range = envelope?.Query(start, end) ?? new(0, TimeSpan.Zero, end - start);
            // Envelope queries clip to their duration. Preserve the full display interval's coverage.
            range = range with { Duration = end - start };
            double left = Math.Max(i * stride, viewport.GetX(start));
            double right = Math.Min((i + 1) * stride, viewport.GetX(end));
            double width = Math.Min(style.BarWidth, Math.Max(0, right - left));
            bars.Add(new((left + right - width) / 2, width, start, end, range));
        }

        double Measure(string text)
        {
            double width = measureLabel(text);
            if (!double.IsFinite(width) || width < 0) throw new ArgumentOutOfRangeException(nameof(measureLabel));
            return width;
        }

        AudioWaveformRulerLabel MakeLabel(TimeSpan time, int row = 0)
        {
            string text = FormatTime(time, culture);
            double width = Measure(text);
            double x = viewport.GetX(time);
            return new(time, text, x, Math.Clamp(x - width / 2, 0, Math.Max(0, viewport.Width - width)), width, row,
                viewport.Mode == AudioWaveformMode.Capture && time > viewport.Duration);
        }

        if (viewport.Mode == AudioWaveformMode.Playback)
        {
            AudioWaveformRulerLabel first = MakeLabel(TimeSpan.Zero);
            AudioWaveformRulerLabel last = MakeLabel(viewport.Duration);
            // The control reserves two text rows when endpoints cannot share a row.
            if (first.LabelLeft + first.Width + style.LabelGap > last.LabelLeft) last = last with { Row = 1 };
            labels.Add(first);
            labels.Add(last);
        }

        double sampleWidth = Math.Max(Measure(FormatTime(AudioWaveformViewport.FromSeconds(Math.Max(0, viewport.EndSeconds)), culture)),
            Measure(FormatTime(AudioWaveformViewport.FromSeconds(Math.Max(0, viewport.StartSeconds)), culture)));
        // Reserve fractional-second width too, since an integral endpoint may have a shorter label.
        sampleWidth = Math.Max(sampleWidth, Measure(FormatTime(TimeSpan.FromMilliseconds(12345), culture)));
        double labelSlots = Math.Clamp(viewport.Width / Math.Max(1, sampleWidth + style.LabelGap), 1, MaximumLabelCount - 2);
        double step = GetRulerStep(span / labelSlots);
        double firstSeconds = Math.Ceiling(Math.Max(0, viewport.StartSeconds) / step) * step;
        for (int i = 0; i < MaximumLabelCount - 2; i++)
        {
            double seconds = firstSeconds + i * step;
            if (seconds > viewport.EndSeconds) break;
            TimeSpan time = AudioWaveformViewport.FromSeconds(seconds);
            if (labels.Any(label => label.Time == time)) continue;
            AudioWaveformRulerLabel candidate = MakeLabel(time);
            if (labels.Any(label => label.Text == candidate.Text)) continue;
            if (candidate.LabelLeft + candidate.Width > viewport.Width) continue;
            if (labels.Any(label => label.Row == 0 && candidate.LabelLeft < label.LabelLeft + label.Width + style.LabelGap &&
                candidate.LabelLeft + candidate.Width + style.LabelGap > label.LabelLeft)) continue;
            labels.Add(candidate);
        }

        labels.Sort((a, b) => a.Time.CompareTo(b.Time));
        return new(style, bars, labels);
    }

    /// <summary>
    /// Capture bins are anchored to recording time, independent of the viewport.
    /// X is relative to startSeconds. Completed bins translate without regrouping
    /// their samples as the recording advances. The latest bin may still grow.
    /// </summary>
    public static IReadOnlyList<AudioWaveformDisplayBar> CreateCaptureBars(double startSeconds, double endSeconds,
        TimeSpan duration, AudioWaveformEnvelope? envelope, AudioWaveformVisualStyle style)
    {
        List<AudioWaveformDisplayBar> bars = [];
        double end = Math.Min(endSeconds, duration.TotalSeconds);
        if (end <= Math.Max(0, startSeconds)) return bars;
        double pitch = style.BarWidth + style.Spacing;
        pitch *= Math.Max(1, Math.Ceiling((end - Math.Max(0, startSeconds)) * AudioWaveformViewport.CapturePixelsPerSecond
            / (pitch * (MaximumBarCount - 1))));
        double interval = pitch / AudioWaveformViewport.CapturePixelsPerSecond;
        double first = Math.Floor(Math.Max(0, startSeconds) / interval);
        for (int i = 0; i < MaximumBarCount; i++)
        {
            TimeSpan start = AudioWaveformViewport.FromSeconds((first + i) * interval);
            TimeSpan stop = AudioWaveformViewport.FromSeconds(Math.Min(end, (first + i + 1) * interval));
            if (stop <= start) break;
            AudioWaveformRange range = envelope?.Query(start, stop) ?? new(0, TimeSpan.Zero, stop - start);
            range = range with { Duration = stop - start };
            double left = (start.TotalSeconds - startSeconds) * AudioWaveformViewport.CapturePixelsPerSecond;
            double right = (stop.TotalSeconds - startSeconds) * AudioWaveformViewport.CapturePixelsPerSecond;
            double width = Math.Min(style.BarWidth, right - left);
            bars.Add(new((left + right - width) / 2, width, start, stop, range));
        }
        return bars;
    }

    private static double GetRulerStep(double minimum)
    {
        foreach (double step in RulerSteps)
        {
            if (step >= minimum) return step;
        }

        // Keep long timelines bounded without walking one tick at a time.
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(minimum / 3600)));
        double hours = minimum / 3600 / magnitude;
        return (hours <= 2 ? 2 : hours <= 5 ? 5 : 10) * magnitude * 3600;
    }

    public static string FormatTime(TimeSpan time, CultureInfo? culture = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(time, TimeSpan.Zero);
        culture ??= CultureInfo.CurrentCulture;
        // Round only the display, using integer clock ticks to avoid floating-point
        // artifacts. Carry rounding across seconds/minutes/hours before formatting.
        const long ticksPerHundredth = TimeSpan.TicksPerSecond / 100;
        long hundredths = time.Ticks / ticksPerHundredth;
        if (time.Ticks % ticksPerHundredth >= ticksPerHundredth / 2) hundredths++;
        long seconds = hundredths / 100;
        long hours = seconds / 3600;
        long minutes = seconds / 60 % 60;
        string whole = hours > 0
            ? $"{hours.ToString(culture)}:{minutes.ToString("00", culture)}:{(seconds % 60).ToString("00", culture)}"
            : $"{minutes.ToString(culture)}:{(seconds % 60).ToString("00", culture)}";
        return time.Ticks % TimeSpan.TicksPerSecond == 0 ? whole
            : whole + culture.NumberFormat.NumberDecimalSeparator + (hundredths % 100).ToString("00", culture);
    }
}
