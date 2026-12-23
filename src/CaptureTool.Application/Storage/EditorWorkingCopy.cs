using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Storage;

namespace CaptureTool.Application.Storage;

internal static class EditorWorkingCopy
{
    public static async Task<bool> OpenAsync(
        IFileSystem files, IScratchArtifactStore scratch, string sourcePath, string owner,
        Func<string, Task<bool>> navigate, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string path = scratch.CreateLeasedArtifactPath(owner, Path.GetExtension(sourcePath));
        bool opened = false;
        try
        {
            await files.CopyFileAsync(sourcePath, path, token);
            token.ThrowIfCancellationRequested();
            opened = await navigate(path);
            return opened;
        }
        finally
        {
            // The editor takes ownership of the lease only after navigation succeeds.
            if (!opened) scratch.DeleteArtifact(path);
        }
    }
}
