using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;

namespace CaptureTool.UiTests;

public sealed partial class ImageEditTextExtractionUiTests
{
    private static string SelectedFormat(ComboBox types) => types.Patterns.Value.IsSupported
        ? types.Patterns.Value.Pattern.Value.Value : types.Patterns.LegacyIAccessible.Pattern.Value.Value;

    private static void SelectAudioFormat(AutomationElement picker, UIA3Automation automation, int processId, string selected)
    {
        var factory = automation.ConditionFactory;
        var process = factory.ByProcessId(processId);
        var format = WaitForElement(picker, automation, "FileTypeControlHost", InteractionTimeout).AsComboBox();
        if (SelectedFormat(format) != selected)
        {
            format.Expand();
            var option = factory.ByName(selected).And(process);
            WaitFor(() => picker.FindFirstDescendant(option) ?? automation.GetDesktop().FindAllChildren(process)
                .Select(root => root.FindFirstDescendant(option)).FirstOrDefault(child => child != null),
                InteractionTimeout, "open file type options").Click();
            WaitFor(() => SelectedFormat(format) == selected ? format : null, InteractionTimeout, "selected output type");
        }
    }

    private static void VerifyAudioExport(Window window, UIA3Automation automation, int processId,
        AutomationElement timeline, string recording, bool mp3, bool cancel)
    {
        var save = WaitForElement(window, automation, "AudioEdit_Save", InteractionTimeout);
        string folder = Path.GetDirectoryName(recording)!;
        string target = Path.Combine(folder, "converted");
        string output = target + (mp3 ? ".wav" : ".mp3");
        var original = File.ReadAllBytes(recording);
        var factory = automation.ConditionFactory;
        var process = factory.ByProcessId(processId);
        var dialogCondition = factory.ByClassName("#32770").And(process).And(factory.ByControlType(ControlType.Window));

        AutomationElement Dialog() => WaitFor(() => window.FindFirstDescendant(dialogCondition)
            ?? automation.GetDesktop().FindFirstChild(dialogCondition), InteractionTimeout, "audio save dialog");

        AutomationElement Button(AutomationElement root, string id) => WaitFor(() =>
            root.FindFirstDescendant(factory.ByAutomationId(id).And(factory.ByControlType(ControlType.Button))),
            InteractionTimeout, "dialog button " + id);

        AutomationElement OpenDialog()
        {
            save.Click();
            var picker = Dialog();
            var types = WaitForElement(picker, automation, "FileTypeControlHost", InteractionTimeout).AsComboBox();
            Assert.AreEqual(mp3 ? "MP3 (*.mp3)" : "WAV (*.wav)", SelectedFormat(types));
            return picker;
        }

        void ChooseDestination(AutomationElement picker)
        {
            SelectAudioFormat(picker, automation, processId, mp3 ? "WAV (*.wav)" : "MP3 (*.mp3)");
            var name = WaitForElement(picker, automation, "1001", InteractionTimeout).AsTextBox();
            name.Focus();
            name.Text = target;
            Assert.AreEqual(target, name.Text);
            Button(picker, "1").Patterns.Invoke.Pattern.Invoke();
        }

        bool replacing = mp3 || cancel;
        if (replacing) File.WriteAllText(output, "keep until confirmed");
        ChooseDestination(OpenDialog());
        if (replacing)
        {
            // Declining must return to the picker without touching the existing file.
            var prompt = Dialog();
            WaitForElementByName(prompt, automation, "Replace this file?" + Environment.NewLine + output, InteractionTimeout);
            Button(prompt, "7").Patterns.Invoke.Pattern.Invoke();
            var retry = Dialog();
            WaitForElement(retry, automation, "FileTypeControlHost", InteractionTimeout);
            Assert.AreEqual("keep until confirmed", File.ReadAllText(output));
            ChooseDestination(retry);
            Button(Dialog(), "6").Patterns.Invoke.Pattern.Invoke();
        }

        if (cancel)
        {
            var progress = WaitForElement(window, automation, "AudioExport_Progress", InteractionTimeout);
            WaitFor(() => progress.Patterns.RangeValue.Pattern.Value.Value > 0 ? progress : null, InteractionTimeout, "conversion progress");
            Assert.IsFalse(save.IsEnabled);
            WaitForElement(window, automation, "AudioExport_Cancel", InteractionTimeout).Patterns.Invoke.Pattern.Invoke();
            WaitFor(() => save.IsEnabled ? save : null, InteractionTimeout, "cancelled conversion");
            Assert.AreEqual("keep until confirmed", File.ReadAllText(output));
        }
        else
        {
            WaitFor(() => File.Exists(output) && save.IsEnabled ? save : null, InteractionTimeout, "completed audio conversion");
            var converted = File.ReadAllBytes(output);
            if (mp3) Assert.IsTrue(converted.AsSpan().StartsWith("RIFF"u8));
            else Assert.AreEqual(0xff, (int)converted[0]);
        }

        Button(OpenDialog(), "2").Patterns.Invoke.Pattern.Invoke();
        WaitFor(() => save.IsEnabled && timeline.IsEnabled ? save : null, InteractionTimeout, "dismissed save dialog");
        CollectionAssert.AreEqual(original, File.ReadAllBytes(recording));
        Assert.IsEmpty(Directory.GetFiles(folder, ".CaptureTool-*"));
    }
}
