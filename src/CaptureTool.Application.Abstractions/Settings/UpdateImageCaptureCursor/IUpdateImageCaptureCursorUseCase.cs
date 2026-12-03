using CaptureTool.Application.Abstractions.UseCases;

namespace CaptureTool.Application.Abstractions.Settings.UpdateImageCaptureCursor;

public interface IUpdateImageCaptureCursorUseCase : IUseCase<UpdateImageCaptureCursorRequest, UpdateImageCaptureCursorResponse>, IConditional<UpdateImageCaptureCursorRequest>
{
}