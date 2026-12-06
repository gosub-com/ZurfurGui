namespace ZurfurGui.Platform;

/// <summary>
/// Platform independent worker.  Windows runs it on a dedicated thread in the same process, and
/// the browser runs it in a separate web worker with its own .NET runtime.
/// </summary>
internal interface OsWorker
{
    /// <summary>
    /// Runs a worker method and returns its result.  Platforms that run in-process call
    /// <paramref name="local"/> on the worker's thread and ignore the codec.  Platforms that run
    /// in a separate runtime send the id and the bytes written by <paramref name="encode"/>, and
    /// use <paramref name="decode"/> to read the response.
    /// </summary>
    Task<T> CallAsync<T>(string id, Func<Task<T>> local, Action<BinaryWriter> encode,
        Func<BinaryReader, T> decode);

    /// <summary>
    /// Stops the worker.  Pending calls fail with a <see cref="Workers.WorkerException"/>.
    /// </summary>
    ValueTask DisposeAsync();
}
