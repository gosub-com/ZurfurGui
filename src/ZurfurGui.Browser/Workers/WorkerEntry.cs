using System.ComponentModel;
using System.Runtime.InteropServices.JavaScript;
using ZurfurGui.Generated;

namespace ZurfurGui.Browser;

/// <summary>
/// The .NET side of a browser web worker.  The worker's JavaScript boots the runtime, runs the
/// application's <c>Main</c> in worker mode (which registers the worker methods), and then calls
/// <see cref="Dispatch"/> for each request.  Only called from BrowserStart.js.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static partial class WorkerEntry
{
    static readonly Dictionary<int, byte[]> s_results = new();
    static int s_nextResult = 1;

    /// <summary>
    /// Runs the registered worker method.  Completes with a handle for <see cref="TakeResult"/>.
    /// A thrown exception rejects the JavaScript promise, which the main thread sees as a failed
    /// call.
    /// </summary>
    /// <remarks>
    /// The JavaScript interop generator can't marshal <c>Task&lt;byte[]&gt;</c>, so a response is
    /// parked in a mailbox and JavaScript collects the bytes with <see cref="TakeResult"/>.
    /// </remarks>
    [JSExport]
    public static async Task<int> Dispatch(string id, byte[] args)
    {
        var result = await ZuiWorkerRuntime.Dispatch(id, args);
        var handle = s_nextResult++;
        s_results[handle] = result;
        return handle;
    }

    /// <summary>
    /// Collects (and releases) the response bytes of a completed call.
    /// </summary>
    [JSExport]
    public static byte[] TakeResult(int handle)
    {
        var result = s_results[handle];
        s_results.Remove(handle);
        return result;
    }
}
