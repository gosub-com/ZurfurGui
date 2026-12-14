using System.Diagnostics;
using MemoryPack;
using ZurfurGui.Audio;
using ZurfurGui.Workers;

namespace TestApp;

/// <summary>
/// The simplest possible synthesizer, for testing audio on each platform.  It lives in a worker
/// and plays a 440 Hz sine in both channels, which starts and stops with a short gain ramp so it
/// doesn't click.  It is a sample and not a real synthesizer.
/// </summary>
public sealed class Synthesizer : IAudioSource, IDisposable
{
    const float FREQUENCY = 440f;
    const float AMPLITUDE = 0.2f;
    const float RAMP_SECONDS = 0.1f;

    long _sampleCount;
    long _missedDeadlines;
    float _phase;
    float _gain;
    float _gainTarget;

    /// <summary>
    /// Creates the synthesizer in the worker and makes it the audio source of that worker.  The
    /// output is empty until <see cref="StartBeep"/> is called.
    /// </summary>
    public Synthesizer()
    {
        AudioSource.Set(this);
    }

    /// <summary>
    /// Fills both channels with the sine, scaled by the gain.  Each frame moves the gain one step
    /// toward its target, so a full ramp takes 100 ms.
    /// </summary>
    public void FillBuffer(Span<float> left, Span<float> right)
    {
        var step = 1f / (RAMP_SECONDS * AudioSource.SampleRate);
        var phaseStep = 2f * MathF.PI * FREQUENCY / AudioSource.SampleRate;
        for (var i = 0; i < left.Length; i++)
        {
            if (_gain < _gainTarget)
                _gain = MathF.Min(_gain + step, _gainTarget);
            else if (_gain > _gainTarget)
                _gain = MathF.Max(_gain - step, _gainTarget);

            var sample = MathF.Sin(_phase) * AMPLITUDE * _gain;
            left[i] = sample;
            right[i] = sample;
            _phase += phaseStep;
            if (_phase >= 2f * MathF.PI)
                _phase -= 2f * MathF.PI;
        }
        _sampleCount += left.Length;
    }

    /// <summary>
    /// Adds the missed render quanta to the total.  A real synthesizer might respond by making its
    /// sound simpler.  Each audio episode that misses its deadline is reported in pieces that
    /// add up to the number of quanta missed (see docs/audio.md), so adding them is correct.
    /// </summary>
    public void MissedDeadline(int count)
    {
        _missedDeadlines += count;
    }

    /// <summary>
    /// Stops being the audio source of the worker.
    /// </summary>
    public void Dispose()
    {
        AudioSource.Set(null);
    }

    /// <summary>
    /// Ramps the beep up from wherever it is now.
    /// </summary>
    [WorkerMethod]
    public void StartBeep()
    {
        _gainTarget = 1;
    }

    /// <summary>
    /// Ramps the beep down from wherever it is now.
    /// </summary>
    [WorkerMethod]
    public void StopBeep()
    {
        _gainTarget = 0;
    }

    /// <summary>
    /// Changes the buffer length and queue size of the running device.
    /// </summary>
    [WorkerMethod]
    public void SetQueueSize(int bufferLength, int queueSize)
    {
        AudioSource.SetQueueSize(bufferLength, queueSize);
    }

    /// <summary>
    /// Returns the sample count, the number of missed render quanta, and the current gain.
    /// </summary>
    [WorkerMethod]
    public SynthesizerStatus GetStatus()
    {
        return new SynthesizerStatus
        {
            SampleCount = _sampleCount,
            MissedDeadlines = _missedDeadlines,
            Gain = _gain
        };
    }

    /// <summary>
    /// Sets the missed deadline count back to zero.  The sample count is not reset.
    /// </summary>
    [WorkerMethod]
    public void ClearMissed()
    {
        _missedDeadlines = 0;
    }

    /// <summary>
    /// Keeps the worker busy without yielding, so the audio can't be filled.
    /// </summary>
    [WorkerMethod]
    public string Spin(int milliseconds)
    {
        var stopwatch = Stopwatch.StartNew();
        var number = 0;
        while (stopwatch.ElapsedMilliseconds < milliseconds)
        {
            number++;
        }
        return DescribeCall("Spin", milliseconds, number, stopwatch);
    }

    /// <summary>
    /// Keeps the worker busy but yields each time, so it can still fill the audio.
    /// </summary>
    [WorkerMethod]
    public async Task<string> YieldAsync(int milliseconds)
    {
        var number = 0;
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < milliseconds)
        {
            number++;
            await Task.Yield();
        }
        return DescribeCall("Yield", milliseconds, number, stopwatch);
    }

    /// <summary>
    /// Keeps the worker busy while waiting in 1 ms increments, allowing other work to run.
    /// </summary>
    [WorkerMethod]
    public async Task<string> DelayAsync(int milliseconds)
    {
        var number = 0;
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < milliseconds)
        {
            number++;
            await Task.Delay(1);
        }
        return DescribeCall("Delay", milliseconds, number, stopwatch);
    }

    // Formats the worker name, loop count, and elapsed time for a test operation.
    string DescribeCall(string method, int milliseconds, int number, Stopwatch stopwatch)
    {
        return $"{Worker.CurrentName}.{method}({milliseconds}), counts={number} "
            + $"in {stopwatch.ElapsedMilliseconds} ms";
    }
}

/// <summary>
/// The state of the <see cref="Synthesizer"/>, sent to the form that shows it.
/// </summary>
[MemoryPackable]
public partial class SynthesizerStatus
{
    public long SampleCount { get; set; }
    public long MissedDeadlines { get; set; }
    public float Gain { get; set; }
}
