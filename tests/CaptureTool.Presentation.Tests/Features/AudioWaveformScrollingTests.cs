using CaptureTool.Domain.Audio;
using CaptureTool.Presentation.Features.Audio;
using FluentAssertions;

namespace CaptureTool.Presentation.Tests.Features;

[TestClass]
public sealed class AudioWaveformScrollingTests
{
    [TestMethod]
    [DataRow(320d)]
    [DataRow(640d)]
    [DataRow(1200d)]
    public void CompletedCaptureBarsTranslateWithoutChangingTimeOrPeak(double width)
    {
        var envelope = new AudioWaveformEnvelope(Seconds(20), [new(Seconds(0), Seconds(4.95), 0),
            new(Seconds(4.95), Seconds(5.05), .8), new(Seconds(5.05), Seconds(20), 0)]);
        var first = Layout(6);
        foreach (double seconds in new[] { 6.017, 6.05, 6.1, 6.2 })
        {
            var next = Layout(seconds);
            foreach (var bar in first.Bars.Where(bar => bar.Range.Peak > 0))
            {
                var translated = next.Bars.Single(item => item.Start == bar.Start);
                translated.End.Should().Be(bar.End);
                translated.Range.Should().Be(bar.Range);
                translated.Width.Should().BeApproximately(bar.Width, 1e-9);
                (translated.X - bar.X).Should().BeApproximately(-(seconds - 6) * 48, 1e-7);
            }
        }
        AudioWaveformLayout Layout(double seconds) => AudioWaveformLayout.Create(
            AudioWaveformViewport.Capture(width, Seconds(seconds)), envelope, text => text.Length * 7);
    }

    [TestMethod]
    public void CaptureClockMovesBetweenPublicationsAndNeverExceedsKnownAudio()
    {
        var clock = new AudioWaveformCaptureClock();
        Guid source = Guid.NewGuid();
        clock.Update(source, Seconds(0), true, Seconds(0));
        clock.Update(source, Seconds(.05), true, Seconds(.05));
        clock.Update(source, Seconds(.1), true, Seconds(.1));
        clock.GetSeconds(Seconds(.116)).Should().BeApproximately(.016, 1e-6);
        clock.GetSeconds(Seconds(.133)).Should().BeApproximately(.033, 1e-6);
        clock.GetSeconds(Seconds(1)).Should().Be(.1);
        long revision = clock.Revision;
        clock.Update(source, Seconds(.8), true, Seconds(1));
        clock.Revision.Should().BeGreaterThan(revision);
        clock.GetSeconds(Seconds(1)).Should().Be(.1, "returning samples must not jump the display");
        clock.GetSeconds(Seconds(1.05)).Should().Be(.1);
        clock.GetSeconds(Seconds(1.116)).Should().BeApproximately(.116, 1e-6);
    }

    [TestMethod]
    public void CaptureClockHandlesJitterPauseResumeAndSourceReplacement()
    {
        var clock = new AudioWaveformCaptureClock();
        Guid source = Guid.NewGuid();
        clock.Update(source, Seconds(0), true, Seconds(0));
        double previous = 0;
        for (int frame = 1; frame <= 600; frame++)
        {
            double now = frame / 60d;
            if (frame % 3 == 0) clock.Update(source, Seconds(now - (frame % 9 == 0 ? .02 : 0)), true, Seconds(now));
            double value = clock.GetSeconds(Seconds(now));
            value.Should().BeGreaterThanOrEqualTo(previous);
            value.Should().BeLessThanOrEqualTo(clock.ConfirmedPosition.TotalSeconds);
            if (now > 1) (value - previous).Should().BeApproximately(1 / 60d, 1e-6);
            previous = value;
        }
        clock.Update(source, Seconds(10), false, Seconds(10));
        clock.GetSeconds(Seconds(100)).Should().Be(10);
        clock.Update(source, Seconds(10), true, Seconds(100));
        clock.GetSeconds(Seconds(100.05)).Should().Be(10);
        clock.Update(Guid.NewGuid(), Seconds(0), true, Seconds(101));
        clock.GetSeconds(Seconds(101.5)).Should().Be(0);
    }

    [TestMethod]
    public void CaptureClockCatchesUpGraduallyAfterLargePublicationDelay()
    {
        var clock = new AudioWaveformCaptureClock();
        Guid source = Guid.NewGuid();
        clock.Update(source, Seconds(0), true, Seconds(0));
        clock.Update(source, Seconds(.05), true, Seconds(.05));
        clock.Update(source, Seconds(1), true, Seconds(1));
        double previous = clock.GetSeconds(Seconds(1));
        for (int frame = 61; frame <= 600; frame++)
        {
            double now = frame / 60d;
            if (frame % 3 == 0) clock.Update(source, Seconds(now), true, Seconds(now));
            double value = clock.GetSeconds(Seconds(now));
            (value - previous).Should().BeInRange(0, 1.25 / 60 + 1e-6);
            previous = value;
        }
        (10 - previous).Should().BeLessThan(.15);
    }

    private static TimeSpan Seconds(double value) => TimeSpan.FromSeconds(value);

    [TestMethod]
    public void CaptureClockRebasesLongRecordingsAndRecoversFromSuspension()
    {
        var clock = new AudioWaveformCaptureClock();
        Guid source = Guid.NewGuid();
        clock.Update(source, Seconds(7200), true, Seconds(0));
        for (int frame = 1; frame <= 4000; frame++)
        {
            double now = frame / 60d;
            if (frame % 3 == 0) clock.Update(source, Seconds(7200 + now), true, Seconds(now));
            clock.GetSeconds(Seconds(now)).Should().BeApproximately(7200 + Math.Max(0, now - .1), 1e-6);
        }
        clock.AnchorSeconds.Should().BeGreaterThan(7250, "local compositor coordinates are periodically rebased");
        clock.Update(source, Seconds(7800), true, Seconds(600));
        clock.GetSeconds(Seconds(600)).Should().BeApproximately(7799.9, 1e-6);
        clock.GetSeconds(Seconds(601)).Should().Be(7800, "suspension recovery still cannot invent recorded frames");
    }
}
