namespace ZurfurGui.Workers;

/// <summary>
/// Marks a static method so it can be called on a <see cref="Worker"/>.  The ZUI source generator
/// emits an extension method with an <c>Async</c> suffix, so a method named <c>Foo(int x)</c>
/// is called as <c>await worker.FooAsync(x)</c>.  The method may return <c>void</c>, <c>T</c>,
/// <c>Task</c>, or <c>Task&lt;T&gt;</c>.  The containing class must be a static, top-level,
/// non-generic partial class.  Parameters and results are limited to primitives, strings, enums,
/// one dimensional arrays, <see cref="System.Collections.Generic.List{T}"/>, and
/// <see cref="System.Collections.Generic.Dictionary{TKey, TValue}"/> of supported types.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class WorkerMethodAttribute : Attribute
{
}
