using CaptureTool.Application.Abstractions.Edit.Audio.SaveAudioFile;
using CaptureTool.Application.Abstractions.Edit.Video.ExportVideoAudio;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Application.UseCases;
using CaptureTool.Domain.Capture;

namespace CaptureTool.Application.Edit.Video.ExportVideoAudio;

internal sealed class ExportVideoAudioUseCase(
    IAudioSavePicker picker,
    IVideoAudioExporter exporter,
    IFileSystem files,
    IUseCaseExecutor executor) : IExportVideoAudioUseCase
{
    public Task<UseCaseResponse<ExportVideoAudioResponse>> ExecuteAsync(ExportVideoAudioRequest request,
        CancellationToken cancellationToken = default) =>
        executor.ExecuteAsync("ExportVideoAudio", async token =>
        {
            string stage = TelemetryFailureStages.Prepare;
            try
            {
                if (string.IsNullOrWhiteSpace(request.VideoPath) || !files.FileExists(request.VideoPath))
                    throw new FileNotFoundException("The source video is unavailable.");
                if (request.TrimStart.HasValue != request.TrimEnd.HasValue ||
                    request.TrimStart < TimeSpan.Zero || request.TrimEnd <= request.TrimStart)
                    throw new InvalidDataException("The selected range is empty or invalid.");

                bool hasAudio = await exporter.HasAudioAsync(request.VideoPath, token);
                token.ThrowIfCancellationRequested();
                if (!hasAudio) return ExportVideoAudioResponse.NoAudioTrack;

                stage = TelemetryFailureStages.PickDestination;
                string name = Path.GetFileNameWithoutExtension(request.SourcePath ?? request.VideoPath);
                var target = picker.Pick(AudioFileFormat.Wav, name + AudioFileFormats.WavExtension)
                    ?? throw new OperationCanceledException("The audio save dialog was dismissed.");
                token.ThrowIfCancellationRequested();
                if (AudioFileFormats.FromExtension(Path.GetExtension(target.FilePath)) != target.Format)
                    throw new InvalidDataException("The audio format and destination extension disagree.");

                stage = TelemetryFailureStages.Write;
                await exporter.ExportAsync(request, target, token);
                return ExportVideoAudioResponse.Exported;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw OutputOperationException.Wrap(exception, stage);
            }
        }, cancellationToken);
}
