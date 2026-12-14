namespace ZurfurGui.Platform;

/// <summary>
/// Platform specific part of an open audio device.  Opening is the factory
/// (<c>AudioDevice.PlatformFactory</c>) and reconfiguring is the worker side hook
/// (<c>AudioSource.PlatformSetQueueSize</c>), so only closing is left here.
/// </summary>
internal interface OsAudio
{
    /// <summary>
    /// Stops the device and releases its resources.  Does nothing if already stopped.
    /// </summary>
    ValueTask DisposeAsync();
}
