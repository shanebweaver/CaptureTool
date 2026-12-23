using CaptureTool.Application.Abstractions.Clipboard;
using CaptureTool.Application.Abstractions.Edit.Video.CopyVideoFile;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Abstractions.Media;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Application.UseCases;

namespace CaptureTool.Application.Edit.Video.CopyVideoFile;

internal sealed class CopyVideoFileUseCase : ICopyVideoFileUseCase
{
    private const string ActivityId = "CopyVideoFile";

    private readonly IUseCaseExecutor _useCaseExecutor;
    private readonly IClipboardService _clipboardService;
    private readonly IScratchArtifactStore _scratchArtifactStore;
    private readonly IVideoFileTrimmer _videoFileTrimmer;
    private readonly IFileSystem _fileSystem;
    private readonly ILogService? _logService;

    public CopyVideoFileUseCase(IClipboardService clipboardService,
        IScratchArtifactStore scratchArtifactStore,
        IVideoFileTrimmer videoFileTrimmer,
        IFileSystem fileSystem,
        IUseCaseExecutor useCaseExecutor,
        ILogService? logService = null)
    {
        _useCaseExecutor = useCaseExecutor;
        _clipboardService = clipboardService;
        _scratchArtifactStore = scratchArtifactStore;
        _videoFileTrimmer = videoFileTrimmer;
        _fileSystem = fileSystem;
        _logService = logService;
    }

    public bool CanExecute(CopyVideoFileRequest request)
    {
        return !string.IsNullOrWhiteSpace(request.VideoPath);
    }

    public Task<UseCaseResponse<CopyVideoFileResponse>> ExecuteAsync(CopyVideoFileRequest request, CancellationToken cancellationToken = default)
    {
        return _useCaseExecutor.ExecuteAsync(
            activityId: ActivityId,
            useCase: async _ =>
            {
                if (string.IsNullOrEmpty(request.VideoPath) || !_fileSystem.FileExists(request.VideoPath))
                {
                    throw new OutputOperationException(new(TelemetryFailureStages.ClipboardPrepare, TelemetryFailureReasons.FileMissing));
                }

                string clipboardVideoPath = request.VideoPath;
                if (TryGetTrim(request, out TimeSpan trimStart, out TimeSpan trimEnd))
                {
                    clipboardVideoPath = _scratchArtifactStore.CreateLeasedArtifactPath("clipboard-video-trim", ".mp4");

                    try
                    {
                        await _videoFileTrimmer.TrimAsync(
                            request.VideoPath,
                            clipboardVideoPath,
                            trimStart,
                            trimEnd,
                            cancellationToken);
                    }
                    catch
                    {
                        TryCleanUpArtifact(clipboardVideoPath, published: false);
                        throw;
                    }
                }
                else
                {
                    clipboardVideoPath = await _scratchArtifactStore.CreateClipboardCopyAsync(request.VideoPath, cancellationToken)
                        ?? request.VideoPath;
                }

                bool ownsScratchArtifact = !string.Equals(
                    clipboardVideoPath,
                    request.VideoPath,
                    StringComparison.OrdinalIgnoreCase);
                try
                {
                    ClipboardFile clipboardVideo = new(clipboardVideoPath);
                    cancellationToken.ThrowIfCancellationRequested();
                    // Wait for the actual bounded clipboard operation. Canceling only the
                    // wait could delete a trimmed file while it is still being published.
                    await _clipboardService.CopyFileAsync(clipboardVideo);
                }
                catch
                {
                    if (ownsScratchArtifact)
                    {
                        TryCleanUpArtifact(clipboardVideoPath, published: false);
                    }
                    throw;
                }
                if (ownsScratchArtifact)
                {
                    // Once published, bookkeeping must never delete the clipboard file.
                    TryCleanUpArtifact(clipboardVideoPath, published: true);
                }
                return new CopyVideoFileResponse();
            },
            cancellationToken: cancellationToken);
    }

    private void TryCleanUpArtifact(string path, bool published)
    {
        try
        {
            if (published) _scratchArtifactStore.RelinquishArtifact(path);
            else _scratchArtifactStore.DeleteArtifact(path);
        }
        catch (Exception exception)
        {
            _logService?.LogException(exception, "Failed to update the clipboard video scratch lease.");
        }
    }

    private static bool TryGetTrim(CopyVideoFileRequest request, out TimeSpan trimStart, out TimeSpan trimEnd)
    {
        trimStart = request.TrimStart.GetValueOrDefault();
        trimEnd = request.TrimEnd.GetValueOrDefault();
        return request.TrimStart.HasValue &&
            request.TrimEnd.HasValue &&
            trimEnd > trimStart;
    }
}
