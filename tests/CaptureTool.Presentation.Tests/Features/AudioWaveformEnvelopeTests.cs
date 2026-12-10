using CaptureTool.Domain.Audio;
using FluentAssertions;

namespace CaptureTool.Presentation.Tests.Features;

[TestClass]
public sealed class AudioWaveformEnvelopeTests
{
    [TestMethod]
    public void Query_DistinguishesMeasuredSilenceMissingAndPartialData()
    {
        var envelope = new AudioWaveformEnvelope(Seconds(4), [Bin(0, 1, 0), Bin(2, 3, .25)]);

        envelope.Query(Seconds(0), Seconds(1)).Should().Be(new AudioWaveformRange(0, Seconds(1), Seconds(1)));
        envelope.Query(Seconds(0), Seconds(1)).IsComplete.Should().BeTrue();
        envelope.Query(Seconds(1), Seconds(2)).HasData.Should().BeFalse();
        envelope.Query(Seconds(.5), Seconds(2.5)).Should().Be(new AudioWaveformRange(.25, Seconds(1), Seconds(2)));
        envelope.IsComplete.Should().BeFalse();
    }

    [TestMethod]
    public void Query_PreservesQuietLevelsAndBriefPeaksWithoutNormalizing()
    {
        var envelope = new AudioWaveformEnvelope(Seconds(2),
            [Bin(0, .95, .02), Bin(.95, 1, .8), Bin(1, 2, .03)]);

        envelope.Query(Seconds(0), Seconds(1)).Peak.Should().Be(.8);
        envelope.Query(Seconds(1), Seconds(2)).Peak.Should().Be(.03);
        envelope.IsComplete.Should().BeTrue();
    }

    [TestMethod]
    public void Query_UsesHalfOpenBoundariesAndClipsOutsideTheRecording()
    {
        var envelope = new AudioWaveformEnvelope(Seconds(2), [Bin(0, 1, .9), Bin(1, 2, .2)]);

        envelope.Query(Seconds(1), Seconds(2)).Peak.Should().Be(.2);
        envelope.Query(Seconds(-4), Seconds(.5)).Should().Be(new AudioWaveformRange(.9, Seconds(.5), Seconds(.5)));
        envelope.Query(Seconds(2), Seconds(4)).HasData.Should().BeFalse();
        envelope.Query(Seconds(1), Seconds(1)).HasData.Should().BeFalse();
        Action reversed = () => envelope.Query(Seconds(2), Seconds(1));
        reversed.Should().Throw<ArgumentOutOfRangeException>();
    }

    [TestMethod]
    public void Constructor_OwnsDataAndRejectsInvalidSpans()
    {
        AudioWaveformBin[] bins = [Bin(0, 1, .2)];
        var envelope = new AudioWaveformEnvelope(Seconds(1), bins);
        bins[0] = Bin(0, 1, 1);
        envelope[0].Peak.Should().Be(.2);
        envelope.Query(Seconds(0), Seconds(1)).Peak.Should().Be(.2);

        Action overlap = () => new AudioWaveformEnvelope(Seconds(2), [Bin(0, 1, .2), Bin(.5, 2, .3)]);
        Action outside = () => new AudioWaveformEnvelope(Seconds(1), [Bin(0, 2, .2)]);
        Action emptySpan = () => new AudioWaveformEnvelope(Seconds(1), [default]);
        overlap.Should().Throw<ArgumentException>();
        outside.Should().Throw<ArgumentException>();
        emptySpan.Should().Throw<ArgumentException>();
    }

    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(-.1)]
    [DataRow(1.1)]
    public void Bin_RejectsInvalidLevels(double peak)
    {
        Action create = () => Bin(0, 1, peak);
        create.Should().Throw<ArgumentOutOfRangeException>();
    }

    [TestMethod]
    public void Query_MatchesLinearReferenceAcrossGapsAndFractionalBoundaries()
    {
        Random random = new(522);
        AudioWaveformBin[] bins = Enumerable.Range(0, 300)
            .Select(i => Bin(i * .1, i * .1 + .07, random.NextDouble())).ToArray();
        var envelope = new AudioWaveformEnvelope(Seconds(30), bins);

        for (int i = 0; i < 500; i++)
        {
            TimeSpan start = Seconds(random.NextDouble() * 30);
            TimeSpan end = Seconds(start.TotalSeconds + random.NextDouble() * (30 - start.TotalSeconds));
            var overlapping = bins.Where(bin => bin.End > start && bin.Start < end).ToArray();
            double peak = overlapping.Select(bin => bin.Peak).DefaultIfEmpty().Max();
            long coveredTicks = overlapping.Sum(bin => Math.Min(bin.End.Ticks, end.Ticks) - Math.Max(bin.Start.Ticks, start.Ticks));

            envelope.Query(start, end).Should().Be(new AudioWaveformRange(peak, TimeSpan.FromTicks(coveredTicks), end - start));
        }
    }

    [TestMethod]
    public void TwoHourEnvelope_StaysWithinStorageBudgetAndRetainsLastPeak()
    {
        const int count = 144_000;
        var bins = Enumerable.Range(0, count).Select(i => new AudioWaveformBin(
            TimeSpan.FromMilliseconds(i * 50), TimeSpan.FromMilliseconds((i + 1) * 50), i == count - 1 ? .7 : 0)).ToArray();
        long before = GC.GetAllocatedBytesForCurrentThread();
        var envelope = new AudioWaveformEnvelope(TimeSpan.FromHours(2), bins);
        long allocation = GC.GetAllocatedBytesForCurrentThread() - before;

        allocation.Should().BeLessThan(16 * 1024 * 1024);
        envelope.IsComplete.Should().BeTrue();
        envelope.Query(TimeSpan.Zero, TimeSpan.FromHours(2)).Peak.Should().Be(.7);
        envelope.Query(TimeSpan.Zero, TimeSpan.FromHours(1)).Peak.Should().Be(0);
    }

    [TestMethod]
    public void EmptyEnvelope_IsUnavailableRatherThanVerifiedSilence()
    {
        var envelope = new AudioWaveformEnvelope(Seconds(2), []);
        envelope.IsComplete.Should().BeFalse();
        envelope.Query(TimeSpan.Zero, Seconds(2)).HasData.Should().BeFalse();
        new AudioWaveformEnvelope(TimeSpan.Zero, []).IsComplete.Should().BeFalse();
    }

    private static TimeSpan Seconds(double value) => TimeSpan.FromSeconds(value);
    private static AudioWaveformBin Bin(double start, double end, double peak) => new(Seconds(start), Seconds(end), peak);
}
