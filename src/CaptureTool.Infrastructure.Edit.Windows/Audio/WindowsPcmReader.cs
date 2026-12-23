using CaptureTool.Domain.Capture;
using Windows.Win32;
using Windows.Win32.Media.MediaFoundation;
using Windows.Win32.System.Com;
using Windows.Win32.System.Com.StructuredStorage;
using Windows.Win32.System.Variant;
using static Windows.Win32.Media.MediaFoundation.MF_SOURCE_READER_CONSTANTS;
using static Windows.Win32.Media.MediaFoundation.MF_SOURCE_READER_FLAG;

namespace CaptureTool.Infrastructure.Edit.Windows.Audio;

internal readonly record struct PcmFormat(uint Rate, int Channels)
{
    public int Stride => Channels * sizeof(short);

    public unsafe void Configure(IMFMediaType* type)
    {
        type->SetGUID(PInvoke.MF_MT_MAJOR_TYPE, PInvoke.MFMediaType_Audio);
        type->SetGUID(PInvoke.MF_MT_SUBTYPE, PInvoke.MFAudioFormat_PCM);
        type->SetUINT32(PInvoke.MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
        type->SetUINT32(PInvoke.MF_MT_AUDIO_SAMPLES_PER_SECOND, Rate);
        type->SetUINT32(PInvoke.MF_MT_AUDIO_NUM_CHANNELS, (uint)Channels);
        type->SetUINT32(PInvoke.MF_MT_AUDIO_BLOCK_ALIGNMENT, (uint)Stride);
        type->SetUINT32(PInvoke.MF_MT_AUDIO_AVG_BYTES_PER_SECOND, checked(Rate * (uint)Stride));
    }
}

internal interface IPcmSink
{
    PcmFormat SelectFormat(PcmFormat source) => source;
    void Begin(PcmFormat format);
    void StreamTick(long timestamp) { }
    void Write(ReadOnlySpan<short> samples, long timestamp, CancellationToken token);
    void Complete(CancellationToken token);
}

/// <summary>One synchronous source reader per worker. No sample or COM pointer crosses an await.</summary>
internal static unsafe class WindowsPcmReader
{
    private const uint Audio = unchecked((uint)MF_SOURCE_READER_FIRST_AUDIO_STREAM);

    internal static void Verify(string path, AudioFileFormat source, CancellationToken token) =>
        Read(path, source, null, token);

    internal static void Read(string path, AudioFileFormat? source, IPcmSink? sink, CancellationToken token,
        IProgress<int>? progress = null, PcmRange? range = null)
    {
        token.ThrowIfCancellationRequested();
        PInvoke.CoInitializeEx(null, COINIT.COINIT_MULTITHREADED).ThrowOnFailure();
        try
        {
            PInvoke.MFStartup(PInvoke.MF_VERSION, PInvoke.MFSTARTUP_LITE).ThrowOnFailure();
            IMFSourceReader* reader = null;
            try
            {
                PInvoke.MFCreateSourceReaderFromURL(path, null, &reader).ThrowOnFailure();
                reader->SetStreamSelection(unchecked((uint)MF_SOURCE_READER_ALL_STREAMS), false);
                reader->SetStreamSelection(Audio, true);
                var format = ConfigurePcm(reader, source, sink);
                // Release transforms in the same apartment, before MFShutdown.
                using (sink as IDisposable)
                {
                    sink?.Begin(format);
                    // Seeking into an MP3 can skip frames or produce silence at the cut.
                    // Decode sequentially and discard the prefix without buffering it.
                    var timeline = source == AudioFileFormat.Mp3 && range.HasValue ? new PcmTimeline(format.Rate) : null;
                    // Embedded codecs (including AAC) need preceding packets to decode the
                    // attack at a cut. Clip against the original video timestamps below.
                    long start = range?.Start ?? 0;
                    long seekStart = source switch
                    {
                        AudioFileFormat.Mp3 => 0,
                        null => Math.Max(0, start - TimeSpan.TicksPerSecond / 10),
                        _ => start
                    };
                    ReadSamples(reader, format, sink, token, progress, range, timeline, seekStart);
                    token.ThrowIfCancellationRequested();
                    sink?.Complete(token);
                }
            }
            finally
            {
                if (reader != null) reader->Release();
                PInvoke.MFShutdown();
            }
        }
        finally
        {
            PInvoke.CoUninitialize();
        }
    }

    private static PcmFormat ConfigurePcm(IMFSourceReader* reader, AudioFileFormat? source, IPcmSink? sink)
    {
        IMFMediaType* native = null;
        IMFMediaType* request = null;
        try
        {
            reader->GetNativeMediaType(Audio, 0, &native);
            native->GetGUID(PInvoke.MF_MT_SUBTYPE, out Guid subtype);
            if (source == AudioFileFormat.Mp3)
                RequireAudioType(native, PInvoke.MFAudioFormat_MP3);
            else if (source == AudioFileFormat.Wav && subtype != PInvoke.MFAudioFormat_PCM && subtype != PInvoke.MFAudioFormat_Float)
                throw new NotSupportedException("Unsupported WAV encoding.");

            native->GetUINT32(PInvoke.MF_MT_AUDIO_SAMPLES_PER_SECOND, out uint rate);
            native->GetUINT32(PInvoke.MF_MT_AUDIO_NUM_CHANNELS, out uint channels);
            var original = new PcmFormat(rate, checked((int)channels));
            // Embedded tracks can be multichannel or high-rate. Ask the reader for a supported PCM mix.
            if (source == null)
                original = new PcmFormat(Math.Clamp(rate, 8000u, 48000u), Math.Min(original.Channels, 2));
            var requested = sink?.SelectFormat(original) ?? original;
            PInvoke.MFCreateMediaType(&request).ThrowOnFailure();
            requested.Configure(request);
            reader->SetCurrentMediaType(Audio, request);
            var actual = GetPcmFormat(reader);
            if (actual != requested)
                throw new NotSupportedException("Windows could not prepare the required audio profile.");
            return actual;
        }
        finally
        {
            if (request != null) request->Release();
            if (native != null) native->Release();
        }
    }

    private static void RequireAudioType(IMFMediaType* type, Guid expected)
    {
        type->GetGUID(PInvoke.MF_MT_MAJOR_TYPE, out Guid major);
        type->GetGUID(PInvoke.MF_MT_SUBTYPE, out Guid subtype);
        if (major != PInvoke.MFMediaType_Audio || subtype != expected)
            throw new NotSupportedException("Unexpected audio encoding.");
    }

    private static PcmFormat GetPcmFormat(IMFSourceReader* reader)
    {
        IMFMediaType* type = null;
        try
        {
            reader->GetCurrentMediaType(Audio, &type);
            RequireAudioType(type, PInvoke.MFAudioFormat_PCM);
            type->GetUINT32(PInvoke.MF_MT_AUDIO_BITS_PER_SAMPLE, out uint bits);
            type->GetUINT32(PInvoke.MF_MT_AUDIO_SAMPLES_PER_SECOND, out uint rate);
            type->GetUINT32(PInvoke.MF_MT_AUDIO_NUM_CHANNELS, out uint channels);
            type->GetUINT32(PInvoke.MF_MT_AUDIO_BLOCK_ALIGNMENT, out uint stride);
            if (bits != 16 || rate is < 8000 or > 48000 || channels is < 1 or > 2 || stride != channels * sizeof(short))
                throw new NotSupportedException("The decoder did not return supported PCM16 audio.");
            return new(rate, (int)channels);
        }
        finally
        {
            if (type != null) type->Release();
        }
    }

    private static long GetDuration(IMFSourceReader* reader)
    {
        var status = reader->GetPresentationAttribute(unchecked((uint)MF_SOURCE_READER_MEDIASOURCE),
            PInvoke.MF_PD_DURATION, out var duration);
        if (status.Failed) return 0;
        try
        {
            return duration.vt == VARENUM.VT_UI8 && duration.uhVal <= long.MaxValue ? (long)duration.uhVal : 0;
        }
        finally
        {
            PInvoke.PropVariantClear(ref duration);
        }
    }

    private static void ReadSamples(IMFSourceReader* reader, PcmFormat format, IPcmSink? sink,
        CancellationToken token, IProgress<int>? progress, PcmRange? range, PcmTimeline? timeline, long start)
    {
        long duration = progress == null ? 0 : (range?.End ?? GetDuration(reader)) - start;
        if (start > 0)
        {
            // Seeking can land before the selection. Clip decoded buffers at both boundaries below.
            var position = new PROPVARIANT { vt = VARENUM.VT_I8, hVal = start };
            reader->SetCurrentPosition(Guid.Empty, position);
        }
        int percent = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            IMFSample* sample = null;
            try
            {
                reader->ReadSample(Audio, 0, out _, out uint status, out long timestamp, &sample);
                var flags = (MF_SOURCE_READER_FLAG)status;
                if ((flags & MF_SOURCE_READERF_ERROR) != 0)
                    throw new InvalidDataException("The audio decoder failed.");
                if ((flags & (MF_SOURCE_READERF_NATIVEMEDIATYPECHANGED | MF_SOURCE_READERF_NEWSTREAM)) != 0 ||
                    ((flags & MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED) != 0 && GetPcmFormat(reader) != format))
                    throw new NotSupportedException("The audio format changed during decoding.");
                if (sink == null)
                {
                    if (sample != null)
                    {
                        sample->GetTotalLength(out uint length);
                        if (length > 0 && length % format.Stride == 0) return;
                    }
                    if ((flags & MF_SOURCE_READERF_ENDOFSTREAM) != 0)
                        throw new InvalidDataException("The exported audio could not be decoded.");
                    continue;
                }
                if ((flags & MF_SOURCE_READERF_STREAMTICK) != 0)
                {
                    timeline?.StreamTick(timestamp);
                    sink.StreamTick(timestamp);
                }
                if (sample != null)
                {
                    if (timeline != null)
                    {
                        timeline.BeginSample(timestamp);
                        timestamp = timeline.Position;
                    }
                    if (timestamp >= range?.End) return;
                    AppendSample(sink, sample, timestamp, token, format, range, timeline);
                }
                if (duration > 0)
                {
                    int value = (int)Math.Clamp(95d * (timestamp - start) / duration, 0, 95);
                    if (value > percent) progress!.Report(percent = value);
                }
                if ((flags & MF_SOURCE_READERF_ENDOFSTREAM) != 0) return;
            }
            finally
            {
                if (sample != null) sample->Release();
            }
        }
    }

    private static void AppendSample(IPcmSink sink, IMFSample* sample, long timestamp, CancellationToken token,
        PcmFormat format, PcmRange? range, PcmTimeline? timeline)
    {
        IMFMediaBuffer* buffer = null;
        try
        {
            sample->ConvertToContiguousBuffer(&buffer);
            byte* data;
            uint capacity, length;
            buffer->Lock(&data, &capacity, &length);
            try
            {
                if (data == null || length > capacity || length % sizeof(short) != 0)
                    throw new InvalidDataException("Invalid PCM sample buffer.");
                var samples = new ReadOnlySpan<short>(data, checked((int)(length / sizeof(short))));
                if (range is { } selection)
                {
                    int frames = samples.Length / format.Channels;
                    samples = selection.Clip(samples, timeline?.SegmentStart ?? timestamp, format, timeline?.Frames ?? 0);
                    timeline?.Advance(frames);
                }
                if (!samples.IsEmpty) sink.Write(samples, timestamp, token);
            }
            finally
            {
                buffer->Unlock();
            }
        }
        finally
        {
            if (buffer != null) buffer->Release();
        }
    }
}

internal readonly record struct PcmRange(long Start, long? End)
{
    // Media Foundation timestamps and TimeSpan both use 100 ns ticks. Cut only at complete PCM frames.
    public ReadOnlySpan<short> Clip(ReadOnlySpan<short> samples, long timestamp, PcmFormat format, long precedingFrames = 0)
    {
        if (samples.Length % format.Channels != 0) throw new InvalidDataException("Partial PCM frame.");
        int frames = samples.Length / format.Channels;
        int Offset(long boundary) => format.Channels * (int)Math.Clamp(
            Math.Round((boundary - (double)timestamp) * format.Rate / TimeSpan.TicksPerSecond) - precedingFrames, 0, frames);
        return samples[Offset(Start)..(End.HasValue ? Offset(End.Value) : samples.Length)];
    }
}
