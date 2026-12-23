using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace CaptureTool.Tests.Fixtures;

internal static class VideoAudioFixture
{
    // Distinct colors let frame tests distinguish the 2–7 second selection from either end.
    public static async Task CreateAsync(string videoPath, CancellationToken token, bool withAudio = true,
        TimeSpan audioDelay = default)
    {
        var composition = new MediaComposition();
        composition.Clips.Add(MediaClip.CreateFromColor(global::Windows.UI.Color.FromArgb(255, 42, 82, 120),
            TimeSpan.FromSeconds(2)));
        composition.Clips.Add(MediaClip.CreateFromColor(global::Windows.UI.Color.FromArgb(255, 180, 50, 30),
            TimeSpan.FromSeconds(5)));
        composition.Clips.Add(MediaClip.CreateFromColor(global::Windows.UI.Color.FromArgb(255, 20, 170, 60),
            TimeSpan.FromSeconds(3)));
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.Vga);
        if (withAudio)
        {
            string audio = Path.ChangeExtension(videoPath, ".tones.wav");
            WriteTones(audio);
            var source = await StorageFile.GetFileFromPathAsync(audio).AsTask(token);
            var track = await BackgroundAudioTrack.CreateFromFileAsync(source).AsTask(token);
            track.Delay = audioDelay;
            composition.BackgroundAudioTracks.Add(track);
        }
        else profile.Audio = null;

        await File.WriteAllBytesAsync(videoPath, [], token);
        var file = await StorageFile.GetFileFromPathAsync(videoPath).AsTask(token);
        var result = await composition.RenderToFileAsync(file, MediaTrimmingPreference.Precise, profile).AsTask(token);
        Assert.AreEqual(TranscodeFailureReason.None, result);
    }

    internal static void WriteTones(string path)
    {
        const int rate = 48000;
        const int bytes = rate * 10 * sizeof(short);
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write("RIFF"u8);
        writer.Write(36 + bytes);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate * sizeof(short));
        writer.Write((short)sizeof(short));
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(bytes);
        for (int i = 0; i < rate * 10; i++)
        {
            int frequency = i >= 2 * rate && i < 7 * rate ? 880 : 440;
            writer.Write((short)(12000 * Math.Sin(2 * Math.PI * frequency * i / rate)));
        }
    }
}
