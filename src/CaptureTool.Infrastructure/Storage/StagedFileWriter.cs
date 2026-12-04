using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.Telemetry;

namespace CaptureTool.Infrastructure.Storage;

/// <summary>Finishes rendering before opening the user's destination for a transactional update.</summary>
public sealed class StagedFileWriter(IScratchArtifactStore scratch, IOutputFileWriter writer)
{
    public async Task WriteAsync(string destinationPath, Func<string, CancellationToken, Task> render, CancellationToken cancellationToken)
    {
        string path = scratch.CreateLeasedArtifactPath("video-export", ".mp4");
        string stage = TelemetryFailureStages.Render;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await render(path, cancellationToken);
            stage = TelemetryFailureStages.Write;
            using FileStream contents = File.OpenRead(path);
            await writer.WriteAsync(destinationPath, contents, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw OutputOperationException.Wrap(exception, stage);
        }
        finally
        {
            // Cleanup cannot change a successful save into a failure or hide its cause.
            try { scratch.DeleteArtifact(path); }
            catch { }
        }
    }
}
