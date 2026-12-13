using System.Diagnostics;
using MemoryPack;
using ZurfurGui.Input;
using ZurfurGui.Workers;

namespace TestApp;

/// <summary>
/// Test object that lives in a worker.  Each method reports the worker it ran on and how many
/// calls this object has handled, so the test form can show that the state stays in the object
/// and whether a busy worker queues the next call.  Disposing it logs on the worker thread.
/// </summary>
public sealed class WorkerTest : IDisposable
{
    int _callCount;

    [WorkerMethod]
    public string MultiArgTest(string a, int b)
    {
        _callCount++;
        return $"a={a}, b={b}, call={_callCount}";
    }

    /// <summary>
    /// Throws a <see cref="WorkerTestAlphaException"/> on the worker to test that the message and
    /// exception type name reach the caller.
    /// </summary>
    [WorkerMethod]
    public string ThrowTest1()
    {
        throw new WorkerTestAlphaException("ThrowTest1 message");
    }

    /// <summary>
    /// Throws a <see cref="WorkerTestBetaException"/> on the worker.  The caller should see a
    /// different exception type name than ThrowTest1.
    /// </summary>
    [WorkerMethod]
    public string ThrowTest2()
    {
        throw new WorkerTestBetaException("ThrowTest2 message");
    }

    /// <summary>
    /// Synchronous method: keeps the worker busy for the given number of seconds.
    /// </summary>
    [WorkerMethod]
    public string Spin(int seconds)
    {
        _callCount++;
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
    public async Task<string> YieldAsync(int seconds)
    {
        _callCount++;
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
    public async Task<string> Delay(int seconds)
    {
        _callCount++;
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
    /// Returns a custom MemoryPackable value to exercise worker serialization.
    /// </summary>
    [WorkerMethod]
    public WorkerPayload Echo(WorkerPayload payload) => payload;

    /// <summary>
    /// Runs on the worker when the object is deleted.  Logs to the debugger so the worker thread
    /// and the time of the disposal can be checked.
    /// </summary>
    public void Dispose()
    {
        Debug.WriteLine($"WorkerTest disposed on {Worker.CurrentName} after {_callCount} calls");
    }

    // Formats the worker name, call number, loop count, and elapsed time
    string Describe(string method, int seconds, int number, Stopwatch stopwatch)
    {
        return $"{Worker.CurrentName}.{method}({seconds}), call={_callCount}, "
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
