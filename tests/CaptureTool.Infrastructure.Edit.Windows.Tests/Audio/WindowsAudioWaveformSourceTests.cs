using CaptureTool.Application.Abstractions.Audio;
using CaptureTool.Infrastructure.DependencyInjection;
using CaptureTool.Infrastructure.Edit.Windows.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;

namespace CaptureTool.Infrastructure.Edit.Windows.Tests.Audio;

[TestClass]
public sealed class WindowsAudioWaveformSourceTests
{
    public TestContext TestContext { get; set; } = null!;

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Audio", name);

    // The tagged VBR fixture puts a 100 ms pulse on each second from 1 to 9,
    // exclusively on the right channel. CBR has two shorter pulses.
    [TestMethod]
    [DataRow("mono-cbr.mp3", 1.8, .3, 1.44)]
    [DataRow("stereo-vbr.mp3", 10d, .95, 9.05)]
    public async Task PrepareAsync_DecodesMarkersAndReleasesTheWorkingFile(string name, double duration, double first, double last)
    {
        using var services = new ServiceCollection().AddGenericServices().AddWindowsEditDomains().BuildServiceProvider();
        var source = services.GetRequiredService<IAudioWaveformSource>();
        string path = Path.Combine(Path.GetTempPath(), $"test # {Guid.NewGuid():N}.MP3");
        File.Copy(Fixture(name), path);
        try
        {
            var result = await source.PrepareAsync(path, TestContext.CancellationToken);
            Assert.IsTrue(result.IsComplete);
            Assert.AreEqual(duration, result.Duration.TotalSeconds, .08);
            var peaks = Enumerable.Range(0, result.Count).Select(i => result[i]).Where(bin => bin.Peak > .35).ToList();
            Assert.IsGreaterThan(1, peaks.Count);
            Assert.AreEqual(first, peaks[0].Start.TotalSeconds, .055);
            Assert.AreEqual(last, peaks[^1].End.TotalSeconds, .085);
            Assert.IsLessThan(.01, result.Query(TimeSpan.FromSeconds(.5), TimeSpan.FromSeconds(.8)).Peak);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public async Task PrepareAsync_InvalidAndCanceledFilesDoNotPublishSilence()
    {
        using var services = new ServiceCollection().AddWindowsEditDomains().BuildServiceProvider();
        var source = services.GetRequiredService<IAudioWaveformSource>();
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.mp3");
        await File.WriteAllBytesAsync(path, "ID3"u8.ToArray(), TestContext.CancellationToken);
        try
        {
            await Assert.ThrowsAsync<OperationCanceledException>(() => source.PrepareAsync(path, new(true)));
            await Assert.ThrowsAsync<System.Runtime.InteropServices.COMException>(() => source.PrepareAsync(path, TestContext.CancellationToken));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    [TestCategory("AudioIntegration")]
    [DataRow("mono-cbr.mp3")]
    [DataRow("stereo-vbr.mp3")]
    public async Task Player_OpensPlaysPausesAndSeeksOnTheWaveformTimeline(string name)
    {
        if (Environment.GetEnvironmentVariable("CAPTURETOOL_RUN_AUDIO_INTEGRATION_TESTS") != "1")
            Assert.Inconclusive("Enable Windows playback integration on a desktop with an audio endpoint.");

        using var services = new ServiceCollection().AddWindowsEditDomains().BuildServiceProvider();
        string path = Fixture(name);
        var envelope = await services.GetRequiredService<IAudioWaveformSource>().PrepareAsync(path, TestContext.CancellationToken);
        using var media = MediaSource.CreateFromStorageFile(await StorageFile.GetFileFromPathAsync(path));
        using var player = new MediaPlayer { IsMuted = true, AutoPlay = false };
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var played = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sought = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = player.PlaybackSession;
        player.MediaOpened += (_, _) => opened.TrySetResult();
        player.MediaFailed += (_, failure) => opened.TrySetException(new IOException(failure.ErrorMessage));
        session.PositionChanged += (sender, _) =>
        {
            if (sender.Position > TimeSpan.Zero) played.TrySetResult();
        };
        session.SeekCompleted += (_, _) => sought.TrySetResult();
        player.Source = media;
        var timeout = TimeSpan.FromSeconds(8);
        await opened.Task.WaitAsync(timeout, TestContext.CancellationToken);
        Assert.AreEqual(envelope.Duration.TotalSeconds, session.NaturalDuration.TotalSeconds, .08);
        Assert.IsTrue(session.CanSeek);
        player.Play();
        await played.Task.WaitAsync(timeout, TestContext.CancellationToken);
        player.Pause();
        session.Position = TimeSpan.FromSeconds(1.4);
        await sought.Task.WaitAsync(timeout, TestContext.CancellationToken);
        Assert.AreEqual(1.4, session.Position.TotalSeconds, .08);
        Assert.AreEqual(MediaPlaybackState.Paused, session.PlaybackState);
        player.Source = null;
    }
}
