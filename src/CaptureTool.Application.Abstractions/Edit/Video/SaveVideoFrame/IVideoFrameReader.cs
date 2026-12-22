namespace CaptureTool.Application.Abstractions.Edit.Video.SaveVideoFrame;

public interface IVideoFrameReader
{
    Task<IVideoFrame> ReadAsync(string videoPath, TimeSpan position, CancellationToken cancellationToken);
}

public interface IVideoFrame : IDisposable
{
    Task<Stream> EncodeAsync(VideoFrameImageFormat format, CancellationToken cancellationToken);
}

public enum VideoFrameImageFormat
{
    Png,
    Jpeg
}
