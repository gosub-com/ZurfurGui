using ZurfurGui.Platform;

namespace ZurfurGui.Workers;

/// <summary>
/// Runs a worker on one dedicated thread.  Work items run one at a time in the order they were
/// queued.  A synchronous method blocks the thread until it returns.  An asynchronous method
/// resumes on this same thread after each await, so other work can run while it is waiting.
/// </summary>
internal sealed class ThreadWorker : OsWorker
{
    readonly object _lock = new();
    readonly Queue<Action> _queue = new();
    readonly HashSet<Action<Exception>> _pending = new();
    readonly Thread _thread;
    bool _closed;

    readonly string _name;

    /// <summary>
    /// True when the current thread is a worker thread.  Used to keep GUI objects off workers.
    /// </summary>
    public static bool IsWorkerThread => Worker.CurrentName != null;

    public ThreadWorker(string name)
    {
        _name = name;
        _thread = new Thread(Run) { IsBackground = true, Name = "ZurfurWorker " + name };
        _thread.Start();
    }

    // Queues the method on the worker thread.  The result task completes on a thread pool thread
    // so the caller's continuation never runs inside the worker.
    public Task<T> CallAsync<T>(string id, Func<Task<T>> local, Action<BinaryWriter> encode,
        Func<BinaryReader, T> decode)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Action<Exception> fail = e => tcs.TrySetException(e);
        lock (_lock)
        {
            if (_closed)
                throw new ObjectDisposedException(nameof(Worker));
            _pending.Add(fail);
        }
        Post(() => _ = Execute(local, tcs, fail));
        return tcs.Task;
    }

    // Closes the queue and fails pending calls.  A method that is running keeps going until it
    // returns, but its result is discarded.
    public ValueTask DisposeAsync()
    {
        List<Action<Exception>> pending;
        lock (_lock)
        {
            if (_closed)
                return default;
            _closed = true;
            pending = _pending.ToList();
            _pending.Clear();
            _queue.Clear();
            Monitor.PulseAll(_lock);
        }
        var exception = new WorkerException("The worker was disposed");
        foreach (var fail in pending)
            fail(exception);
        return default;
    }

    // Runs on the worker thread.  Exceptions are caught so a failing call never kills the worker.
    // The await resumes on this thread because of the worker's synchronization context.
    async Task Execute<T>(Func<Task<T>> local, TaskCompletionSource<T> tcs, Action<Exception> fail)
    {
        try
        {
            tcs.TrySetResult(await local());
        }
        catch (Exception e)
        {
            tcs.TrySetException(new WorkerException(e.Message, e));
        }
        finally
        {
            lock (_lock)
                _pending.Remove(fail);
        }
    }

    // Adds a work item to the queue.  Items posted after the worker is disposed are dropped.
    void Post(Action work)
    {
        lock (_lock)
        {
            if (_closed)
                return;
            _queue.Enqueue(work);
            Monitor.Pulse(_lock);
        }
    }

    // The worker thread's main loop
    void Run()
    {
        Worker.CurrentName = _name;
        SynchronizationContext.SetSynchronizationContext(new WorkerSynchronizationContext(this));
        while (true)
        {
            Action work;
            lock (_lock)
            {
                while (_queue.Count == 0 && !_closed)
                    Monitor.Wait(_lock);
                if (_closed)
                    return;
                work = _queue.Dequeue();
            }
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
            if (!IsWorkerThread)
                throw new NotSupportedException("Synchronous send to a worker is not supported");
            d(state);
        }
    }
}
