using CaptureTool.Application.Abstractions.UseCases;

namespace CaptureTool.Application.Abstractions.Edit.Video.SaveVideoFrame;

public sealed record SaveVideoFrameRequest(string VideoPath, TimeSpan Position, string? SourcePath = null);

public sealed record SaveVideoFrameResponse(string FilePath);

public interface ISaveVideoFrameUseCase : IUseCase<SaveVideoFrameRequest, SaveVideoFrameResponse>
{
}
