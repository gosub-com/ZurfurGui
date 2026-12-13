using ZurfurGui.Workers;
using MemoryPack;

namespace ZurfurGui.Generated;

/// <summary>
/// The registration entry points called by code emitted by the ZUI source generator for worker
/// classes, and the internal call helpers used by <see cref="ZuiRemoteConnection"/>.  The
/// generated code is compiled into the application's assembly, so the Register methods must be
/// public, but application code should never call them.  The work is done by
/// <see cref="WorkerHost"/>, which also registers its own built-in handlers.
/// </summary>
[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
public static class ZuiWorkerRuntime
{
    /// <summary>
    /// Calls a handler on a worker and returns its result.  The arguments are passed as a tuple
    /// (a <c>ValueTuple</c> with one element per parameter, empty for none).  Used by
    /// <see cref="ZuiRemoteConnection"/> and <see cref="Worker.GetInfoAsync"/>.  The call stops
    /// waiting with an <see cref="OperationCanceledException"/> when either the caller's token
    /// or the owner's token (the connection or worker) is cancelled, but the worker keeps
    /// running the method and its result is ignored.  If the owner is already cancelled an
    /// <see cref="ObjectDisposedException"/> is thrown.  A failure of the method is thrown as a
    /// <see cref="WorkerException"/>.
    /// </summary>
    internal static async Task<TResult> Call<TArgs, TResult>(Worker worker, string id, TArgs args,
        CancellationToken cancellationToken, CancellationToken ownerToken)
    {
        var response = await Send(worker, id, args, cancellationToken, ownerToken);
        return MemoryPackSerializer.Deserialize<TResult>(WorkerHost.Unwrap(response))!;
    }

    /// <summary>
    /// Calls a handler that doesn't return a value.  See <see cref="Call{TArgs, TResult}"/>.
    /// </summary>
    internal static async Task CallVoid<TArgs>(Worker worker, string id, TArgs args,
        CancellationToken cancellationToken, CancellationToken ownerToken)
    {
        WorkerHost.Unwrap(await Send(worker, id, args, cancellationToken, ownerToken));
    }

    /// <summary>
    /// Registers the constructor of a worker class.  The handler creates the object on the
    /// worker, stores it in the worker's <see cref="WorkerHost"/>, and returns its id.  Called
    /// from the generated <c>ZurfurMain.InitializeWorkers</c> of each project that has worker
    /// methods.
    /// </summary>
    public static void RegisterCreate<T>(string id, Func<T> factory) where T : class
    {
        WorkerHost.Register(id, (host, request) =>
            Task.FromResult(MemoryPackSerializer.Serialize(host.Add(factory()))));
    }

    /// <summary>
    /// Registers an instance method that returns a value.  The request holds the object's id and
    /// the arguments tuple.  The handler finds the object and returns the task that runs the
    /// method.
    /// </summary>
    public static void RegisterMethod<T, TArgs, TResult>(string id,
        Func<T, TArgs, Task<TResult>> handler) where T : class
    {
        WorkerHost.Register(id, async (host, request) =>
        {
            var (objectId, args) = MemoryPackSerializer.Deserialize<(long, TArgs)>(request);
            return MemoryPackSerializer.Serialize(await handler(host.Get<T>(objectId), args));
        });
    }

    /// <summary>
    /// Registers an instance method that doesn't return a value.
    /// </summary>
    public static void RegisterVoidMethod<T, TArgs>(string id, Func<T, TArgs, Task> handler)
        where T : class
    {
        WorkerHost.Register(id, async (host, request) =>
        {
            var (objectId, args) = MemoryPackSerializer.Deserialize<(long, TArgs)>(request);
            await handler(host.Get<T>(objectId), args);
            return Array.Empty<byte>();
        });
    }

    // Sends the request to the worker and waits for the response, or for cancellation
    static async Task<byte[]> Send<TArgs>(Worker worker, string id, TArgs args,
        CancellationToken cancellationToken, CancellationToken ownerToken)
    {
        if (ownerToken.IsCancellationRequested)
            throw new ObjectDisposedException(nameof(Worker));
        cancellationToken.ThrowIfCancellationRequested();
        var request = MemoryPackSerializer.Serialize(args);
        var response = worker.Os.SendAsync(id, request);
        if (!cancellationToken.CanBeCanceled)
            return await response.WaitAsync(ownerToken);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, ownerToken);
        return await response.WaitAsync(linked.Token);
    }
}
