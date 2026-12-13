namespace ZurfurGui.Platform;

/// <summary>
/// Platform specific part of a worker.  It only moves bytes: Windows runs the request on a
/// dedicated thread in the same process, and the browser sends it to a web worker with its own
/// .NET runtime.  Serialization and dispatching are the same on every platform and live in
/// <see cref="Generated.ZuiWorkerRuntime"/> and <see cref="Workers.WorkerHost"/>.
/// </summary>
internal interface OsWorker
{
    /// <summary>
    /// Delivers a request to the worker and completes with its response.  The worker must pass
    /// the request to the worker's <see cref="Workers.WorkerHost.Dispatch"/> on the worker's own thread or
    /// runtime, and return the bytes it produces without looking at them (a failing method is
    /// reported inside those bytes).  If the worker itself fails (for example it was disposed)
    /// the task fails with a <see cref="Workers.WorkerException"/>.
    /// </summary>
    Task<byte[]> SendAsync(string id, byte[] request);

    /// <summary>
    /// Stops the worker.  Pending calls fail with a <see cref="Workers.WorkerException"/>.
    /// </summary>
    ValueTask DisposeAsync();
}
