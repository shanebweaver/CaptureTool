using CaptureTool.Domain.Audio;
using CaptureTool.Presentation.Features.Audio;
using FluentAssertions;
using System.Globalization;

namespace CaptureTool.Presentation.Tests.Features;

[TestClass]
public sealed class AudioWaveformLayoutTests
{
    [TestMethod]
    [DataRow(320d, AudioWaveformDensity.Compact)]
    [DataRow(640d, AudioWaveformDensity.Standard)]
    [DataRow(1200d, AudioWaveformDensity.Spacious)]
    public void Playback_ReferenceClipRetainsFullDurationEventAndHeadTime(double width, AudioWaveformDensity density)
    {
        var viewport = AudioWaveformViewport.Playback(width, Seconds(19.14));
        var envelope = new AudioWaveformEnvelope(Seconds(19.14), [Bin(0, 10, 0), Bin(10, 10.05, .7), Bin(10.05, 19.14, .02)]);
        var layout = Create(viewport, envelope);

        layout.Style.Density.Should().Be(density);
        viewport.GetTime(viewport.GetX(Seconds(12.52))).Should().Be(Seconds(12.52));
        viewport.GetX(Seconds(19.14)).Should().Be(width);
        layout.Bars.Where(bar => bar.Range.Peak == .7).Should().OnlyContain(bar => bar.Start < Seconds(10.05) && bar.End > Seconds(10));
        layout.Bars.Max(bar => bar.Range.Peak).Should().Be(.7);
        layout.Labels.First().Time.Should().Be(TimeSpan.Zero);
        layout.Labels.Last().Time.Should().Be(Seconds(19.14));
        layout.Labels.Last().Text.Should().Be("0:19.14");
        layout.Bars.Should().OnlyContain(bar => bar.X >= 0 && bar.X + bar.Width <= width);
        AssertNoOverlap(layout);
    }

    [TestMethod]
    public void ResponsiveTreatments_ChangeWidthSpacingAndDetail()
    {
        var compact = Create(AudioWaveformViewport.Playback(320, Seconds(19.14)));
        var standard = Create(AudioWaveformViewport.Playback(640, Seconds(19.14)));
        var spacious = Create(AudioWaveformViewport.Playback(1200, Seconds(19.14)));
        compact.Style.BarWidth.Should().BeLessThan(standard.Style.BarWidth);
        compact.Style.Spacing.Should().BeGreaterThan(standard.Style.Spacing);
        standard.Style.Spacing.Should().BeGreaterThan(spacious.Style.Spacing);
        compact.Bars.Count.Should().BeLessThan(standard.Bars.Count);
        standard.Bars.Count.Should().BeLessThan(spacious.Bars.Count);
        compact.Labels.Count.Should().BeLessThan(spacious.Labels.Count);
    }

    [TestMethod]
    public void Capture_WiderViewportRevealsHistoryWithSameScaleAndCenteredHead()
    {
        var narrow = AudioWaveformViewport.Capture(480, Seconds(30));
        var wide = AudioWaveformViewport.Capture(960, Seconds(30));

        narrow.StartSeconds.Should().Be(25);
        wide.StartSeconds.Should().Be(20);
        narrow.GetX(Seconds(30)).Should().Be(narrow.HeadX);
        wide.GetX(Seconds(30)).Should().Be(wide.HeadX);
        (narrow.HeadX - narrow.GetX(Seconds(28))).Should().Be(wide.HeadX - wide.GetX(Seconds(28)));
        Create(wide).Labels.Should().Contain(label => label.IsFuture);
    }

