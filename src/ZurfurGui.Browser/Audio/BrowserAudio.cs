using System.Runtime.InteropServices.JavaScript;
using ZurfurGui.Audio;
using ZurfurGui.Browser.Interop;
using ZurfurGui.Platform;
using ZurfurGui.Workers;

namespace ZurfurGui.Browser;

/// <summary>
/// An audio device in a browser.  The main thread creates the audio context and worklet, hands
/// one end of a message channel to the worklet and the other to the worker, and is then no
/// longer involved.  The samples travel between the worker and the worklet directly.
/// </summary>
internal sealed class BrowserAudio : OsAudio
{
    readonly int _audioId;
    bool _disposed;

    BrowserAudio(int audioId)
    {
        _audioId = audioId;
    }

    /// <summary>
    /// Opens the device.  This is the factory that <c>BrowserStart.Start</c> gives to
    /// <see cref="AudioDevice"/>.  It is not <c>async</c> so that the JavaScript call, which
    /// creates and resumes the audio context, is made before it returns and so inside the user
    /// gesture.
    /// </summary>
    public static Task<OsAudio> Create(Worker worker, int sampleRate, int bufferLength,
        int queueSize)
    {
        if (worker.Os is not BrowserWorker browserWorker)
            throw new InvalidOperationException("The worker doesn't run in a web worker");
        var open = AudioInterop.OpenAudio(browserWorker.WorkerId, sampleRate, bufferLength,
            queueSize);
        return Finish(open);
    }

    /// <summary>
    /// Closes the audio context.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;
        try
        {
            await AudioInterop.CloseAudio(_audioId);
        }
        catch (JSException)
        {
            // Closing a context that is already closed, or a page that is going away
        }
    }

    // A JavaScript failure carries a message that explains what is wrong (for example, that
    // audio needs HTTPS), so it is passed on as an ordinary exception
    static async Task<OsAudio> Finish(Task<int> open)
    {
        try
        {
            return new BrowserAudio(await open);
        }
        catch (JSException e)
        {
            throw new InvalidOperationException(e.Message, e);
        }
    }
}
