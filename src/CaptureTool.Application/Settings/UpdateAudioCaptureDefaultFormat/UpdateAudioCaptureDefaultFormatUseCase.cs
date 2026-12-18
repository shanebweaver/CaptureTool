using CaptureTool.Application.Abstractions.Settings;
using CaptureTool.Application.Abstractions.Settings.UpdateAudioCaptureDefaultFormat;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Application.UseCases;
using CaptureTool.Domain.Capture;

namespace CaptureTool.Application.Settings.UpdateAudioCaptureDefaultFormat;

internal sealed class UpdateAudioCaptureDefaultFormatUseCase(
    ISettingsService settingsService,
    IUseCaseExecutor useCaseExecutor) : IUpdateAudioCaptureDefaultFormatUseCase
{
    public bool CanExecute(UpdateAudioCaptureDefaultFormatRequest request)
        => request.Format is AudioFileFormat.Wav or AudioFileFormat.Mp3;

    public Task<UseCaseResponse<UpdateAudioCaptureDefaultFormatResponse>> ExecuteAsync(
        UpdateAudioCaptureDefaultFormatRequest request, CancellationToken cancellationToken = default)
        => useCaseExecutor.ExecuteAsync(
            activityId: "UpdateAudioCaptureDefaultFormat",
            useCase: async _ =>
            {
                if (!CanExecute(request))
                {
                    return new UpdateAudioCaptureDefaultFormatResponse(false);
                }

                SettingsMutationResult result = await settingsService.TrySetAndSaveAsync(
                    CaptureToolSettings.Settings_AudioCapture_DefaultSaveFormat,
                    request.Format.GetExtension(),
                    cancellationToken);
                return new UpdateAudioCaptureDefaultFormatResponse(result.Succeeded);
            },
            cancellationToken: cancellationToken);
}
