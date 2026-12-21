namespace CaptureTool.Domain.Capture;

public enum AudioFileFormat
{
    Wav,
    Mp3,
}

public static class AudioFileFormats
{
    public const string WavExtension = ".wav";
    public const string Mp3Extension = ".mp3";

    public static string GetExtension(this AudioFileFormat format) => format switch
    {
        AudioFileFormat.Wav => WavExtension,
        AudioFileFormat.Mp3 => Mp3Extension,
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unknown audio file format."),
    };

    // Unknown file extensions must stay unknown. Only the recording preference defaults to WAV.
    public static AudioFileFormat? FromExtension(string? extension)
    {
        if (string.Equals(extension, WavExtension, StringComparison.OrdinalIgnoreCase))
        {
            return AudioFileFormat.Wav;
        }

        return string.Equals(extension, Mp3Extension, StringComparison.OrdinalIgnoreCase)
            ? AudioFileFormat.Mp3
            : null;
    }
}
