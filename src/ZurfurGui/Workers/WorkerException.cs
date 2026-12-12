namespace ZurfurGui.Workers;

/// <summary>
/// Thrown from a worker call when the method running on the worker fails, or when the worker
/// itself fails (for example, it was disposed while the call was pending).
/// </summary>
public sealed class WorkerException : Exception
{
    /// <summary>
    /// Creates an exception from the message and the full type name of the exception that was
    /// thrown on the worker.  There is no inner exception because it can't cross to a web worker.
    /// </summary>
    public WorkerException(string message, string exceptionType)
        : base(message)
    {
        ExceptionType = exceptionType;
    }

    /// <summary>
    /// The full type name (<see cref="Type.FullName"/>) of the exception thrown on the worker, for
    /// example <c>System.InvalidOperationException</c>.  It is the name of this class when the
    /// worker itself failed (for example, it was disposed while the call was pending).
    /// </summary>
    public string ExceptionType { get; }
}
