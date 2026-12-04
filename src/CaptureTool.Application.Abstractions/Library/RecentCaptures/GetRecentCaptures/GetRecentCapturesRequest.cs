using CaptureTool.Domain.Capture;

namespace CaptureTool.Application.Abstractions.Library.RecentCaptures.GetRecentCaptures;

public sealed record GetRecentCapturesRequest(
    int Skip = 0,
    int Take = 5,
    RecentCaptureSortOrder SortOrder = RecentCaptureSortOrder.RecentActivityDescending,
    CaptureFileType? MediaType = null);
