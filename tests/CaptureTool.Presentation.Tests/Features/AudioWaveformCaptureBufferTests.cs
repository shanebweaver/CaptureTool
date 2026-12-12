using CaptureTool.Domain.Audio;
using FluentAssertions;

namespace CaptureTool.Presentation.Tests.Features;

[TestClass]
public sealed class AudioWaveformCaptureBufferTests
{
    [TestMethod]
    [DataRow(1)]
    [DataRow(5)]
    [DataRow(10)]
    public void AppendingBeforeDisplayUpdates_PreservesBriefPeaksAndAbsoluteLevels(int callbackFrames)
    {
        var buffer = new AudioWaveformCaptureBuffer(1000);
        for (int frame = 0; frame < 600; frame += callbackFrames)
        {
            double peak = Enumerable.Range(frame, callbackFrames).Max(i => i is 37 or 257 or 599 ? .4 : .02);
            buffer.Append(new(frame, callbackFrames, 1000, peak));
        }
        // No snapshots or UI updates occurred while the audio arrived.
        var result = buffer.CreateSnapshot();
        result.Count.Should().Be(12);
        result.IsComplete.Should().BeTrue();
        result.Duration.Should().Be(TimeSpan.FromMilliseconds(600));
        result[0].Peak.Should().Be(.4);
        result[5].Peak.Should().Be(.4);
        result[11].Peak.Should().Be(.4);
        result[1].Peak.Should().Be(.02);
    }

    [TestMethod]
    [DataRow(44100u)]
    [DataRow(48000u)]
    public void FrameTime_DoesNotAccumulateCallbackRounding(uint rate)
    {
        var buffer = new AudioWaveformCaptureBuffer(rate);
        for (int frame = 0; frame < rate; frame++) buffer.Append(new(frame, 1, rate, 0));
        buffer.Duration.Should().Be(TimeSpan.FromSeconds(1));
        var result = buffer.CreateSnapshot();
        result.IsComplete.Should().BeTrue();
        result.Count.Should().Be(20);
        result.Query(TimeSpan.Zero, result.Duration).Peak.Should().Be(0);
    }

    [TestMethod]
    public void MissingAndUnmeasuredFrames_DoNotBecomeSilenceOrMoveLaterAudioEarlier()
    {
        var buffer = new AudioWaveformCaptureBuffer(1000);
        buffer.Append(new(0, 10, 1000, 0));
        buffer.Append(new(10, 10, 1000, null));
        buffer.Append(new(30, 10, 1000, .25)); // Frames 20..30 were not delivered.
        var result = buffer.CreateSnapshot();
        result.Duration.Should().Be(TimeSpan.FromMilliseconds(40));
        result.Count.Should().Be(2); // Do not merge across a gap within one 50 ms bin.
        result.IsComplete.Should().BeFalse();
        result.Query(TimeSpan.Zero, TimeSpan.FromMilliseconds(10)).IsComplete.Should().BeTrue();
        result.Query(TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(30)).HasData.Should().BeFalse();
        result[1].Start.Should().Be(TimeSpan.FromMilliseconds(30));
        result[1].Peak.Should().Be(.25);
    }

    [TestMethod]
    public void Snapshot_RemainsImmutableWhenTheLastBinChanges()
    {
        var buffer = new AudioWaveformCaptureBuffer(1000);
        buffer.Append(new(0, 10, 1000, .1));
        var earlier = buffer.CreateSnapshot();
        buffer.Append(new(10, 10, 1000, .8));
        earlier.Duration.Should().Be(TimeSpan.FromMilliseconds(10));
        earlier[0].Peak.Should().Be(.1);
        earlier[0].End.Should().Be(TimeSpan.FromMilliseconds(10));
        buffer.CreateSnapshot()[0].Peak.Should().Be(.8);
    }

    [TestMethod]
    public void InvalidOrderOrFormat_DoesNotModifyAcceptedData()
    {
        var buffer = new AudioWaveformCaptureBuffer(1000);
        buffer.Append(new(0, 20, 1000, .25));
        Action overlap = () => buffer.Append(new(10, 20, 1000, .9));
        Action changedRate = () => buffer.Append(new(20, 20, 48000, .9));
        Action emptyBlock = () => buffer.Append(default);
        overlap.Should().Throw<ArgumentException>();
        changedRate.Should().Throw<ArgumentException>();
        emptyBlock.Should().Throw<ArgumentException>();
        buffer.FramePosition.Should().Be(20);
        buffer.CreateSnapshot()[0].Peak.Should().Be(.25);
    }

