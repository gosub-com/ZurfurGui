using System.Diagnostics;

using ZurfurGui.Audio;
using ZurfurGui.Base;
using ZurfurGui.Controls;
using ZurfurGui.Workers;

namespace TestApp;

/// <summary>
/// Manual test form for audio.  It creates a worker with a <see cref="Synthesizer"/> as soon as
/// it is created, and the Start Audio Device button then opens the audio device for that worker.
/// The beep, spin, yield, and delay buttons show how the device behaves, and the status shows the
/// sample count and missed deadlines reported by the worker.
/// </summary>
public partial class FormTestSynthesizer
{
    const int MAXIMUM_LOG_ENTRIES = 10000;
    const int SAMPLE_RATE = 48000;

    // The time the ramp down takes (100 ms) plus margin for the worker, the queue, and the device
    // to play it out.  There is no event to wait for.
    const int RAMP_DOWN_WAIT_MS = 200;

    static readonly int[] s_bufferLengths = [128, 256, 384, 512, 768, 1024];

    readonly CancellationTokenSource _pollingCancellation = new();
    Worker? _worker;
    SynthesizerProxy? _synthesizer;
    AudioDevice? _audioDevice;
    bool _opening;
    bool _detached;
    bool _eventLogEnabled = true;

    // Initializes the form, attaches the handlers, and creates the worker and synthesizer.
    public FormTestSynthesizer()
    {
        InitializeControl();

        buttonStartAudio.Click = ButtonStartAudio_Click;
        buttonStopAudio.Click = ButtonStopAudio_Click;
        buttonStartBeep.Click = () => Call("StartBeep", (t) => t.StartBeepAsync());
        buttonStopBeep.Click = () => Call("StopBeep", (t) => t.StopBeepAsync());
        buttonSpin.Click = () => CallResult("Spin(1000)", (t) => t.SpinAsync(1000));
        buttonYield.Click = () => CallResult("Yield(1000)", (t) => t.YieldAsync(1000));
        buttonDelay.Click = () => CallResult("Delay(1000)", (t) => t.DelayAsync(1000));
        buttonClearMissed.Click = () => Call("ClearMissed", (t) => t.ClearMissedAsync());
        buttonClearLog.ClickSync(() => eventLogText.DataContext.Text = []);
        checkDisableEventLog.DataContext.PropertyChanged += (s, e) =>
        {
            _eventLogEnabled = checkDisableEventLog.DataContext.IsChecked != true;
            View.InvalidateGuiState();
        };
        comboBufferLength.DataContext.PropertyChanged += Combo_PropertyChanged;
        comboQueueSize.DataContext.PropertyChanged += Combo_PropertyChanged;

        _ = CreateWorkerAsync();
        _ = PollAsync(_pollingCancellation.Token);
    }

    /// <summary>
    /// Sets the GUI state that depends on the form's data.
    /// </summary>
    public void SetGuiState()
    {
        var isReady = _worker != null && _synthesizer != null;
        var isDeviceOpen = _audioDevice != null;

        buttonStartAudio.View.IsEnabled = isReady && !isDeviceOpen && !_opening;
        buttonStopAudio.View.IsEnabled = isDeviceOpen;
        buttonStartBeep.View.IsEnabled = isDeviceOpen;
        buttonStopBeep.View.IsEnabled = isDeviceOpen;
        panelSynthCalls.View.IsEnabled = _synthesizer != null;
        eventLog.View.IsEnabled = _eventLogEnabled;
    }

