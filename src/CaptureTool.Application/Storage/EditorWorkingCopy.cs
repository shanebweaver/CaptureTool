using CaptureTool.Application.Abstractions.EditSessions;
using CaptureTool.Application.Abstractions.Files;
using CaptureTool.Application.Abstractions.Storage;

namespace CaptureTool.Application.Storage;

internal sealed class EditorWorkingCopy(
    IFileSystem files, IScratchArtifactStore scratch,
    IActiveEditSessionService sessions, IEditSessionGuard guard)
{
    public async Task<bool> OpenAsync(string sourcePath, string owner,
        Func<string, Task<bool>> navigate, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var session = sessions.CurrentSession;
        int? revision = session?.EditRevision;
        string path = scratch.CreateLeasedArtifactPath(owner, Path.GetExtension(sourcePath));
        bool opened = false;
        try
        {
            await files.CopyFileAsync(sourcePath, path, token);
            token.ThrowIfCancellationRequested();
            // The navigation guard ran before the copy. The user can still edit while it runs.
            if (!ReferenceEquals(session, sessions.CurrentSession)) return false;
            if (session is { HasUnsavedChanges: true } && session.EditRevision != revision &&
                !await guard.CanLeaveCurrentSessionAsync(token)) return false;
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
