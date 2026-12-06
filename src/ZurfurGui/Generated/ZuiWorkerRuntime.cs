using ZurfurGui.Workers;

namespace ZurfurGui.Generated;

/// <summary>
/// The entry points called by code emitted by the ZUI source generator for worker methods.  The
/// generated code is compiled into the application's assembly, so these must be public, but
/// application code should never call them.
/// </summary>
[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
public static class ZuiWorkerRuntime
{
    static readonly Dictionary<string, Func<byte[], Task<byte[]>>> s_handlers = new();

    /// <summary>
    /// Calls a worker method that returns a value.  <paramref name="local"/> runs the method
    /// directly (used when the worker shares this process) and <paramref name="encode"/> writes
    /// the arguments (used when the worker is a separate runtime).  When the token is cancelled the
    /// caller stops waiting and gets an <see cref="OperationCanceledException"/>, but the worker
    /// keeps running the method and its result is ignored.
    /// </summary>
    public static async Task<T> Call<T>(Worker worker, string id, Func<Task<T>> local,
        Action<BinaryWriter> encode, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var task = worker.Os.CallAsync(id, local, encode, r => WorkerCodec.Read<T>(r));
        return await task.WaitAsync(cancellationToken);
    }

    /// <summary>
    /// Calls a worker method that doesn't return a value.  See <see cref="Call{T}"/>.
    /// </summary>
    public static async Task CallVoid(Worker worker, string id, Func<Task> local,
        Action<BinaryWriter> encode, CancellationToken cancellationToken)
    {
        await Call(worker, id, async () => { await local(); return true; }, encode,
            cancellationToken);
    }

    /// <summary>
    /// Writes one argument.  Called from generated code that encodes a request.
    /// </summary>
    public static void Write<T>(BinaryWriter writer, T value)
        => WorkerCodec.Write(writer, value);

    /// <summary>
    /// Reads one argument.  Called from generated code that decodes a request.
    /// </summary>
    public static T Read<T>(BinaryReader reader)
        => WorkerCodec.Read<T>(reader);

    /// <summary>
    /// Registers the handler for a worker method that returns a value.  The handler reads the
    /// arguments and returns the task that runs the method.  Called from the generated
    /// InitializeWorkers function, which only runs inside a browser web worker.
    /// </summary>
    public static void Register<T>(string id, Func<BinaryReader, Task<T>> handler)
    {
        s_handlers[id] = async bytes =>
        {
            using var reader = new BinaryReader(new MemoryStream(bytes));
            var result = await handler(reader);
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            WorkerCodec.Write(writer, result);
            writer.Flush();
            return stream.ToArray();
        };
    }

    /// <summary>
    /// Registers the handler for a worker method that doesn't return a value.
    /// </summary>
    public static void RegisterVoid(string id, Func<BinaryReader, Task> handler)
    {
        s_handlers[id] = async bytes =>
        {
            using var reader = new BinaryReader(new MemoryStream(bytes));
            await handler(reader);
            return new byte[] { 1 };  // Matches the bool that CallVoid reads
        };
    }

    /// <summary>
    /// Runs the registered handler for a request that arrived at a browser web worker.
    /// </summary>
    internal static Task<byte[]> Dispatch(string id, byte[] args)
    {
        if (!s_handlers.TryGetValue(id, out var handler))
            throw new InvalidOperationException($"Worker method '{id}' is not registered");
        return handler(args);
    }
}