    // Creates the worker and synthesizer.  The Start Audio Device click handler needs them
    // already, because a browser only starts audio from the click itself, before any await.
    async Task CreateWorkerAsync()
    {
        try
        {
            var worker = await Worker.CreateAsync("audio");
            var synthesizer = await SynthesizerProxy.CreateAsync(worker);
            if (_detached)
            {
                await synthesizer.DisposeAsync();
                await worker.DisposeAsync();
                return;
            }
            _worker = worker;
            _synthesizer = synthesizer;
            View.InvalidateGuiState();
            AddLog("Worker and synthesizer are ready");
        }
        catch (Exception ex)
        {
            AddLog($"Create worker failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // Opens the audio device.  The call to OpenAsync must stay the first thing that happens in
    // this handler (no await before it), so a browser sees it as part of the user gesture.
    Task ButtonStartAudio_Click()
    {
        if (_worker == null || _synthesizer == null)
        {
            AddLog("The worker is not ready yet");
            return Task.CompletedTask;
        }
        if (_audioDevice != null || _opening)
        {
            AddLog("The audio device is already open");
            return Task.CompletedTask;
        }

        var bufferLength = SelectedBufferLength();
        var queueSize = SelectedQueueSize();
        Task<AudioDevice> openTask;
        try
        {
            openTask = AudioDevice.OpenAsync(_worker, SAMPLE_RATE, bufferLength, queueSize);
        }
        catch (Exception ex)
        {
            AddLog($"Open audio failed: {ex.GetType().Name}: {ex.Message}");
            return Task.CompletedTask;
        }

        _opening = true;
        View.InvalidateGuiState();
        AddLog($"Opening audio device (buffer length {bufferLength}, queue size {queueSize})...");
        return FinishOpenAsync(openTask);
    }

    // Waits for the device to open and keeps it
    async Task FinishOpenAsync(Task<AudioDevice> openTask)
    {
        try
        {
            var device = await openTask;
            if (_detached)
            {
                await device.DisposeAsync();
                return;
            }
            _audioDevice = device;
            View.InvalidateGuiState();
            AddLog("Audio device is open");
        }
        catch (Exception ex)
        {
            AddLog($"Open audio failed: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            _opening = false;
            View.InvalidateGuiState();
        }
    }

    // Fades the beep out, waits for the fade to be played, then closes the device.
    async Task ButtonStopAudio_Click()
    {
        var device = _audioDevice;
        if (device == null)
        {
            AddLog("The audio device is not open");
            return;
        }

        _audioDevice = null;
        View.InvalidateGuiState();
        AddLog("Closing audio device...");
        try
        {
            if (_synthesizer != null)
            {
                await _synthesizer.StopBeepAsync();
                await Task.Delay(RAMP_DOWN_WAIT_MS);
            }
            await device.DisposeAsync();
            AddLog("Audio device is closed");
        }
        catch (Exception ex)
        {
            AddLog($"Close audio failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // Calls a method of the synthesizer and logs the call and the result
    async Task Call(string function, Func<SynthesizerProxy, Task> call)
    {
        var synthesizer = _synthesizer;
        if (synthesizer == null)
        {
            AddLog("The synthesizer is not ready yet");
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        AddLog($"CALL {function}");
        try
        {
            await call(synthesizer);
            AddLog($"RETURN {function} after {stopwatch.ElapsedMilliseconds} ms");
        }
        catch (Exception ex)
        {
            AddLog($"FAILED {function}: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // Calls a synthesizer method that returns its counter and elapsed time.
    async Task CallResult(string function, Func<SynthesizerProxy, Task<string>> call)
    {
        var synthesizer = _synthesizer;
        if (synthesizer == null)
        {
            AddLog("The synthesizer is not ready yet");
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        AddLog($"CALL {function}");
        try
        {
            var result = await call(synthesizer);
            AddLog($"RETURN {function} after {stopwatch.ElapsedMilliseconds} ms: {result}");
        }
        catch (Exception ex)
        {
            AddLog($"FAILED {function}: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // A combo box changed.  An open device is changed at once, otherwise the next start uses it.
    async void Combo_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != "SelectedIndex" || _audioDevice == null || _synthesizer == null)
            return;

        var bufferLength = SelectedBufferLength();
        var queueSize = SelectedQueueSize();
        AddLog($"SetQueueSize(buffer length {bufferLength}, queue size {queueSize})");
        try
        {
            await _synthesizer.SetQueueSizeAsync(bufferLength, queueSize);
        }
        catch (Exception ex)
        {
            AddLog($"SetQueueSize failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // The buffer length selected in the combo box
    int SelectedBufferLength()
    {
        var index = comboBufferLength.DataContext.SelectedIndex;
        return s_bufferLengths[Math.Clamp(index ?? 5, 0, s_bufferLengths.Length - 1)];
    }

    // The queue size selected in the combo box, which lists 1 to 16
    int SelectedQueueSize()
    {
        return Math.Clamp((comboQueueSize.DataContext.SelectedIndex ?? 3) + 1, 1, 16);
    }

    // 4x per second, shows what the worker and the synthesizer report
    async Task PollAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(0.25), cancellationToken);
                var worker = _worker;
                var synthesizer = _synthesizer;
                if (worker == null || synthesizer == null)
                    continue;
                try
                {
                    var info = await worker.GetInfoAsync(cancellationToken);
                    var status = await synthesizer.GetStatusAsync(cancellationToken);
                    statusText.DataContext.Text = new TextLines(new List<string>
                    {
                        $"Device: {(_audioDevice != null ? "open" : "closed")}",
                        $"Samples: {status.SampleCount}  Missed: {status.MissedDeadlines}  "
                            + $"Gain: {status.Gain:F2}",
                        $"{worker.Name}: GC: {info.Gen2}, {info.Gen1}, {info.Gen0}, "
                            + $"Mem={info.MemoryBytes / 1024 / 1024} MB"
                    });
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    AddLog($"Status failed: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// Stops polling when the form is removed from its window, and closes the device, the
    /// synthesizer, and the worker.
    /// </summary>
    public void OnDetach()
    {
        _detached = true;
        _pollingCancellation.Cancel();
        _ = ShutDownAsync();
    }

    // Disposes in this order: the device, the synthesizer, and the worker
    async Task ShutDownAsync()
    {
        var device = _audioDevice;
        var synthesizer = _synthesizer;
        var worker = _worker;
        _audioDevice = null;
        _synthesizer = null;
        _worker = null;
        try
        {
            if (device != null)
                await device.DisposeAsync();
            if (synthesizer != null)
                await synthesizer.DisposeAsync();
            if (worker != null)
                await worker.DisposeAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Audio shutdown failed: {ex.Message}");
        }
    }

    // Appends an entry to the log while keeping it within the configured limit
    void AddLog(string line)
    {
        var log = new List<string>(eventLogText.DataContext.Text ?? []);
        if (log.Count >= MAXIMUM_LOG_ENTRIES)
            log.RemoveAt(0);
        log.Add(line);
        eventLogText.DataContext.Text = new TextLines(log);
    }
}
