using CaptureTool.Application.Abstractions.Localization;
using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.TaskEnvironment;

namespace CaptureTool.Presentation.Notifications;

public sealed class OutputFailureNotifier(
    ITaskEnvironment taskEnvironment,
    ILocalizationService localization,
    IAppNotificationService notifications) : IOutputFailureNotifier
{
    public void Notify(OutputOperation operation) => taskEnvironment.TryExecute(() =>
    {
        string message = GetMessage(localization, operation);
        if (notifications.CurrentNotification?.Message == message) return;
        if (operation == OutputOperation.ClipboardPersistence) notifications.ShowInfo(message);
        else notifications.ShowError(message);
    });

    public static string GetMessage(ILocalizationService localization, OutputOperation operation)
    {
        string key = $"OutputFailure_{operation}";
        string translated = localization.GetString(key);
        if (!string.IsNullOrWhiteSpace(translated) && translated != key) return translated;
        return operation switch
        {
            OutputOperation.AutoSave => "Auto-save couldn't save to your chosen folder. Your capture is still available in the app. Save it to another folder, or change the auto-save folder in Settings.",
            OutputOperation.AutoCopy => "Your capture couldn't be copied to the clipboard. Open it in the editor and try Copy again.",
            OutputOperation.Save => "The save couldn't be completed. Your edits are still available. Try again or save to another folder.",
            OutputOperation.Copy => "The clipboard couldn't be updated. Keep the app open and try Copy again.",
            _ => "Copied, but Windows couldn't keep the clipboard content available after the app closes. Keep the app open to paste, or try Copy again."
        };
    }
}
