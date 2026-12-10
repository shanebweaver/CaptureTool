using CaptureTool.Application.Abstractions.Analysis;
using CaptureTool.Application.Abstractions.Audio;
using CaptureTool.Application.Abstractions.Cancellation;
using CaptureTool.Application.Abstractions.Capture.Assets;
using CaptureTool.Application.Abstractions.Edit.Image.ChromaKey;
using CaptureTool.Application.Abstractions.Edit.Image.Description;
using CaptureTool.Application.Abstractions.Edit.Image.ForegroundExtraction;
using CaptureTool.Application.Abstractions.Edit.Image.ObjectErase;
using CaptureTool.Application.Abstractions.Edit.Image.ObjectExtraction;
using CaptureTool.Application.Abstractions.Edit.Image.SuperResolution;
using CaptureTool.Application.Abstractions.Edit.Image.TextExtraction;
using CaptureTool.Application.Abstractions.Edit.Video.SuperResolution;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Globalization;
using CaptureTool.Application.Abstractions.Library.CaptureDetails;
using CaptureTool.Application.Abstractions.Library.RecentCaptures;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Metrics;
using CaptureTool.Application.Abstractions.Navigation;
using CaptureTool.Application.Abstractions.Settings;
using CaptureTool.Application.Abstractions.Store;
using CaptureTool.Application.Abstractions.TaskEnvironment;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Abstractions.Time;
using CaptureTool.Infrastructure.Analysis.Persistence;
using CaptureTool.Infrastructure.Analysis.Sources;
using CaptureTool.Infrastructure.Cancellation;
using CaptureTool.Infrastructure.Audio;
using CaptureTool.Infrastructure.CaptureAssets;
using CaptureTool.Infrastructure.Features;
using CaptureTool.Infrastructure.Files;
using CaptureTool.Infrastructure.Globalization;
using CaptureTool.Infrastructure.Logging;
using CaptureTool.Infrastructure.Metrics;
using CaptureTool.Infrastructure.Navigation;
using CaptureTool.Infrastructure.RecentCaptures;
using CaptureTool.Infrastructure.Settings;
using CaptureTool.Infrastructure.TaskEnvironment;
using CaptureTool.Infrastructure.Telemetry;
using CaptureTool.Infrastructure.Time;
using Microsoft.Extensions.DependencyInjection;

namespace CaptureTool.Infrastructure.DependencyInjection;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddGenericServices(this IServiceCollection services)
    {
        services.AddSingleton<IAudioWaveformSource, WaveFileWaveformSource>();
        services.AddSingleton<ICancellationService, CancellationService>();
        services.AddSingleton<CaptureTool.Application.Abstractions.Ai.IAiDeviceSupport>(_ => CaptureTool.Infrastructure.Ai.WindowsAiDeviceSupport.Current);
        services.AddSingleton<ICaptureDetailsFeatureAvailability, CaptureDetailsFeatureAvailability>();
        services.AddSingleton<IStoreFeatureAvailability, StoreFeatureAvailability>();
        services.AddSingleton<IChromaKeyFeatureAvailability, ChromaKeyFeatureAvailability>();
        services.AddSingleton<IImageSuperResolutionFeatureAvailability, ImageSuperResolutionFeatureAvailability>();
        services.AddSingleton<ITextExtractionFeatureAvailability, TextExtractionFeatureAvailability>();
        services.AddSingleton<IImageDescriptionFeatureAvailability, ImageDescriptionFeatureAvailability>();
        services.AddSingleton<IImageForegroundExtractionFeatureAvailability, ImageForegroundExtractionFeatureAvailability>();
        services.AddSingleton<IImageObjectEraseFeatureAvailability, ImageObjectEraseFeatureAvailability>();
        services.AddSingleton<IImageObjectExtractionFeatureAvailability, ImageObjectExtractionFeatureAvailability>();
        services.AddSingleton<IVideoSuperResolutionFeatureAvailability, VideoSuperResolutionFeatureAvailability>();
        services.AddSingleton<IFileSystem, LocalFileSystem>();
        services.AddSingleton<IGlobalizationService, GlobalizationService>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<ISettingsService, LocalSettingsService>();
        services.AddSingleton<IAppMetricsService, LocalAppMetricsService>();
        services.AddSingleton<IRecentCaptureCatalog, LocalRecentCaptureCatalog>();
        services.AddSingleton<LocalCaptureAssetCatalog>();
        services.AddSingleton<ICaptureAssetCatalog>(provider => provider.GetRequiredService<LocalCaptureAssetCatalog>());
        services.AddSingleton<ICaptureNameStore>(provider => provider.GetRequiredService<LocalCaptureAssetCatalog>());
        services.AddSingleton<LocalCaptureAnalysisStore>();
        services.AddSingleton<ICaptureAnalysisStore>(provider => provider.GetRequiredService<LocalCaptureAnalysisStore>());
        services.AddSingleton<ICaptureMetadataReader>(provider => provider.GetRequiredService<LocalCaptureAnalysisStore>());
        services.AddSingleton<IAnalysisExecutionStore>(provider => provider.GetRequiredService<LocalCaptureAnalysisStore>());
        services.AddSingleton<IAnalysisSource, LocalAnalysisSource>();
        services.AddSingleton<ICaptureMemoryPolicyStore, LocalCaptureMemoryPolicyStore>();
        services.AddSingleton<IBackgroundTaskRunner, BackgroundTaskRunner>();
        services.AddSingleton<ITelemetryConsentService, TelemetryConsentService>();
        services.AddSingleton<ITelemetryEventSink, NullTelemetryService>();
        services.AddSingleton<ITelemetryService, ConsentAwareTelemetryService>();
        services.AddSingleton<IClock, SystemClock>();
#if DEBUG
        services.AddSingleton<ILogService, DebugLogService>();
#else
        services.AddSingleton<ILogService, ShortTermMemoryLogService>();
#endif
        return services;
    }
}
