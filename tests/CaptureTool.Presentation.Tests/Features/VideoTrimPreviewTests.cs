using CaptureTool.Presentation.Features.VideoEdit;
using FluentAssertions;

namespace CaptureTool.Presentation.Tests.Features;

[TestClass]
public sealed class VideoTrimPreviewTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task CancelClearsLoadingImmediatelyAndLateCompletionCannotHideANewerPreview(bool fail)
    {
        using var preview = new VideoTrimPreview();
        var old = new TaskCompletionSource();
        var latest = new TaskCompletionSource();
        CancellationToken oldToken = default;
        var first = preview.RunAsync(token => { oldToken = token; return old.Task; });
        preview.IsRendering.Should().BeTrue();
        preview.Cancel();
        oldToken.IsCancellationRequested.Should().BeTrue();
        preview.IsRendering.Should().BeFalse();
        var second = preview.RunAsync(_ => latest.Task);
        if (fail) old.SetException(new IOException());
        else old.SetResult();
        await first;
        preview.IsRendering.Should().BeTrue();
        latest.SetResult();
        await second;
        preview.IsRendering.Should().BeFalse();
    }
}
