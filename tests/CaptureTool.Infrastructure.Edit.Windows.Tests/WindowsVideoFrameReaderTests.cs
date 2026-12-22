using CaptureTool.Application.Abstractions.Edit.Video.SaveVideoFrame;
using CaptureTool.Infrastructure.Edit.Windows.DependencyInjection;
using CaptureTool.Tests.Fixtures;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using System.Drawing;
using System.Drawing.Imaging;

namespace CaptureTool.Infrastructure.Edit.Windows.Tests;

[TestClass]
[DoNotParallelize] // Avoid competing with the audio export fixtures for a video encoder.
public sealed class WindowsVideoFrameReaderTests
{
    public TestContext TestContext { get; set; } = null!;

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
