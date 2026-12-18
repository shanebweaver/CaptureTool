using CaptureTool.Infrastructure.Edit.Windows.Audio;

namespace CaptureTool.Infrastructure.Edit.Windows.Tests.Audio;

[TestClass]
public sealed class PcmWaveformBuilderTests
{
    [TestMethod]
    public void SplitPackets_KeepThePeakOfEitherChannelAndPartialTail()
    {
        var builder = new PcmWaveformBuilder(48000, 2);
        var samples = new short[4802];
        samples[1] = short.MinValue;
        samples[^2] = 16384;
        builder.Append(samples.AsSpan(0, 2000), -20000, default);
        builder.Append(samples.AsSpan(2000), 188333, default);
        var result = builder.Finish(default);
        Assert.IsTrue(result.IsComplete);
        Assert.AreEqual(2, result.Count);
        Assert.AreEqual(1d, result[0].Peak);
        Assert.AreEqual(.5d, result[1].Peak);
        Assert.AreEqual(TimeSpan.FromMilliseconds(50), result[1].Start);
        Assert.AreEqual(TimeSpan.FromTicks(500208), result.Duration);
    }

    [TestMethod]
    public void StreamTickAndCoarsening_KeepMissingCoverageAndPeaks()
    {
        var builder = new PcmWaveformBuilder(8000, 1, limit: 4);
        var samples = new short[800];
        samples[10] = -8192;
        builder.Append(samples, 0, default);
        builder.StreamTick(TimeSpan.FromMilliseconds(100).Ticks);
        samples[500] = 16384;
        builder.Append(samples, TimeSpan.FromMilliseconds(200).Ticks, default);
        builder.Append(new short[8000], TimeSpan.FromMilliseconds(300).Ticks, default);
        var result = builder.Finish(default);

        Assert.IsLessThanOrEqualTo(4, result.Count);
        Assert.AreEqual(TimeSpan.FromMilliseconds(1300), result.Duration);
        Assert.IsFalse(result.IsComplete);
        Assert.IsFalse(result.Query(TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(200)).HasData);
        Assert.AreEqual(.25d, result[0].Peak);
        Assert.AreEqual(.5d, result.Query(TimeSpan.FromMilliseconds(200), result.Duration).Peak);
    }

    [TestMethod]
    public void InvalidInputAndCancellation_DoNotPublishAnEnvelope()
    {
        var builder = new PcmWaveformBuilder(44100, 2);
        Assert.ThrowsExactly<InvalidDataException>(() => builder.Append([1], 0, default));
        Assert.ThrowsExactly<InvalidDataException>(() => builder.Finish(default));
        Assert.ThrowsExactly<OperationCanceledException>(() => builder.Append([0, 0], 0, new(true)));
        builder.Append([0, 0], 0, default);
        Assert.ThrowsExactly<OperationCanceledException>(() => builder.Finish(new(true)));
    }
}
