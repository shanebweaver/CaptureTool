namespace CaptureTool.Application.Abstractions.Outputs;

public sealed class OutputOperationException : IOException
{
    public OutputFailure Failure { get; }

    public OutputOperationException(OutputFailure failure, Exception? innerException = null)
        : base($"Output operation failed: {failure.Stage} ({failure.Reason}).", innerException)
    {
        Failure = failure;
        if (innerException is not null) HResult = innerException.HResult;
    }

    public static OutputOperationException Wrap(Exception exception, string stage) =>
        exception as OutputOperationException ?? new(OutputFailure.FromException(exception, stage), exception);
}
