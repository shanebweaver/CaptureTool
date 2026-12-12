using CaptureKit.Abstractions;
using CaptureTool.Domain.Audio;
using FluentAssertions;
using System.Runtime.InteropServices;

namespace CaptureTool.Infrastructure.Capture.Windows.Tests;

[TestClass]
public sealed class RecordedAudioWaveformAdapterTests
{
    [TestMethod]
    [DataRow(8, new byte[] { 128, 192 })]
    [DataRow(16, new byte[] { 0, 0, 0, 64 })]
    [DataRow(24, new byte[] { 0, 0, 0, 0, 0, 64 })]
    [DataRow(32, new byte[] { 0, 0, 0, 0, 0, 0, 0, 64 })]
    public void IntegerPcm_UsesAllChannelsAndAbsoluteLevels(int bits, byte[] bytes)
    {
        var result = Read(bytes, Format(AudioSampleEncoding.PcmInteger, bits, channels: 2));
        result.Should().ContainSingle().Which.Peak.Should().Be(.5);
        result[0].FrameCount.Should().Be(1);
    }

    [TestMethod]
    public void Identical32BitBytes_UseDeclaredEncodingInsteadOfGuessing()
    {
        byte[] bytes = BitConverter.GetBytes(.5f);
        Read(bytes, Format(AudioSampleEncoding.IeeeFloat, 32))[0].Peak.Should().Be(.5);
        Read(bytes, Format(AudioSampleEncoding.PcmInteger, 32))[0].Peak.Should().Be(0x3F000000 / 2147483648d);
    }

    [TestMethod]
    public void ExtensiblePcm_IgnoresPaddingBits()
    {
        var format = Format(AudioSampleEncoding.PcmInteger, 32);
        format.ValidBitsPerSample = 24;
        Read(BitConverter.GetBytes(0x400000FF), format)[0].Peak.Should().Be(.5);
        Read(BitConverter.GetBytes(unchecked((int)0x800000FF)), format)[0].Peak.Should().Be(1);
    }

    [TestMethod]
    public void FloatingPoint_ClipsFiniteLevelsAndTreatsNonfiniteDataAsUnknown()
    {
        Read(BitConverter.GetBytes(-1.5d), Format(AudioSampleEncoding.IeeeFloat, 64))[0].Peak.Should().Be(1);
        Read(BitConverter.GetBytes(float.NaN), Format(AudioSampleEncoding.IeeeFloat, 32))[0].Peak.Should().BeNull();
        Read(BitConverter.GetBytes(float.PositiveInfinity), Format(AudioSampleEncoding.IeeeFloat, 32))[0].Peak.Should().BeNull();
    }

    [TestMethod]
    public void LargeCallbacks_SplitOnRecordingTimeBinsWithoutLosingBriefPeaks()
    {
        float[] samples = new float[120];
        samples[17] = .75f;
        samples[96] = .25f;
        byte[] bytes = new byte[samples.Length * 4];
        Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
        var result = Read(bytes, Format(AudioSampleEncoding.IeeeFloat, 32));
        result.Select(block => block.FirstFrame).Should().Equal(0, 50, 100);
        result.Select(block => block.FrameCount).Should().Equal(50, 50, 20);
        result.Select(block => block.Peak).Should().Equal(.75, .25, 0);
        result.Should().OnlyContain(block => block.SampleRate == 1000);
    }

    [TestMethod]
    public void CallbackAcrossBinBoundary_PreservesAbsoluteFrameOffsets()
    {
        var format = Format(AudioSampleEncoding.PcmInteger, 16);
        format.FirstFrame = 40;
        var result = Read(new byte[40], format);
        result.Select(block => block.FirstFrame).Should().Equal(40, 50);
        result.Select(block => block.FrameCount).Should().Equal(10, 10);
        result.Should().OnlyContain(block => block.Peak == 0);
    }

    [TestMethod]
    public void UnknownOrMalformedFormat_PreservesTimeWithoutDereferencingBuffer()
    {
        foreach (int invalidField in Enumerable.Range(0, 5))
        {
            var sample = Format(AudioSampleEncoding.PcmInteger, 32);
            sample.DataPointer = 1; // Must never be read with these invalid descriptors.
            sample.FirstFrame = 48000;
            sample.NumFrames = 480;
            switch (invalidField)
            {
                case 0: sample.Encoding = AudioSampleEncoding.Unknown; break;
                case 1: sample.BlockAlign = 1; break;
                case 2: sample.Channels = 0; break;
                case 3: sample.ValidBitsPerSample = 33; break;
                case 4: sample.DataPointer = 0; break;
            }
            var blocks = new List<AudioWaveformFrameBlock>();
            RecordedAudioWaveformAdapter.Visit(sample, blocks.Add);
            blocks.Should().ContainSingle().Which.Should().Be(new AudioWaveformFrameBlock(48000, 480, 1000, null));
        }
    }

    [TestMethod]
    public void InvalidTiming_IsRejectedBeforeReadingNativeMemory()
    {
        var sample = Format(AudioSampleEncoding.IeeeFloat, 32);
        sample.DataPointer = 1;
        sample.NumFrames = 1;
        sample.FirstFrame = long.MaxValue;
        var blocks = new List<AudioWaveformFrameBlock>();
        RecordedAudioWaveformAdapter.Visit(sample, blocks.Add);
        sample.FirstFrame = 0;
        sample.SampleRate = 0;
        RecordedAudioWaveformAdapter.Visit(sample, blocks.Add);
        blocks.Should().BeEmpty();
    }

    private static RecordedAudioSampleData Format(AudioSampleEncoding encoding, int bits, ushort channels = 1)
        => new() { Encoding = encoding, BitsPerSample = (ushort)bits, ValidBitsPerSample = (ushort)bits,
            Channels = channels, BlockAlign = (ushort)(channels * bits / 8), SampleRate = 1000 };

    private static List<AudioWaveformFrameBlock> Read(byte[] bytes, RecordedAudioSampleData sample)
    {
        nint memory = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, memory, bytes.Length);
            sample.DataPointer = memory;
            sample.NumFrames = (uint)(bytes.Length / sample.BlockAlign);
            var result = new List<AudioWaveformFrameBlock>();
            RecordedAudioWaveformAdapter.Visit(sample, result.Add);
            return result;
        }
        finally { Marshal.FreeHGlobal(memory); }
    }
}
