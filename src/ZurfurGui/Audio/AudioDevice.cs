using ZurfurGui.Platform;
using ZurfurGui.Workers;

namespace ZurfurGui.Audio;

/// <summary>
/// UI side of the audio device.  Opens the device on behalf of a worker, whose synthesizer
/// (see <see cref="IAudioSource"/>) then supplies the samples.  Samples never pass through the
/// calling thread.  Only one device can be open at a time in an application.  In a browser,
/// <see cref="OpenAsync"/> must be called from a user gesture, before the first <c>await</c> of
/// the click or key handler, and the worker must already exist (see docs/audio.md).
/// </summary>
public sealed class AudioDevice : IAsyncDisposable
{
    const int SUPPORTED_SAMPLE_RATE = 48000;

    // The platform start function replaces this.  It is never replaced inside a browser web
    // worker, so a worker can't open a device.
    internal static Func<Worker, int, int, int, Task<OsAudio>> PlatformFactory { get; set; }
        = (_, _, _, _) => throw new InvalidOperationException(
            "Audio is not available here.  Start the application with WinStart.Start or "
            + "BrowserStart.Start.  A browser worker can't open an audio device.");

    static readonly object s_lock = new();
    static bool s_isOpen;

    readonly OsAudio _os;
    readonly CancellationTokenRegistration _workerDisposed;
    int _disposed;

    AudioDevice(Worker worker, OsAudio os)
    {
        _os = os;
        // Close the device if the worker is disposed first.  This runs at once if it already was.
        _workerDisposed = worker.DisposedToken.Register(() => _ = DisposeAsync().AsTask());
    }

    /// <summary>
    /// Opens the audio device for the worker.  The sample rate must be 48000, the buffer length
    /// (frames per buffer) 128, 256, 384, 512, 768, or 1024, and the queue size (buffers in
    /// circulation) 1 to 16, or <see cref="ArgumentOutOfRangeException"/> is thrown.  Latency is
    /// roughly queueSize * bufferLength / sampleRate plus the platform's own latency.  Throws
    /// <see cref="InvalidOperationException"/> if a device is already open.  Dispose the device
    /// before its worker.
    /// </summary>
    /// <remarks>
    /// This is deliberately not an <c>async</c> method.  The platform factory is called before
    /// it returns, so a browser opens its audio context while the user gesture is still valid.
    /// </remarks>
    public static Task<AudioDevice> OpenAsync(Worker worker, int sampleRate, int bufferLength,
        int queueSize)
    {
        ArgumentNullException.ThrowIfNull(worker);
        if (sampleRate != SUPPORTED_SAMPLE_RATE)
            throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate,
                "Only a sample rate of 48000 is supported");
        AudioSource.Validate(bufferLength, queueSize);
        worker.DisposedToken.ThrowIfCancellationRequested();

        lock (s_lock)
        {
            if (s_isOpen)
                throw new InvalidOperationException("An audio device is already open");
            s_isOpen = true;
        }

        Task<OsAudio> osTask;
        try
        {
            osTask = PlatformFactory(worker, sampleRate, bufferLength, queueSize);
        }
        catch
        {
            Release();
            throw;
        }
        return FinishOpenAsync(worker, osTask);
    }

    /// <summary>
    /// Stops the device.  Safe to call more than once.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _workerDisposed.Dispose();
        try
        {
            await _os.DisposeAsync();
        }
        finally
        {
            Release();
        }
    }

    // Waits for the platform to open the device
    static async Task<AudioDevice> FinishOpenAsync(Worker worker, Task<OsAudio> osTask)
    {
        OsAudio os;
        try
        {
            os = await osTask;
        }
        catch
        {
            Release();
            throw;
        }
        return new AudioDevice(worker, os);
    }

    // Allows another device to be opened
    static void Release()
    {
        lock (s_lock)
            s_isOpen = false;
    }
}
