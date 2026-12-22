using CaptureTool.Application.Abstractions.Edit.Audio.SaveAudioFile;
using CaptureTool.Application.Abstractions.Edit.Video.ExportVideoAudio;
using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Domain.Audio;
using CaptureTool.Domain.Capture;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Windows.Media.Editing;
using Windows.Storage;
using Windows.Win32;
using Windows.Win32.Storage.FileSystem;

namespace CaptureTool.Infrastructure.Edit.Windows.Audio;

internal sealed class WindowsAudioExportService : IAudioExportService, IVideoAudioExporter
{
    private readonly Func<string, FileStream> _createOutput;

    public WindowsAudioExportService() : this(path =>
        new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536)) { }

    internal WindowsAudioExportService(Func<string, FileStream> createOutput) => _createOutput = createOutput;

    public Task ExportAsync(string workingPath, string? originalPath, AudioSaveTarget target,
        IProgress<int>? progress, CancellationToken cancellationToken, AudioTrimRange? trim = null) =>
        Task.Run(() => Export(workingPath, originalPath, target, progress, cancellationToken,
            trim == null ? null : new PcmRange(trim.Start.Ticks, trim.End.Ticks)), cancellationToken);

    public async Task<bool> HasAudioAsync(string videoPath, CancellationToken cancellationToken)
    {
        var file = await StorageFile.GetFileFromPathAsync(videoPath).AsTask(cancellationToken).ConfigureAwait(false);
        var clip = await MediaClip.CreateFromFileAsync(file).AsTask(cancellationToken).ConfigureAwait(false);
        return clip.EmbeddedAudioTracks.Count > 0;
    }

    public Task ExportAsync(ExportVideoAudioRequest request, AudioSaveTarget target, CancellationToken cancellationToken) =>
        Task.Run(() => Export(request.VideoPath, request.SourcePath, target, request.Progress, cancellationToken,
            new PcmRange(request.TrimStart.GetValueOrDefault().Ticks, request.TrimEnd?.Ticks), isVideo: true), cancellationToken);

    private void Export(string workingPath, string? originalPath, AudioSaveTarget target,
        IProgress<int>? progress, CancellationToken token, PcmRange? range, bool isVideo = false)
    {
        string source = Path.GetFullPath(workingPath);
        string destination = Path.GetFullPath(target.FilePath);
        AudioFileFormat? format = isVideo ? null : AudioFileFormats.FromExtension(Path.GetExtension(source))
            ?? throw new NotSupportedException("Unknown audio source format.");
        // A selected interval always needs decoding, even for a same-format save.
        bool copyWholeFile = range == null && format == target.Format;
        if (AudioFileFormats.FromExtension(Path.GetExtension(destination)) != target.Format ||
            destination.AsSpan(Path.GetPathRoot(destination)!.Length).Contains(':'))
            throw new InvalidDataException("Invalid audio destination.");

        token.ThrowIfCancellationRequested();
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        var current = VersionOf(destination);
        if (SameFile(current, ReadVersion(input.SafeFileHandle)))
        {
            if (copyWholeFile) return;
            throw new IOException("Cannot convert onto the open file.");
        }
        if (!string.IsNullOrEmpty(originalPath) &&
            (string.Equals(Path.GetFullPath(originalPath), destination, StringComparison.OrdinalIgnoreCase) ||
             (current.HasValue && SameFile(current, VersionOf(originalPath)))))
            throw new IOException("Cannot overwrite the original behind a working copy.");

        CheckDestination(target, current);
        progress?.Report(0);
        string stage = Path.Combine(Path.GetDirectoryName(destination)!,
            $".CaptureTool-{Guid.NewGuid():N}{target.Format.GetExtension()}");
        AudioFileVersion? staged = null;
        try
        {
            using (var output = _createOutput(stage))
            {
                staged = ReadVersion(output.SafeFileHandle);
                if (copyWholeFile)
                    Copy(input, output, progress, token);
                else
                {
                    try
                    {
                        IPcmSink sink = target.Format == AudioFileFormat.Mp3 ? new Mp3Writer(output) : new PcmWaveWriter(output);
                        WindowsPcmReader.Read(source, format, sink, token, progress, range);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        throw OutputOperationException.Wrap(ex, TelemetryFailureStages.Render);
                    }
                }
                output.Flush(flushToDisk: true);
            }

            token.ThrowIfCancellationRequested();
            var completed = VersionOf(stage);
            if (!SameFile(staged, completed)) throw new IOException("The temporary audio file changed.");
            if (!copyWholeFile) WindowsPcmReader.Verify(stage, target.Format, token);
            progress?.Report(99);
            if (VersionOf(stage) != completed) throw new IOException("The temporary audio file changed.");
            CheckDestination(target, VersionOf(destination));
            token.ThrowIfCancellationRequested();

            // The sibling rename is the commit point. Never fall back to an in-place copy.
            var flags = MOVE_FILE_FLAGS.MOVEFILE_WRITE_THROUGH;
            if (target.ConfirmedVersion.HasValue) flags |= MOVE_FILE_FLAGS.MOVEFILE_REPLACE_EXISTING;
            if (!PInvoke.MoveFileEx(stage, destination, flags))
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            staged = null;
        }
        finally
        {
            if (staged != null && SameFile(staged, VersionOf(stage))) File.Delete(stage);
        }
    }

    private static void Copy(FileStream input, Stream output, IProgress<int>? progress, CancellationToken token)
    {
        byte[] bytes = new byte[65536];
        int percent = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int read = input.Read(bytes);
            if (read == 0) break;
            output.Write(bytes.AsSpan(0, read));
            int value = (int)(95d * input.Position / input.Length);
            if (value > percent) progress?.Report(percent = value);
        }
    }

    private static bool SameFile(AudioFileVersion? left, AudioFileVersion? right) =>
        left is { } a && right is { } b && a.Volume == b.Volume && a.FileId == b.FileId;

    private static void CheckDestination(AudioSaveTarget target, AudioFileVersion? current)
    {
        if (target.ConfirmedVersion != current)
            throw new IOException("The selected destination changed. Choose the destination again.");
    }

    internal static AudioFileVersion? VersionOf(string path)
    {
        try
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return ReadVersion(handle);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private static AudioFileVersion ReadVersion(SafeHandle handle)
    {
        if (!PInvoke.GetFileInformationByHandle(handle, out var info))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        return new(info.dwVolumeSerialNumber,
            ((ulong)info.nFileIndexHigh << 32) | info.nFileIndexLow,
            ((ulong)info.nFileSizeHigh << 32) | info.nFileSizeLow,
            ((long)info.ftLastWriteTime.dwHighDateTime << 32) | (uint)info.ftLastWriteTime.dwLowDateTime);
    }
}
