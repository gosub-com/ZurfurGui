using System.Diagnostics;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using ZurfurGui.Audio;
using ZurfurGui.Platform;
using ZurfurGui.Workers;

namespace ZurfurGui.Windows;

/// <summary>
/// Plays the audio of a worker's <see cref="IAudioSource"/> on Windows using NAudio and WinMM.
/// It mirrors the browser: a queue of fixed size buffers circulates between the device and the
/// worker thread, and a buffer goes back to the worker for refilling as soon as the device has
/// copied its last sample.  The synthesizer therefore runs only on the worker thread, one call
/// at a time, exactly as in the browser.  The queued buffers are planar (left channel, then right
/// channel) like the synthesizer's, and are interleaved when the device reads them.  Copying and
/// garbage are accepted here, because simple and safe code matters most on Windows.
/// </summary>
internal sealed class WindowsAudio : OsAudio, ISampleProvider
{
    // WinMM asks for a large chunk at once (about half the latency), which is far more than a
    // small queue holds.  When the queue runs dry the device thread waits this long in total, per
    // chunk, for the worker to return buffers before it plays silence.
    const int WAIT_BUDGET_MS = 20;
    const int BUFFER_MS = 50;       // Two buffers of this size make about 100 ms of latency
    const int BUFFER_COUNT = 2;
    const int SAMPLE_RATE = 48000;

    // There is only one device at a time.  The worker side hook finds it here.
    static WindowsAudio? s_current;

    readonly object _lock = new();  // Guards everything below that is shared with the worker
    readonly ThreadWorker _thread;
    readonly Queue<float[]> _ready = new();
    readonly int _initialBufferLength;
    readonly int _initialQueueSize;
    WaveOut? _waveOut;
    float[]? _current;          // The buffer being played, and the frame index of the next sample
    int _position;
    int _generation = 1;        // Changes whenever the queue size changes; stale buffers are dropped
    bool _primed;               // True once queueSize buffers of this generation have arrived
    bool _missing;              // The previous chunk was missed (an episode is going)
    int _pending;               // Quanta missed in this episode and not yet reported
    bool _closed;

    /// <summary>
    /// The format of the samples that <see cref="Read"/> supplies: 32 bit float, stereo, 48 kHz.
    /// </summary>
    public WaveFormat WaveFormat { get; } =
        WaveFormat.CreateIeeeFloatWaveFormat(SAMPLE_RATE, 2);

    WindowsAudio(ThreadWorker thread, int bufferLength, int queueSize)
    {
        _thread = thread;
        _initialBufferLength = bufferLength;
        _initialQueueSize = queueSize;
    }

    /// <summary>
    /// Opens the device.  This is the factory that <c>WinStart.Start</c> gives to
    /// <see cref="AudioDevice"/>.
    /// </summary>
    public static async Task<OsAudio> Create(Worker worker, int sampleRate, int bufferLength,
        int queueSize)
    {
        if (worker.Os is not ThreadWorker thread)
            throw new InvalidOperationException("The worker doesn't run on a thread");
        var audio = new WindowsAudio(thread, bufferLength, queueSize);
        s_current = audio;
        try
        {
            await audio.StartAsync(worker.DisposedToken);
        }
        catch
        {
            await audio.DisposeAsync();
            throw;
        }
        return audio;
    }

    // Configures the worker and fills the first buffers on the worker thread, and then starts
    // the device so that it never sees an empty queue at the start.
    async Task StartAsync(CancellationToken workerDisposed)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = workerDisposed.Register(
            () => started.TrySetCanceled(workerDisposed));
        _thread.Post(() =>
        {
            try
            {
                AudioSource.Configure(SAMPLE_RATE, _initialBufferLength, _initialQueueSize);
                FillPool(_generation, _initialBufferLength, _initialQueueSize);
                started.TrySetResult();
            }
            catch (Exception e)
            {
                started.TrySetException(e);
            }
        });
        await started.Task;

