using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Media.MediaFoundation;
using static Windows.Win32.Media.MediaFoundation.MFT_MESSAGE_TYPE;

namespace CaptureTool.Infrastructure.Edit.Windows.Audio;

/// <summary>
/// Drives the synchronous Windows MP3 transform explicitly. A normal end-of-input
/// alone can lose the final sound, especially on recordings shorter than a frame.
/// </summary>
internal sealed unsafe class Mp3Writer(Stream output) : IPcmSink, IDisposable
{
    private const uint BytesPerSecond = 192000 / 8;
    private IMFTransform* _encoder;
    private MFT_OUTPUT_STREAM_INFO _info;
    private PcmFormat _format;
    private long _frames;

    public PcmFormat SelectFormat(PcmFormat source) =>
        new(source.Rate is 32000 or 44100 or 48000 ? source.Rate : 44100, Math.Min(2, source.Channels));

    public void Begin(PcmFormat format)
    {
        _format = format;
        MP3ACMCodecWrapper.CreateInstance(out _encoder).ThrowOnFailure();
        ConfigureOutput();
        IMFMediaType* pcm = null;
        try
        {
            PInvoke.MFCreateMediaType(&pcm).ThrowOnFailure();
            format.Configure(pcm);
            _encoder->SetInputType(0, pcm, 0);
        }
        finally
        {
            if (pcm != null) pcm->Release();
        }

        _encoder->ProcessMessage(MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, 0);
        _encoder->ProcessMessage(MFT_MESSAGE_NOTIFY_START_OF_STREAM, 0);
        _encoder->GetOutputStreamInfo(0, out _info);
    }

    private void ConfigureOutput()
    {
        IMFMediaType* mono = null;
        try
        {
            for (uint index = 0; ; index++)
            {
                IMFMediaType* type = null;
                try
                {
                    var hr = _encoder->GetOutputAvailableType(0, index, &type);
                    if (hr == HRESULT.MF_E_NO_MORE_TYPES) break;
                    hr.ThrowOnFailure();
                    type->GetUINT32(PInvoke.MF_MT_AUDIO_SAMPLES_PER_SECOND, out uint rate);
                    type->GetUINT32(PInvoke.MF_MT_AUDIO_NUM_CHANNELS, out uint channels);
                    if (rate != _format.Rate || channels != _format.Channels) continue;
                    type->GetUINT32(PInvoke.MF_MT_AUDIO_AVG_BYTES_PER_SECOND, out uint bytes);
                    if (bytes == BytesPerSecond)
                    {
                        _encoder->SetOutputType(0, type, 0);
                        return;
                    }

                    // Windows may only advertise mono up to 128 kbps. Retain
                    // the codec's other attributes and request exactly 192.
                    if (channels == 1 && bytes == 16000 && mono == null)
                    {
                        PInvoke.MFCreateMediaType(&mono).ThrowOnFailure();
                        type->CopyAllItems((IMFAttributes*)mono);
                        mono->SetUINT32(PInvoke.MF_MT_AUDIO_AVG_BYTES_PER_SECOND, BytesPerSecond);
                    }
                }
                finally
                {
                    if (type != null) type->Release();
                }
            }

            if (mono == null) throw new NotSupportedException("No matching Windows MP3 encoder profile.");
            _encoder->SetOutputType(0, mono, 0);
        }
        finally
        {
            if (mono != null) mono->Release();
        }
    }

    public void Write(ReadOnlySpan<short> samples, long timestamp, CancellationToken token)
    {
        if (samples.Length % _format.Channels != 0) throw new InvalidDataException("Partial PCM frame.");
        while (!samples.IsEmpty)
        {
            token.ThrowIfCancellationRequested();
            int count = Math.Min(4096 * _format.Channels, samples.Length);
            var bytes = MemoryMarshal.AsBytes(samples[..count]);
            IMFSample* input = null;
            IMFMediaBuffer* buffer = null;
            try
            {
                PInvoke.MFCreateMemoryBuffer((uint)bytes.Length, &buffer).ThrowOnFailure();
                byte* data;
                buffer->Lock(&data, null, null);
                try { bytes.CopyTo(new Span<byte>(data, bytes.Length)); }
                finally { buffer->Unlock(); }
                buffer->SetCurrentLength((uint)bytes.Length);
                PInvoke.MFCreateSample(&input).ThrowOnFailure();
                input->AddBuffer(buffer);
                long start = TimeAt(_frames);
                _frames += count / _format.Channels;
                input->SetSampleTime(start);
                input->SetSampleDuration(TimeAt(_frames) - start);
                Process(input, token);
            }
            finally
            {
                if (input != null) input->Release();
                if (buffer != null) buffer->Release();
            }
            samples = samples[count..];
        }
    }

