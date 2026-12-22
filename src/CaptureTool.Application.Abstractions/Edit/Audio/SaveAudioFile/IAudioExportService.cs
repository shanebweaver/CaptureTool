using CaptureTool.Domain.Audio;
using CaptureTool.Domain.Capture;

namespace CaptureTool.Application.Abstractions.Edit.Audio.SaveAudioFile;

/// <summary>The file that the user agreed to replace. A null version permits creation only.</summary>
public readonly record struct AudioFileVersion(uint Volume, ulong FileId, ulong Length, long LastWriteTime);

public sealed record AudioSaveTarget(string FilePath, AudioFileFormat Format, AudioFileVersion? ConfirmedVersion = null);

public interface IAudioSavePicker
{
    AudioSaveTarget? Pick(AudioFileFormat sourceFormat, string? suggestedName);
}

public interface IAudioExportService
{
    Task ExportAsync(string workingPath, string? originalPath, AudioSaveTarget target,
        IProgress<int>? progress, CancellationToken cancellationToken, AudioTrimRange? trim = null);
}
