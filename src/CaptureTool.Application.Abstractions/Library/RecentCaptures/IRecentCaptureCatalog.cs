using CaptureTool.Domain.Capture;

namespace CaptureTool.Application.Abstractions.Library.RecentCaptures;

public interface IRecentCaptureCatalog
{
    IReadOnlyList<RecentCaptureCatalogEntry> GetEntries();

    void RecordCaptured(string filePath, CaptureFileType captureFileType);

    void RecordOpened(string filePath, CaptureFileType captureFileType);

    void ReplacePath(string oldFilePath, string newFilePath);

    /// <summary>Retargets a retained capture without restoring removed history or making it more recent.</summary>
    void UpdateAutoSavePath(string retainedPath, string savedPath);

    void Touch(string filePath);

    bool Remove(string filePath);

    int RemoveRange(IEnumerable<string> filePaths);

    void Clear();
}