    [TestMethod]
    public void InvalidFrameMetadataAndLevels_AreRejected()
    {
        Action negativeOffset = () => _ = new AudioWaveformFrameBlock(-1, 1, 1000, 0);
        Action noFrames = () => _ = new AudioWaveformFrameBlock(0, 0, 1000, 0);
        Action unknownRate = () => _ = new AudioWaveformFrameBlock(0, 1, 0, 0);
        Action nonfinitePeak = () => _ = new AudioWaveformFrameBlock(0, 1, 1000, double.NaN);
        Action unnormalizedPeak = () => _ = new AudioWaveformFrameBlock(0, 1, 1000, 1.1);
        Action overflowingTime = () => _ = new AudioWaveformFrameBlock(0, long.MaxValue, 1, 0);
        negativeOffset.Should().Throw<ArgumentOutOfRangeException>();
        noFrames.Should().Throw<ArgumentOutOfRangeException>();
        unknownRate.Should().Throw<ArgumentOutOfRangeException>();
        nonfinitePeak.Should().Throw<ArgumentOutOfRangeException>();
        unnormalizedPeak.Should().Throw<ArgumentOutOfRangeException>();
        overflowingTime.Should().Throw<OverflowException>();
    }

    [TestMethod]
    public void TwoHoursOfCapture_BoundsRetentionAndSnapshotAllocation()
    {
        var buffer = new AudioWaveformCaptureBuffer(1000);
        const long frames = 1000 * 60 * 60 * 2;
        long beforeAppend = GC.GetAllocatedBytesForCurrentThread();
        for (long frame = 0; frame < frames; frame += 10)
            buffer.Append(new(frame, 10, 1000, frame == frames - 10 ? .75 : .1));
        long appendAllocation = GC.GetAllocatedBytesForCurrentThread() - beforeAppend;
        long beforeSnapshot = GC.GetAllocatedBytesForCurrentThread();
        var result = buffer.CreateSnapshot();
        long snapshotAllocation = GC.GetAllocatedBytesForCurrentThread() - beforeSnapshot;

        appendAllocation.Should().BeLessThan(64 * 1024);
        snapshotAllocation.Should().BeLessThan(1024 * 1024);
        buffer.Duration.Should().Be(TimeSpan.FromHours(2));
        buffer.RetainedFrom.Should().Be(TimeSpan.FromMinutes(115));
        buffer.Count.Should().Be(6000);
        result.Count.Should().Be(buffer.Count);
        result[0].Start.Should().Be(buffer.RetainedFrom);
        result[result.Count - 1].End.Should().Be(buffer.Duration);
        result[result.Count - 1].Peak.Should().Be(.75);
        result.Query(TimeSpan.Zero, TimeSpan.FromMinutes(1)).HasData.Should().BeFalse();
        result.Query(buffer.RetainedFrom, buffer.Duration).IsComplete.Should().BeTrue();
        result.IsComplete.Should().BeFalse(); // Expired history is not invented silence.
    }

    [TestMethod]
    public void FragmentedInput_RespectsCapacityWithoutBridgingGaps()
    {
        var buffer = new AudioWaveformCaptureBuffer(1000, maximumBinCount: 4);
        for (int frame = 0; frame < 100; frame += 2)
        {
            buffer.Append(new(frame, 1, 1000, 0));
            buffer.Append(new(frame + 1, 1, 1000, null));
        }
        var result = buffer.CreateSnapshot();
        result.Count.Should().Be(4);
        result.Duration.Should().Be(TimeSpan.FromMilliseconds(100));
        result.Query(TimeSpan.Zero, result.Duration).CoveredDuration.Should().Be(TimeSpan.FromMilliseconds(4));
        result.IsComplete.Should().BeFalse();
    }

    [TestMethod]
    public void ExpiringHistory_ClipsPartialBinsWithoutChangingPeakOrDuration()
    {
        var buffer = new AudioWaveformCaptureBuffer(1000, historyDuration: TimeSpan.FromMilliseconds(75));
        buffer.Append(new(0, 100, 1000, .2));
        var result = buffer.CreateSnapshot();
        result[0].Start.Should().Be(TimeSpan.FromMilliseconds(25));
        result[0].Peak.Should().Be(.2);
        result[result.Count - 1].End.Should().Be(TimeSpan.FromMilliseconds(100));
        result.Query(buffer.RetainedFrom, buffer.Duration).IsComplete.Should().BeTrue();
    }
}
