using CaptureTool.Application.Abstractions.Files;

namespace CaptureTool.Infrastructure.Files;

public sealed class LocalFileSystem : IFileSystem
{
    public bool FileExists(string filePath) => File.Exists(filePath);

    public Stream OpenRead(string filePath) => File.OpenRead(filePath);

    public bool DirectoryExists(string folderPath) => Directory.Exists(folderPath);

    public IEnumerable<string> EnumerateFiles(string folderPath, string searchPattern) =>
        Directory.EnumerateFiles(folderPath, searchPattern);

    public IEnumerable<string> EnumerateFileSystemEntries(string folderPath) =>
        Directory.EnumerateFileSystemEntries(folderPath);

    public DateTime GetLastWriteTimeUtc(string filePath) => File.GetLastWriteTimeUtc(filePath);

    public void SetLastWriteTimeUtc(string filePath, DateTime lastWriteTimeUtc) =>
        File.SetLastWriteTimeUtc(filePath, lastWriteTimeUtc);

    public void CreateDirectory(string folderPath) => Directory.CreateDirectory(folderPath);

    public void CreateEmptyFile(string filePath)
    {
        using FileStream stream = new(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    }

    public void CopyFile(string sourcePath, string destinationPath, bool overwrite) =>
        File.Copy(sourcePath, destinationPath, overwrite);

    public Task CopyFileAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken) =>
        // Opening either stream can block on slow storage even when using async handles.
        Task.Run(async () =>
        {
            await using FileStream source = new(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            cancellationToken.ThrowIfCancellationRequested();
            await using FileStream destination = new(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous);
            await source.CopyToAsync(destination, cancellationToken);
        }, cancellationToken);

    public void DeleteFile(string filePath) => File.Delete(filePath);

    public void DeleteDirectory(string folderPath, bool recursive) =>
        Directory.Delete(folderPath, recursive);

    public Task WriteAllTextAsync(string filePath, string contents, CancellationToken cancellationToken = default) =>
        File.WriteAllTextAsync(filePath, contents, cancellationToken);
}
