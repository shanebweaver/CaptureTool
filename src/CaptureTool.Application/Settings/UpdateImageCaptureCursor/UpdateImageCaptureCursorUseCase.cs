using CaptureTool.Application.Abstractions.Settings;
using CaptureTool.Application.Abstractions.Settings.UpdateImageCaptureCursor;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Application.UseCases;

namespace CaptureTool.Application.Settings.UpdateImageCaptureCursor;

internal sealed class UpdateImageCaptureCursorUseCase : IUpdateImageCaptureCursorUseCase
{
    private const string ActivityId = "UpdateImageCaptureCursor";

    private readonly IUseCaseExecutor _useCaseExecutor;
    private readonly ISettingsService _settingsService;

    public UpdateImageCaptureCursorUseCase(ISettingsService settingsService,
        IUseCaseExecutor useCaseExecutor)
    {
        _useCaseExecutor = useCaseExecutor;
        _settingsService = settingsService;
    }

    public bool CanExecute(UpdateImageCaptureCursorRequest request) => true;

    public Task<UseCaseResponse<UpdateImageCaptureCursorResponse>> ExecuteAsync(UpdateImageCaptureCursorRequest request, CancellationToken cancellationToken = default)
    {
        return _useCaseExecutor.ExecuteAsync(
            activityId: ActivityId,
            useCase: async _ =>
            {
                SettingsMutationResult result = await _settingsService.TrySetAndSaveAsync(
                    CaptureToolSettings.Settings_ImageCapture_IncludeCursor,
                    request.IsEnabled,
                    cancellationToken);
                return new UpdateImageCaptureCursorResponse(result.Succeeded);
            },
            cancellationToken: cancellationToken);
    }
}
