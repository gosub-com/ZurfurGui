using System.Diagnostics;
using MemoryPack;
using ZurfurGui.Input;
using ZurfurGui.Workers;

namespace TestApp;

/// <summary>
/// Test methods that run on a worker.  Each method reports the thread it started and finished on
/// so the test form can show whether calls run on the same thread, and whether a busy worker
/// queues the next call.
/// </summary>
public static class WorkerTest
{
    [WorkerMethod]
    public static string MultiArgTest(string a, int b)
    {
        return $"a={a}, b={b}";
    }

    /// <summary>
    /// Throws a <see cref="WorkerTestAlphaException"/> on the worker to test that the message and
    /// exception type name reach the caller.
    /// </summary>
    [WorkerMethod]
    public static string ThrowTest1()
    {
        throw new WorkerTestAlphaException("ThrowTest1 message");
    }

    /// <summary>
    /// Throws a <see cref="WorkerTestBetaException"/> on the worker.  The caller should see a
    /// different exception type name than ThrowTest1.
    /// </summary>
    [WorkerMethod]
    public static string ThrowTest2()
    {
        throw new WorkerTestBetaException("ThrowTest2 message");
    }

    /// <summary>
    /// Synchronous method: keeps the worker busy for the given number of seconds.
    /// </summary>
    [WorkerMethod]
    public static string Spin(int seconds)
    {
        var number = 0;
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < seconds * 1000)
        {
            number++;
        }
        return Describe("Spin", seconds, number, stopwatch);
    }

    /// <summary>
    /// Loops for the given number of seconds, yielding to the worker each time so it can run other calls.
    /// </summary>
    [WorkerMethod]
    public static async Task<string> YieldAsync(int seconds)
    {
        var number = 0;
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < seconds * 1000)
        {
            number++;
            await Task.Yield();
        }
        return Describe("Yield", seconds, number, stopwatch);
    }


    /// <summary>
    /// Waits for the given number of seconds in 100 ms increments.
    /// </summary>
    [WorkerMethod]
    public static async Task<string> Delay(int seconds)
    {
        var number = 0;
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < seconds * 1000)
        {
            number++;
            await Task.Delay(100);
        }
        return Describe("Delay", seconds, number, stopwatch);
    }

    /// <summary>
    /// Returns this worker's GC collection counts and managed memory usage.
    /// </summary>
    [WorkerMethod]
    public static string GetMemoryInfo()
    {
        return $"GC: {GC.CollectionCount(2)}, {GC.CollectionCount(1)}, "
            + $"{GC.CollectionCount(0)}, Mem={GC.GetTotalMemory(false) / 1024 / 1024} MB";
    }

    /// <summary>
    /// Returns a custom MemoryPackable value to exercise worker serialization.
    /// </summary>
    [WorkerMethod]
    public static WorkerPayload Echo(WorkerPayload payload) => payload;

    // Formats the worker name, threads, call number, and elapsed time
    static string Describe(string method, int seconds, int number, Stopwatch stopwatch)
    {
        return $"{Worker.CurrentName}.{method}({seconds}), "
            + $"counts={number} in {stopwatch.ElapsedMilliseconds} ms";
    }
}

/// <summary>
/// A custom exception thrown by ThrowTest1 to check the exception type name.
/// </summary>
public sealed class WorkerTestAlphaException : Exception
{
    public WorkerTestAlphaException(string message) : base(message) { }
}

/// <summary>
/// A second custom exception thrown by ThrowTest2 to check the exception type name.
/// </summary>
public sealed class WorkerTestBetaException : Exception
{
    public WorkerTestBetaException(string message) : base(message) { }
}

/// <summary>
/// A custom worker payload serialized by MemoryPack.
/// </summary>
[MemoryPackable]
public partial class WorkerPayload
{
    public string Text { get; set; } = "";
}
