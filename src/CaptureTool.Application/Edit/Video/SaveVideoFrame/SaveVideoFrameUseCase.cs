using CaptureTool.Application.Abstractions.Edit.Video.SaveVideoFrame;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Application.UseCases;
using CaptureTool.Domain.FileSystem;

namespace CaptureTool.Application.Edit.Video.SaveVideoFrame;

internal sealed class SaveVideoFrameUseCase(
    IVideoFrameReader reader,
    IFilePickerService picker,
    IOutputFileWriter writer,
    IFileSystem files,
    IUseCaseExecutor executor) : ISaveVideoFrameUseCase
{
    public Task<UseCaseResponse<SaveVideoFrameResponse>> ExecuteAsync(SaveVideoFrameRequest request,
        CancellationToken cancellationToken = default) =>
        executor.ExecuteAsync("SaveVideoFrame", async token =>
        {
            string stage = TelemetryFailureStages.Prepare;
            try
            {
                if (string.IsNullOrWhiteSpace(request.VideoPath) || !files.FileExists(request.VideoPath))
                    throw new FileNotFoundException("The source video is unavailable.");
                if (request.Position < TimeSpan.Zero)
                    throw new ArgumentOutOfRangeException(nameof(request.Position));

                // Resolve the selected frame before the picker can create a destination.
                stage = TelemetryFailureStages.Render;
                using var frame = await reader.ReadAsync(request.VideoPath, request.Position, token);
                token.ThrowIfCancellationRequested();

                stage = TelemetryFailureStages.PickDestination;
                string name = Path.GetFileNameWithoutExtension(request.SourcePath ?? request.VideoPath);
                string suggestion = $@"{name} - {(int)request.Position.TotalHours:D2}-{request.Position:mm\-ss\-fff}";
                var file = await picker.PickSaveFileAsync(FilePickerType.Image, UserFolder.Pictures, suggestion)
                    ?? throw new OperationCanceledException("The image save dialog was dismissed.");
                token.ThrowIfCancellationRequested();
                var format = Path.GetExtension(file.FilePath).ToLowerInvariant() switch
                {
                    ".png" => VideoFrameImageFormat.Png,
                    ".jpg" or ".jpeg" => VideoFrameImageFormat.Jpeg,
                    _ => throw new InvalidDataException("Unsupported image file extension.")
                };

                stage = TelemetryFailureStages.Render;
                using Stream image = await frame.EncodeAsync(format, token);
                token.ThrowIfCancellationRequested();
                stage = TelemetryFailureStages.Write;
                string savedPath = await writer.WriteAsync(file.FilePath, image, token);
                return new SaveVideoFrameResponse(savedPath);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw OutputOperationException.Wrap(exception, stage);
            }
        }, cancellationToken);
}
