namespace CaptureTool.Application.Abstractions.Storage;

public interface IOutputFileWriter
{
    /// <summary>Commits a complete output without truncating an existing file on write failure.
    /// Returns the actual path, including a storage-provider rename.</summary>
    Task<string> WriteAsync(string destinationPath, Stream contents, CancellationToken cancellationToken = default);
}
