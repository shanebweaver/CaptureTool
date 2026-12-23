using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Abstractions.Capture.Assets;
using CaptureTool.Application.Abstractions.Edit.Video.SaveVideoFile;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Media;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Application.UseCases;
using CaptureTool.Domain.FileSystem;

namespace CaptureTool.Application.Edit.Video.SaveVideoFile;

internal sealed class SaveVideoFileUseCase : ISaveVideoFileUseCase
{
    private const string ActivityId = "SaveVideoFile";

    private readonly IUseCaseExecutor _useCaseExecutor;
    private readonly IFilePickerService _filePickerService;
    private readonly IVideoFileTrimmer _videoFileTrimmer;
    private readonly IFileSystem _fileSystem;
    private readonly ICaptureNamingService? _names;
    private readonly IOutputFileWriter _fileWriter;

    public SaveVideoFileUseCase(IFilePickerService filePickerService,
        IVideoFileTrimmer videoFileTrimmer,
        IFileSystem fileSystem,
        IUseCaseExecutor useCaseExecutor, IOutputFileWriter fileWriter, ICaptureNamingService? names = null)
    {
        _useCaseExecutor = useCaseExecutor;
        _filePickerService = filePickerService;
        _videoFileTrimmer = videoFileTrimmer;
        _fileSystem = fileSystem;
        _names = names;
        _fileWriter = fileWriter;
    }

    public bool CanExecute(SaveVideoFileRequest request)
    {
        return !string.IsNullOrWhiteSpace(request.VideoPath);
    }

    public Task<UseCaseResponse<SaveVideoFileResponse>> ExecuteAsync(SaveVideoFileRequest request, CancellationToken cancellationToken = default)
    {
        return _useCaseExecutor.ExecuteAsync(
            activityId: ActivityId,
            useCase: async _ =>
            {
                string stage = TelemetryFailureStages.Prepare;
                try
                {
                    if (string.IsNullOrEmpty(request.VideoPath) || !_fileSystem.FileExists(request.VideoPath))
                        throw new FileNotFoundException("The source video is unavailable.");
                    var name = _names == null ? null : await _names.GetNameAsync(request.SourcePath ?? request.VideoPath, cancellationToken);
                    stage = TelemetryFailureStages.PickDestination;
                    FileReference? file = await _filePickerService.PickSaveFileAsync(FilePickerType.Video, UserFolder.Videos, name?.SuggestedFileName());
                    if (file is null) throw new OperationCanceledException("The save picker was dismissed.");
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!string.Equals(Path.GetExtension(file.FilePath), ".mp4", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Video output requires an MP4 destination.");

                    if (TryGetTrim(request, out TimeSpan trimStart, out TimeSpan trimEnd))
                    {
                        stage = TelemetryFailureStages.Render;
                        await _videoFileTrimmer.TrimAsync(request.VideoPath, file.FilePath, trimStart, trimEnd, cancellationToken);
                    }
                    else if (!string.Equals(Path.GetFullPath(request.VideoPath), Path.GetFullPath(file.FilePath), StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.Equals(Path.GetExtension(request.VideoPath), ".mp4", StringComparison.OrdinalIgnoreCase))
                        {
                            stage = TelemetryFailureStages.Write;
                            using Stream contents = _fileSystem.OpenRead(request.VideoPath);
                            await _fileWriter.WriteAsync(file.FilePath, contents, cancellationToken);
                        }
                        else
                        {
                            stage = TelemetryFailureStages.Render;
                            await _videoFileTrimmer.RenderMp4Async(request.VideoPath, file.FilePath, cancellationToken);
                        }
                    }
                    return new SaveVideoFileResponse();
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    throw OutputOperationException.Wrap(exception, stage);
                }
            },
            cancellationToken: cancellationToken);
    }

    private static bool TryGetTrim(SaveVideoFileRequest request, out TimeSpan trimStart, out TimeSpan trimEnd)
    {
        trimStart = request.TrimStart.GetValueOrDefault();
        trimEnd = request.TrimEnd.GetValueOrDefault();
        return request.TrimStart.HasValue &&
            request.TrimEnd.HasValue &&
            trimEnd > trimStart;
    }
}
