using CaptureTool.Application.Abstractions.Audio;
using CaptureTool.Domain.Audio;
using CaptureTool.Domain.Capture;
using CaptureTool.Infrastructure.Audio;

namespace CaptureTool.Infrastructure.Edit.Windows.Audio;

internal sealed class WindowsAudioWaveformSource : IAudioWaveformSource
{
    private readonly WaveFileWaveformSource _wave = new();

    public Task<AudioWaveformEnvelope> PrepareAsync(string audioPath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(audioPath);
        return AudioFileFormats.FromExtension(Path.GetExtension(audioPath)) switch
        {
            AudioFileFormat.Wav => _wave.PrepareAsync(audioPath, cancellationToken),
            AudioFileFormat.Mp3 => Task.Run(() => Mp3WaveformReader.Read(Path.GetFullPath(audioPath), cancellationToken), cancellationToken),
            _ => throw new NotSupportedException("The audio file format is unsupported.")
        };
    }
}
