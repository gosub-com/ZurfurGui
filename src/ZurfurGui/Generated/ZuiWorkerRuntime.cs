using ZurfurGui.Workers;

namespace ZurfurGui.Generated;

/// <summary>
/// The entry points called by code emitted by the ZUI source generator for worker methods.  The
/// generated code is compiled into the application's assembly, so these must be public, but
/// application code should never call them.  The work is done by <see cref="WorkerHost"/>.
/// </summary>
[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
public static class ZuiWorkerRuntime
{
    /// <summary>
    /// Calls a worker method that returns a value.  <paramref name="encode"/> writes the
    /// arguments.  When the token is cancelled the caller stops waiting and gets an
    /// <see cref="OperationCanceledException"/>, but the worker keeps running the method and its
    /// result is ignored.
    /// </summary>
    public static async Task<T> Call<T>(Worker worker, string id, Action<BinaryWriter> encode,
        CancellationToken cancellationToken)
    {
        var response = await Send(worker, id, encode, cancellationToken);
        using var reader = WorkerHost.OpenResponse(response);
        return WorkerCodec.Read<T>(reader);
    }

    /// <summary>
    /// Calls a worker method that doesn't return a value.  See <see cref="Call{T}"/>.
    /// </summary>
    public static async Task CallVoid(Worker worker, string id, Action<BinaryWriter> encode,
        CancellationToken cancellationToken)
    {
        var response = await Send(worker, id, encode, cancellationToken);
        WorkerHost.OpenResponse(response).Dispose();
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
    /// Registers a worker method that returns a value.  The handler reads the arguments and
    /// returns the task that runs the method.  Called from the module initializer generated into
    /// each assembly that has worker methods.
    /// </summary>
    public static void Register<T>(string id, Func<BinaryReader, Task<T>> handler)
    {
        WorkerHost.Register(id, async (reader, writer) =>
            WorkerCodec.Write(writer, await handler(reader)));
    }

    /// <summary>
    /// Registers a worker method that doesn't return a value.
    /// </summary>
    public static void RegisterVoid(string id, Func<BinaryReader, Task> handler)
    {
        WorkerHost.Register(id, (reader, writer) => handler(reader));
    }

    // Sends the request to the worker and waits for the response, or for cancellation
    static async Task<byte[]> Send(Worker worker, string id, Action<BinaryWriter> encode,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var request = WorkerHost.WriteRequest(encode);
        return await worker.Os.SendAsync(id, request).WaitAsync(cancellationToken);
    }
}
