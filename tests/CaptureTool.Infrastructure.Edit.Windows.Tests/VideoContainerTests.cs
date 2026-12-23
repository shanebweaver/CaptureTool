using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Infrastructure.Windows.Media;
using CaptureTool.Infrastructure.Windows.Storage;
using FluentAssertions;
using Moq;
using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace CaptureTool.Infrastructure.Edit.Windows.Tests;

[TestClass]
[DoNotParallelize]
public sealed class VideoContainerTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task FullWmvRenderWritesAPlayableMp4Container()
    {
        var token = TestContext.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("VideoContainer-");
        try
        {
            string source = Path.Combine(folder.FullName, "test.wmv");
            string target = Path.Combine(folder.FullName, "saved.mp4");
            var composition = new MediaComposition();
            composition.Clips.Add(MediaClip.CreateFromColor(global::Windows.UI.Color.FromArgb(255, 120, 10, 50),
                TimeSpan.FromSeconds(2)));
            var profile = MediaEncodingProfile.CreateWmv(VideoEncodingQuality.Vga);
            profile.Audio = null;
            await File.WriteAllBytesAsync(source, [], token);
            var file = await StorageFile.GetFileFromPathAsync(source).AsTask(token);
            var result = await composition.RenderToFileAsync(file, MediaTrimmingPreference.Precise, profile).AsTask(token);
            result.Should().Be(TranscodeFailureReason.None);
            var scratch = new Mock<IScratchArtifactStore>();
            scratch.Setup(s => s.CreateLeasedArtifactPath("video-export", ".mp4"))
                .Returns(Path.Combine(folder.FullName, "render.mp4"));
            var renderer = new WindowsVideoFileTrimmer(scratch.Object, new WindowsOutputFileWriter());
            await renderer.RenderMp4Async(source, target, token);
            var output = await File.ReadAllBytesAsync(target, token);
            output.AsSpan(4, 4).SequenceEqual("ftyp"u8).Should().BeTrue();
            var saved = await StorageFile.GetFileFromPathAsync(target).AsTask(token);
            var clip = await MediaClip.CreateFromFileAsync(saved).AsTask(token);
            clip.OriginalDuration.TotalSeconds.Should().BeApproximately(2, .1);
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
