using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using ZurfurGui.Audio;

namespace ZurfurGui.Browser;

/// <summary>
/// The .NET side of the audio pump that runs inside a browser web worker.  The worker's
/// JavaScript receives buffers from the audio worklet, asks <see cref="Fill"/> for samples,
/// copies them out of the WebAssembly memory, and sends the buffers back.  Only called from
/// BrowserStart.js.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static partial class AudioEntry
{
    // One block of unmanaged memory for the whole worker, holding the left channel followed by
    // the right channel (2 * frames floats).  The synthesizer fills the two halves, and JavaScript
    // copies the whole block into the buffer it is about to transfer.  Unmanaged memory never
    // moves, so its address can safely be handed to JavaScript.  A buffer that is transferred to
    // the worklet can't live in the WebAssembly memory, so that one memcpy is the only copy.
    static nint s_scratch;
    static int s_scratchFrames;

    /// <summary>
    /// An audio device was attached to this worker.
    /// </summary>
    [JSExport]
    public static void Attach(int sampleRate, int bufferLength, int queueSize)
        => AudioSource.Configure(sampleRate, bufferLength, queueSize);

    /// <summary>
    /// The audio device was detached from this worker.
    /// </summary>
    [JSExport]
    public static void Detach()
    {
        AudioSource.Reset();
        FreeScratch();
    }

    /// <summary>
    /// Fills the scratch block from the synthesizer (left channel first, then the right channel)
    /// and returns its address in the WebAssembly memory.  JavaScript reads
    /// <c>2 * BufferLength</c> floats from there before it calls into .NET again, because the next
    /// call may replace the block, and the memory may grow, which replaces JavaScript's view.
    /// </summary>
    [JSExport]
    public static unsafe int Fill()
    {
        var frames = AudioSource.BufferLength;
        if (s_scratchFrames != frames)
        {
            FreeScratch();
            s_scratch = (nint)NativeMemory.AlignedAlloc((nuint)(2 * frames * sizeof(float)), 16);
            s_scratchFrames = frames;
        }
        var left = (float*)s_scratch;
        AudioSource.Fill(new Span<float>(left, frames), new Span<float>(left + frames, frames));
        return (int)s_scratch;
    }

    /// <summary>
    /// The worklet reported missed quanta (see <see cref="IAudioSource.MissedDeadline"/>).
    /// </summary>
    [JSExport]
    public static void MissedDeadline(int count) => AudioSource.Missed(count);

    // Releases the scratch block, if there is one
    static unsafe void FreeScratch()
    {
        if (s_scratch != 0)
            NativeMemory.AlignedFree((void*)s_scratch);
        s_scratch = 0;
        s_scratchFrames = 0;
    }
}
