using CaptureKit.Windows;
using CaptureTool.Application.Abstractions.Capture;
using FluentAssertions;
using System.Collections.Concurrent;
using System.Diagnostics;

namespace CaptureTool.Infrastructure.Capture.Windows.Tests;

[TestClass]
public sealed class CaptureKitAudioRecordingIntegrationTests
{
    [TestMethod]
    [TestCategory("AudioIntegration")]
    public async Task NativeRecordedFrames_MatchFinalizedWavAcrossPauseResumeAndRestart()
    {
        if (Environment.GetEnvironmentVariable("CAPTURETOOL_RUN_AUDIO_INTEGRATION_TESTS") != "1")
            Assert.Inconclusive("Enable native audio integration on a Windows desktop with an audio endpoint.");
        var recorder = new WindowsAudioRecorder(new AudioCaptureService());
        var received = new ConcurrentQueue<AudioCaptureFrameBlock>();
        recorder.AudioFramesCaptured += (_, block) => received.Enqueue(block);
        string folder = Path.Combine(Path.GetTempPath(), "CaptureToolAudioIntegration", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        for (int run = 0; run < 2; run++)
        {
            string path = Path.Combine(folder, $"silent-{run}.wav");
            Guid id = Guid.NewGuid();
            bool active = false;
            try
            {
                // Neither microphone nor system content is recorded. Native WASAPI
                // and the real WAV writer still supply accepted, timed silence.
                recorder.StartCapture(new(path, CaptureDesktopAudio: false, AudioInputSourceId: null, SessionId: id));
                active = true;
                await WaitFor(() => received.Count(block => block.SessionId == id) >= 10);
                recorder.Pause();
                int pausedCount = received.Count;
                await Task.Delay(250);
                received.Count.Should().Be(pausedCount);
                recorder.Resume();
                await WaitFor(() => received.Count >= pausedCount + 10);
                active = false;
                recorder.StopCapture().FilePath.Should().Be(path);
                var frames = received.Where(block => block.SessionId == id).Select(block => block.Frames).ToArray();
                frames[0].FirstFrame.Should().Be(0);
                frames.Should().OnlyContain(block => block.Peak == 0);
                for (int index = 1; index < frames.Length; index++)
                    frames[index].FirstFrame.Should().Be(frames[index - 1].EndFrame);
                var (rate, alignment, dataSize) = ReadWavMetadata(path);
                frames.Should().OnlyContain(block => block.SampleRate == rate);
                frames[^1].EndFrame.Should().Be(dataSize / alignment);
                int stoppedCount = received.Count;
                await Task.Delay(100);
                received.Count.Should().Be(stoppedCount);
            }
            finally
            {
                if (active) recorder.StopCapture();
                if (File.Exists(path)) File.Delete(path);
            }
        }
        Directory.Delete(folder);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition() && elapsed.Elapsed < TimeSpan.FromSeconds(5)) await Task.Delay(20);
        condition().Should().BeTrue("the native writer must emit recorded-frame callbacks");
    }

    private static (uint Rate, ushort Alignment, long DataSize) ReadWavMetadata(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        reader.BaseStream.Position = 12;
        uint rate = 0;
        ushort alignment = 0;
        while (reader.BaseStream.Position + 8 <= reader.BaseStream.Length)
        {
            string kind = new(reader.ReadChars(4));
            uint size = reader.ReadUInt32();
            long end = reader.BaseStream.Position + size;
            if (kind == "fmt ")
            {
                reader.ReadUInt16(); reader.ReadUInt16();
                rate = reader.ReadUInt32(); reader.ReadUInt32();
                alignment = reader.ReadUInt16();
            }
            if (kind == "data") return (rate, alignment, size);
            reader.BaseStream.Position = end + (size & 1);
        }
        throw new InvalidDataException("The finalized recording contains no WAV data chunk.");
    }
}
