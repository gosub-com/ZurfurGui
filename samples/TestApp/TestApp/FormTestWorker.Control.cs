using System.Diagnostics;

using ZurfurGui.Base;
using ZurfurGui.Controls;
using ZurfurGui.Controls.ListBox;
using ZurfurGui.Workers;

namespace TestApp;

/// <summary>
/// Manual test form for workers.  New Worker creates a worker, Create Remote Object creates a
/// <see cref="WorkerTest"/> in the selected worker, and the Spin, Yield, and Delay buttons call
/// a method on the selected object.  The log shows each call and return so you can check how
/// calls run and whether a busy worker queues calls.  The worker list shows the object count
/// reported by the worker, which should match the number of objects listed here.
/// </summary>
public partial class FormTestWorker
{
    const int MAXIMUM_LOG_ENTRIES = 10000;

    // A worker and the remote objects this form created in it
    sealed class WorkerItem
    {
        public WorkerItem(Worker worker) => Worker = worker;
        public Worker Worker { get; }
        public List<WorkerTestProxy> Objects { get; } = new();
    }

    readonly List<WorkerItem> _workers = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly CancellationTokenSource _memoryPollingCancellation = new();
    int _nextWorkerId;
    int _workerListVersion;
    bool _eventLogEnabled = true;

    // Initializes the form and attaches the button handlers.
    public FormTestWorker()
    {
        InitializeControl();

        buttonNewWorker.Click = ButtonNewWorker_Click;
        buttonDeleteWorker.Click = ButtonDeleteWorker_Click;
        buttonCreateObject.Click = ButtonCreateObject_Click;
        buttonDeleteObject.Click = ButtonDeleteObject_Click;
        listWorkers.SelectionChanged += (s, e) => RefillObjects();
        listObjects.SelectionChanged += (s, e) => View.InvalidateGuiState();
        buttonClearLog.ClickSync(() => eventLogText.DataContext.Text = []);

        buttonSpin1.Click = () => Call("Spin(1)", (t) => t.SpinAsync(1));
        buttonSpin5.Click = () => Call("Spin(5)", (t) => t.SpinAsync(5));
        buttonSpin10.Click = () => Call("Spin(10)", (t) => t.SpinAsync(10));
        buttonYield1.Click = () => Call("Yield(1)", (t) => t.YieldAsync(1));
        buttonYield5.Click = () => Call("Yield(5)", (t) => t.YieldAsync(5));
        buttonYield10.Click = () => Call("Yield(10)", (t) => t.YieldAsync(10));
        buttonDelay1.Click = () => Call("Delay(1)", (t) => t.DelayAsync(1));
        buttonDelay5.Click = () => Call("Delay(5)", (t) => t.DelayAsync(5));
        buttonDelay10.Click = () => Call("Delay(10)", (t) => t.DelayAsync(10));
        buttonMultiArgTest.Click = () =>
            Call("MultiArgTest(hello, 3)", (t) => t.MultiArgTestAsync("hello", 3));
        buttonThrowTest1.Click = () => Call("ThrowTest1()", (t) => t.ThrowTest1Async());
        buttonThrowTest2.Click = () => Call("ThrowTest2()", (t) => t.ThrowTest2Async());

        buttonSlowCommand.Click = ButtonSlowCommand_Click;
        checkDisableEventLog.DataContext.PropertyChanged += (s, e) =>
        {
            _eventLogEnabled = checkDisableEventLog.DataContext.IsChecked != true;
            View.InvalidateGuiState();
        };

        _ = ButtonNewWorker_Click();
        _ = PollWorkerMemoryAsync(_memoryPollingCancellation.Token);
    }

    /// <summary>
    /// Sets the GUI state that depends on the form's data.
    /// </summary>
    public void SetGuiState()
    {
        var hasWorker = SelectedWorker() != null;
        var hasObject = SelectedObject() != null;

        buttonDeleteWorker.View.IsEnabled = hasWorker;
        buttonCreateObject.View.IsEnabled = hasWorker;
        buttonDeleteObject.View.IsEnabled = hasObject;
        panelObjectCalls.View.IsEnabled = hasObject;
        buttonMultiArgTest.View.IsEnabled = hasObject;
        buttonThrowTest1.View.IsEnabled = hasObject;
        buttonThrowTest2.View.IsEnabled = hasObject;
        eventLog.View.IsEnabled = _eventLogEnabled;
    }

    // A slow command, to see that the button is disabled while it runs.
    async Task ButtonSlowCommand_Click()
    {
        AddLog("Slow command started");
        await Task.Delay(3000);
        AddLog("Slow command finished");
    }

    // Creates a new worker and selects it in the worker list.
    async Task ButtonNewWorker_Click()
    {
        var name = $"worker{++_nextWorkerId}";
        AddLog($"Creating {name}...");
        try
        {
            var worker = await Worker.CreateAsync(name);
            _workers.Add(new WorkerItem(worker));
            listWorkers.DataContext.Items.Add(new ListBoxItemTextData
            {
                Text = new TextLines(name)
            });
            _workerListVersion++;
            listWorkers.Select(_workers.Count - 1);
            View.InvalidateGuiState();
            AddLog($"Created {name}");
        }
        catch (Exception ex)
        {
            AddLog($"Create {name} failed: {ex.Message}");
        }
    }

