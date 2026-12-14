namespace ZurfurGui.Audio;

/// <summary>
/// Implemented by a synthesizer that produces stereo audio.  The synthesizer lives on a worker
/// (see <see cref="Workers.Worker"/>) and registers itself with <see cref="AudioSource.Set"/>.
/// Both methods are only called on that worker, one at a time and never in the middle of a
/// synchronous worker method, so the synthesizer needs no locks.
/// </summary>
public interface IAudioSource
{
    /// <summary>
    /// Fills the left and right channel buffers.  Each has exactly
    /// <see cref="AudioSource.BufferLength"/> samples, and both must be filled completely.  The
    /// platform owns and recycles the memory (the spans usually are the two halves of one block),
    /// so the spans can't be kept.  The contents on entry are undefined.  Must not throw: if it
    /// does, both channels are replaced with silence and the error is logged.
    /// </summary>
    void FillBuffer(Span<float> left, Span<float> right);

    /// <summary>
    /// The device ran out of data and played silence.  The count is in units of 128 samples
    /// (2.7 ms at 48 kHz), one per hardware tick, and is the number of ticks missed since the
    /// previous call, so the sum of all the counts is the total.  The first miss of an episode
    /// is reported at once as 1, for quick feedback.  If the next tick is supplied, the episode
    /// is over and there is nothing more.  If more ticks are missed, they are counted and
    /// reported in one call when the next buffer arrives.  The synthesizer may react by calling
    /// <see cref="AudioSource.SetQueueSize"/>, or ignore it.
    /// </summary>
    void MissedDeadline(int count);
}
