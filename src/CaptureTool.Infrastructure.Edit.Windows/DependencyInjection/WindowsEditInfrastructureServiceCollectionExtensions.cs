using CaptureTool.Application.Abstractions.Audio;
using CaptureTool.Application.Abstractions.Edit.Audio.SaveAudioFile;
using CaptureTool.Application.Abstractions.Edit.Image.ChromaKey;
using CaptureTool.Application.Abstractions.Edit.Image.Description;
using CaptureTool.Application.Abstractions.Edit.Image.ForegroundExtraction;
using CaptureTool.Application.Abstractions.Edit.Image.ObjectErase;
using CaptureTool.Application.Abstractions.Edit.Image.Rendering;
using CaptureTool.Application.Abstractions.Edit.Image.SuperResolution;
using CaptureTool.Application.Abstractions.Edit.Image.TextExtraction;
using CaptureTool.Application.Abstractions.Edit.Video.ExportVideoAudio;
using CaptureTool.Application.Abstractions.Edit.Video.SaveVideoFrame;
using CaptureTool.Application.Abstractions.Edit.Video.SuperResolution;
using CaptureTool.Infrastructure.Edit.Windows.Audio;
using CaptureTool.Infrastructure.Edit.Windows.ChromaKey;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CaptureTool.Infrastructure.Edit.Windows.DependencyInjection;

public static class WindowsEditInfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddWindowsEditDomains(this IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Singleton<IAudioWaveformSource, WindowsAudioWaveformSource>());
        services.AddSingleton<IAudioSavePicker, WindowsAudioSavePicker>();
        services.AddSingleton<IAudioExportService, WindowsAudioExportService>();
        services.AddSingleton<IVideoAudioExporter, WindowsAudioExportService>();
        services.AddSingleton<IVideoFrameReader, WindowsVideoFrameReader>();
        services.AddSingleton<IChromaKeyService, Win2DChromaKeyService>();
        services.AddSingleton<IImageSuperResolutionService, WindowsImageSuperResolutionService>();
        services.AddSingleton<ITextExtractionService, WindowsTextExtractionService>();
        services.AddSingleton<IImageDescriptionService, WindowsImageDescriptionService>();
        services.AddSingleton<IImageForegroundExtractionService, WindowsImageForegroundExtractionService>();
        services.AddSingleton<IImageObjectEraseService, WindowsImageObjectEraseService>();
        services.AddSingleton<IVideoSuperResolutionService, WindowsVideoSuperResolutionService>();
        services.AddSingleton<IImageCanvasExporter, Win2DImageCanvasExporter>();
        services.AddSingleton<IImageCanvasPrinter, Win2DImageCanvasPrinter>();
        return services;
    }
}
