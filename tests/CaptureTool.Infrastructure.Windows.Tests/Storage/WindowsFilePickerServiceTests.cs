using CaptureTool.Application.Abstractions.Storage;
using CaptureTool.Infrastructure.Windows.Storage;

namespace CaptureTool.Infrastructure.Windows.Tests.Storage;

[TestClass]
public sealed class WindowsFilePickerServiceTests
{
    [TestMethod]
    [DataRow(FilePickerType.Audio)]
    [DataRow(FilePickerType.CaptureMedia)]
    public void OpenFilters_IncludeBothAudioFormats(FilePickerType picker)
    {
        var filters = WindowsFilePickerService.GetOpenFileExtensions(picker);
        CollectionAssert.IsSubsetOf(new[] { ".wav", ".mp3" }, filters);
        CollectionAssert.AllItemsAreUnique(filters);
    }
}
