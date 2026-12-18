using CaptureTool.Application.Abstractions.UseCases;

namespace CaptureTool.Application.Abstractions.Settings.UpdateAudioCaptureDefaultFormat;

public interface IUpdateAudioCaptureDefaultFormatUseCase :
    IUseCase<UpdateAudioCaptureDefaultFormatRequest, UpdateAudioCaptureDefaultFormatResponse>,
    IConditional<UpdateAudioCaptureDefaultFormatRequest>
{
}
