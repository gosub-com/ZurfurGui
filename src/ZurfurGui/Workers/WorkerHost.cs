using System.Collections.Concurrent;
using MemoryPack;

namespace ZurfurGui.Workers;

/// <summary>
/// The platform independent half of a worker call.  The calling side serializes the arguments
/// into a request and deserializes the response.  The worker side looks up the registered handler
/// and runs it.  Only the movement of the bytes between the two sides is platform specific
/// (<c>OsWorker</c>).  A request is the MemoryPack-encoded arguments.  A response is a status
/// byte followed by either the MemoryPack-encoded result or, when the method fails, the
/// MemoryPack-encoded exception type name and message.  <see cref="Dispatch"/> writes the
/// response and <see cref="Unwrap"/> reads it, so the platforms only move bytes.  The handler
/// registry is static, but there is one instance per worker.  It owns the remote objects that
/// were created in that worker, and is only used from the worker's own thread, so it needs no
/// locks.
/// </summary>
internal sealed class WorkerHost
{
    const byte StatusOk = 0;
    const byte StatusFailed = 1;

    static readonly ConcurrentDictionary<string, Func<WorkerHost, byte[], Task<byte[]>>>
        s_handlers = new();

    readonly Dictionary<long, object> _objects = new();
    long _nextId;

    // Registers the built-in handlers, which are the same for every worker and need no generated
    // code.  The names start with '$' so they can't collide with 'Namespace.Class.Method'.
    static WorkerHost()
    {
        Register("$delete", async (host, request) =>
        {
            await host.RemoveAsync(MemoryPackSerializer.Deserialize<long>(request));
            return Array.Empty<byte>();
        });
        Register("$info", (host, request) => Task.FromResult(
            MemoryPackSerializer.Serialize(host.GetInfo())));
        Register("$disposeAll", async (host, request) =>
        {
            await host.DisposeAllAsync();
            return Array.Empty<byte>();
        });
    }

    /// <summary>
    /// The number of remote objects that live in this worker.
    /// </summary>
    public int ObjectCount => _objects.Count;

    /// <summary>
    /// Registers the handler for a worker method or a constructor.  Called from the generated
    /// <c>ZurfurMain.InitializeWorkers</c> of each project that has worker methods.
    /// </summary>
    public static void Register(string id, Func<WorkerHost, byte[], Task<byte[]>> handler)
        => s_handlers[id] = handler;

    /// <summary>
    /// Stores a new remote object and returns its id.  Ids start at 1, only go up, and are unique
    /// only within this worker.
    /// </summary>
    public long Add(object obj)
    {
        var id = ++_nextId;
        _objects[id] = obj;
        return id;
    }

    /// <summary>
    /// Finds a remote object.  Throws a clear error if it doesn't exist or has another type.
    /// </summary>
    public T Get<T>(long id) where T : class
    {
        if (!_objects.TryGetValue(id, out var obj))
            throw new InvalidOperationException($"Remote object {id} does not exist");
        return obj as T ?? throw new InvalidOperationException(
            $"Remote object {id} is a {obj.GetType().FullName}, not a {typeof(T).FullName}");
    }

    /// <summary>
    /// Removes an object and then disposes it.  Removing first lets it be garbage collected even
    /// if <c>Dispose</c> throws or the object is still running an async method.  Does nothing for
    /// an unknown id.  Calls already running on the object are not cancelled or waited for.
    /// </summary>
    public async Task RemoveAsync(long id)
    {
        if (!_objects.Remove(id, out var obj))
            return;
        if (obj is IAsyncDisposable asyncDisposable)
            await asyncDisposable.DisposeAsync();
        else if (obj is IDisposable disposable)
            disposable.Dispose();
    }

    /// <summary>
    /// Removes and disposes every object, and keeps going if one fails.  Throws an
    /// <see cref="AggregateException"/> at the end if any failed.
    /// </summary>
    public async Task DisposeAllAsync()
    {
        List<Exception>? failures = null;
        foreach (var id in _objects.Keys.ToList())
        {
            try
            {
                await RemoveAsync(id);
            }
            catch (Exception e)
            {
                (failures ??= new()).Add(e);
            }
        }
        if (failures != null)
            throw new AggregateException(failures);
    }

    /// <summary>
    /// Runs the registered handler for a request and returns the response.  Called by the
    /// platform's worker on its own thread or runtime.  It never throws.  If the handler isn't
    /// registered or fails, the response holds the message and type name of the exception.  This
    /// is the one place that is done.
    /// </summary>
    public async Task<byte[]> Dispatch(string id, byte[] request)
    {
        try
        {
            return WithStatus(StatusOk, await FindHandler(id)(this, request));
        }
        catch (Exception e)
        {
            var failure = MemoryPackSerializer.Serialize(
                (e.GetType().FullName ?? e.GetType().Name, e.Message));
            return WithStatus(StatusFailed, failure);
        }
    }

    /// <summary>
    /// Reads the response of <see cref="Dispatch"/>.  Returns the encoded result, or throws the
    /// <see cref="WorkerException"/> that describes the failure of the method.
    /// </summary>
    public static ReadOnlySpan<byte> Unwrap(byte[] response)
    {
        var payload = response.AsSpan(1);
        if (response[0] == StatusOk)
            return payload;
        var (type, message) = MemoryPackSerializer.Deserialize<(string, string)>(payload);
        throw new WorkerException(message, type);
    }

    // Copies the payload behind a status byte
    static byte[] WithStatus(byte status, byte[] payload)
    {
        var response = new byte[payload.Length + 1];
        response[0] = status;
        payload.CopyTo(response, 1);
        return response;
    }

    // Collects the state returned by Worker.GetInfoAsync
    WorkerInfo GetInfo() => new()
    {
        Name = Worker.CurrentName ?? "",
        ObjectCount = ObjectCount,
        MemoryBytes = GC.GetTotalMemory(false),
        Gen0 = GC.CollectionCount(0),
        Gen1 = GC.CollectionCount(1),
        Gen2 = GC.CollectionCount(2),
    };

    // Registrations are made by ZurfurMain.InitializeWorkers.  A browser web worker doesn't run
    // MainApp, so its Main calls InitializeWorkers before BrowserStart.Start.
    static Func<WorkerHost, byte[], Task<byte[]>> FindHandler(string id)
    {
        if (!s_handlers.TryGetValue(id, out var handler))
            throw new InvalidOperationException($"Worker method '{id}' is not registered");
        return handler;
    }
}