        _waveOut = new WaveOut { BufferMilliseconds = BUFFER_MS, NumberOfBuffers = BUFFER_COUNT };
        _waveOut.Init(new SampleToWaveProvider16(this));
        _waveOut.Play();
    }

    /// <summary>
    /// Stops and disposes the device, empties the queue, and resets the worker's audio state
    /// (unless the worker is already gone).
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        lock (_lock)
        {
            if (_closed)
                return;
            _closed = true;
            _ready.Clear();
            _current = null;
            Monitor.PulseAll(_lock);    // Wakes a Read that is waiting for the worker
        }
        Interlocked.CompareExchange(ref s_current, null, this);

        var waveOut = _waveOut;
        if (waveOut != null)
        {
            // Stopping waits for the device thread, so keep it off the caller's thread
            await Task.Run(() =>
            {
                waveOut.Stop();
                waveOut.Dispose();
            });
        }
        _thread.Post(AudioSource.Reset);
    }

    /// <summary>
    /// Runs on the worker thread (the synthesizer called <see cref="AudioSource.SetQueueSize"/>).
    /// This is the hook that <c>WinStart.Start</c> gives to <see cref="AudioSource"/>.
    /// </summary>
    public static void SetQueueSize(int bufferLength, int queueSize)
        => s_current?.Reconfigure(bufferLength, queueSize);

    /// <summary>
    /// Called on the device thread, and asks for as many samples (left and right interleaved)
    /// as the span holds.  Always supplies all of them, because stopping short would end playback.
    /// The queued buffers are planar, so this is where the channels are interleaved.
    /// </summary>
    public int Read(Span<float> buffer)
    {
        var count = buffer.Length;
        var deadline = Stopwatch.GetTimestamp()
            + Stopwatch.Frequency * WAIT_BUDGET_MS / 1000;
        var written = 0;        // Floats written, always a whole number of frames
        bool counted;
        lock (_lock)
        {
            var generation = _generation;
            var wasPrimed = _primed && !_closed;
            while (wasPrimed && count - written >= 2)
            {
                var current = _current;
                if (current == null)
                {
                    if (!_ready.TryDequeue(out current))
                    {
                        // Out of data.  Wait for the worker to return buffers, but not for long
                        var remainingMs = (deadline - Stopwatch.GetTimestamp()) * 1000.0
                            / Stopwatch.Frequency;
                        if (_closed || remainingMs <= 0)
                            break;
                        Monitor.Wait(_lock, (int)Math.Ceiling(remainingMs));
                        if (generation != _generation || !_primed)
                            break;      // The queue size changed while waiting
                        continue;
                    }
                    _current = current;
                    _position = 0;
                }

                // The buffer holds the left channel and then the right channel
                var frames = current.Length / 2;
                var take = Math.Min((count - written) / 2, frames - _position);
                var left = current.AsSpan(_position, take);
                var right = current.AsSpan(frames + _position, take);
                var target = buffer.Slice(written, 2 * take);
                for (var i = 0; i < take; i++)
                {
                    target[2 * i] = left[i];
                    target[2 * i + 1] = right[i];
                }
                written += 2 * take;
                _position += take;
                if (_position >= frames)
                    Recycle(current, generation);
            }

            // A change of the queue size while reading is not a miss, and neither is a queue
            // that isn't primed yet or a closed device
            counted = wasPrimed && generation == _generation && _primed && !_closed;
            if (counted)
                CountMisses((count - written) / 2);
        }

        // WinMM keeps playing what it gets, so silence fills whatever the worker didn't supply.
        // This is a missed deadline.  Silence is the simplest thing to play and not the best
        // one, and this should be improved in the future.
        if (written < count)
            buffer.Slice(written).Clear();
        return count;
    }

    // Hands the used buffer back to the worker thread for refilling.  Call with the lock held.
    void Recycle(float[] used, int generation)
    {
        _current = null;
        _thread.Post(() => Refill(used, generation));
    }

    // Counts misses and reports them.  Call with the lock held.
    //
    // The rules are the same as in the browser's worklet: the first missed quantum of an episode
    // is reported at once as 1.  If the next quantum is fully supplied nothing more is said.
    // Otherwise the further missed quanta are only counted, and reported in one call when the
    // episode ends (the next chunk that is fully supplied).  The unit is a quantum of 128 frames
    // (2.7 ms at 48 kHz), so the silent frames of the chunk are rounded up to quanta, and the
    // counts of an episode add up to its total.
    void CountMisses(int silentFrames)
    {
        if (silentFrames > 0)
        {
            var quanta = (silentFrames + AudioSource.QUANTUM_FRAMES - 1) / AudioSource.QUANTUM_FRAMES;
            if (!_missing)
            {
                _missing = true;
                _pending += quanta - 1;
                ReportMissed(1);
            }
            else
            {
                _pending += quanta;
            }
        }
        else if (_missing)
        {
            _missing = false;
            if (_pending > 0)
                ReportMissed(_pending);
            _pending = 0;
        }
    }

    // Tells the synthesizer on its own thread
    void ReportMissed(int count) => _thread.Post(() => AudioSource.Missed(count));

    // Worker thread.  Fills a buffer that the device has used up and puts it back in the queue.
    // A buffer of an older generation belongs to a queue that was replaced, so it is dropped.
    void Refill(float[] buffer, int generation)
    {
        lock (_lock)
        {
            if (_closed || generation != _generation)
                return;
        }
        AudioSource.Fill(buffer.AsSpan(0, buffer.Length / 2), buffer.AsSpan(buffer.Length / 2));
        lock (_lock)
        {
            if (_closed || generation != _generation)
                return;
            _ready.Enqueue(buffer);
            Monitor.Pulse(_lock);
        }
    }

    // Worker thread.  Replaces the queue with new buffers of the new size.  Until the new queue
    // is full the device plays silence without counting misses.
    void Reconfigure(int bufferLength, int queueSize)
    {
        int generation;
        lock (_lock)
        {
            if (_closed)
                return;
            generation = ++_generation;
            _ready.Clear();
            _current = null;
            _primed = false;
            _missing = false;
            _pending = 0;
        }
        FillPool(generation, bufferLength, queueSize);
    }

    // Worker thread.  Fills queueSize new buffers, and then the queue is primed.  Gives up if
    // the queue size changes again or the device closes while it is working.
    void FillPool(int generation, int bufferLength, int queueSize)
    {
        for (var i = 0; i < queueSize; i++)
        {
            var buffer = new float[2 * bufferLength];   // Left channel, then right channel
            AudioSource.Fill(buffer.AsSpan(0, bufferLength), buffer.AsSpan(bufferLength));
            lock (_lock)
            {
                if (_closed || generation != _generation)
                    return;
                _ready.Enqueue(buffer);
                Monitor.Pulse(_lock);
            }
        }
        lock (_lock)
        {
            if (!_closed && generation == _generation)
                _primed = true;
        }
    }
}
