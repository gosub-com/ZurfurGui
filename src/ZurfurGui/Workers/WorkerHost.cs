using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace ZurfurGui.Workers;

/// <summary>
/// The platform independent half of a worker call.  The calling side writes a request and reads
/// a response.  The worker side looks up the registered method, runs it, and writes the response.
/// Only the movement of the bytes between the two sides is platform specific (<c>OsWorker</c>).
/// A request is the encoded arguments.  A response is a status byte followed by either the
/// encoded result or the error message.
/// </summary>
internal static class WorkerHost
{
    const byte StatusOk = 0;
    const byte StatusError = 1;

    // Reads the arguments from the first parameter and writes the result to the second
    static readonly ConcurrentDictionary<string, Func<BinaryReader, BinaryWriter, Task>> s_handlers
        = new();
    static readonly object s_loadLock = new();
    static bool s_registrationsLoaded;

    /// <summary>
    /// Registers the handler for a worker method.  Called from code generated into the module
    /// initializer of each assembly that has worker methods.
    /// </summary>
    public static void Register(string id, Func<BinaryReader, BinaryWriter, Task> handler)
        => s_handlers[id] = handler;

    /// <summary>
    /// Writes the arguments of a call.  Used by the calling side.
    /// </summary>
    public static byte[] WriteRequest(Action<BinaryWriter> encode)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            encode(writer);
        return stream.ToArray();
    }

    /// <summary>
    /// Checks the status of a response.  Throws a <see cref="WorkerException"/> if the method
    /// failed, otherwise returns a reader positioned at the encoded result.  Used by the calling
    /// side.
    /// </summary>
    public static BinaryReader OpenResponse(byte[] response)
    {
        var reader = new BinaryReader(new MemoryStream(response));
        if (reader.ReadByte() == StatusError)
            throw new WorkerException(reader.ReadString());
        return reader;
    }

    /// <summary>
    /// Runs the registered method for a request and returns the response.  Called by the
    /// platform's worker on its own thread or runtime.  A failure inside the method is returned
    /// in the response, so this never throws.
    /// </summary>
    public static async Task<byte[]> Dispatch(string id, byte[] request)
    {
        try
        {
            var handler = FindHandler(id);
            using var reader = new BinaryReader(new MemoryStream(request));
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(StatusOk);
            await handler(reader, writer);
            writer.Flush();
            return stream.ToArray();
        }
        catch (Exception e)
        {
            return WriteError(e.Message);
        }
    }

    // Registrations are made by module initializers, which run when an assembly is first used.
    // A worker may not have touched the assembly with the worker methods (a browser web worker
    // only runs Main), so the first miss runs the module initializers of the application's
    // assemblies.
    static Func<BinaryReader, BinaryWriter, Task> FindHandler(string id)
    {
        if (!s_handlers.TryGetValue(id, out var handler))
        {
            RunModuleInitializers();
            if (!s_handlers.TryGetValue(id, out handler))
                throw new InvalidOperationException($"Worker method '{id}' is not registered");
        }
        return handler;
    }

    // Runs the module initializer (once) of the entry assembly and every non-framework assembly
    // it references, directly or indirectly.
    static void RunModuleInitializers()
    {
        lock (s_loadLock)
        {
            if (s_registrationsLoaded)
                return;
            s_registrationsLoaded = true;

            var pending = new Stack<Assembly>(AppDomain.CurrentDomain.GetAssemblies());
            if (Assembly.GetEntryAssembly() is { } entry)
                pending.Push(entry);

            var visited = new HashSet<string>();
            while (pending.Count > 0)
            {
                var assembly = pending.Pop();
                var name = assembly.GetName().Name ?? "";
                if (IsFrameworkAssembly(name) || !visited.Add(name))
                    continue;

                RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
                foreach (var reference in assembly.GetReferencedAssemblies())
                {
                    try
                    {
                        pending.Push(Assembly.Load(reference));
                    }
                    catch (Exception e) when (e is IOException or BadImageFormatException)
                    {
                        // Not present (for example, trimmed), so it has no worker methods
                    }
                }
            }
        }
    }

    static bool IsFrameworkAssembly(string name)
        => name == "mscorlib" || name == "netstandard" || name == "WindowsBase"
            || name.StartsWith("System") || name.StartsWith("Microsoft");

    static byte[] WriteError(string message)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(StatusError);
            writer.Write(message);
        }
        return stream.ToArray();
    }
}
