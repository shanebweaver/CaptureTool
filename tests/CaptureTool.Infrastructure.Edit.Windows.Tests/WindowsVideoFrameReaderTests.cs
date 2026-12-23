using CaptureTool.Application.Abstractions.Edit.Video.SaveVideoFrame;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Infrastructure.Windows.Media;
using CaptureTool.Infrastructure.Windows.Storage;
using CaptureTool.Infrastructure.Edit.Windows.DependencyInjection;
using CaptureTool.Tests.Fixtures;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Windows.Media.Editing;
using Windows.Storage;
using System.Drawing;
using System.Drawing.Imaging;

namespace CaptureTool.Infrastructure.Edit.Windows.Tests;

[TestClass]
[DoNotParallelize] // Avoid competing with the audio export fixtures for a video encoder.
public sealed class WindowsVideoFrameReaderTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(2000, 7000, 180, 50)]
    [DataRow(1250, 8580, 20, 170)]
    public async Task ReopenedTrimCanSaveTheLastFrameAtItsReportedDuration(
        int startMs, int endMs, int red, int green)
    {
        var token = TestContext.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("TrimEnd-");
        try
        {
            string source = Path.Combine(folder.FullName, "source.mp4");
            string trimmed = Path.Combine(folder.FullName, "trimmed.mp4");
            await VideoAudioFixture.CreateAsync(source, token, withAudio: false);
            var scratch = new Mock<IScratchArtifactStore>();
            scratch.Setup(s => s.CreateLeasedArtifactPath("video-export", ".mp4"))
                .Returns(Path.Combine(folder.FullName, "stage.mp4"));
            var trimmer = new WindowsVideoFileTrimmer(scratch.Object, new WindowsOutputFileWriter());
            await trimmer.TrimAsync(source, trimmed, TimeSpan.FromMilliseconds(startMs), TimeSpan.FromMilliseconds(endMs), token);
            var file = await StorageFile.GetFileFromPathAsync(trimmed).AsTask(token);
            var clip = await MediaClip.CreateFromFileAsync(file).AsTask(token);
            using var frame = await new WindowsVideoFrameReader().ReadAsync(trimmed, clip.OriginalDuration, token);
            using var image = await frame.EncodeAsync(VideoFrameImageFormat.Png, token);
            using var bitmap = new Bitmap(image);
            var pixel = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
            ((int)pixel.R).Should().BeInRange(red - 20, red + 20);
            ((int)pixel.G).Should().BeInRange(green - 20, green + 20);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [TestMethod]
    public async Task ReadsFullSizeFramesAtStartMiddleAndEnd()
    {
        using var services = new ServiceCollection().AddWindowsEditDomains().BuildServiceProvider();
        var reader = services.GetRequiredService<IVideoFrameReader>();
        var token = TestContext.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("VideoFrame-");
        string path = Path.Combine(folder.FullName, "video.mp4");
        try
        {
            await VideoAudioFixture.CreateAsync(path, token, withAudio: false);
            await CheckFrameAsync(0, VideoFrameImageFormat.Png, 42, 82, 120);
            await CheckFrameAsync(4125, VideoFrameImageFormat.Jpeg, 180, 50, 30);
            await CheckFrameAsync(10000, VideoFrameImageFormat.Png, 20, 170, 60);
        }
        finally
        {
            folder.Delete(true);
        }

        async Task CheckFrameAsync(int milliseconds, VideoFrameImageFormat format, int red, int green, int blue)
        {
            using var frame = await reader.ReadAsync(path, TimeSpan.FromMilliseconds(milliseconds), token);
            using Stream image = await frame.EncodeAsync(format, token);
            using var bitmap = new Bitmap(image);
            bitmap.RawFormat.Guid.Should().Be((format == VideoFrameImageFormat.Png ? ImageFormat.Png : ImageFormat.Jpeg).Guid);
            bitmap.Size.Should().Be(new Size(640, 480));
            var pixel = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
            ((int)pixel.R).Should().BeInRange(red - 10, red + 10);
            ((int)pixel.G).Should().BeInRange(green - 10, green + 10);
            ((int)pixel.B).Should().BeInRange(blue - 10, blue + 10);
        }
    }
}
