using CaptureTool.Application.Abstractions.Outputs;
using CaptureTool.Application.Abstractions.TaskEnvironment;
using CaptureTool.Application.Abstractions.Telemetry;
using CaptureTool.Application.Abstractions.Windowing;

namespace CaptureTool.Infrastructure.Clipboard;

/// <summary>Publishes on the UI thread, with a bounded focus wait and contention retries.</summary>
public sealed class ClipboardPublisher(
    IMainWindowActivationService activation,
    ITaskEnvironment ui)
{
    private long _latestRequest;
    private static readonly int[] RetryDelays = [50, 150, 300];

    // Reserve before preparing content, so a slow old image cannot replace a newer copy.
    public long BeginRequest() => Interlocked.Increment(ref _latestRequest);

    public async Task PublishAsync(long request, Func<bool> publish, Action flush, Action<Exception> flushFailed)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        for (int attempt = 0; ; attempt++)
        {
            ThrowIfSuperseded(request);
            try
            {
                await activation.WaitUntilActivatedAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                ThrowIfSuperseded(request);
                throw new OutputOperationException(new(TelemetryFailureStages.ClipboardPublish, TelemetryFailureReasons.FocusUnavailable));
            }

            try
            {
                await OnUiAsync(() =>
                {
                    ThrowIfSuperseded(request);
                    if (timeout.IsCancellationRequested)
                        throw new OutputOperationException(new(TelemetryFailureStages.ClipboardPublish, TelemetryFailureReasons.FocusUnavailable));
                    if (!publish())
                        throw new OutputOperationException(new(TelemetryFailureStages.ClipboardPublish, TelemetryFailureReasons.ClipboardBusy));

                    // Publication succeeded. A persistence failure must not cause a second
                    // publication or deletion of a file that is now on the clipboard.
                    try { flush(); }
                    catch (Exception exception)
                    {
                        try { flushFailed(exception); }
                        catch { /* Reporting must not invalidate published content. */ }
                    }
                }, timeout.Token);
                return;
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                ThrowIfSuperseded(request);
                throw new OutputOperationException(new(TelemetryFailureStages.ClipboardPublish, TelemetryFailureReasons.FocusUnavailable));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                OutputFailure failure = OutputFailure.FromException(exception, TelemetryFailureStages.ClipboardPublish);
                if (attempt >= RetryDelays.Length || timeout.IsCancellationRequested ||
                    failure.Reason is not (TelemetryFailureReasons.ClipboardBusy or TelemetryFailureReasons.AccessDenied))
                    throw OutputOperationException.Wrap(exception, TelemetryFailureStages.ClipboardPublish);
            }

            await Task.Delay(RetryDelays[attempt]);
        }
    }

    private void ThrowIfSuperseded(long request)
    {
        if (request != Volatile.Read(ref _latestRequest))
            throw new OperationCanceledException("A newer clipboard request replaced this operation.");
    }

    private async Task OnUiAsync(Action action, CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int state = 0;
        using var registration = cancellationToken.Register(() =>
        {
            // A queued operation can be canceled, but once publishing starts we must
            // observe its real result. Otherwise callers may delete a published file.
            if (Interlocked.CompareExchange(ref state, 2, 0) == 0)
                completion.TrySetCanceled(cancellationToken);
        });
        if (!ui.TryExecute(() =>
        {
            if (Interlocked.CompareExchange(ref state, 1, 0) != 0) return;
            try { action(); completion.TrySetResult(); }
            catch (Exception exception) { completion.TrySetException(exception); }
        }))
            throw new OutputOperationException(new(TelemetryFailureStages.ClipboardPublish, TelemetryFailureReasons.FocusUnavailable));
        await completion.Task;
    }
}
