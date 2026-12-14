using System.Runtime.InteropServices.JavaScript;

namespace ZurfurGui.Browser.Interop;

/// <summary>
/// JavaScript functions (in BrowserStart.js) for audio.  <c>openAudio</c> and <c>closeAudio</c>
/// run on the main thread.  <c>audioSetQueueSize</c> is defined inside a web worker by
/// <c>workerBoot</c>, and is only called from code running on a worker.
/// </summary>
internal static partial class AudioInterop
{
    /// <summary>
    /// Creates the audio context and worklet and attaches them to the web worker.  The call into
    /// JavaScript runs synchronously, so the context is created and resumed inside the user
    /// gesture when this is called from one.  Completes with an id for <see cref="CloseAudio"/>.
    /// </summary>
    [JSImport("globalThis.ZurfurGui.openAudio")]
    public static partial Task<int> OpenAudio(int workerId, int sampleRate, int bufferLength,
        int queueSize);

    /// <summary>
    /// Detaches the worker, disconnects the worklet, and closes the audio context.
    /// </summary>
    [JSImport("globalThis.ZurfurGui.closeAudio")]
    public static partial Task CloseAudio(int audioId);

    /// <summary>
    /// Worker only.  Tells the worker's JavaScript to send the new queue size to the worklet and
    /// to replace its buffers.
    /// </summary>
    [JSImport("globalThis.ZurfurGui.audioSetQueueSize")]
    public static partial void SetQueueSize(int bufferLength, int queueSize);
}
