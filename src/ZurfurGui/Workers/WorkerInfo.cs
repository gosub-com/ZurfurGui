using MemoryPack;

namespace ZurfurGui.Workers;

/// <summary>
/// A snapshot of the state of a worker, returned by <see cref="Worker.GetInfoAsync"/>.  Useful to
/// check that objects are deleted when they should be and to watch the worker's memory.
/// </summary>
[MemoryPackable]
public partial class WorkerInfo
{
    /// <summary>
    /// The name the worker was created with.
    /// </summary>
    public string Name { get; set; } = "";

    /// <summary>
    /// The number of remote objects that currently live in the worker.
    /// </summary>
    public int ObjectCount { get; set; }

    /// <summary>
    /// The managed memory in use by the worker, in bytes.  On Windows this is the whole process.
    /// </summary>
    public long MemoryBytes { get; set; }

    /// <summary>
    /// The number of generation 0 garbage collections.
    /// </summary>
    public int Gen0 { get; set; }

    /// <summary>
    /// The number of generation 1 garbage collections.
    /// </summary>
    public int Gen1 { get; set; }

    /// <summary>
    /// The number of generation 2 garbage collections.
    /// </summary>
    public int Gen2 { get; set; }
}
