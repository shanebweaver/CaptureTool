using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.Telemetry;
using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.Storage;
using Windows.Storage.Provider;
using Windows.Storage.Streams;

namespace CaptureTool.Infrastructure.Windows.Storage;

public sealed class WindowsOutputFileWriter : IOutputFileWriter
{
    public Task<string> WriteAsync(string destinationPath, Stream contents, CancellationToken cancellationToken = default) =>
        WriteTransactionAsync(destinationPath, async stream =>
        {
            if (contents.CanSeek) contents.Position = 0;
            Stream destination = stream.AsStreamForWrite();
            await contents.CopyToAsync(destination, cancellationToken);
            await destination.FlushAsync(cancellationToken);
        }, cancellationToken);

    internal static async Task<string> WriteTransactionAsync(string filePath, Func<IRandomAccessStream, Task> writeAsync,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(writeAsync);

        cancellationToken.ThrowIfCancellationRequested();
        string destinationPath = Path.GetFullPath(filePath);
        StorageFile file;
        bool createdFile = false;
        try
        {
            file = await StorageFile.GetFileFromPathAsync(destinationPath);
        }
        catch (IOException exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            string directoryPath = Path.GetDirectoryName(destinationPath)
                ?? throw new InvalidOperationException("The output destination does not have a parent directory.");
            Directory.CreateDirectory(directoryPath);
            StorageFolder folder = await StorageFolder.GetFolderFromPathAsync(directoryPath);
            file = await folder.CreateFileAsync(Path.GetFileName(destinationPath), CreationCollisionOption.FailIfExists);
            createdFile = true;
        }

        bool committed = false;
        try
        {
            // Coordinate updates on the destination so its storage provider owns the save.
            // Local files have no cached-file updater (including in unpackaged test hosts).
            bool deferUpdates = file.Provider.Id != "computer";
            if (deferUpdates)
            {
                CachedFileManager.DeferUpdates(file);
            }
            try
            {
                // A WinRT transaction stages changes without moving a sibling file over a
                // provider-managed destination. Disposing without committing preserves it.
                using StorageStreamTransaction transaction = await file.OpenTransactedWriteAsync();
                IRandomAccessStream stream = transaction.Stream;
                stream.Size = 0;
                stream.Seek(0);
                await writeAsync(stream);
                if (!await stream.FlushAsync())
                {
                    throw new IOException($"Failed to flush output '{destinationPath}'.");
                }

                cancellationToken.ThrowIfCancellationRequested();
                await transaction.CommitAsync();
                committed = true;
            }
            catch
            {
                if (deferUpdates)
                {
                    try
                    {
                        await CompleteUpdatesAsync(file);
                    }
                    catch
                    {
                        // Release the update deferral without hiding the original write failure.
                    }
                }
                throw;
            }

            if (deferUpdates)
            {
                await CompleteUpdatesAsync(file);
            }
            return file.Path;
        }
        finally
        {
            if (createdFile && !committed)
            {
                try
                {
                    await file.DeleteAsync(StorageDeleteOption.PermanentDelete);
                }
                catch
                {
                    // Cleanup of a newly created file must not hide the save failure.
                }
            }
        }
    }

    private static async Task CompleteUpdatesAsync(StorageFile file)
    {
        try
        {
            IAsyncOperation<FileUpdateStatus> update;
            try
            {
                update = CachedFileManager.CompleteUpdatesAsync(file);
            }
            catch (COMException exception) when (IsMissingOneDriveUpdater(exception.HResult, file.Provider.Id, file.Path))
            {
                // A local OneDrive sync folder may have no cached-file updater. Only
                // handle the synchronous lookup failure, never a failed update.
                return;
            }
            ValidateUpdateStatus(await update);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw OutputOperationException.Wrap(exception, TelemetryFailureStages.ProviderComplete);
        }
    }

    internal static bool IsMissingOneDriveUpdater(int hresult, string providerId, string path) =>
        hresult == unchecked((int)0x80070490) && providerId == "OneDrive" && File.Exists(path);

    internal static void ValidateUpdateStatus(FileUpdateStatus status)
    {
        if (status is FileUpdateStatus.Complete or FileUpdateStatus.CompleteAndRenamed) return;
        string reason = status == FileUpdateStatus.UserInputNeeded
            ? TelemetryFailureReasons.ProviderInputNeeded
            : TelemetryFailureReasons.ProviderUnavailable;
        throw new OutputOperationException(new(TelemetryFailureStages.ProviderComplete, reason));
    }
}
