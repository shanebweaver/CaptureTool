namespace CaptureTool.Application.Abstractions.Files;

public interface IFileSystem
{
    bool FileExists(string filePath);
    Stream OpenRead(string filePath);
    bool DirectoryExists(string folderPath);
    IEnumerable<string> EnumerateFiles(string folderPath, string searchPattern);
    IEnumerable<string> EnumerateFileSystemEntries(string folderPath);
    DateTime GetLastWriteTimeUtc(string filePath);
    void SetLastWriteTimeUtc(string filePath, DateTime lastWriteTimeUtc);
    void CreateDirectory(string folderPath);
    void CreateEmptyFile(string filePath);
    void CopyFile(string sourcePath, string destinationPath, bool overwrite);
    Task CopyFileAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken);
    void DeleteFile(string filePath);
    void DeleteDirectory(string folderPath, bool recursive);
    Task WriteAllTextAsync(string filePath, string contents, CancellationToken cancellationToken = default);
}
