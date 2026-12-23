using CaptureTool.Infrastructure.Storage;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.Media;
using System.Runtime.InteropServices;
using Windows.Media.Editing;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace CaptureTool.Infrastructure.Windows.Media;

public sealed class WindowsVideoFileTrimmer(IScratchArtifactStore scratch, IOutputFileWriter writer) : IVideoFileTrimmer
{
    public Task RenderMp4Async(string sourcePath, string destinationPath, CancellationToken cancellationToken = default)
        => RenderAsync(sourcePath, destinationPath, TimeSpan.Zero, null, cancellationToken);

    public Task TrimAsync(
        string sourcePath,
        string destinationPath,
        TimeSpan trimStart,
        TimeSpan trimEnd,
        CancellationToken cancellationToken = default)
        => RenderAsync(sourcePath, destinationPath, trimStart, trimEnd, cancellationToken);

    private async Task RenderAsync(string sourcePath, string destinationPath, TimeSpan trimStart,
        TimeSpan? trimEnd, CancellationToken cancellationToken)
    {
        StorageFile sourceFile = await StorageFile.GetFileFromPathAsync(sourcePath).AsTask(cancellationToken);
        MediaClip clip = await MediaClip.CreateFromFileAsync(sourceFile).AsTask(cancellationToken);
        TimeSpan normalizedTrimStart = Max(TimeSpan.Zero, trimStart);
        TimeSpan normalizedTrimEnd = Min(clip.OriginalDuration, trimEnd ?? clip.OriginalDuration);

        if (normalizedTrimEnd <= normalizedTrimStart)
        {
            throw new InvalidOperationException("Cannot trim video to an empty duration.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        clip.TrimTimeFromStart = normalizedTrimStart;
        clip.TrimTimeFromEnd = clip.OriginalDuration - normalizedTrimEnd;

        var composition = new MediaComposition();
        composition.Clips.Add(clip);

        await new StagedFileWriter(scratch, writer).WriteAsync(destinationPath, async (renderPath, token) =>
        {
            // The fallback may reset its own scratch file, never the user's destination.
            EnsureOutputFileExists(renderPath);
            StorageFile destinationFile = await StorageFile.GetFileFromPathAsync(renderPath);
            TranscodeFailureReason result = await RenderWithFallbackAsync(composition, destinationFile, renderPath, token);
            if (result != TranscodeFailureReason.None)
                throw new InvalidOperationException($"Failed to trim video. Transcode failure: {result}.");
        }, cancellationToken);
    }

    private static async Task<TranscodeFailureReason> RenderWithFallbackAsync(
        MediaComposition composition,
        StorageFile destinationFile,
        string destinationPath,
        CancellationToken cancellationToken)
    {
        try
        {
            return await composition.RenderToFileAsync(
                destinationFile,
                MediaTrimmingPreference.Precise).AsTask(cancellationToken);
        }
        catch (COMException)
        {
            ResetOutputFile(destinationPath);
            destinationFile = await StorageFile.GetFileFromPathAsync(destinationPath);
            return await composition.RenderToFileAsync(
                destinationFile,
                MediaTrimmingPreference.Fast).AsTask(cancellationToken);
        }
    }

    private static void ResetOutputFile(string destinationPath)
    {
        if (File.Exists(destinationPath))
        {
            File.Delete(destinationPath);
        }

        EnsureOutputFileExists(destinationPath);
    }

    private static TimeSpan Max(TimeSpan left, TimeSpan right)
    {
        return left >= right ? left : right;
    }

    private static TimeSpan Min(TimeSpan left, TimeSpan right)
    {
        return left <= right ? left : right;
    }

    private static void EnsureOutputFileExists(string destinationPath)
    {
        string? directoryPath = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrWhiteSpace(directoryPath))
        {
            Directory.CreateDirectory(directoryPath);
        }

        if (!File.Exists(destinationPath))
        {
            using FileStream stream = File.Create(destinationPath);
        }
    }
}