    [TestMethod]
    public void Capture_StartAndPauseDoNotInventHistoryFutureActivityOrNegativeLabels()
    {
        var ready = Create(AudioWaveformViewport.Capture(640, TimeSpan.Zero));
        ready.Bars.Should().BeEmpty();
        ready.Labels.Should().OnlyContain(label => label.Time >= TimeSpan.Zero);

        var viewport = AudioWaveformViewport.Capture(640, Seconds(1));
        var envelope = new AudioWaveformEnvelope(Seconds(1), [Bin(0, 1, .2)]);
        var first = Create(viewport, envelope);
        var paused = Create(viewport, envelope);
        first.Bars.Should().Equal(paused.Bars);
        first.Labels.Should().Equal(paused.Labels);
        first.Bars.Should().OnlyContain(bar => bar.Start >= TimeSpan.Zero && bar.End <= Seconds(1) && bar.X + bar.Width <= viewport.HeadX);
    }

    [TestMethod]
    public void MissingDataAndMeasuredSilenceRemainDifferentAfterLayout()
    {
        var envelope = new AudioWaveformEnvelope(Seconds(4), [Bin(0, 1, 0), Bin(2, 3, .1)]);
        var layout = Create(AudioWaveformViewport.Playback(480, Seconds(4)), envelope);
        layout.Bars.Should().Contain(bar => bar.Range.IsComplete && bar.Range.Peak == 0);
        layout.Bars.Should().Contain(bar => !bar.Range.HasData);
        layout.Bars.Max(bar => bar.Range.Peak).Should().Be(.1);

        var longerMedia = Create(AudioWaveformViewport.Playback(480, Seconds(8)), envelope);
        longerMedia.Bars.Where(bar => bar.Start >= Seconds(4)).Should().OnlyContain(bar => !bar.Range.HasData);
    }

    [TestMethod]
    public void Ruler_UsesMeasuredTextAndStacksCrowdedEndpoints()
    {
        var layout = AudioWaveformLayout.Create(AudioWaveformViewport.Playback(90, Seconds(19.14)), null, text => text.Length * 20, CultureInfo.InvariantCulture);
        layout.Labels.Should().HaveCount(2);
        layout.Labels[0].Row.Should().Be(0);
        layout.Labels[1].Row.Should().Be(1);
        AssertNoOverlap(layout);

        var scaled = AudioWaveformLayout.Create(AudioWaveformViewport.Playback(640, TimeSpan.FromHours(2)), null, text => text.Length * 24, CultureInfo.InvariantCulture);
        scaled.Labels.Last().Text.Should().Be("2:00:00");
        AssertNoOverlap(scaled);
    }

    [TestMethod]
    public void VeryShortAndTwoHourTimelinesHaveBoundedDetailAndExactEndpoints()
    {
        foreach (TimeSpan duration in new[] { TimeSpan.FromTicks(1), TimeSpan.FromMilliseconds(5), TimeSpan.FromHours(2) })
        {
            var viewport = AudioWaveformViewport.Playback(100_000, duration);
            var layout = Create(viewport);
            layout.Bars.Count.Should().BeLessThanOrEqualTo(AudioWaveformLayout.MaximumBarCount);
            layout.Labels.Count.Should().BeLessThanOrEqualTo(AudioWaveformLayout.MaximumLabelCount);
            layout.Labels.Last().Time.Should().Be(duration);
            viewport.GetTime(-20).Should().Be(TimeSpan.Zero);
            viewport.GetTime(viewport.Width + 20).Should().Be(duration);
            AssertNoOverlap(layout);
        }
    }

    [TestMethod]
    public void TwoHourSource_RendersBoundedDetailWithoutLosingPeaksNearEitherEndpoint()
    {
        const int count = 144_000;
        var bins = Enumerable.Range(0, count).Select(i => new AudioWaveformBin(
            TimeSpan.FromMilliseconds(i * 50), TimeSpan.FromMilliseconds((i + 1) * 50), i is 1 or count - 2 ? .8 : .01)).ToArray();
        var envelope = new AudioWaveformEnvelope(TimeSpan.FromHours(2), bins);
        var viewport = AudioWaveformViewport.Playback(1200, envelope.Duration);
        long before = GC.GetAllocatedBytesForCurrentThread();
        var layout = Create(viewport, envelope);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        allocated.Should().BeLessThan(256 * 1024);
        layout.Bars.Should().HaveCount(240);
        layout.Bars.First().Range.Peak.Should().Be(.8);
        layout.Bars.Last().Range.Peak.Should().Be(.8);
        layout.Bars.Skip(1).SkipLast(1).Should().OnlyContain(bar => bar.Range.Peak == .01);
        layout.Bars.Should().OnlyContain(bar => bar.Range.IsComplete);
        layout.Labels.Last().Time.Should().Be(envelope.Duration);
    }

