using CaptureTool.Presentation.ViewModels;

namespace CaptureTool.Presentation.Features.VideoEdit;

/// <summary>UI-thread ownership of the current render and its loading indicator.</summary>
public sealed class VideoTrimPreview : ViewModelBase
{
    private CancellationTokenSource? _current;
    public bool IsRendering => _current != null;

    public override void Dispose()
    {
        Cancel();
        base.Dispose();
    }

    public void Cancel()
    {
        if (_current is not { } pending) return;
        _current = null;
        RaisePropertyChanged(nameof(IsRendering));
        pending.Cancel();
    }

    public async Task RunAsync(Func<CancellationToken, Task> render)
    {
        Cancel();
        using var request = new CancellationTokenSource();
        _current = request;
        RaisePropertyChanged(nameof(IsRendering));
        try
        {
            await render(request.Token);
        }
        catch (Exception) when (request.IsCancellationRequested)
        {
            // A superseded renderer may fail after its replacement has started.
        }
        finally
        {
            if (_current == request)
            {
                _current = null;
                RaisePropertyChanged(nameof(IsRendering));
            }
        }
    }
}
