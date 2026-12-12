using System.Collections.Concurrent;
using MemoryPack;

namespace ZurfurGui.Workers;

/// <summary>
/// The platform independent half of a worker call.  The calling side serializes the arguments
/// into a request and deserializes the response.  The worker side looks up the registered method
/// and runs it.  Only the movement of the bytes between the two sides is platform specific
/// (<c>OsWorker</c>).  A request is the MemoryPack-encoded arguments.  A response is a status
/// byte followed by either the MemoryPack-encoded result or, when the method fails, the
/// MemoryPack-encoded exception type name and message.  <see cref="Dispatch"/> writes the
/// response and <see cref="Unwrap"/> reads it, so the platforms only move bytes.
/// </summary>
internal static class WorkerHost
{
    const byte StatusOk = 0;
    const byte StatusFailed = 1;

    static readonly ConcurrentDictionary<string, Func<byte[], Task<byte[]>>> s_handlers = new();

    /// <summary>
    /// Registers the handler for a worker method.  Called from the generated
    /// <c>ZurfurMain.InitializeWorkers</c> of each project that has worker methods.
    /// </summary>
    public static void Register(string id, Func<byte[], Task<byte[]>> handler)
        => s_handlers[id] = handler;

    /// <summary>
    /// Runs the registered method for a request and returns the response.  Called by the
    /// platform's worker on its own thread or runtime.  It never throws.  If the method isn't
    /// registered or the method fails, the response holds the message and type name of the
    /// exception.  This is the one place that is done.
    /// </summary>
    public static async Task<byte[]> Dispatch(string id, byte[] request)
    {
        try
        {
            return WithStatus(StatusOk, await FindHandler(id)(request));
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

    // Registrations are made by ZurfurMain.InitializeWorkers.  A browser web worker doesn't run
    // MainApp, so its Main calls InitializeWorkers before BrowserStart.Start.
    static Func<byte[], Task<byte[]>> FindHandler(string id)
    {
        if (!s_handlers.TryGetValue(id, out var handler))
            throw new InvalidOperationException($"Worker method '{id}' is not registered");
        return handler;
    }
}
