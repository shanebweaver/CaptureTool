using CaptureTool.Domain.Audio;

namespace CaptureTool.Application.Abstractions.Edit.Audio.SaveAudioFile;

public sealed record SaveAudioFileRequest(string AudioFilePath, string? SourcePath = null,
    IProgress<int>? Progress = null, AudioTrimRange? Trim = null);
