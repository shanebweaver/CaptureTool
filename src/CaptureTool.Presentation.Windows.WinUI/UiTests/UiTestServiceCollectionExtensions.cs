using CaptureTool.Application.Abstractions.Analysis;
using CaptureTool.Application.Abstractions.Edit.Image.Rendering;
using CaptureTool.Application.Abstractions.Edit.Image.TextExtraction;
using CaptureTool.Application.Abstractions.Localization;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.Themes;
using CaptureTool.Application.Analysis;
using CaptureTool.Domain.Analysis;
using CaptureTool.Domain.Analysis.Payloads;
using CaptureTool.FeatureManagement;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CaptureTool.Presentation.Windows.WinUI.UiTests;

internal static class UiTestServiceCollectionExtensions
{
    public static IServiceCollection AddUiTestServices(
        this IServiceCollection services,
        UiTestLaunchOptions options)
    {
        services.AddSingleton(options);
        // Screenshot runs reuse isolation and process-local appearance, but retain
        // the real renderer, editing services, AI availability, and feature flags.
        services.AddSingleton<ILocalizationService, UiTestLocalizationService>();
        services.AddSingleton<IStorageService, UiTestStorageService>();
        services.AddSingleton<IThemeService, UiTestThemeService>();
        services.AddSingleton<ILogService, UiTestFileLogService>();
        if (UiTestLaunchOptions.ScreenshotMode) return services;

        if (UiTestLaunchOptions.LiveAudioFixture is not null)
            services.AddSingleton<CaptureKit.Abstractions.IAudioCaptureService, UiTestAudioCaptureService>();

        if (UiTestLaunchOptions.MediaTabs)
            services.AddSingleton<IFeatureManager, UiTestMediaTabsFeatureManager>();
        services.AddSingleton<IImageCanvasExporter, UiTestImageCanvasExporter>();
        services.AddSingleton<ITextExtractionFeatureAvailability, UiTestTextExtractionFeatureAvailability>();
        services.AddSingleton<ITextExtractionService, UiTestTextExtractionService>();
        services.RemoveAll<IMediaAnalyzer>();
        services.RemoveAll<IMetadataProcessor>();
        services.AddSingleton<IMetadataProcessor, StructuredFactsProcessor>();
        foreach (var model in MetadataEnrichmentConfiguration.SemanticModels)
            services.AddSingleton<IMetadataProcessor>(new UiTestMetadataProcessor(model.Descriptor));
        var metadataIds = MetadataEnrichmentConfiguration.Steps.Append(MetadataEnrichmentConfiguration.AltTextStep).SelectMany(step => step.Candidates).ToHashSet(StringComparer.Ordinal);
        foreach (var group in CaptureAnalysisConfiguration.CreateDefault().Plans
            .SelectMany(plan => plan.Steps.SelectMany(step => step.Candidates.Select(id => new { Id = id, step.Capability, plan.MediaKind })))
            .Where(candidate => !metadataIds.Contains(candidate.Id))
            .GroupBy(candidate => candidate.Id))
            services.AddSingleton<IMediaAnalyzer>(sp => new UiTestMediaAnalyzer(new(group.Key, group.First().Capability,
                group.Select(candidate => candidate.MediaKind).Distinct().ToArray()), sp.GetRequiredService<ILogService>()));

        return services;
    }

    private sealed class UiTestMediaTabsFeatureManager : IFeatureManager
    {
        public bool IsEnabled(FeatureFlag featureFlag) =>
            featureFlag == AppFeatures.Feature_CaptureDetails_ImageTextTab ||
            featureFlag == AppFeatures.Feature_CaptureDetails_VideoTextTab ||
            featureFlag == AppFeatures.Feature_CaptureDetails_VideoSpeechTab ||
            featureFlag == AppFeatures.Feature_CaptureDetails_AudioSpeechTab ||
            new MicrosoftFeatureManager().IsEnabled(featureFlag);
    }

    private sealed class UiTestMetadataProcessor(MetadataProcessorDescriptor descriptor) : IMetadataProcessor
    {
        public MetadataProcessorDescriptor Descriptor => descriptor;
        public ValueTask<AnalyzerAvailability> GetAvailabilityAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(UiTestLaunchOptions.AiProfile is "none" or "legacy-ocr"
                ? AnalyzerAvailability.Unsupported : AnalyzerAvailability.Ready);
        public async Task<AnalyzerOutcome> ProcessAsync(MetadataProcessorInput input, CancellationToken cancellationToken)
        {
            if (!UiTestLaunchOptions.DetailsFixture || input.Entries.Count == 0)
                return AnalyzerOutcome.Unsuccessful(AnalyzerOutcomeKind.Unsupported, "ui-test-provider");
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            MetadataTextEntry entry = input.Entries[0];
            AnalysisEvidence[] evidence = [new(entry.ResultId, entry.EntryIndex, 0, entry.Text.Length)];
            AnalysisPayload payload = descriptor.Capability == AnalysisCapability.CaptureSynopsis
                ? new CaptureSynopsisMetadata(
                    (SuggestedText[])[new("Invoice INV-2048 totals USD 125.00 and is due on 2026-10-15.", evidence)], input.Coverage)
                : descriptor.Capability == AnalysisCapability.CaptureName
                ? new CaptureNameMetadata(new("Contoso invoice", evidence), input.Coverage)
                : descriptor.Capability == AnalysisCapability.ImageAltText
                ? new ImageAltTextMetadata(new("Invoice INV-2048 from Contoso showing a total of USD 125.00, due October 15, 2026.", evidence), input.Coverage)
                : new CaptureClassificationMetadata(CaptureCategory.Document, evidence, (SuggestedText[])[new("invoice", evidence)], input.Coverage);
            return AnalyzerOutcome.Success(payload, new(descriptor.Id, "ui-test", "fixture", "1"));
        }
    }
}