    private long TimeAt(long frame) => (long)((Int128)frame * TimeSpan.TicksPerSecond / _format.Rate);

    private void Process(IMFSample* input, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (input != null)
            {
                var accepted = _encoder->ProcessInput(0, input, 0);
                if (accepted != HRESULT.MF_E_NOTACCEPTING)
                {
                    accepted.ThrowOnFailure();
                    input = null;
                }
            }

            MFT_OUTPUT_DATA_BUFFER result = default;
            IMFMediaBuffer* memory = null;
            try
            {
                if ((_info.dwFlags & (uint)_MFT_OUTPUT_STREAM_INFO_FLAGS.MFT_OUTPUT_STREAM_PROVIDES_SAMPLES) == 0)
                {
                    PInvoke.MFCreateAlignedMemoryBuffer(Math.Max(65536, _info.cbSize),
                        _info.cbAlignment == 0 ? 0 : _info.cbAlignment - 1, &memory).ThrowOnFailure();
                    PInvoke.MFCreateSample(&result.pSample).ThrowOnFailure();
                    result.pSample->AddBuffer(memory);
                }
                uint status;
                var hr = _encoder->ProcessOutput(0, 1, &result, &status);
                if (hr == HRESULT.MF_E_TRANSFORM_NEED_MORE_INPUT && input == null) return;
                hr.ThrowOnFailure();
                if (result.pSample == null) throw new InvalidDataException("Missing encoded sample.");
                WriteEncoded(result.pSample);
            }
            finally
            {
                if (memory != null) memory->Release();
                if (result.pEvents != null) result.pEvents->Release();
                if (result.pSample != null) result.pSample->Release();
            }
        }
    }

    private void WriteEncoded(IMFSample* sample)
    {
        IMFMediaBuffer* buffer = null;
        try
        {
            sample->ConvertToContiguousBuffer(&buffer);
            byte* data;
            uint size;
            buffer->Lock(&data, null, &size);
            try
            {
                if (size == 0) throw new InvalidDataException("Empty MP3 sample.");
                output.Write(new ReadOnlySpan<byte>(data, checked((int)size)));
            }
            finally { buffer->Unlock(); }
        }
        finally
        {
            if (buffer != null) buffer->Release();
        }
    }

    public void Complete(CancellationToken token)
    {
        _encoder->ProcessMessage(MFT_MESSAGE_NOTIFY_END_OF_STREAM, 0);
        _encoder->ProcessMessage(MFT_MESSAGE_COMMAND_DRAIN, 0);
        Process(null, token);
        _encoder->ProcessMessage(MFT_MESSAGE_NOTIFY_END_STREAMING, 0);
        VerifyFrames(token);
    }

    private void VerifyFrames(CancellationToken token)
    {
        output.Position = 0;
        Span<byte> frame = stackalloc byte[865]; // 192 kbps at 32 kHz, including a padding byte.
        long decodedFrames = 0;
        while (output.Position < output.Length)
        {
            token.ThrowIfCancellationRequested();
            output.ReadExactly(frame[..4]);
            uint rate = ((frame[2] >> 2) & 3) switch { 0 => 44100, 1 => 48000, 2 => 32000, _ => 0 };
            if (frame[0] != 0xff || (frame[1] & 0xfe) != 0xfa || (frame[2] >> 4) != 11 ||
                rate != _format.Rate || ((frame[3] >> 6) == 3) != (_format.Channels == 1))
                throw new InvalidDataException("The encoder returned an unexpected MP3 profile.");
            int length = (int)(1152 * BytesPerSecond / rate) + ((frame[2] >> 1) & 1);
            output.ReadExactly(frame[4..length]);
            decodedFrames += 1152;
        }
        if (_frames == 0 || decodedFrames < _frames) throw new InvalidDataException("Incomplete MP3 output.");
    }

    public void Dispose()
    {
        if (_encoder != null) _encoder->Release();
        _encoder = null;
    }
}
