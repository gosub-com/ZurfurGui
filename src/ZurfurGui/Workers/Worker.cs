using MemoryPack;
using ZurfurGui.Generated;
using ZurfurGui.Platform;

namespace ZurfurGui.Workers;

/// <summary>
/// A background worker that holds objects whose classes have methods marked with
/// <see cref="WorkerMethodAttribute"/>.  The caller creates an object in the worker with the
/// generated <c>&lt;Class&gt;Proxy.CreateAsync(worker)</c> and calls its methods through the
/// proxy.  A worker is expensive in the browser (it is a separate .NET runtime), so it is only
/// created by an explicit call to <see cref="CreateAsync"/>.  Calls to one worker never run at
/// the same time: a synchronous method blocks the worker until it returns, and an asynchronous
/// method lets other calls run while it is awaiting.  Static data is shared with the application
/// on Windows but is duplicated per worker in the browser, so worker methods should not depend
/// on statics.
/// </summary>
public sealed class Worker : IDisposable, IAsyncDisposable
{
    // The platform start function (WinStart.Start or BrowserStart.Start) replaces this.  It is
    // never replaced inside a browser web worker, so a worker can't create another worker.
    internal static Func<string, Task<OsWorker>> PlatformFactory { get; set; }
        = _ => throw new InvalidOperationException(
            "Workers are not available here.  Start the application with WinStart.Start or "
            + "BrowserStart.Start.  A browser worker can't create another worker.");

    [ThreadStatic] static string? s_currentName;

    // Cancelled when the worker is disposed so every pending call stops waiting.  It is never
    // disposed because it holds no wait handle or timer, and reading Token would then throw.
    readonly CancellationTokenSource _disposedSource = new();
    int _disposed;

    internal OsWorker Os { get; }

    /// <summary>
    /// Cancelled when the worker is disposed.
    /// </summary>
    internal CancellationToken DisposedToken => _disposedSource.Token;

    /// <summary>
    /// True when the current code is running on a worker.  Used to keep GUI objects off workers.
    /// </summary>
    internal static bool IsWorkerThread => s_currentName != null;

    /// <summary>
    /// The name of the worker running the current code, or null when not running on a worker.
    /// </summary>
    public static string? CurrentName
    {
        get => s_currentName;
        internal set => s_currentName = value;
    }

    /// <summary>
    /// The name this worker was created with.
    /// </summary>
    public string Name { get; }

    private Worker(string name, OsWorker os)
    {
        Name = name;
        Os = os;
    }

    /// <summary>
    /// Creates and starts a new worker.  The name is only used for diagnostics.
    /// </summary>
    public static async Task<Worker> CreateAsync(string name)
    {
        var os = await PlatformFactory(name);
        return new Worker(name, os);
    }

    /// <summary>
    /// Gets the object count, memory use, and garbage collection counts of the worker.
    /// </summary>
    public Task<WorkerInfo> GetInfoAsync(CancellationToken cancellationToken = default)
        => ZuiWorkerRuntime.Call<ValueTuple, WorkerInfo>(
            this, "$info", default, cancellationToken, DisposedToken);

    /// <summary>
    /// Stops the worker at once.  Pending calls are cancelled and throw
    /// <see cref="OperationCanceledException"/>, and later calls throw
    /// <see cref="ObjectDisposedException"/>.  The objects' <c>Dispose</c> methods are not run,
    /// so use this to stop a worker that is stuck.  It also stops a worker whose
    /// <see cref="DisposeAsync"/> is still waiting, which then throws a
    /// <see cref="WorkerException"/>.  Safe to call more than once.
    /// </summary>
    public void Dispose()
    {
        // Os.DisposeAsync does nothing the second time, so this works after DisposeAsync started
        Interlocked.Exchange(ref _disposed, 1);
        _disposedSource.Cancel();
        _ = Os.DisposeAsync().AsTask();
    }

    /// <summary>
    /// Cancels pending calls (as <see cref="Dispose()"/> does), asks the worker to dispose all of
    /// its objects and waits for that to finish, and then stops the worker.  It waits as long as
    /// the worker is busy, so use <see cref="Dispose()"/> for a worker that is stuck.  The worker
    /// is stopped even if an object's <c>Dispose</c> throws, and the failure is thrown as a
    /// <see cref="WorkerException"/>.  Does nothing if the worker was already disposed.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _disposedSource.Cancel();
        try
        {
            // The cancelled token must not be used here, so this goes straight to the platform
            var request = MemoryPackSerializer.Serialize(default(ValueTuple));
            WorkerHost.Unwrap(await Os.SendAsync("$disposeAll", request));
        }
        finally
        {
            await Os.DisposeAsync();
        }
    }
}
