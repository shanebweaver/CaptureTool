namespace CaptureTool.Application.Abstractions.Media;

public interface IVideoFileTrimmer
{
    Task RenderMp4Async(string sourcePath, string destinationPath, CancellationToken cancellationToken = default);

    Task TrimAsync(
        string sourcePath,
        string destinationPath,
        TimeSpan trimStart,
        TimeSpan trimEnd,
        CancellationToken cancellationToken = default);
}
