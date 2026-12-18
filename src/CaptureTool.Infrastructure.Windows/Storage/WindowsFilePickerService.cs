using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Application.Abstractions.Windowing;
using CaptureTool.Domain.Capture;
using CaptureTool.Domain.FileSystem;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace CaptureTool.Infrastructure.Windows.Storage;

public sealed partial class WindowsFilePickerService : IFilePickerService
{
    private readonly IWindowHandleProvider _windowHandleProvider;

    public WindowsFilePickerService(IWindowHandleProvider windowHandleProvider)
    {
        _windowHandleProvider = windowHandleProvider;
    }

    public async Task<IFolder?> PickFolderAsync(UserFolder userFolder)
    {
        PickerLocationId locationId = GetPickerLocationIdForUserFolder(userFolder);

        var picker = new FolderPicker
        {
            ViewMode = PickerViewMode.Thumbnail,
            SuggestedStartLocation = locationId,
        };
        picker.FileTypeFilter.Add("*");

        nint hwnd = _windowHandleProvider.GetMainWindowHandle();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

        StorageFolder folder = await picker.PickSingleFolderAsync();
        if (folder is null)
        {
            return null;
        }

        return new WindowsFolder(folder.Path);
    }

    public async Task<FileReference?> PickFileAsync(FilePickerType fileType, UserFolder userFolder)
    {
        PickerLocationId locationId = GetPickerLocationIdForUserFolder(userFolder);

        var filePicker = new FileOpenPicker
        {
            ViewMode = PickerViewMode.Thumbnail,
            SuggestedStartLocation = locationId
        };

        switch (fileType)
        {
            case FilePickerType.Image:
                filePicker.FileTypeFilter.Add(".png");
                filePicker.FileTypeFilter.Add(".jpg");
                filePicker.FileTypeFilter.Add(".jpeg");
                filePicker.FileTypeFilter.Add(".bmp");
                //filePicker.FileTypeFilter.Add(".gif");
                break;

            case FilePickerType.Audio:
                filePicker.FileTypeFilter.Add(".wav");
                break;

            case FilePickerType.Video:
                filePicker.FileTypeFilter.Add(".mp4");
                filePicker.FileTypeFilter.Add(".avi");
                filePicker.FileTypeFilter.Add(".mov");
                break;

            case FilePickerType.CaptureMedia:
                filePicker.FileTypeFilter.Add(".png");
                filePicker.FileTypeFilter.Add(".jpg");
                filePicker.FileTypeFilter.Add(".jpeg");
                filePicker.FileTypeFilter.Add(".bmp");
                filePicker.FileTypeFilter.Add(".wav");
                filePicker.FileTypeFilter.Add(".mp4");
                filePicker.FileTypeFilter.Add(".avi");
                filePicker.FileTypeFilter.Add(".mov");
                filePicker.FileTypeFilter.Add(".wmv");
                break;

            default:
                throw new InvalidOperationException("Unexpected file type value.");
        }

        nint hwnd = _windowHandleProvider.GetMainWindowHandle();
        WinRT.Interop.InitializeWithWindow.Initialize(filePicker, hwnd);

        StorageFile file = await filePicker.PickSingleFileAsync();
        if (file is null)
        {
            return null;
        }

        return new FileReference(file.Path);
    }

    public async Task<FileReference?> PickSaveFileAsync(FilePickerType fileType, UserFolder userFolder, string? suggestedName = null)
    {
        var filePicker = new FileSavePicker
        {
            SuggestedStartLocation = GetPickerLocationIdForUserFolder(userFolder)
        };

        switch (fileType)
        {
            case FilePickerType.Image:
                unsafe
                {
#pragma warning disable IDE0028 // Simplify collection initialization
                    filePicker.FileTypeChoices.Add("PNG", new List<string>() { ".png" });
                    filePicker.FileTypeChoices.Add("JPG", new List<string>() { ".jpg" });
#pragma warning restore IDE0028 // Simplify collection initialization
                }
                break;

            case FilePickerType.Video:
                unsafe
                {
#pragma warning disable IDE0028 // Simplify collection initialization
                    filePicker.FileTypeChoices.Add("MP4", new List<string>() { ".mp4" });
#pragma warning restore IDE0028 // Simplify collection initialization
                }
                break;

            case FilePickerType.Audio:
            case FilePickerType.Mp3:
                unsafe
                {
                    bool mp3 = fileType == FilePickerType.Mp3;
                    string extension = mp3 ? AudioFileFormats.Mp3Extension : AudioFileFormats.WavExtension;
#pragma warning disable IDE0028 // Simplify collection initialization
                    filePicker.FileTypeChoices.Add(mp3 ? "MP3" : "WAV", new List<string>() { extension });
#pragma warning restore IDE0028 // Simplify collection initialization
                }
                break;

            case FilePickerType.CaptureMedia:
                throw new InvalidOperationException("Capture media picker type is only supported for opening files.");

            case FilePickerType.Text:
                unsafe
                {
#pragma warning disable IDE0028 // Simplify collection initialization
                    filePicker.FileTypeChoices.Add("Text", new List<string>() { ".txt" });
#pragma warning restore IDE0028 // Simplify collection initialization
                }
                filePicker.SuggestedFileName = "CaptureToolLogs";
                break;

            default:
                throw new InvalidOperationException("Unexpected file type value.");
        }

        nint hwnd = _windowHandleProvider.GetMainWindowHandle();
        WinRT.Interop.InitializeWithWindow.Initialize(filePicker, hwnd);

        if (!string.IsNullOrWhiteSpace(suggestedName)) filePicker.SuggestedFileName = suggestedName;
        StorageFile file = await filePicker.PickSaveFileAsync();
        if (file is null)
        {
            return null;
        }

        return new FileReference(file.Path);
    }

    private static PickerLocationId GetPickerLocationIdForUserFolder(UserFolder userFolder)
    {
        PickerLocationId locationId = userFolder switch
        {
            UserFolder.Pictures => PickerLocationId.PicturesLibrary,
            UserFolder.Music => PickerLocationId.MusicLibrary,
            UserFolder.Videos => PickerLocationId.VideosLibrary,
            UserFolder.Documents => PickerLocationId.DocumentsLibrary,
            _ => throw new InvalidOperationException("Unexpected user folder value."),
        };

        return locationId;
    }

}
