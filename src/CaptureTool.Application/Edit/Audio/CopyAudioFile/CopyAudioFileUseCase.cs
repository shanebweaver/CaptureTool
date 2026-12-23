using CaptureTool.Application.Abstractions.Clipboard;
using CaptureTool.Application.Abstractions.Edit.Audio.CopyAudioFile;
using CaptureTool.Application.Abstractions.Edit.Audio.SaveAudioFile;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Application.UseCases;
using CaptureTool.Domain.Capture;

namespace CaptureTool.Application.Edit.Audio.CopyAudioFile;

internal sealed class CopyAudioFileUseCase(IClipboardService clipboard, IFileSystem files,
    IUseCaseExecutor executor, IAudioExportService exporter, IScratchArtifactStore scratch,
    ILogService log) : ICopyAudioFileUseCase
{
    public bool CanExecute(CopyAudioFileRequest request) =>
        !string.IsNullOrEmpty(request.AudioPath) && files.FileExists(request.AudioPath);

    public Task<UseCaseResponse<CopyAudioFileResponse>> ExecuteAsync(CopyAudioFileRequest request, CancellationToken cancellationToken = default)
    {
        return executor.ExecuteAsync("CopyAudioFile", async token =>
        {
            if (!CanExecute(request)) return new CopyAudioFileResponse(false);
            string? artifact = null;
            bool published = false;
            try
            {
                if (request.Trim is { } trim)
                {
                    var format = AudioFileFormats.FromExtension(Path.GetExtension(request.AudioPath))
                        ?? throw new NotSupportedException("Unknown audio source format.");
                    artifact = scratch.CreateLeasedArtifactPath("clipboard-audio-trim", format.GetExtension());
                    await exporter.ExportAsync(request.AudioPath, null, new(artifact, format), request.Progress, token, trim);
                }
                else
                {
                    artifact = await scratch.CreateClipboardCopyAsync(request.AudioPath, token);
                }

                token.ThrowIfCancellationRequested();
                await clipboard.CopyFileAsync(new ClipboardFile(artifact ?? request.AudioPath));
                published = true;
                return new CopyAudioFileResponse();
            }
            finally
            {
                if (artifact != null)
                {
                    try
                    {
                        // The clipboard references this file until the user pastes it.
                        if (published) scratch.RelinquishArtifact(artifact);
                        else scratch.DeleteArtifact(artifact);
                    }
                    catch (Exception ex) { log.LogException(ex, "Failed to release the clipboard audio file."); }
                }
            }
        }, cancellationToken);
    }
}
