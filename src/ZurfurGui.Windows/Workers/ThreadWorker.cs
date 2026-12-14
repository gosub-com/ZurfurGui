using System.Collections.Concurrent;
using ZurfurGui.Platform;
using ZurfurGui.Workers;

namespace ZurfurGui.Windows;

/// <summary>
/// Runs a worker on one dedicated thread.  Requests run one at a time in the order they were
/// queued.  A synchronous method blocks the thread until it returns.  An asynchronous method
/// resumes on this same thread after each await, so other requests can run while it is waiting.
/// This is the Windows implementation of a web worker.
/// </summary>
internal sealed class ThreadWorker : OsWorker
{
    readonly object _lock = new();  // Guards _pending and the transition to closed
    readonly BlockingCollection<Action> _queue = new();
    readonly HashSet<TaskCompletionSource<byte[]>> _pending = new();
    readonly Thread _thread;
    readonly string _name;
    readonly WorkerHost _host = new();  // Only touched from the worker thread
    volatile bool _closed;

    /// <summary>
    /// Starts a worker thread.  This is the factory that <c>WinStart.Start</c> gives to
    /// <see cref="Worker"/>.
    /// </summary>
    public static Task<OsWorker> Create(string name)
        => Task.FromResult<OsWorker>(new ThreadWorker(name));

    ThreadWorker(string name)
    {
        _name = name;
        _thread = new Thread(Run) { IsBackground = true, Name = "ZurfurWorker " + name };
        _thread.Start();
    }

    // Queues the request on the worker thread.  The result task completes on a thread pool thread
    // so the caller's continuation never runs inside the worker.
    public Task<byte[]> SendAsync(string id, byte[] request)
    {
        var tcs = new TaskCompletionSource<byte[]>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock)
        {
            if (_closed)
                throw new ObjectDisposedException(nameof(Worker));
            _pending.Add(tcs);
        }
        Post(() => _ = Execute(id, request, tcs));
        return tcs.Task;
    }

    // Closes the queue and fails pending calls.  A method that is running keeps going until it
    // returns, but its result is discarded.
    public ValueTask DisposeAsync()
    {
        List<TaskCompletionSource<byte[]>> pending;
        lock (_lock)
        {
            if (_closed)
                return default;
            _closed = true;
            pending = _pending.ToList();
            _pending.Clear();
        }
        _queue.CompleteAdding();
        var exception = new WorkerException(
            "The worker was disposed", typeof(WorkerException).FullName!);
        foreach (var tcs in pending)
            tcs.TrySetException(exception);
        return default;
    }

    // Runs on the worker thread.  The await resumes on this thread because of the worker's
    // synchronization context.  WorkerHost.Dispatch reports a failing method in its response, so
    // the catch is only a guard that keeps the worker thread alive and the caller from waiting
    // forever.
    async Task Execute(string id, byte[] request, TaskCompletionSource<byte[]> tcs)
    {
        try
        {
            tcs.TrySetResult(await _host.Dispatch(id, request));
        }
        catch (Exception e)
        {
            tcs.TrySetException(e);
        }
        finally
        {
            lock (_lock)
                _pending.Remove(tcs);
        }
    }

    // Adds a work item to the queue, to run on the worker thread (used by WindowsAudio too).
    // Items posted after the worker is disposed are dropped.
    internal void Post(Action work)
    {
        try
        {
            _queue.Add(work);
        }
        catch (InvalidOperationException)
        {
            // The queue was closed by DisposeAsync
        }
    }

    // The worker thread's main loop
    void Run()
    {
        Worker.CurrentName = _name;
        SynchronizationContext.SetSynchronizationContext(new WorkerSynchronizationContext(this));
        foreach (var work in _queue.GetConsumingEnumerable())
        {
            // Work still queued when the worker was disposed is dropped
            if (_closed)
                return;
            work();
        }
    }

    // Sends async continuations back to the worker thread.  The base class is required by .NET.
    sealed class WorkerSynchronizationContext : SynchronizationContext
    {
        readonly ThreadWorker _owner;

        public WorkerSynchronizationContext(ThreadWorker owner) => _owner = owner;

        public override void Post(SendOrPostCallback d, object? state)
            => _owner.Post(() => d(state));

        public override void Send(SendOrPostCallback d, object? state)
        {
            if (!Worker.IsWorkerThread)
                throw new NotSupportedException("Synchronous send to a worker is not supported");
            d(state);
        }
    }
}
