using CaptureTool.Application.Abstractions.UseCases;

namespace CaptureTool.Application.Abstractions.Edit.Video.ExportVideoAudio;

public sealed record ExportVideoAudioRequest(string VideoPath, TimeSpan? TrimStart = null, TimeSpan? TrimEnd = null,
    string? SourcePath = null, IProgress<int>? Progress = null);

public enum ExportVideoAudioResponse
{
    NoAudioTrack,
    Exported
}

public interface IExportVideoAudioUseCase : IUseCase<ExportVideoAudioRequest, ExportVideoAudioResponse>
{
}
