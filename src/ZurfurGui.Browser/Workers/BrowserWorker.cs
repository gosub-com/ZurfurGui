using System.Runtime.InteropServices.JavaScript;
using ZurfurGui.Browser.Interop;
using ZurfurGui.Platform;
using ZurfurGui.Workers;

namespace ZurfurGui.Browser;

/// <summary>
/// A worker that runs in a browser web worker.  The web worker is a separate .NET runtime, so
/// arguments and results are sent as bytes and the method runs there, not through
/// <c>local</c>.  The worker answers one request at a time as its event loop allows.
/// </summary>
internal sealed class BrowserWorker : OsWorker
{
    readonly int _workerId;
    bool _disposed;

    BrowserWorker(int workerId)
    {
        _workerId = workerId;
    }

    // Starts the web worker and its .NET runtime, and completes when it is ready for calls.
    public static async Task<OsWorker> Create(string name)
    {
        var workerId = await WorkerInterop.CreateWorker(name);
        return new BrowserWorker(workerId);
    }

    public async Task<T> CallAsync<T>(string id, Func<Task<T>> local, Action<BinaryWriter> encode,
        Func<BinaryReader, T> decode)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using var request = new MemoryStream();
        using (var writer = new BinaryWriter(request, System.Text.Encoding.UTF8, leaveOpen: true))
            encode(writer);

        byte[] response;
        try
        {
            response = await WorkerInterop.CallWorker(_workerId, id, request.ToArray());
        }
        catch (JSException e)
        {
            throw new WorkerException(e.Message, e);
        }

        using var reader = new BinaryReader(new MemoryStream(response));
        return decode(reader);
    }

    public ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true;
            WorkerInterop.TerminateWorker(_workerId);
        }
        return default;
    }
}
