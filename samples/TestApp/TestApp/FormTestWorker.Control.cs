using System.Diagnostics;

using ZurfurGui.Base;
using ZurfurGui.Controls;
using ZurfurGui.Controls.ListBox;
using ZurfurGui.Workers;

namespace TestApp;

/// <summary>
/// Manual test form for workers.  New Worker creates a worker, and the Spin, Yield, and Delay
/// buttons call a method on the selected worker.  The log shows each call and return along with
/// the thread ids so you can check how calls run and whether a busy worker queues calls.
/// </summary>
public partial class FormTestWorker
{
    const int MAXIMUM_LOG_ENTRIES = 10000;

    readonly List<Worker> _workers = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly CancellationTokenSource _memoryPollingCancellation = new();
    int _nextWorkerId;
    int _workerListVersion;

    // Initializes the form and attaches the button handlers.
    public FormTestWorker()
    {
        InitializeControl();

        buttonNewWorker.Click += ButtonNewWorker_Click;
        buttonDeleteWorker.Click += ButtonDeleteWorker_Click;
        buttonClearLog.Click += (s, e) => eventLogText.DataContext.Text = [];

        buttonSpin1.Click += (s, e) => Call("Spin(1)", (t) => t.SpinAsync(1));
        buttonSpin5.Click += (s, e) => Call("Spin(5)", (t) => t.SpinAsync(5));
        buttonSpin10.Click += (s, e) => Call("Spin(10)", (t) => t.SpinAsync(10));
        buttonYield1.Click += (s, e) => Call("Yield(1)", (t) => t.YieldAsync(1));
        buttonYield5.Click += (s, e) => Call("Yield(5)", (t) => t.YieldAsync(5));
        buttonYield10.Click += (s, e) => Call("Yield(10)", (t) => t.YieldAsync(10));
        buttonDelay1.Click += (s, e) => Call("Delay(1)", (t) => t.DelayAsync(1));
        buttonDelay5.Click += (s, e) => Call("Delay(5)", (t) => t.DelayAsync(5));
        buttonDelay10.Click += (s, e) => Call("Delay(10)", (t) => t.DelayAsync(10));
        buttonMultiArgTest.Click += (s, e) =>
            Call("MultiArgTest(hello, 3)", (t) => t.MultiArgTestAsync("hello", 3));
        buttonThrowTest1.Click += (s, e) => Call("ThrowTest1()", (t) => t.ThrowTest1Async());
        buttonThrowTest2.Click += (s, e) => Call("ThrowTest2()", (t) => t.ThrowTest2Async());

        ButtonNewWorker_Click(null, EventArgs.Empty);
        _ = PollWorkerMemoryAsync(_memoryPollingCancellation.Token);
    }

    // Creates a new worker and selects it in the worker list.
    async void ButtonNewWorker_Click(object? sender, EventArgs e)
    {
        var name = $"worker{++_nextWorkerId}";
        AddLog($"Creating {name}...");
        try
        {
            var worker = await Worker.CreateAsync(name);
            _workers.Add(worker);
            listWorkers.DataContext.Items.Add(new ListBoxItemTextData
            {
                Text = new TextLines(name)
            });
            _workerListVersion++;
            listWorkers.Select(_workers.Count - 1);
            AddLog($"Created {name}");
        }
        catch (Exception ex)
        {
            AddLog($"Create {name} failed: {ex.Message}");
        }
    }

    // Removes and disposes the selected worker, selecting its next neighbor when available.
    async void ButtonDeleteWorker_Click(object? sender, EventArgs e)
    {
        var selectedIndex = listWorkers.SelectedIndex;
        if (selectedIndex == null)
        {
            AddLog("Select a worker");
            return;
        }

        var index = selectedIndex.Value;
        var worker = _workers[index];
        var nextIndex = index < _workers.Count - 1 ? index : index - 1;
        _workers.RemoveAt(index);
        listWorkers.DataContext.Items.RemoveAt(index);
        _workerListVersion++;
        if (_workers.Count > 0)
            listWorkers.Select(nextIndex);

        AddLog($"Deleting {worker.Name}...");
        try
        {
            await worker.DisposeAsync();
            AddLog($"Deleted {worker.Name}");
        }
        catch (Exception ex)
        {
            AddLog($"Delete {worker.Name} failed: {ex.Message}");
        }
    }

    // Calls a method of WorkerTestProxy on the selected worker and logs the call and the result.
    async void Call(string function, Func<WorkerTestProxy, Task<string>> call)
    {
        var selectedIndex = listWorkers.SelectedIndex;
        if (selectedIndex == null)
        {
            AddLog("Select a worker");
            return;
        }

        var worker = _workers[selectedIndex.Value];
        var start = _clock.ElapsedMilliseconds;
        AddLog($"CALL {worker.Name}.{function}");
        try
        {
            var result = await call(new WorkerTestProxy(worker));
            AddLog($"RETURN {worker.Name}.{function} after {_clock.ElapsedMilliseconds - start} ms"
                + $": {result}");
        }
        catch (Exception ex)
        {
            // A WorkerException carries the type name of the exception thrown on the worker
            var exceptionType = ex is WorkerException workerException
                ? $", ExceptionType={workerException.ExceptionType}" : "";
            AddLog($"FAILED {worker.Name}.{function}: {ex.GetType().Name}: {ex.Message}"
                + exceptionType);
        }
    }

    // Polls each worker for memory information without overlapping polling passes.
    async Task PollWorkerMemoryAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
                for (var index = 0; index < _workers.Count; index++)
                {
                    var version = _workerListVersion;
                    var worker = _workers[index];
                    try
                    {
                        var memory = await new WorkerTestProxy(worker)
                            .GetMemoryInfoAsync(cancellationToken);
                        if (version == _workerListVersion)
                        {
                            listWorkers.DataContext.Items[index].Text
                                = new TextLines($"{worker.Name}: {memory}");
                        }
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        if (version == _workerListVersion)
                            AddLog($"Memory info for {worker.Name} failed: "
                                + $"{ex.GetType().Name}: {ex.Message}");
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    // Stops memory polling when the form is removed from its window.
    public void OnDetach()
    {
        _memoryPollingCancellation.Cancel();
    }

    // Appends a time stamped entry to the log while keeping it within the configured limit.
    void AddLog(string line)
    {
        var log = new List<string>(eventLogText.DataContext.Text ?? []);
        if (log.Count >= MAXIMUM_LOG_ENTRIES)
            log.RemoveAt(0);
        log.Add($"{line}");
        eventLogText.DataContext.Text = new TextLines(log);
    }
}
