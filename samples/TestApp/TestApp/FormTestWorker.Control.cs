using System.Diagnostics;

using ZurfurGui.Base;
using ZurfurGui.Controls;
using ZurfurGui.Controls.ListBox;
using ZurfurGui.Workers;

namespace TestApp;

/// <summary>
/// Manual test form for workers.  New Worker creates a worker, and the Spin and Delay buttons
/// call a method on the selected worker.  The log shows each call and return along with the thread
/// ids so you can check that every call runs on the same thread and a busy worker queues calls.
/// </summary>
public partial class FormTestWorker
{
    const int MAXIMUM_LOG_ENTRIES = 10000;

    readonly List<Worker> _workers = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    int _nextWorkerId;

    // Initializes the form and attaches the button handlers.
    public FormTestWorker()
    {
        InitializeControl();

        buttonNewWorker.Click += ButtonNewWorker_Click;
        buttonDeleteWorker.Click += ButtonDeleteWorker_Click;
        buttonClearLog.Click += (s, e) => eventLogText.DataContext.Text = new TextLines("No calls yet.");
        listWorkers.SelectionChanged += (s, e) => UpdateCurrentWorker();

        buttonSpin1.Click += (s, e) => Call("Spin 1", 1, (t, n) => t.SpinSecondsAsync(n));
        buttonSpin2.Click += (s, e) => Call("Spin 2", 2, (t, n) => t.SpinSecondsAsync(n));
        buttonSpin5.Click += (s, e) => Call("Spin 5", 5, (t, n) => t.SpinSecondsAsync(n));
        buttonSpin10.Click += (s, e) => Call("Spin 10", 10, (t, n) => t.SpinSecondsAsync(n));
        buttonDelay1.Click += (s, e) => Call("Delay 1", 1, (t, n) => t.DelaySecondsAsync(n));
        buttonDelay2.Click += (s, e) => Call("Delay 2", 2, (t, n) => t.DelaySecondsAsync(n));
        buttonDelay5.Click += (s, e) => Call("Delay 5", 5, (t, n) => t.DelaySecondsAsync(n));
        buttonDelay10.Click += (s, e) => Call("Delay 10", 10, (t, n) => t.DelaySecondsAsync(n));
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

    // Calls a method of RemoteWorkerTest on the selected worker and logs the call and the result.
    async void Call(string label, int seconds, Func<RemoteWorkerTest, int, Task<string>> call)
    {
        var selectedIndex = listWorkers.SelectedIndex;
        if (selectedIndex == null)
        {
            AddLog("Select a worker");
            return;
        }

        var worker = _workers[selectedIndex.Value];
        var start = _clock.ElapsedMilliseconds;
        AddLog($"CALL {label} on {worker.Name} (UI thread {Environment.CurrentManagedThreadId})");
        try
        {
            var result = await call(new RemoteWorkerTest(worker), seconds);
            AddLog($"RETURN {label} on {worker.Name} after {_clock.ElapsedMilliseconds - start} ms "
                + $"(UI thread {Environment.CurrentManagedThreadId}): {result}");
        }
        catch (Exception ex)
        {
            AddLog($"FAILED {label} on {worker.Name}: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // Shows which worker is selected to receive calls.
    void UpdateCurrentWorker()
    {
        var selectedIndex = listWorkers.SelectedIndex;
        currentWorker.DataContext.Text = selectedIndex is int index
            ? new TextLines($"Selected: {_workers[index].Name}")
            : new TextLines("Select a worker");
    }

    // Appends a time stamped entry to the log while keeping it within the configured limit.
    void AddLog(string line)
    {
        var log = new List<string>(eventLogText.DataContext.Text ?? []);
        if (log.Count >= MAXIMUM_LOG_ENTRIES)
            log.RemoveAt(0);
        log.Add($"[{_clock.ElapsedMilliseconds,6} ms] {line}");
        eventLogText.DataContext.Text = new TextLines(log);
    }
}
