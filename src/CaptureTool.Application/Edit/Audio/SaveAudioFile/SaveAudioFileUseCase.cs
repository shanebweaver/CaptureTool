using CaptureTool.Application.Abstractions.Capture.Assets;
using CaptureTool.Application.Abstractions.Edit.Audio.SaveAudioFile;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Application.UseCases;
using CaptureTool.Domain.Capture;

namespace CaptureTool.Application.Edit.Audio.SaveAudioFile;

internal sealed class SaveAudioFileUseCase(
    IAudioSavePicker picker,
    IAudioExportService exporter,
    IFileSystem files,
    IUseCaseExecutor executor,
    ICaptureNamingService? names = null) : ISaveAudioFileUseCase
{
    public bool CanExecute(SaveAudioFileRequest request) =>
        AudioFileFormats.FromExtension(Path.GetExtension(request.AudioFilePath)) != null &&
        files.FileExists(request.AudioFilePath);

    public Task<UseCaseResponse<SaveAudioFileResponse>> ExecuteAsync(SaveAudioFileRequest request,
        CancellationToken cancellationToken = default)
    {
        return executor.ExecuteAsync("SaveAudioFile", async token =>
        {
            string stage = TelemetryFailureStages.Prepare;
            try
            {
                token.ThrowIfCancellationRequested();
                var source = AudioFileFormats.FromExtension(Path.GetExtension(request.AudioFilePath));
                if (source == null || !files.FileExists(request.AudioFilePath))
                    throw new FileNotFoundException("The source audio is unavailable.");

                var name = names == null ? null : await names.GetNameAsync(request.SourcePath ?? request.AudioFilePath, token);
                stage = TelemetryFailureStages.PickDestination;
                token.ThrowIfCancellationRequested();
                var target = picker.Pick(source.Value, name?.SuggestedFileName())
                    ?? throw new OperationCanceledException("The audio save dialog was dismissed.");
                if (AudioFileFormats.FromExtension(Path.GetExtension(target.FilePath)) != target.Format)
                    throw new InvalidDataException("The audio format and destination extension disagree.");

                token.ThrowIfCancellationRequested();
                stage = TelemetryFailureStages.Write;
                await exporter.ExportAsync(request.AudioFilePath, request.SourcePath, target, request.Progress, token, request.Trim);
                return new SaveAudioFileResponse();
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw OutputOperationException.Wrap(exception, stage);
            }
        }, cancellationToken);
    }
}
