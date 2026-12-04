using CaptureTool.Application.Abstractions.Capture.Assets;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Library.RecentCaptures;
using CaptureTool.Application.Abstractions.Library.RecentCaptures.GetRecentCaptures;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Application.UseCases;
using System.Security.Cryptography;

namespace CaptureTool.Application.Library.RecentCaptures.GetRecentCaptures;

internal sealed class GetRecentCapturesUseCase : IGetRecentCapturesUseCase
{
    private const string ActivityId = "GetRecentCaptures";

    private readonly IUseCaseExecutor _useCaseExecutor;
    private readonly IRecentCaptureCatalog _recentCaptureCatalog;
    private readonly IFileSystem _fileSystem;
    private readonly ICaptureAssetCatalog? _assets;

    public GetRecentCapturesUseCase(
        IRecentCaptureCatalog recentCaptureCatalog,
        IFileSystem fileSystem,
        IUseCaseExecutor useCaseExecutor, ICaptureAssetCatalog? assets = null)
    {
        _useCaseExecutor = useCaseExecutor;
        _recentCaptureCatalog = recentCaptureCatalog;
        _fileSystem = fileSystem;
        _assets = assets;
    }

    public bool CanExecute(GetRecentCapturesRequest request)
    {
        return request.Skip >= 0 && request.Take > 0;
    }

    public Task<UseCaseResponse<GetRecentCapturesResponse>> ExecuteAsync(GetRecentCapturesRequest request, CancellationToken cancellationToken = default)
    {
        return _useCaseExecutor.ExecuteAsync(
            activityId: ActivityId,
            useCase: async _ =>
            {
                int skip = Math.Max(0, request.Skip);
                int take = request.Take <= 0 ? 5 : request.Take;

                var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var capturedDates = new Dictionary<string, DateTimeOffset?>(StringComparer.OrdinalIgnoreCase);
                if (_assets != null)
                {
                    try
                    {
                        var assets = await _assets.ReadAllAsync(cancellationToken);
                        foreach (var group in assets.SelectMany(asset => new[] { asset.SourcePath, asset.PreferredPath }
                            .Where(path => path != null).Distinct(StringComparer.OrdinalIgnoreCase).Select(path => (Path: path!, Asset: asset)))
                            .GroupBy(item => item.Path, StringComparer.OrdinalIgnoreCase))
                        {
                            if (group.Count() == 1)
                            {
                                var asset = group.First().Asset;
                                capturedDates[group.Key] = asset.CapturedAt;
                                if (asset.Name is { } name)
                                {
                                    names[group.Key] = name.Text;
                                }
                            }
                        }
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CryptographicException) { }
                }
                // Resolve any interrupted rename before pruning old history paths.
                IReadOnlyList<RecentCaptureCatalogEntry> catalogEntries = _recentCaptureCatalog.GetEntries();
                string[] missingFilePaths = catalogEntries
                    .Where(entry => !_fileSystem.FileExists(entry.FilePath))
                    .Select(entry => entry.FilePath)
                    .ToArray();
                if (missingFilePaths.Length > 0)
                {
                    _recentCaptureCatalog.RemoveRange(missingFilePaths);
                }

                var matchingEntries = catalogEntries
                    .Where(entry => _fileSystem.FileExists(entry.FilePath))
                    .Where(entry => request.MediaType is null || entry.CaptureFileType == request.MediaType);
                // Unknown capture dates stay last in either direction; activity is not a capture date.
                var orderedEntries = request.SortOrder switch
                {
                    RecentCaptureSortOrder.DateCapturedAscending => matchingEntries
                        .OrderBy(entry => capturedDates.GetValueOrDefault(entry.FilePath) is null)
                        .ThenBy(entry => capturedDates.GetValueOrDefault(entry.FilePath))
                        .ThenByDescending(entry => entry.LastActivityUtc),
                    RecentCaptureSortOrder.DateCapturedDescending => matchingEntries
                        .OrderBy(entry => capturedDates.GetValueOrDefault(entry.FilePath) is null)
                        .ThenByDescending(entry => capturedDates.GetValueOrDefault(entry.FilePath))
                        .ThenByDescending(entry => entry.LastActivityUtc),
                    RecentCaptureSortOrder.FileNameAscending => matchingEntries
                        .OrderBy(entry => Path.GetFileName(entry.FilePath), StringComparer.CurrentCultureIgnoreCase),
                    RecentCaptureSortOrder.FileNameDescending => matchingEntries
                        .OrderByDescending(entry => Path.GetFileName(entry.FilePath), StringComparer.CurrentCultureIgnoreCase),
                    _ => matchingEntries.OrderByDescending(entry => entry.LastActivityUtc),
                };
                IReadOnlyList<RecentCapture> requestedCaptures = orderedEntries
                    .ThenBy(entry => entry.FilePath, StringComparer.OrdinalIgnoreCase)
                    .Skip(skip)
                    .Take(take + 1)
                    .Select(entry => new RecentCapture(
                        entry.FilePath,
                        names.GetValueOrDefault(entry.FilePath) ?? Path.GetFileName(entry.FilePath),
                        entry.CaptureFileType))
                    .ToArray();

                IReadOnlyList<RecentCapture> recentCaptures = requestedCaptures
                    .Take(take)
                    .ToArray();

                return new GetRecentCapturesResponse(recentCaptures, requestedCaptures.Count > take);
            },
            cancellationToken: cancellationToken);
    }
}
