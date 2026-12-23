namespace CaptureTool.Application.Edit.Video;

internal readonly record struct VideoTrimRange(TimeSpan Start, TimeSpan End)
{
    // Only two absent bounds mean the caller chose the whole file.
    public static VideoTrimRange? FromBounds(TimeSpan? start, TimeSpan? end)
    {
        if (start is null && end is null) return null;
        if (start is not { } from || end is not { } to || from < TimeSpan.Zero || to <= from)
            throw new InvalidDataException("The selected range is empty or invalid.");
        return new(from, to);
    }
}
