namespace CaptureTool.Application.Abstractions.Outputs;

public enum OutputOperation
{
    AutoSave,
    AutoCopy,
    Save,
    Copy,
    ClipboardPersistence
}

public interface IOutputFailureNotifier
{
    void Notify(OutputOperation operation);
}
