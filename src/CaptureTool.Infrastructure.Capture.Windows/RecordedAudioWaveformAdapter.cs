using CaptureKit.Abstractions;
using CaptureTool.Domain.Audio;

namespace CaptureTool.Infrastructure.Capture.Windows;

/// <summary>Consumes the borrowed native buffer synchronously, before any display throttling.</summary>
internal static class RecordedAudioWaveformAdapter
{
    public static unsafe void Visit(RecordedAudioSampleData sample, Action<AudioWaveformFrameBlock> accept)
    {
        AudioWaveformFrameBlock unknown;
        try { unknown = new(sample.FirstFrame, sample.NumFrames, sample.SampleRate, null); }
        catch (ArgumentException) { return; }
        catch (OverflowException) { return; }

        bool integer = sample.Encoding == AudioSampleEncoding.PcmInteger && sample.BitsPerSample is 8 or 16 or 24 or 32;
        bool floating = sample.Encoding == AudioSampleEncoding.IeeeFloat && sample.BitsPerSample is 32 or 64 &&
            sample.ValidBitsPerSample == sample.BitsPerSample;
        if (sample.DataPointer == 0 || sample.Channels == 0 || (!integer && !floating) ||
            sample.ValidBitsPerSample == 0 || sample.ValidBitsPerSample > sample.BitsPerSample ||
            sample.BlockAlign != (uint)sample.Channels * (sample.BitsPerSample / 8) ||
            (long)sample.NumFrames * sample.BlockAlign > int.MaxValue)
        {
            accept(unknown);
            return;
        }

        int bytesPerSample = sample.BitsPerSample / 8;
        long framesPerBin = Math.Max(1, (sample.SampleRate + 10L) / 20);
        byte* data = (byte*)sample.DataPointer;
        long frame = sample.FirstFrame;
        long end = unknown.EndFrame;
        while (frame < end)
        {
            long count = Math.Min(framesPerBin - frame % framesPerBin, end - frame);
            byte* next = data + (frame - sample.FirstFrame) * sample.BlockAlign;
            double peak = 0;
            bool measured = true;
            for (long index = 0; index < count * sample.Channels; index++, next += bytesPerSample)
            {
                double value;
                if (floating)
                    value = sample.BitsPerSample == 32 ? *(float*)next : *(double*)next;
                else
                {
                    int raw = sample.BitsPerSample switch
                    {
                        8 => next[0] - 128,
                        16 => *(short*)next,
                        24 => (next[0] << 8 | next[1] << 16 | next[2] << 24) >> 8,
                        _ => *(int*)next,
                    };
                    // Extensible PCM valid bits are left-aligned; discard padding.
                    raw >>= sample.BitsPerSample - sample.ValidBitsPerSample;
                    value = raw / (double)(1L << (sample.ValidBitsPerSample - 1));
                }
                if (!double.IsFinite(value)) measured = false;
                else peak = Math.Max(peak, Math.Min(1, Math.Abs(value)));
            }
            accept(new(frame, count, sample.SampleRate, measured ? peak : null));
            frame += count;
        }
    }
}
