using System.Runtime.InteropServices.JavaScript;
using ZurfurGui.Browser.Interop;
using ZurfurGui.Platform;
using ZurfurGui.Workers;

namespace ZurfurGui.Browser;

/// <summary>
/// A worker that runs in a browser web worker.  The web worker is a separate .NET runtime, so
/// requests and responses are sent as bytes.  The worker answers one request at a time as its
/// event loop allows.  This is the browser counterpart of the Windows <c>ThreadWorker</c>.
/// </summary>
internal sealed class BrowserWorker : OsWorker
{
    readonly int _workerId;
    bool _disposed;

    // The id of the web worker that BrowserStart.js tracks (used by BrowserAudio)
    internal int WorkerId => _workerId;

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

    // Posts the request to the web worker, whose JavaScript passes it to WorkerEntry.Dispatch
    public async Task<byte[]> SendAsync(string id, byte[] request)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        try
        {
            return await WorkerInterop.CallWorker(_workerId, id, request);
        }
        // A failure in the method arrives as a WorkerException.  A JavaScript error here means the
        // worker itself failed (for example, it was terminated while the call was pending).
        catch (JSException e)
        {
            throw new WorkerException(e.Message, typeof(WorkerException).FullName!);
        }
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
