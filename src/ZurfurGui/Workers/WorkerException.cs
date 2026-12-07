namespace ZurfurGui.Workers;

/// <summary>
/// Thrown from a worker call when the method running on the worker fails, or when the worker
/// itself fails (for example, it was disposed while the call was pending).
/// </summary>
public sealed class WorkerException : Exception
{
    /// <summary>
    /// Creates an exception with the failure message and optional underlying exception.
    /// </summary>
    public WorkerException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
