using CaptureKit.Abstractions;
using CaptureTool.Application.Abstractions.Settings;
using CaptureTool.Domain.Capture;
using Moq;
using System.Drawing;

namespace CaptureTool.Infrastructure.Capture.Windows.Tests;

[TestClass]
public sealed class WindowsScreenCaptureTests
{
    [TestMethod]
    public void CaptureAllMonitors_WhenCursorDisabled_DoesNotCaptureCursor()
    {
        var displays = new Mock<IDisplayCaptureService>();
        DisplayCapture display = CreateDisplay();
        displays.Setup(service => service.CaptureDisplays()).Returns(new[] { display });
        var settings = new Mock<ISettingsService>();
        var capture = new WindowsScreenCapture(displays.Object, settings.Object,
            () => throw new AssertFailedException("Disabled cursor capture must not query the pointer."));

        MonitorCaptureResult[] monitors = capture.CaptureAllMonitors();

        Assert.AreSame(display.PixelBuffer, monitors[0].PixelBuffer);
        CollectionAssert.AreEqual(new byte[16], monitors[0].PixelBuffer);
    }

    [TestMethod]
    public void CaptureAllMonitors_ReadsSettingEachTimeAndFreezesCursorBeforeDisplays()
    {
        var displays = new Mock<IDisplayCaptureService>();
        var settings = new Mock<ISettingsService>();
        settings.SetupSequence(service => service.Get(CaptureToolSettings.Settings_ImageCapture_IncludeCursor))
            .Returns(true).Returns(false);
        var cursor = new TestCursor();
        bool cursorCaptured = false;
        int captureCount = 0;
        displays.Setup(service => service.CaptureDisplays()).Returns(() =>
        {
            Assert.IsTrue(cursorCaptured);
            return new[] { CreateDisplay() };
        });
        var capture = new WindowsScreenCapture(displays.Object, settings.Object, () =>
        {
            cursorCaptured = true;
            captureCount++;
            return cursor;
        });

        Assert.AreEqual((byte)123, capture.CaptureAllMonitors()[0].PixelBuffer[0]);
        Assert.AreEqual((byte)0, capture.CaptureAllMonitors()[0].PixelBuffer[0]);
        Assert.AreEqual(1, captureCount);
        Assert.AreEqual(1, cursor.DrawCount);
        Assert.AreEqual(1, cursor.DisposeCount);
    }

    [TestMethod]
    public void CaptureAllMonitors_WhenCursorHidden_KeepsScreenshotUnchanged()
    {
        var displays = new Mock<IDisplayCaptureService>();
        displays.Setup(service => service.CaptureDisplays()).Returns(new[] { CreateDisplay() });
        var settings = new Mock<ISettingsService>();
        settings.Setup(service => service.Get(CaptureToolSettings.Settings_ImageCapture_IncludeCursor)).Returns(true);
        var capture = new WindowsScreenCapture(displays.Object, settings.Object, () => null);

        CollectionAssert.AreEqual(new byte[16], capture.CaptureAllMonitors()[0].PixelBuffer);
    }

    [TestMethod]
    public void CaptureAllMonitors_WhenDisplayCaptureFails_DisposesCursorSnapshot()
    {
        var displays = new Mock<IDisplayCaptureService>();
        displays.Setup(service => service.CaptureDisplays()).Throws(new InvalidOperationException());
        var settings = new Mock<ISettingsService>();
        settings.Setup(service => service.Get(CaptureToolSettings.Settings_ImageCapture_IncludeCursor)).Returns(true);
        var cursor = new TestCursor();
        var capture = new WindowsScreenCapture(displays.Object, settings.Object, () => cursor);

        Assert.ThrowsExactly<InvalidOperationException>(() => capture.CaptureAllMonitors());
        Assert.AreEqual(1, cursor.DisposeCount);
    }

    private sealed class TestCursor : IScreenshotCursor
    {
        public int DrawCount { get; private set; }
        public int DisposeCount { get; private set; }

        public void Draw(MonitorCaptureResult monitor)
        {
            DrawCount++;
            monitor.PixelBuffer[0] = 123;
        }

        public void Dispose() => DisposeCount++;
    }

    private static DisplayCapture CreateDisplay()
        => new(1, new byte[16], 96, 96, new Rectangle(0, 0, 2, 2), new Rectangle(0, 0, 2, 2), true);

    [TestMethod]
    public void SaveImageToFile_WhenDestinationIsReserved_ReplacesReservation()
    {
        string filePath = Path.Combine(Path.GetTempPath(), $"CaptureTool-{Guid.NewGuid():N}.png");

        try
        {
            File.Create(filePath).Dispose();
            using var image = new Bitmap(2, 2);
            var screenCapture = new WindowsScreenCapture(Mock.Of<IDisplayCaptureService>(), Mock.Of<ISettingsService>());

            screenCapture.SaveImageToFile(image, filePath);

            Assert.IsGreaterThan(0, new FileInfo(filePath).Length);
        }
        finally
        {
            File.Delete(filePath);
        }
    }
}
