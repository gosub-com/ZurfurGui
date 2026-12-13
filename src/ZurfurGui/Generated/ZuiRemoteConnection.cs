using ZurfurGui.Workers;

namespace ZurfurGui.Generated;

/// <summary>
/// The caller side of one remote object: the worker it lives in, its id, and the cancellation
/// that severs the connection when the object or the worker is disposed.  The generated
/// <c>&lt;Class&gt;Proxy</c> holds one and forwards everything to it.  The generated code is
/// compiled into the application's assembly, so this must be public, but application code should
/// never use it.  The logic lives here rather than in the generated code so it is written once.
/// </summary>
[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
public sealed class ZuiRemoteConnection : IDisposable, IAsyncDisposable
{
    readonly CancellationTokenSource _severed;
    readonly CancellationToken _severedToken;
    int _disposed;

    /// <summary>
    /// The worker that holds the object.
    /// </summary>
    public Worker Worker { get; }

    /// <summary>
    /// The id the worker assigned to the object.  Only unique within that worker.
    /// </summary>
    public long Id { get; }

    private ZuiRemoteConnection(Worker worker, long id)
    {
        Worker = worker;
        Id = id;
        _severed = CancellationTokenSource.CreateLinkedTokenSource(worker.DisposedToken);
        _severedToken = _severed.Token;
    }

    /// <summary>
    /// Creates the object on the worker with the registered constructor and returns the
    /// connection to it.  If the constructor throws, a <see cref="WorkerException"/> is thrown
    /// and no object exists.
    /// </summary>
    public static async Task<ZuiRemoteConnection> CreateAsync(Worker worker, string constructorId)
    {
        var id = await ZuiWorkerRuntime.Call<ValueTuple, long>(
            worker, constructorId, default, default, worker.DisposedToken);
        return new ZuiRemoteConnection(worker, id);
    }

    /// <summary>
    /// Calls a method of the object that returns a value.
    /// </summary>
    public Task<TResult> Call<TArgs, TResult>(string methodId, TArgs args,
        CancellationToken cancellationToken)
        => ZuiWorkerRuntime.Call<(long, TArgs), TResult>(
            Worker, methodId, (Id, args), cancellationToken, _severedToken);

    /// <summary>
    /// Calls a method of the object that doesn't return a value.
    /// </summary>
    public Task CallVoid<TArgs>(string methodId, TArgs args, CancellationToken cancellationToken)
        => ZuiWorkerRuntime.CallVoid<(long, TArgs)>(
            Worker, methodId, (Id, args), cancellationToken, _severedToken);

    /// <summary>
    /// Severs the connection and deletes the object, without waiting for the worker.  Pending
    /// calls are cancelled at once.  Later calls throw <see cref="ObjectDisposedException"/>.
    /// A failure of the disposal on the worker can't be observed.
    /// </summary>
    public void Dispose()
    {
        // The connection is severed before the first await of DisposeAsync
        DisposeAsync().AsTask().ContinueWith(
            task => _ = task.Exception,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
    }

    /// <summary>
    /// Severs the connection and deletes the object, and completes after the worker has
    /// disposed it.  Pending calls are cancelled at once, but calls already running on the
    /// worker are not stopped.  A <see cref="WorkerException"/> is thrown if the object's
    /// <c>Dispose</c> threw.  Safe to call more than once.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _severed.Cancel();
        _severed.Dispose();

        try
        {
            // Only the worker's token is used, because the connection's is cancelled now
            await ZuiWorkerRuntime.CallVoid(
                Worker, "$delete", Id, default, Worker.DisposedToken);
        }
        catch (ObjectDisposedException)
        {
            // The worker was disposed, and the object went with it
        }
        catch (OperationCanceledException)
        {
        }
    }
}
