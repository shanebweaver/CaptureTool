using CaptureTool.Application.Abstractions.Edit.Audio.SaveAudioFile;
using CaptureTool.Application.Abstractions.Localization;
using CaptureTool.Application.Abstractions.Windowing;
using CaptureTool.Domain.Capture;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.Common;
using Windows.Win32.UI.WindowsAndMessaging;
using static Windows.Win32.UI.Shell.FILEOPENDIALOGOPTIONS;
using static Windows.Win32.UI.WindowsAndMessaging.MESSAGEBOX_STYLE;

namespace CaptureTool.Infrastructure.Edit.Windows.Audio;

/// <summary>Collect a path without asking a storage provider to create or truncate a file.</summary>
internal sealed unsafe class WindowsAudioSavePicker(IWindowHandleProvider window, ILocalizationService strings) : IAudioSavePicker
{
    public AudioSaveTarget? Pick(AudioFileFormat sourceFormat, string? suggestedName)
    {
        var owner = new HWND(window.GetMainWindowHandle());
        FileSaveDialog.CreateInstance(out IFileSaveDialog* dialog).ThrowOnFailure();
        try
        {
            dialog->GetOptions(out var options);
            // Confirm the specific file version below, before any lengthy encoding.
            dialog->SetOptions((options & ~FOS_OVERWRITEPROMPT) | FOS_FORCEFILESYSTEM |
                FOS_PATHMUSTEXIST | FOS_STRICTFILETYPES | FOS_NOTESTFILECREATE | FOS_NOCHANGEDIR);
            fixed (char* wav = "WAV (*.wav)", mp3 = "MP3 (*.mp3)", wavePattern = "*.wav", mp3Pattern = "*.mp3")
            {
                COMDLG_FILTERSPEC* filters = stackalloc COMDLG_FILTERSPEC[2];
                filters[0] = new() { pszName = wav, pszSpec = wavePattern };
                filters[1] = new() { pszName = mp3, pszSpec = mp3Pattern };
                dialog->SetFileTypes(2, filters);
            }
            dialog->SetFileTypeIndex(sourceFormat == AudioFileFormat.Wav ? 1u : 2u);
            dialog->SetDefaultExtension(sourceFormat.GetExtension()[1..]);
            if (!string.IsNullOrWhiteSpace(suggestedName)) dialog->SetFileName(suggestedName);

            string music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
            if (music.Length > 0 && PInvoke.SHCreateItemFromParsingName(music, null, out IShellItem* folder).Succeeded)
            {
                try { dialog->SetDefaultFolder(folder); }
                finally { folder->Release(); }
            }
            while (true)
            {
                try { dialog->Show(owner); }
                catch (Exception ex) when (ex.HResult == unchecked((int)0x800704C7)) { return null; }

                dialog->GetFileTypeIndex(out uint selection);
                string path = GetPath(dialog);
                var format = selection switch
                {
                    1 => AudioFileFormat.Wav,
                    2 => AudioFileFormat.Mp3,
                    _ => throw new InvalidDataException("Unexpected audio file type.")
                };
                if (AudioFileFormats.FromExtension(Path.GetExtension(path)) != format)
                {
                    PInvoke.MessageBox(owner, strings.GetString("AudioExport_ExtensionMismatch"), "Capture Tool", MB_OK | MB_ICONWARNING);
                    continue;
                }
                var version = WindowsAudioExportService.VersionOf(path);
                if (version != null)
                {
                    string message = strings.GetString("AudioExport_Replace") + Environment.NewLine + path;
                    var answer = PInvoke.MessageBox(owner, message, "Capture Tool", MB_YESNO | MB_ICONWARNING | MB_DEFBUTTON2);
                    if (answer != MESSAGEBOX_RESULT.IDYES) continue;
                }
                return new(path, format, version);
            }
        }
        finally { dialog->Release(); }
    }

    private static string GetPath(IFileSaveDialog* dialog)
    {
        IShellItem* item = null;
        try
        {
            dialog->GetResult(&item);
            item->GetDisplayName(SIGDN.SIGDN_FILESYSPATH, out PWSTR path);
            try { return path.ToString(); }
            finally { PInvoke.CoTaskMemFree(path.Value); }
        }
        finally
        {
            if (item != null) item->Release();
        }
    }
}
