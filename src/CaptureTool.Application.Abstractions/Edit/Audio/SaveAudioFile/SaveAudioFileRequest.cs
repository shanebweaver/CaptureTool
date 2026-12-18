namespace CaptureTool.Application.Abstractions.Edit.Audio.SaveAudioFile;

public sealed record SaveAudioFileRequest(string AudioFilePath, string? SourcePath = null, IProgress<int>? Progress = null);
