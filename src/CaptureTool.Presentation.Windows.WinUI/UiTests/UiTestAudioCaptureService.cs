using CaptureKit.Abstractions;
using CaptureTool.Application.Abstractions.Settings;
using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace CaptureTool.Presentation.Windows.WinUI.UiTests;

/// <summary>
/// Deterministic samples at the CaptureKit boundary for desktop geometry/lifecycle
/// tests. The production WindowsAudioRecorder and all higher layers remain real.
/// </summary>
internal sealed class UiTestAudioCaptureService(ISettingsService settings) : IAudioCaptureService
{
    public IAudioCaptureSession CreateSession(AudioCaptureOptions options)
    {
        // Desktop fixtures stay in the isolated retained folder and leave the clipboard alone.
        settings.Set(CaptureToolSettings.Settings_AudioCapture_AutoSave, false);
        settings.Set(CaptureToolSettings.Settings_AudioCapture_AutoCopy, false);
        return new Session(options);
    }

    private sealed class Session(AudioCaptureOptions options) : IRecordedAudioCaptureSession
    {
        private const uint Rate = 48000;
        private const int FramesPerCallback = 480;
        private readonly object _gate = new();
        private readonly byte[] _samples = new byte[FramesPerCallback * 4];
        private BinaryWriter? _writer;
        private Timer? _timer;
        private GCHandle _pin;
        private long _frames;
        private bool _desktopEnabled = options.CaptureAudio;

        public event EventHandler<AudioSampleRecordedEventArgs>? SampleRecorded;
        public event EventHandler<AudioSampleCapturedEventArgs>? SampleCaptured { add { } remove { } }
        public bool IsRecording { get; private set; }
        public bool IsPaused { get; private set; }
        public AudioCaptureOptions Options => options;

        public void Start()
        {
            lock (_gate)
            {
                _writer = new BinaryWriter(File.Open(options.OutputPath, FileMode.Create, FileAccess.Write, FileShare.Read));
                _writer.Write("RIFF"u8); _writer.Write(38); _writer.Write("WAVEfmt "u8);
                _writer.Write(18); _writer.Write((ushort)3); _writer.Write((ushort)1);
                _writer.Write(Rate); _writer.Write(Rate * 4); _writer.Write((ushort)4);
                _writer.Write((ushort)32); _writer.Write((ushort)0); _writer.Write("data"u8); _writer.Write(0);
                _pin = GCHandle.Alloc(_samples, GCHandleType.Pinned);
                IsRecording = true;
                _timer = new Timer(_ => Emit(), null, 0, 10);
            }
        }

        private void Emit()
        {
            lock (_gate)
            {
                if (!IsRecording || IsPaused) return;
                for (int frame = 0; frame < FramesPerCallback; frame++)
                {
                    long position = _frames + frame;
                    // A 100 ms pulse centered on every whole second.
                    bool pulse = position % Rate < Rate / 20 || position % Rate >= Rate * 19 / 20;
                    float sample = _desktopEnabled && pulse ? (float)(.75 * Math.Sin(position * Math.Tau * 440 / Rate)) : 0;
                    BinaryPrimitives.WriteSingleLittleEndian(_samples.AsSpan(frame * 4), sample);
                }
                _writer!.Write(_samples);
                var data = new RecordedAudioSampleData
                {
                    DataPointer = _pin.AddrOfPinnedObject(), FirstFrame = _frames, NumFrames = FramesPerCallback,
                    SampleRate = Rate, Channels = 1, BitsPerSample = 32, ValidBitsPerSample = 32,
                    BlockAlign = 4, Encoding = UiTestLaunchOptions.LiveAudioFixture == "unknown-waveform"
                        ? AudioSampleEncoding.Unknown : AudioSampleEncoding.IeeeFloat,
                };
                _frames += FramesPerCallback;
                SampleRecorded?.Invoke(this, new(data));
            }
        }

        public AudioCaptureResult Stop()
        {
            lock (_gate)
            {
                IsRecording = false;
                IsPaused = false;
                _timer?.Dispose();
                _timer = null;
                if (_writer is not null)
                {
                    _writer.BaseStream.Position = 4; _writer.Write(checked((int)(_frames * 4 + 38)));
                    _writer.BaseStream.Position = 42; _writer.Write(checked((int)(_frames * 4)));
                    _writer.Dispose();
                    _writer = null;
                }
                if (_pin.IsAllocated) _pin.Free();
                if (UiTestLaunchOptions.LiveAudioFixture == "stop-failure") throw new IOException("Simulated WAV finalization failure.");
                return new(options.OutputPath);
            }
        }

        public void Pause() { lock (_gate) IsPaused = true; }
        public void Resume() { lock (_gate) IsPaused = false; }
        public void SetAudioCaptureEnabled(bool enabled) { lock (_gate) _desktopEnabled = enabled; }
        public void SetAudioInputSource(string? sourceId) { }
        public void SetAudioInputVolume(int volumePercentage) { }
        public void Cancel() { if (IsRecording) Stop(); }
        public void Dispose() => Cancel();
    }
}
