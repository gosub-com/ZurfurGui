using ZurfurGui.Workers;
using MemoryPack;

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
    /// Calls a worker method that returns a value.  The arguments are passed as a tuple (a
    /// <c>ValueTuple</c> with one element per parameter, empty for none).  When the token is
    /// cancelled the caller stops waiting and gets an <see cref="OperationCanceledException"/>,
    /// but the worker keeps running the method and its result is ignored.  A failure of the
    /// method is thrown as a <see cref="WorkerException"/>.
    /// </summary>
    public static async Task<TResult> Call<TArgs, TResult>(Worker worker, string id, TArgs args,
        CancellationToken cancellationToken)
    {
        var response = await Send(worker, id, args, cancellationToken);
        return MemoryPackSerializer.Deserialize<TResult>(WorkerHost.Unwrap(response))!;
    }

    /// <summary>
    /// Calls a worker method that doesn't return a value.  See <see cref="Call{TArgs, TResult}"/>.
    /// </summary>
    public static async Task CallVoid<TArgs>(Worker worker, string id, TArgs args,
        CancellationToken cancellationToken)
    {
        WorkerHost.Unwrap(await Send(worker, id, args, cancellationToken));
    }

    /// <summary>
    /// Registers a worker method that returns a value.  The handler receives the deserialized
    /// arguments tuple and returns the task that runs the method.  Called from the generated
    /// <c>ZurfurMain.InitializeWorkers</c> of each project that has worker methods.
    /// </summary>
    public static void Register<TArgs, TResult>(string id, Func<TArgs, Task<TResult>> handler)
    {
        WorkerHost.Register(id, async request =>
            MemoryPackSerializer.Serialize(
                await handler(MemoryPackSerializer.Deserialize<TArgs>(request)!)));
    }

    /// <summary>
    /// Registers a worker method that doesn't return a value.
    /// </summary>
    public static void RegisterVoid<TArgs>(string id, Func<TArgs, Task> handler)
    {
        WorkerHost.Register(id, async request =>
        {
            await handler(MemoryPackSerializer.Deserialize<TArgs>(request)!);
            return Array.Empty<byte>();
        });
    }

    // Sends the request to the worker and waits for the response, or for cancellation
    static Task<byte[]> Send<TArgs>(Worker worker, string id, TArgs args,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var request = MemoryPackSerializer.Serialize(args);
        return worker.Os.SendAsync(id, request).WaitAsync(cancellationToken);
    }
}
