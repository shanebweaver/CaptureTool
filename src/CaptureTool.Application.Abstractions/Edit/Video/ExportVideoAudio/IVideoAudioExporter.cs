using CaptureTool.Application.Abstractions.Edit.Audio.SaveAudioFile;

namespace CaptureTool.Application.Abstractions.Edit.Video.ExportVideoAudio;

public interface IVideoAudioExporter
{
    Task<bool> HasAudioAsync(string videoPath, CancellationToken cancellationToken);
    Task ExportAsync(ExportVideoAudioRequest request, AudioSaveTarget target, CancellationToken cancellationToken);
}