    [TestMethod]
    public void ZeroWidthOrUnknownDurationProducesNoInvalidGeometry()
    {
        Create(AudioWaveformViewport.Playback(0, Seconds(5))).Bars.Should().BeEmpty();
        Create(AudioWaveformViewport.Playback(640, TimeSpan.Zero)).Labels.Should().BeEmpty();
        AudioWaveformViewport.Playback(0, Seconds(5)).GetTime(10).Should().Be(TimeSpan.Zero);
        Action nanWidth = () => AudioWaveformViewport.Playback(double.NaN, Seconds(5));
        nanWidth.Should().Throw<ArgumentOutOfRangeException>();
    }

    [TestMethod]
    [DataRow(0L, "0:00")]
    [DataRow(150_000_000L, "0:15")]
    [DataRow(153_000_000L, "0:15.30")]
    [DataRow(170_496_666L, "0:17.05")]
    [DataRow(170_449_999L, "0:17.04")]
    [DataRow(170_450_000L, "0:17.05")]
    [DataRow(1L, "0:00.00")]
    [DataRow(599_950_000L, "1:00.00")]
    [DataRow(35_999_950_000L, "1:00:00.00")]
    public void FormatTime_RoundsFractionToTwoDigits(long ticks, string expected)
    {
        AudioWaveformLayout.FormatTime(TimeSpan.FromTicks(ticks), CultureInfo.InvariantCulture).Should().Be(expected);
    }

    [TestMethod]
    public void FormatTime_PreservesHoursAndCulture()
    {
        AudioWaveformLayout.FormatTime(Seconds(19.14), CultureInfo.GetCultureInfo("fr-FR")).Should().Be("0:19,14");
        AudioWaveformLayout.FormatTime(Seconds(15.3), CultureInfo.GetCultureInfo("fr-FR")).Should().Be("0:15,30");
        AudioWaveformLayout.FormatTime(TimeSpan.FromHours(27) + Seconds(.125), CultureInfo.InvariantCulture).Should().Be("27:00:00.13");
    }

    [TestMethod]
    public void Ruler_RoundsDisplayWithoutChangingEndpointTimeOrRepeatingLabels()
    {
        TimeSpan duration = TimeSpan.FromTicks(170_496_666);
        var layout = Create(AudioWaveformViewport.Playback(640, duration));
        layout.Labels.Last().Text.Should().Be("0:17.05");
        layout.Labels.Last().Time.Should().Be(duration);
        layout.Labels.Last().X.Should().Be(640);
        AssertNoOverlap(layout);

        var shortClip = Create(AudioWaveformViewport.Playback(1200, TimeSpan.FromMilliseconds(14)));
        shortClip.Labels.Select(label => label.Text).Should().OnlyHaveUniqueItems();
    }

    private static AudioWaveformLayout Create(AudioWaveformViewport viewport, AudioWaveformEnvelope? envelope = null)
        => AudioWaveformLayout.Create(viewport, envelope, text => text.Length * 7, CultureInfo.InvariantCulture);

    private static void AssertNoOverlap(AudioWaveformLayout layout)
    {
        foreach (var row in layout.Labels.GroupBy(label => label.Row))
        {
            var labels = row.OrderBy(label => label.LabelLeft).ToArray();
            for (int i = 1; i < labels.Length; i++)
            {
                labels[i].LabelLeft.Should().BeGreaterThanOrEqualTo(labels[i - 1].LabelLeft + labels[i - 1].Width);
            }
        }
    }

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);
    private static AudioWaveformBin Bin(double start, double end, double peak) => new(Seconds(start), Seconds(end), peak);
}
