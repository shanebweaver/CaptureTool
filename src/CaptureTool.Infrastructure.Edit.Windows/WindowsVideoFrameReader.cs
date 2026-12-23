using CaptureTool.Application.Abstractions.Edit.Video.SaveVideoFrame;
using Windows.Graphics.Imaging;
using Windows.Media.Editing;
using Windows.Storage;
using Windows.Storage.Streams;

namespace CaptureTool.Infrastructure.Edit.Windows;

internal sealed class WindowsVideoFrameReader : IVideoFrameReader
{
    public async Task<IVideoFrame> ReadAsync(string videoPath, TimeSpan position, CancellationToken cancellationToken)
    {
        var file = await StorageFile.GetFileFromPathAsync(videoPath).AsTask(cancellationToken).ConfigureAwait(false);
        var clip = await MediaClip.CreateFromFileAsync(file).AsTask(cancellationToken).ConfigureAwait(false);
        var video = clip.GetVideoEncodingProperties();
        if (video.Width == 0 || video.Height == 0 || clip.OriginalDuration <= TimeSpan.Zero)
            throw new InvalidDataException("The video has no decodable frames.");

        // The player's end position is just beyond the last frame.
        var timestamp = TimeSpan.FromTicks(Math.Min(position.Ticks, clip.OriginalDuration.Ticks - 1));
        var composition = new MediaComposition();
        composition.Clips.Add(clip);
        using var image = await ReadThumbnailAsync().ConfigureAwait(false);
        var decoder = await BitmapDecoder.CreateAsync(image).AsTask(cancellationToken).ConfigureAwait(false);
        var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore)
            .AsTask(cancellationToken).ConfigureAwait(false);
        return new Frame(bitmap);

        async Task<IRandomAccessStream> ReadThumbnailAsync()
        {
            var rate = video.FrameRate;
            var frameTime = rate.Numerator > 0 && rate.Denominator > 0
                ? TimeSpan.FromSeconds((double)rate.Denominator / rate.Numerator)
                : TimeSpan.FromSeconds(1d / 30);
            var lastFrame = TimeSpan.FromTicks(Math.Max(0, clip.OriginalDuration.Ticks - frameTime.Ticks));
            try
            {
                return await ThumbnailAtAsync(timestamp).ConfigureAwait(false);
            }
            catch (ArgumentException) when (timestamp > lastFrame)
            {
                // A rendered trim can end between frames. MediaComposition can reject
                // the final tick even though the player reports this duration.
                cancellationToken.ThrowIfCancellationRequested();
                return await ThumbnailAtAsync(lastFrame).ConfigureAwait(false);
            }
        }

        async Task<IRandomAccessStream> ThumbnailAtAsync(TimeSpan time) =>
            await composition.GetThumbnailAsync(time, checked((int)video.Width), checked((int)video.Height),
                VideoFramePrecision.NearestFrame).AsTask(cancellationToken).ConfigureAwait(false);
    }

    private sealed class Frame(SoftwareBitmap bitmap) : IVideoFrame
    {
        public async Task<Stream> EncodeAsync(VideoFrameImageFormat format, CancellationToken cancellationToken)
        {
            var encoderId = format switch
            {
                VideoFrameImageFormat.Png => BitmapEncoder.PngEncoderId,
                VideoFrameImageFormat.Jpeg => BitmapEncoder.JpegEncoderId,
                _ => throw new ArgumentOutOfRangeException(nameof(format))
            };
            var image = new InMemoryRandomAccessStream();
            try
            {
                var encoder = await BitmapEncoder.CreateAsync(encoderId, image).AsTask(cancellationToken).ConfigureAwait(false);
                encoder.SetSoftwareBitmap(bitmap);
                await encoder.FlushAsync().AsTask(cancellationToken).ConfigureAwait(false);
                image.Seek(0);
                return image.AsStreamForRead();
            }
            catch
            {
                image.Dispose();
                throw;
            }
        }

        public void Dispose() => bitmap.Dispose();
    }
}
