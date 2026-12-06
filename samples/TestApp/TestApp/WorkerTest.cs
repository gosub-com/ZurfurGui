using System.Diagnostics;
using ZurfurGui.Workers;

namespace TestApp;

/// <summary>
/// Test methods that run on a worker.  Each method reports the thread it started and finished on
/// so the test form can show whether calls run on the same thread, and whether a busy worker
/// queues the next call.
/// </summary>
public static partial class WorkerTest
{
    // Statics are shared with the app on Windows, but each browser worker has its own copy
    static int s_callCount;

    /// <summary>
    /// Synchronous method: keeps the worker busy for the given number of seconds.
    /// </summary>
    [WorkerMethod]
    public static string SpinSeconds(int seconds)
    {
        var startThread = Environment.CurrentManagedThreadId;
        var number = ++s_callCount;
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < seconds * 1000)
        {
        }
        return Describe("SpinSeconds", seconds, startThread, number, stopwatch);
    }

    /// <summary>
    /// Asynchronous method: waits for the given number of seconds without blocking the worker.
    /// </summary>
    [WorkerMethod]
    public static async Task<string> DelaySeconds(int seconds)
    {
        var startThread = Environment.CurrentManagedThreadId;
        var number = ++s_callCount;
        var stopwatch = Stopwatch.StartNew();
        await Task.Delay(seconds * 1000);
        return Describe("DelaySeconds", seconds, startThread, number, stopwatch);
    }

    // Formats the worker name, threads, call number, and elapsed time
    static string Describe(string method, int seconds, int startThread, int number,
        Stopwatch stopwatch)
    {
        return $"{method}({seconds}) worker={Worker.CurrentName}, "
            + $"thread {startThread} -> {Environment.CurrentManagedThreadId}, "
            + $"static call count={number}, {stopwatch.ElapsedMilliseconds} ms";
    }
}
