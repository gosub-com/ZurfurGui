using ZurfurGui.Platform;

namespace ZurfurGui.Workers;

/// <summary>
/// A background worker that runs methods marked with <see cref="WorkerMethodAttribute"/>.  A worker
/// is expensive in the browser (it is a separate .NET runtime), so it is only created by an
/// explicit call to <see cref="CreateAsync"/>.  Calls to one worker never run at the same time:
/// a synchronous method blocks the worker until it returns, and an asynchronous method lets
/// other calls run while it is awaiting.  Static data is shared with the application on Windows
/// but is duplicated per worker in the browser, so worker methods should not depend on statics.
/// </summary>
public sealed class Worker : IAsyncDisposable
{
    // The platform start function (WinStart.Start or BrowserStart.Start) replaces this.  It is
    // never replaced inside a browser web worker, so a worker can't create another worker.
    internal static Func<string, Task<OsWorker>> PlatformFactory { get; set; }
        = _ => throw new InvalidOperationException(
            "Workers are not available here.  Start the application with WinStart.Start or "
            + "BrowserStart.Start.  A browser worker can't create another worker.");

    [ThreadStatic] static string? s_currentName;

    internal OsWorker Os { get; }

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
    /// Stops the worker.  Calls that are still pending fail with a <see cref="WorkerException"/>.
    /// </summary>
    public ValueTask DisposeAsync() => Os.DisposeAsync();
}
