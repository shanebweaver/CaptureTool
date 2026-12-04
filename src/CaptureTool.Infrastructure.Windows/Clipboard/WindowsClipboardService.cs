using CaptureTool.Application.Abstractions.Clipboard;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.TaskEnvironment;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Abstractions.Windowing;
using CaptureTool.Infrastructure.Clipboard;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace CaptureTool.Infrastructure.Windows.Clipboard;

public partial class WindowsClipboardService(
    IMainWindowActivationService activation,
    ITaskEnvironment ui,
    ILogService log,
    ITelemetryService telemetry,
    IOutputFailureNotifier? notifications = null) : IClipboardService
{
    private readonly ClipboardPublisher _publisher = new(activation, ui);
    private InMemoryRandomAccessStream? _retainedBitmap;

    public async Task CopyTextAsync(string text)
    {
        long request = _publisher.BeginRequest();
        var package = new DataPackage();
        package.SetText(text);
        await PublishAsync(request, package);
    }

    public async Task CopyBitmapAsync(ClipboardFile clipboardFile)
    {
        long request = _publisher.BeginRequest();
        try
        {
            StorageFile file = await StorageFile.GetFileFromPathAsync(clipboardFile.FilePath);
            using IRandomAccessStream stream = await file.OpenAsync(FileAccessMode.Read);
            InMemoryRandomAccessStream bitmap = await CreateClipboardBitmapStreamAsync(stream);
            await PublishBitmapAsync(request, bitmap);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw OutputOperationException.Wrap(exception, TelemetryFailureStages.ClipboardPrepare);
        }
    }

    public async Task CopyStreamAsync(IClipboardStreamSource streamSource)
    {
        long request = _publisher.BeginRequest();
        try
        {
            using var stream = streamSource.GetStream();
            if (stream.CanSeek) stream.Position = 0;
            using IRandomAccessStream randomAccessStream = stream.AsRandomAccessStream();
            InMemoryRandomAccessStream bitmap = await CreateClipboardBitmapStreamAsync(randomAccessStream);
            await PublishBitmapAsync(request, bitmap);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw OutputOperationException.Wrap(exception, TelemetryFailureStages.ClipboardPrepare);
        }
    }

    public async Task CopyFileAsync(ClipboardFile clipboardFile)
    {
        long request = _publisher.BeginRequest();
        try
        {
            DataPackage package = await CreateFileDataPackageAsync(clipboardFile);
            await PublishAsync(request, package);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw OutputOperationException.Wrap(exception, TelemetryFailureStages.ClipboardPrepare);
        }
    }

    private async Task PublishBitmapAsync(long request, InMemoryRandomAccessStream bitmap)
    {
        DataPackage package;
        try
        {
            package = new DataPackage();
            package.SetBitmap(RandomAccessStreamReference.CreateFromStream(bitmap));
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
        // PublishAsync now owns the stream, including retention after a failed flush.
        await PublishAsync(request, package, bitmap);
    }

    private async Task PublishAsync(long request, DataPackage package, InMemoryRandomAccessStream? bitmap = null)
    {
        bool published = false;
        try
        {
            await _publisher.PublishAsync(request,
                () =>
                {
                    if (!global::Windows.ApplicationModel.DataTransfer.Clipboard.SetContentWithOptions(package, null)) return false;
                    published = true;
                    // Dispose the preceding payload only after Windows has accepted its replacement.
                    DisposeRetainedBitmap();
                    _retainedBitmap = bitmap;
                    return true;
                },
                () =>
                {
                    global::Windows.ApplicationModel.DataTransfer.Clipboard.Flush();
                    DisposeRetainedBitmap();
                },
                exception =>
                {
                    log.LogException(exception, "Clipboard content was set, but could not be persisted.");
                    OutputTelemetry.TrackFailure(telemetry, "clipboard", "persist",
                        OutputFailure.FromException(exception, TelemetryFailureStages.ClipboardFlush));
                    notifications?.Notify(OutputOperation.ClipboardPersistence);
                });
        }
        finally
        {
            if (!published) bitmap?.Dispose();
        }
    }

    internal static async Task<DataPackage> CreateFileDataPackageAsync(ClipboardFile clipboardFile)
    {
        // Missing sources must fail explicitly; a silent return would report a copy that never happened.
        var file = await StorageFile.GetFileFromPathAsync(clipboardFile.FilePath);
        var package = new DataPackage();
        // Keep the registered List<IStorageItem> type: arrays fail WinRT marshalling under NativeAOT.
        var items = new List<IStorageItem> { file };
        package.SetStorageItems(items);
        return package;
    }

    private void DisposeRetainedBitmap()
    {
        InMemoryRandomAccessStream? previous = _retainedBitmap;
        _retainedBitmap = null;
        try { previous?.Dispose(); }
        catch { /* Cleanup must not invalidate an accepted clipboard update. */ }
    }

    private static async Task<InMemoryRandomAccessStream> CreateClipboardBitmapStreamAsync(IRandomAccessStream stream)
    {
        stream.Seek(0);
        BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream);
        using SoftwareBitmap softwareBitmap = await decoder.GetSoftwareBitmapAsync();
        using SoftwareBitmap converted = SoftwareBitmap.Convert(softwareBitmap,
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        InMemoryRandomAccessStream inMemoryStream = new();
        try
        {
            BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, inMemoryStream);
            encoder.SetSoftwareBitmap(converted);
            await encoder.FlushAsync();
            inMemoryStream.Seek(0);
            return inMemoryStream;
        }
        catch
        {
            inMemoryStream.Dispose();
            throw;
        }
    }
}
