using System.Diagnostics;

namespace ZurfurGui.Audio;

/// <summary>
/// Worker side of the audio device.  There is one source per worker, which in practice is one per
/// application.  A synthesizer registers itself with <see cref="Set"/> in its constructor (which
/// runs on the worker), and reads the current configuration while it fills buffers.  The state
/// is per worker, so it is thread local.
/// </summary>
public static class AudioSource
{
    // Number of frames in one hardware tick (the browser's render quantum).  Misses are counted
    // in these.
    internal const int QUANTUM_FRAMES = 128;

    // Errors from a failing source are written at most this often
    const long ERROR_LOG_INTERVAL_MS = 1000;

    [ThreadStatic] static IAudioSource? s_source;
    [ThreadStatic] static int s_sampleRate;
    [ThreadStatic] static int s_bufferLength;
    [ThreadStatic] static int s_queueSize;
    [ThreadStatic] static long s_lastErrorTick;

    // The platform start function sets this.  It changes the queue of the open device.  It is
    // called on the worker, after the new values are stored.
    internal static Action<int, int>? PlatformSetQueueSize { get; set; }

    /// <summary>
    /// The sample rate of the open device, or 0 until a device is open.  Read it in
    /// <see cref="IAudioSource.FillBuffer"/> and not in the constructor, because the device may
    /// not be open yet.
    /// </summary>
    public static int SampleRate => s_sampleRate;

    /// <summary>
    /// The number of frames (left and right pairs) in each buffer, or 0 until a device is open.
    /// </summary>
    public static int BufferLength => s_bufferLength;

    /// <summary>
    /// The number of buffers that circulate between the synthesizer and the device, or 0 until a
    /// device is open.
    /// </summary>
    public static int QueueSize => s_queueSize;

    /// <summary>
    /// Registers the synthesizer that supplies the audio for this worker, or removes it when
    /// null.  Call it from the synthesizer's constructor and from its <c>Dispose</c>.  Until a
    /// source is set, buffers are filled with silence.
    /// </summary>
    public static void Set(IAudioSource? source) => s_source = source;

    /// <summary>
    /// Changes the buffer length and queue size of the open device.  Call it on the worker,
    /// typically from <see cref="IAudioSource.MissedDeadline"/>.  The active platform backend
    /// determines when the change takes effect and how already-generated buffers are handled.
    /// Throws <see cref="ArgumentOutOfRangeException"/> for invalid values and
    /// <see cref="InvalidOperationException"/> when no device is open for this worker.
    /// </summary>
    public static void SetQueueSize(int bufferLength, int queueSize)
    {
        Validate(bufferLength, queueSize);
        if (s_sampleRate == 0)
            throw new InvalidOperationException("No audio device is open for this worker");
        s_bufferLength = bufferLength;
        s_queueSize = queueSize;
        PlatformSetQueueSize?.Invoke(bufferLength, queueSize);
    }

    // Throws if the buffer length or queue size is not one of the allowed values
    internal static void Validate(int bufferLength, int queueSize)
    {
        if (bufferLength != 128 && bufferLength != 256 && bufferLength != 384
            && bufferLength != 512 && bufferLength != 768 && bufferLength != 1024)
            throw new ArgumentOutOfRangeException(nameof(bufferLength), bufferLength,
                "The buffer length must be 128, 256, 384, 512, 768, or 1024");
        if (queueSize < 1 || queueSize > 16)
            throw new ArgumentOutOfRangeException(nameof(queueSize), queueSize,
                "The queue size must be 1 to 16");
    }

    // The platform calls this on the worker when a device opens
    internal static void Configure(int sampleRate, int bufferLength, int queueSize)
    {
        s_sampleRate = sampleRate;
        s_bufferLength = bufferLength;
        s_queueSize = queueSize;
    }

    // The platform calls this on the worker when the device closes
    internal static void Reset()
    {
        s_sampleRate = 0;
        s_bufferLength = 0;
        s_queueSize = 0;
    }

    // Asks the source to fill the two channels.  Both are cleared when there is no source or
    // the source throws, so a failing synthesizer is silent and the audio keeps running.
    internal static void Fill(Span<float> left, Span<float> right)
    {
        var source = s_source;
        if (source != null)
        {
            try
            {
                source.FillBuffer(left, right);
                return;
            }
            catch (Exception e)
            {
                LogError(e);
            }
        }
        left.Clear();
        right.Clear();
    }

    // Tells the source that the device played silence.  Does nothing when there is no source.
    // The count is in quanta of 128 frames, and the platform follows the episode rules
    // described in IAudioSource.MissedDeadline.
    internal static void Missed(int count)
    {
        var source = s_source;
        if (source == null)
            return;
        try
        {
            source.MissedDeadline(count);
        }
        catch (Exception e)
        {
            LogError(e);
        }
    }

    // A failing source is called for every buffer, so the error is written once a second
    static void LogError(Exception e)
    {
        var now = Environment.TickCount64;
        if (s_lastErrorTick != 0 && now - s_lastErrorTick < ERROR_LOG_INTERVAL_MS)
            return;
        s_lastErrorTick = now;
        var text = $"Audio source failed: {e.GetType().Name}: {e.Message}";
        Console.Error.WriteLine(text);
        Debug.WriteLine(text);
    }
}
