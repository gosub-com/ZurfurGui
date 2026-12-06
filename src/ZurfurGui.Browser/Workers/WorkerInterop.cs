using System.Runtime.InteropServices.JavaScript;

namespace ZurfurGui.Browser.Interop;

/// <summary>
/// Main-thread JavaScript functions (in BrowserStart.js) that create web workers and call into them.
/// </summary>
internal static partial class WorkerInterop
{
    /// <summary>
    /// Creates a worker, boots .NET inside it, and returns its id when it is ready.
    /// </summary>
    [JSImport("globalThis.ZurfurGui.createWorker")]
    public static partial Task<int> CreateWorker(string name);

    /// <summary>
    /// Sends a request to the worker and completes with the response bytes.
    /// </summary>
    public static async Task<byte[]> CallWorker(int workerId, string method, byte[] args)
    {
        var handle = await CallWorkerHandle(workerId, method, args);
        return TakeResult(handle);
    }

    // The JavaScript interop generator can't marshal Task<byte[]>, so the response is parked in
    // JavaScript and collected by handle.
    [JSImport("globalThis.ZurfurGui.callWorker")]
    private static partial Task<int> CallWorkerHandle(int workerId, string method, byte[] args);

    [JSImport("globalThis.ZurfurGui.takeWorkerResult")]
    private static partial byte[] TakeResult(int handle);

    /// <summary>
    /// Terminates the worker and fails any calls still waiting for it.
    /// </summary>
    [JSImport("globalThis.ZurfurGui.terminateWorker")]
    public static partial void TerminateWorker(int workerId);
}
