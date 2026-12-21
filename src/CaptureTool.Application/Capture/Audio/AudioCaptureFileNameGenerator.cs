using CaptureTool.Application.Abstractions.Time;
using CaptureTool.Domain.Capture;

namespace CaptureTool.Application.Capture.Audio;

internal sealed class AudioCaptureFileNameGenerator
{
    private readonly IClock _clock;

    public AudioCaptureFileNameGenerator(IClock clock)
    {
        _clock = clock;
    }

    public string GetNewCaptureFileName(AudioFileFormat format)
        => CaptureFileNameFormatter.Create(_clock.Now, format.GetExtension().TrimStart('.'));
}
