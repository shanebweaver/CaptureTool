using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.Telemetry;
using Windows.Storage.Provider;
using CaptureTool.Infrastructure.Windows.Storage;
using FluentAssertions;
using Windows.Storage.Streams;

namespace CaptureTool.Infrastructure.Windows.Tests.Storage;

[TestClass]
public sealed class WindowsOutputFileWriterTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task WriteAsync_WhenWriteSucceeds_ReplacesDestinationWithoutTrailingBytes()
    {
        string directoryPath = CreateTestDirectory();
        string destinationPath = Path.Combine(directoryPath, "image.png");
        await File.WriteAllTextAsync(destinationPath, "old image with more bytes");

        await WindowsOutputFileWriter.WriteTransactionAsync(destinationPath, stream => WriteTextAsync(stream, "new"));

        (await File.ReadAllTextAsync(destinationPath)).Should().Be("new");
        Directory.GetFiles(directoryPath).Should().Equal(destinationPath);
    }

    [TestMethod]
    public async Task WriteAsync_WhenWriteFails_PreservesDestinationAndOriginalException()
    {
        string directoryPath = CreateTestDirectory();
        string destinationPath = Path.Combine(directoryPath, "image.png");
        await File.WriteAllTextAsync(destinationPath, "old");
        var failure = new IOException("The image write failed.");

        Func<Task> action = () => WindowsOutputFileWriter.WriteTransactionAsync(destinationPath, async stream =>
        {
            await WriteTextAsync(stream, "incomplete");
            throw failure;
        });

        (await action.Should().ThrowAsync<IOException>()).Which.Should().BeSameAs(failure);
        (await File.ReadAllTextAsync(destinationPath)).Should().Be("old");
        Directory.GetFiles(directoryPath).Should().Equal(destinationPath);

        // A failed write must also release the transaction and provider update deferral.
        await WindowsOutputFileWriter.WriteTransactionAsync(destinationPath, stream => WriteTextAsync(stream, "retry"));
        (await File.ReadAllTextAsync(destinationPath)).Should().Be("retry");
    }

    [TestMethod]
    public async Task WriteAsync_WhenDestinationDirectoryDoesNotExist_CreatesImage()
    {
        string destinationPath = Path.Combine(CreateTestDirectory(), "new-folder", "image.png");

        await WindowsOutputFileWriter.WriteTransactionAsync(destinationPath, stream => WriteTextAsync(stream, "new"));

        (await File.ReadAllTextAsync(destinationPath)).Should().Be("new");
    }

    [TestMethod]
    public async Task WriteAsync_WhenNewFileWriteFails_RemovesEmptyDestination()
    {
        string directoryPath = CreateTestDirectory();
        string destinationPath = Path.Combine(directoryPath, "image.png");
        Func<Task> action = () => WindowsOutputFileWriter.WriteTransactionAsync(destinationPath, async stream =>
        {
            await WriteTextAsync(stream, "incomplete");
            throw new IOException("The image write failed.");
        });

        await action.Should().ThrowAsync<IOException>().WithMessage("The image write failed.");

        Directory.GetFiles(directoryPath).Should().BeEmpty();
    }

    [TestMethod]
    public async Task WriteAsync_WhenDestinationIsReadOnly_PreservesDestination()
    {
        string destinationPath = Path.Combine(CreateTestDirectory(), "image.png");
        await File.WriteAllTextAsync(destinationPath, "old");
        File.SetAttributes(destinationPath, FileAttributes.ReadOnly);
        try
        {
            Func<Task> action = () => WindowsOutputFileWriter.WriteTransactionAsync(
                destinationPath, stream => WriteTextAsync(stream, "new"));

            await action.Should().ThrowAsync<UnauthorizedAccessException>();
            (await File.ReadAllTextAsync(destinationPath)).Should().Be("old");
        }
        finally
        {
            File.SetAttributes(destinationPath, FileAttributes.Normal);
        }
    }

    [TestMethod]
    public void MissingCachedUpdaterRequiresAnExistingOneDriveFileAndExactError()
    {
        const int notFound = unchecked((int)0x80070490);
        string path = Path.Combine(CreateTestDirectory(), "frame.jpg");
        WindowsOutputFileWriter.IsMissingOneDriveUpdater(notFound, "OneDrive", path).Should().BeFalse();
        File.WriteAllText(path, "saved");
        WindowsOutputFileWriter.IsMissingOneDriveUpdater(notFound, "OneDrive", path).Should().BeTrue();
        WindowsOutputFileWriter.IsMissingOneDriveUpdater(notFound, "other", path).Should().BeFalse();
        WindowsOutputFileWriter.IsMissingOneDriveUpdater(unchecked((int)0x80070005), "OneDrive", path).Should().BeFalse();
    }

    [TestMethod]
    [DataRow(FileUpdateStatus.Complete)]
    [DataRow(FileUpdateStatus.CompleteAndRenamed)]
    public void SuccessfulProviderOutcomesAreAccepted(FileUpdateStatus status)
    {
        WindowsOutputFileWriter.ValidateUpdateStatus(status);
    }

    [TestMethod]
    [DataRow(FileUpdateStatus.CurrentlyUnavailable, TelemetryFailureReasons.ProviderUnavailable)]
    [DataRow(FileUpdateStatus.UserInputNeeded, TelemetryFailureReasons.ProviderInputNeeded)]
    [DataRow(FileUpdateStatus.Incomplete, TelemetryFailureReasons.ProviderUnavailable)]
    public void ProviderProblemsHaveDistinctDiagnostics(FileUpdateStatus status, string reason)
    {
        var error = Assert.ThrowsExactly<OutputOperationException>(() => WindowsOutputFileWriter.ValidateUpdateStatus(status));
        Assert.AreEqual(TelemetryFailureStages.ProviderComplete, error.Failure.Stage);
        Assert.AreEqual(reason, error.Failure.Reason);
    }

    [TestMethod]
    public async Task CancellationBeforeCommitPreservesDestination()
    {
        string path = Path.Combine(CreateTestDirectory(), "video.mp4");
        await File.WriteAllTextAsync(path, "original");
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => WindowsOutputFileWriter.WriteTransactionAsync(path, async stream =>
        {
            await WriteTextAsync(stream, "replacement");
            await cancellation.CancelAsync();
        }, cancellation.Token));
        Assert.AreEqual("original", await File.ReadAllTextAsync(path));
    }

    [TestMethod]
    public async Task StreamWriterFlushesFinalBufferedBytesAndReturnsActualPath()
    {
        string path = Path.Combine(CreateTestDirectory(), "output.mp4");
        byte[] expected = [1, 2, 3, 4, 5];
        using var contents = new MemoryStream(expected);
        string savedPath = await new WindowsOutputFileWriter().WriteAsync(path, contents);
        Assert.AreEqual(path, savedPath);
        CollectionAssert.AreEqual(expected, await File.ReadAllBytesAsync(path));
    }

    private static async Task WriteTextAsync(IRandomAccessStream stream, string text)
    {
        using DataWriter writer = new(stream);
        try
        {
            writer.WriteString(text);
            await writer.StoreAsync();
        }
        finally
        {
            writer.DetachStream();
        }
    }

    private string CreateTestDirectory()
    {
        string directoryPath = Path.Combine(TestContext.TestRunDirectory!, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directoryPath);
        return directoryPath;
    }
}
