namespace ZurfurGui.Workers;

/// <summary>
/// Marks an instance method of a class that can live in a <see cref="Worker"/>.  The ZUI source
/// generator emits a proxy class named after the class with a <c>Proxy</c> suffix.  It has a
/// <c>CreateAsync(worker)</c> that creates the object in the worker, and an <c>Async</c> method
/// per worker method, so a method named <c>Foo(int x)</c> is called as
/// <c>await proxy.FooAsync(x)</c>.  The method may return <c>void</c>, <c>T</c>, <c>Task</c>, or
/// <c>Task&lt;T&gt;</c>.  The containing class must be a top-level, non-generic, non-static,
/// non-abstract class with a public or internal parameterless constructor.  Parameters and
/// results can use MemoryPack built-in types or custom types marked with <c>[MemoryPackable]</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class WorkerMethodAttribute : Attribute
{
}
