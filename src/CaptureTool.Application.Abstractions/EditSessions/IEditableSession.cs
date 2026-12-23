namespace CaptureTool.Application.Abstractions.EditSessions;

public interface IEditableSession
{
    string EditSessionName { get; }
    bool HasUnsavedChanges { get; }
    /// <summary>Changes with the edit, even when the session was already dirty.</summary>
    int EditRevision { get; }
    Task<bool> SaveAsync(CancellationToken cancellationToken = default);
}
