using CaptureTool.Application.Abstractions.Capture.Assets;
using CaptureTool.Application.Abstractions.Edit.Audio.SaveAudioFile;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Application.UseCases;
using CaptureTool.Domain.Capture;
using CaptureTool.Domain.FileSystem;

namespace CaptureTool.Application.Edit.Audio.SaveAudioFile;

internal sealed class SaveAudioFileUseCase : ISaveAudioFileUseCase
{
    private const string ActivityId = "SaveAudioFile";

    private readonly IUseCaseExecutor _useCaseExecutor;
    private readonly IFilePickerService _filePickerService;
    private readonly IFileSystem _fileSystem;
    private readonly ICaptureNamingService? _names;

    public SaveAudioFileUseCase(IFilePickerService filePickerService,
        IFileSystem fileSystem,
        IUseCaseExecutor useCaseExecutor, ICaptureNamingService? names = null)
    {
        _useCaseExecutor = useCaseExecutor;
        _filePickerService = filePickerService;
        _fileSystem = fileSystem;
        _names = names;
    }

    public bool CanExecute(SaveAudioFileRequest request)
    {
        string filePath = request.AudioFilePath;
        bool canExecute = !string.IsNullOrEmpty(filePath) && _fileSystem.FileExists(filePath);
        return canExecute;
    }

    public Task<UseCaseResponse<SaveAudioFileResponse>> ExecuteAsync(SaveAudioFileRequest request, CancellationToken cancellationToken = default)
    {
        return _useCaseExecutor.ExecuteAsync(
            activityId: ActivityId,
            useCase: async _ =>
            {
                string filePath = request.AudioFilePath;
                if (string.IsNullOrEmpty(filePath) || !_fileSystem.FileExists(filePath))
                {
                    return new SaveAudioFileResponse(false);
                }

                // A direct copy must keep the source encoding, regardless of the recording preference.
                var format = AudioFileFormats.FromExtension(Path.GetExtension(filePath));
                if (format is null) return new SaveAudioFileResponse(false);

                var name = _names == null ? null : await _names.GetNameAsync(request.SourcePath ?? request.AudioFilePath, cancellationToken);
                var pickerType = format == AudioFileFormat.Mp3 ? FilePickerType.Mp3 : FilePickerType.Audio;
                FileReference? file = await _filePickerService.PickSaveFileAsync(pickerType, UserFolder.Music, name?.SuggestedFileName());
                if (file is null || AudioFileFormats.FromExtension(Path.GetExtension(file.FilePath)) != format)
                {
                    return new SaveAudioFileResponse(false);
                }

                _fileSystem.CopyFile(filePath, file.FilePath, true);
                return new SaveAudioFileResponse();
            },
            cancellationToken: cancellationToken);
    }
}