    // Removes and disposes the selected worker, selecting its next neighbor when available.
    async Task ButtonDeleteWorker_Click()
    {
        var selectedIndex = listWorkers.SelectedIndex;
        if (selectedIndex == null)
        {
            AddLog("Select a worker");
            return;
        }

        var index = selectedIndex.Value;
        var worker = _workers[index].Worker;
        var nextIndex = index < _workers.Count - 1 ? index : index - 1;
        _workers.RemoveAt(index);
        listWorkers.DataContext.Items.RemoveAt(index);
        _workerListVersion++;
        if (_workers.Count > 0)
            listWorkers.Select(nextIndex);
        View.InvalidateGuiState();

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

    // Creates a remote object in the selected worker, adds it to the object list and selects it.
    async Task ButtonCreateObject_Click()
    {
        var item = SelectedWorker();
        if (item == null)
        {
            AddLog("Select a worker");
            return;
        }

        var name = item.Worker.Name;
        AddLog($"Creating object in {name}...");
        try
        {
            var proxy = await WorkerTestProxy.CreateAsync(item.Worker);
            item.Objects.Add(proxy);
            AddLog($"Created {name}/{proxy.Id}");
            if (SelectedWorker() == item)
            {
                AddObjectItem(proxy);
                listObjects.Select(item.Objects.Count - 1);
            }
            View.InvalidateGuiState();
        }
        catch (Exception ex)
        {
            AddLog($"Create object in {name} failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // Removes the selected remote object from the list, then deletes it in the worker.  Calls
    // that are still pending on it are cancelled at once.
    async Task ButtonDeleteObject_Click()
    {
        var item = SelectedWorker();
        var selectedIndex = listObjects.SelectedIndex;
        if (item == null || selectedIndex == null || selectedIndex.Value >= item.Objects.Count)
        {
            AddLog("Select a remote object");
            return;
        }

        var index = selectedIndex.Value;
        var proxy = item.Objects[index];
        var name = $"{item.Worker.Name}/{proxy.Id}";
        item.Objects.RemoveAt(index);
        RefillObjects();
        listObjects.SelectNearest(index);
        View.InvalidateGuiState();

        AddLog($"Deleting {name}...");
        try
        {
            await proxy.DisposeAsync();
            AddLog($"Deleted {name}");
        }
        catch (Exception ex)
        {
            AddLog($"Delete {name} failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // Calls a method of the selected remote object and logs the call and the result.
    async Task Call(string function, Func<WorkerTestProxy, Task<string>> call)
    {
        var item = SelectedWorker();
        var selectedIndex = listObjects.SelectedIndex;
        if (item == null || selectedIndex == null || selectedIndex.Value >= item.Objects.Count)
        {
            AddLog("Select a remote object");
            return;
        }

        var proxy = item.Objects[selectedIndex.Value];
        var name = $"{item.Worker.Name}/{proxy.Id}";
        var start = _clock.ElapsedMilliseconds;
        AddLog($"CALL {name}.{function}");
        try
        {
            var result = await call(proxy);
            AddLog($"RETURN {name}.{function} after {_clock.ElapsedMilliseconds - start} ms"
                + $": {result}");
        }
        catch (Exception ex)
        {
            // A WorkerException carries the type name of the exception thrown on the worker
            var exceptionType = ex is WorkerException workerException
                ? $", ExceptionType={workerException.ExceptionType}" : "";
            AddLog($"FAILED {name}.{function}: {ex.GetType().Name}: {ex.Message}"
                + exceptionType);
        }
    }

    // The worker selected in the worker list, or null
    WorkerItem? SelectedWorker()
    {
        var index = listWorkers.SelectedIndex;
        return index != null && index.Value < _workers.Count ? _workers[index.Value] : null;
    }

    // The remote object selected in the object list, or null
    WorkerTestProxy? SelectedObject()
    {
        var item = SelectedWorker();
        var index = listObjects.SelectedIndex;
        return item != null && index != null && index.Value < item.Objects.Count
            ? item.Objects[index.Value] : null;
    }

    // Shows the objects of the selected worker in the object list
    void RefillObjects()
    {
        listObjects.DataContext.Items.Clear();
        var item = SelectedWorker();
        if (item != null)
        {
            foreach (var proxy in item.Objects)
                AddObjectItem(proxy);
            listObjects.SelectNearest(item.Objects.Count - 1);
        }
        View.InvalidateGuiState();
    }

    // Adds one remote object to the object list
    void AddObjectItem(WorkerTestProxy proxy)
    {
        listObjects.DataContext.Items.Add(new ListBoxItemTextData
        {
            Text = new TextLines($"Id {proxy.Id}")
        });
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
                    var item = _workers[index];
                    var worker = item.Worker;
                    try
                    {
                        var info = await worker.GetInfoAsync(cancellationToken);
                        if (version == _workerListVersion)
                        {
                            // A count that differs from the list means a leak or a failed delete
                            var local = item.Objects.Count;
                            var objects = info.ObjectCount == local
                                ? $"{local}" : $"{info.ObjectCount} (list has {local})";
                            listWorkers.DataContext.Items[index].Text = new TextLines(
                                $"{worker.Name}: objects={objects}, "
                                + $"GC: {info.Gen2}, {info.Gen1}, {info.Gen0}, "
                                + $"Mem={info.MemoryBytes / 1024 / 1024} MB");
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
