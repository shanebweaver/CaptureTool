using CaptureTool.Domain.Audio;

namespace CaptureTool.Application.Abstractions.Edit.Audio.CopyAudioFile;

public sealed record CopyAudioFileRequest(string AudioPath, AudioTrimRange? Trim = null, IProgress<int>? Progress = null);
