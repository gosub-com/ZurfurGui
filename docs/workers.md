# Workers

## Overview

A worker runs code in the background so the GUI stays responsive. You write an ordinary class,
create an instance of it inside a worker, and call its methods marked with `[WorkerMethod]`
through a generated `<Class>Proxy` type. The object lives in the worker and keeps its state
there. Workers look the same on every platform:

```csharp
public sealed class Hasher : IDisposable        // IDisposable or IAsyncDisposable, optional
{
    int mCount;                                  // state that lives in the worker

    [WorkerMethod]
    public string Hash(string text) { mCount++; ... }    // or async Task<string>

    public void Dispose() { ... }                // runs on the worker when the object is deleted
}

await using var worker = await Worker.CreateAsync("hasher");
await using var hasher = await HasherProxy.CreateAsync(worker);    // generated
var hash = await hasher.HashAsync("hello");
var info = await worker.GetInfoAsync();                            // info.ObjectCount == 1
```

There are no static worker methods. A singleton is an object that is created once.

Rules the caller can rely on:

- Every call is asynchronous and returns a `Task` or `Task<T>`, even when the method is synchronous.
- The method may return `void`, `T`, `Task`, or `Task<T>`. `async void` is an error.
- A worker runs one method at a time. A synchronous method blocks the worker until it returns, so
  later calls wait their turn. An asynchronous method lets other calls run while it is awaiting.
- All calls on a worker run on the same thread (Windows) or in the same web worker (browser).
- A worker is only created by `Worker.CreateAsync`. The generated code never creates one, because
  each browser worker is a complete .NET runtime.
- `HasherProxy.CreateAsync(worker)` creates the object inside the worker and completes when its
  constructor has run. The proxy has a `Worker` property and an `Id` property, the `long` the
  worker assigned to the object. Ids start at 1 for each worker and are not unique across
  workers. Only data crosses the boundary: you can't get the `Hasher` itself, only call its
  methods.
- A failure inside the method (or the constructor) is thrown to the caller as a `WorkerException`.
- Only the proxy that created an object can reach it, so an object can never be used on the wrong
  worker. Each worker has its own objects, on every platform.
- `Worker.GetInfoAsync()` returns a `WorkerInfo` with the worker's name, its `ObjectCount`,
  memory in use, and garbage collection counts. Use it to check that objects are deleted.

## Deleting objects and workers

Nothing deletes an object for you, so a forgotten `DisposeAsync` keeps it alive until its worker
is gone.

- `await proxy.DisposeAsync()` deletes the object. If the class implements `IAsyncDisposable`
  (preferred) or `IDisposable`, that runs on the worker first, and the task completes when it has
  finished. A `Dispose` that throws is reported as a `WorkerException`.
- `proxy.Dispose()` deletes the object without waiting. It returns at once and the worker
  disposes the object later. A failure of that later disposal is not reported.
- Both can be called more than once. `await using` picks `DisposeAsync` and `using` picks
  `Dispose`.
- `await worker.DisposeAsync()` disposes all the objects that are left, waits for that, and then
  stops the worker. The worker is stopped even if an object's `Dispose` throws, and the failure
  is thrown as a `WorkerException`. It waits for the worker to get to the request, so it can
  wait as long as the worker is busy.
- `worker.Dispose()` stops the worker at once and does not run the objects' `Dispose` methods
  (their memory goes with the worker). Use it for a worker that is stuck, even one whose
  `DisposeAsync` is still waiting (that call then throws a `WorkerException`). Calling both is
  fine.
- Disposing an object or a worker cancels the calls that are pending on it at once: they throw
  `OperationCanceledException`. A call made afterward throws `ObjectDisposedException`. Deleting an
  object after its worker was disposed does nothing.

## Declaring worker methods

- The containing class must be a top-level, non-generic, non-static, non-abstract class that is
  `public` or `internal`, and it needs a `public` or `internal` parameterless constructor (the
  implicit one counts). It does not need to be `partial`, because the generator adds a separate
  class and leaves yours alone. A class with no `[WorkerMethod]` methods gets no proxy and can't be
  created in a worker.
- The method must be an instance method, non-generic, not overloaded, and `public` or `internal`.
- The generated class is named by adding `Proxy` to the class name (`Hasher` gives `HasherProxy`)
  and is in the same namespace. It is `public` when your class is `public`, and `internal`
  otherwise. It is an error if a type with that name already exists.
- Each generated method is named by adding `Async` to the method name, so `Hash` becomes
  `HashAsync`, because every call is asynchronous. A name that already ends in `Async` is kept as
  it is. Two worker methods in one class can't produce the same generated name, so `Hash` and
  `HashAsync` together are an error. The names `CreateAsync` and `DisposeAsync` belong to the
  proxy, so a worker method can't generate them.
- Parameters and results can use MemoryPack built-in types, including primitives, enums, unmanaged
  structs, arrays, and supported standard collections. Custom types can be used when decorated with
  `[MemoryPackable]`. Types nested in collections must also be supported. `ref`, `out`, and `in` are
  not allowed. Other types, such as delegates, events, and controls, are errors.
- A parameter can't be named `cancellationToken`.
- A method can have at most 8 parameters, because they are sent as a tuple. Group more into a
  `[MemoryPackable]` type.
- Add `using` for the class's namespace to use the generated class from another namespace.

MemoryPackable types must meet MemoryPack's source-generation requirements, such as being
`partial`. MemoryPack reports errors for invalid declarations at build time.

```csharp
[MemoryPackable]
public partial class HashRequest
{
    public string Text { get; set; } = "";
}
```

Each generated method takes the same parameters as the original plus an optional
`CancellationToken`. The proxy is a handle to one object. Create as many objects as you like in a
worker, each with its own proxy and its own state.

## Cancellation

Cancelling the token passed to a call makes the caller stop waiting and throw
`OperationCanceledException`. The worker is not interrupted. It keeps running the method and the
result is ignored. A call that was already queued behind a long method still runs later. Disposing
the object or worker cancels pending calls in the same way (see above). Nothing is sent to the
worker, so work that is already running there finishes and its result is dropped.

## Platform differences and known gaps

- **Static data.** A browser worker is a separate .NET runtime, so every static field is duplicated
  per worker and per the main application. On Windows a worker is a thread in the same process, so
  statics are shared. A method that depends on statics behaves differently on the two platforms and
  is not thread safe on Windows. The generator does not detect this. Keep per-worker state in the
  remote object itself, which belongs to one worker on every platform. If you need a static, use
  thread local storage (`[ThreadStatic]` or `ThreadLocal<T>`) so each worker gets its own on both
  platforms, and initialize it lazily because a `[ThreadStatic]` initializer runs only for the
  first thread.
- **Memory sharing.** Arguments and results are copied through the worker codec on every
  platform, so a worker never sees or changes a caller's array, and the caller never sees the
  worker's. Dictionary comparers are not preserved.
- **No GUI on a worker.** Creating a `View` on a worker throws. Do not touch controls from a
  worker method. A browser worker has no canvas.
- **Cost.** Each browser worker downloads and boots its own .NET runtime, which takes a few hundred
  milliseconds. Create few workers, and keep them.
- **Cancellation** only abandons the wait (see above). It doesn't reach the worker, and a
  `CreateAsync` call can't be cancelled.
- **Deleting doesn't wait for running calls.** An asynchronous method that is awaiting when its
  object is deleted continues against a disposed object, because the worker runs other requests
  while it awaits. Its caller has already been cancelled. A synchronous method that is already
  running finishes before the delete runs.
- **Disposing a worker** with `DisposeAsync` waits for the worker to get to the request, so it can
  wait forever on a worker that is stuck. Use `Dispose` for that.
- **`proxy.Dispose()`** doesn't wait and doesn't report a failure of the object's `Dispose`.
- **No constructor parameters.** The object is created with its parameterless constructor. Send
  the starting data in a call after `CreateAsync`.
- **Browser worker boot.** The worker runs the application's `Main` with the arguments
  `--zurfur-worker <name>`. `Main` must call `ZurfurMain.InitializeWorkers()` and then
  `BrowserStart.Start` and do nothing heavy.
- **Nested workers.** A worker can't create another worker in the browser.
- **Where worker methods can live.** In the application's assembly or in a library it
  references. Each project registers its own worker methods, and an application registers the
  libraries' (see Application setup).

## Application setup

A Windows application needs nothing beyond `WinStart.Start`. A browser application needs two things:

- `Program.Main` must call `ZurfurMain.InitializeWorkers()` and then
  `BrowserStart.Start(args, ZurfurMain.MainApp)` and do nothing else heavy. `Main` runs again
  inside every web worker, where `Start` creates no GUI and returns. A web worker doesn't run
  `MainApp`, so `InitializeWorkers` is what registers its worker methods.
- `index.html` must set `globalThis.ZurfurGui.dotnetUrl = import.meta.resolve(FRAMEWORK)` after it
  evaluates `GetBrowserStartScript()`. A Blob worker can't see the page's import map, so it needs
  the fingerprinted `dotnet.js` URL. `BrowserStart.js` falls back to `./_framework/dotnet.js` when
  it isn't set. See `samples/TestApp/TestApp.Browser/wwwroot/index.html`.

Worker methods are registered by the generated `ZurfurMain.InitializeWorkers()`, so a project with
`[WorkerMethod]` methods needs a `ZurfurMain` class like any other project (the generator reports
`ZUI005` otherwise). `ZurfurMain.InitializeControls()` calls it, so a Windows application, and a
browser application's main thread, need no extra code.

If a library has worker methods, call its `InitializeWorkers()` from the application's. Implement
the optional partial method that the generator declares in your `ZurfurMain`. The call is removed
if you don't implement it:

```csharp
public static partial class ZurfurMain
{
    static partial void InitializeLibraryWorkers()
        => ThirdPartyDll.ZurfurMain.InitializeWorkers();
}
```

<!-- INTERNAL -->

## Implementation Section

### Platform abstraction

A call goes through the same steps on every platform. Only the middle step is platform specific:

1. A generated `<Class>Proxy` method passes its parameters, as a tuple, to
   `ZuiRemoteConnection.Call` or `CallVoid`, which forwards them with the object id to
   `ZuiWorkerRuntime.Call` or `CallVoid`. They serialize `(id, tuple)` with `MemoryPackSerializer`.
2. `ZuiWorkerRuntime` passes the method id and request bytes to `OsWorker.SendAsync`. This is the
   only platform-specific step.
3. On the worker's own thread or runtime, that worker's `WorkerHost` instance dispatches. It finds
   the registered handler, which looks up the object by id in the instance and calls the method
   on it with the deserialized tuple.
4. The worker serializes the result (if any) with MemoryPack and returns the bytes behind a
   status byte. `ZuiWorkerRuntime.Call` reads the status and deserializes the result.

So stepping through a call on Windows runs the same encode, dispatch, and decode code as the
browser. A method that throws does not fail the platform call. `WorkerHost.Dispatch` catches it in
one place and returns a failure response holding the exception's message and `Type.FullName`
(`ExceptionType`). `WorkerHost.Unwrap`, called by `ZuiWorkerRuntime`, turns that back into a
`WorkerException` on the caller side. The platforms never look inside the bytes.

Each worker has its own `WorkerHost` instance, which holds that worker's objects: a dictionary of
`long` id to object, with ids counted up from 1. On Windows `ThreadWorker` owns one. In the browser
`WorkerEntry` has one static `WorkerHost`, which is per web worker because each web worker is its
own runtime. The handler registry (method id to handler) is static and shared, since it is only
code.

`Worker` (public) holds an internal `OsWorker`. `Worker.PlatformFactory` creates it. It throws until
the platform start function replaces it: `WinStart.Start` sets it to `ThreadWorker.Create` and
`BrowserStart.Start` sets it to `BrowserWorker.Create`. A browser worker never replaces it, so the
default's exception is also what stops a worker from creating another worker.

### Detailed call sequence

This sequence follows the successful call of a two-parameter worker method that returns a string.
Other signatures use a corresponding tuple and result type. Void methods use `CallVoid` and
`RegisterVoid`, and their responses have a status byte and an empty payload. A thrown exception
is not a normal result: it becomes a failure response (status 1); see Platform abstraction above.

#### Call path

1. **User code - caller side:** The caller invokes the generated proxy
   `proxy.MultiArgTestAsync("hello", 3)`.
2. **Generated code - caller side:** The proxy packs the parameters into the tuple `("hello", 3)`
   and calls `this._remote.Call<(string, int), string>(methodId, args, cancellationToken)`. Here
   `args` names the tuple argument; generated code may pass the tuple expression directly. The
   method id identifies `TestApp.WorkerTest.MultiArgTest`. The generated proxy does not serialize
   the parameters itself.
3. **Common library - caller side:** `ZuiRemoteConnection.Call` calls
   `ZuiWorkerRuntime.Call<(long, (string, int)), string>` with the worker, the method id, the
   tuple `(Id, args)`, the caller's token, and the connection's token. That calls its internal
   `Send` function. `Send` throws
   `ObjectDisposedException` if the object or worker is already disposed. Otherwise it
   MemoryPack-serializes `(id, tuple)` into request bytes, then calls
   `worker.Os.SendAsync(methodId, requestBytes)`. It waits with the caller's token linked to the
   object's and the worker's, so deleting either cancels the wait.
4. **Platform:** Windows `ThreadWorker.SendAsync` queues the method id and request bytes on its
   worker thread. In the browser, `BrowserWorker.SendAsync` calls `WorkerInterop.CallWorker`,
   which invokes `ZurfurGui.callWorker` through JS interop. JavaScript sends the id and bytes to
   the web worker with `postMessage`.
5. **Common library - worker side:** Before the call, generated startup registration has placed a
   handler for the method id in `WorkerHost`. This worker's `WorkerHost.Dispatch` looks up that
   handler and invokes it with the host and the request bytes.
6. **Common library - worker side, registered handler:** `ZuiWorkerRuntime.RegisterMethod` creates
   the byte handler stored in `WorkerHost`. When invoked, it MemoryPack-deserializes the request
   bytes into `(id, tuple)`, gets the object with `host.Get<T>(id)`, and passes the object and
   the tuple to the generated registration lambda. An unknown id fails with a clear error.
7. **Generated code - worker side:** The generated lambda calls the method on the object,
   supplying the tuple items as separate arguments: `args.Item1` is the first parameter and
   `args.Item2` is the second. The generator emits this registration into
   `ZurfurMain.InitializeWorkers`.
8. **User code - worker side:** The worker method runs with the deserialized parameters.

#### Return path

9. **User code and generated code - worker side:** The method produces its result. For a
   synchronous method, the generated lambda wraps the result in `Task.FromResult`. For an
   asynchronous method, the generated lambda calls the method and returns its `Task`; the handler
   created by `ZuiWorkerRuntime.RegisterMethod` awaits that task before proceeding. If the method throws,
   the handler's task faults instead of producing a result, and `WorkerHost.Dispatch` catches it
   in the next step.
10. **Common library - worker side:** `WorkerHost.Dispatch` writes the response, a status byte
    followed by the payload. On success the payload is the MemoryPack-serialized result produced
    by the registered handler. On failure `Dispatch` catches the exception and the payload is the
    MemoryPack-serialized original type name and message. `Dispatch` never throws.
11. **Platform - return to caller:** The response bytes are returned as is. On Windows,
    `ThreadWorker` completes the pending task with them. In the browser, `WorkerEntry.Dispatch`
    parks them and returns a handle. Worker JavaScript retrieves them using
    `WorkerEntry.TakeResult` and posts them to the main thread. Main-thread JavaScript parks them
    under another handle, and `WorkerInterop.CallWorker` collects them through JS interop.
12. **Common library - caller side:** `ZuiWorkerRuntime.Call<(long, (string, int)), string>` receives the
    response bytes from `Send` and passes them to the static `WorkerHost.Unwrap`. On success
    `Unwrap` returns the result bytes, which `Call` MemoryPack-deserializes as a string. On
    failure `Unwrap` throws a `WorkerException` and no result is deserialized.
13. **User code - caller side:** On success, awaiting the proxy returns the result. On failure,
    awaiting it throws the `WorkerException`, including the worker exception's message and
    original type name in its `ExceptionType` property.

### Wire format

A request is the MemoryPack-encoded `(long, TArgs)`: the object id and the arguments tuple, a
`ValueTuple` with one element per parameter in declaration order (a method has at most 8
parameters). A method with no parameters sends an empty `ValueTuple`, and one parameter is a
`ValueTuple<T>`. The method id travels separately, not in the bytes. The platform interface and
the response format did not need to change for objects.

The method id is `Namespace.Class.Method` for a method, `Namespace.Class..ctor` for creating an
object (the request is empty and the response is the new `long` id), and one of the built-in ids
below. Built-in ids start with `$` so they can't collide with a class name.

| Id | Request | Response | Meaning |
|----|---------|----------|---------|
| `$delete` | `long` id | empty | Remove the object, then run its `DisposeAsync` or `Dispose`. |
| `$info` | empty | `WorkerInfo` | The worker's name, object count, memory, and GC counts. |
| `$disposeAll` | empty | empty | Delete every object. Fails if any `Dispose` threw. |

A response is a status byte followed by the payload. Status 0 means success, and the payload is
the MemoryPack-encoded result (empty for a void method). Status 1 means the method failed, and
the payload is the MemoryPack-encoded `(string, string)` of the exception's type name and message.
`WorkerHost.Dispatch` writes it and `WorkerHost.Unwrap` reads it. It costs one extra copy of the
result per call. Only a failure of the worker itself (disposed, terminated) is reported by the
platform, as a `WorkerException` from `SendAsync`.

### Registration

The generated `ZurfurMain.InitializeWorkers()` registers every worker method of the project with
`ZuiWorkerRuntime` (and so `WorkerHost`). The same code runs on every platform. It is idempotent,
and it ends with a call to the optional partial method `InitializeLibraryWorkers()`.

On Windows a worker thread shares the process with the main thread, so the registrations made by
`MainApp` (through `InitializeControls`) are already there. A browser web worker is a separate
runtime that only runs `Main`, so `Main` calls `InitializeWorkers()` before `BrowserStart.Start`.
`WorkerHost` does no searching: an id that isn't registered fails the call with an error. The
registration references each constructor and method directly, so the trimmer keeps them. For each
class it emits one `RegisterCreate` (which constructs the object and stores it in the host), then
one `RegisterMethod` or `RegisterVoidMethod` per method.

### Windows

`ThreadWorker` (in `ZurfurGui.Windows`) runs one background thread per worker. Requests go on a
`BlockingCollection` and the thread takes one at a time and calls `WorkerHost.Dispatch`. A custom
`SynchronizationContext` posts async continuations back to the same collection, so a method resumes
on the same thread after each `await`. The result task completes with
`RunContinuationsAsynchronously`, so the caller's continuation never runs on the worker thread.
`Task.Run` is never used. `Worker.IsWorkerThread` is checked in the `View` constructor.

`ThreadWorker.DisposeAsync` completes the collection and fails pending calls. A method that is
already running keeps going until it returns and its result is dropped. Work still queued is
never run. It does not dispose the objects: `Worker.DisposeAsync` sends `$disposeAll` first, and
`Worker.Dispose` skips that and just calls this.

### Browser

`BrowserWorker` (in `ZurfurGui.Browser`) calls JavaScript in `BrowserStart.js`. `createWorker` builds
a module worker from a Blob URL (so no extra file is deployed), imports `dotnet.js`, creates the
runtime, and calls `runMain` with `--zurfur-worker <name>`. `Main` calls `BrowserStart.Start`, which
sets `Worker.CurrentName` and returns. The page's `index.html` sets `globalThis.ZurfurGui.dotnetUrl`
to the resolved `dotnet.js` URL because a Blob worker can't see the page's import map.

Requests and responses are byte arrays sent with `postMessage`. `WorkerEntry.Dispatch` (called from
the worker's JavaScript) calls `WorkerHost.Dispatch`. The JavaScript interop generator can't marshal
`Task<byte[]>`, so `Dispatch` completes with an integer handle and JavaScript collects the bytes with
`WorkerEntry.TakeResult`.

`workerBoot` also carries the audio pump. It handles the `audioAttach` and `audioDetach` messages and
the audio message port, which the main thread sets up for [Audio](audio.md). These messages don't
touch the call and result traffic.

### Generated code

For each class with worker methods the generator emits one file, `<Namespace>.<Class>.Worker.g.cs`,
with the proxy type. Your class is not touched.

- `<Class>Proxy`, a `sealed` class (`public` or `internal` to match the user's class) with:
  - a private constructor taking a `ZuiRemoteConnection`, which holds the `Worker`, the object
    id, and a cancellation source that is cancelled when the object is deleted;
  - `Worker` and `Id` properties;
  - `static Task<<Class>Proxy> CreateAsync(Worker worker)`, which sends `<Class>..ctor`;
  - `Dispose()` and `DisposeAsync()`, which delete the object;
  - a method per worker method: `<Method>Async(..., CancellationToken cancellationToken =
    default)`. Each calls `this._remote.Call<TArgs, TResult>` or `CallVoid`. The generated code
    uses `this._remote` so a parameter named `_remote` can't hide the field.

`ZuiRemoteConnection` is public, because generated code in other assemblies uses it, and hidden
from IntelliSense. `DisposeAsync` cancels its source first, so pending calls end at once. It then
sends `$delete`, and ignores `ObjectDisposedException` (the worker is already gone) and
`OperationCanceledException`. `Dispose()` starts `DisposeAsync` and doesn't wait. Cancelling
happens before its first `await`, so calls made after `Dispose()` returns already fail.

The registration is in `ZurfurMain.g.cs` (emitted by `ZuiEmitMain`, using `EmitRegistrations` in
`ZuiEmitWorker`), not in the worker file. `InitializeWorkers` registers the class constructor and
each method with `ZuiWorkerRuntime` using lambdas that call the user's code by fully qualified
name. The registered handler receives the object and the arguments tuple and returns a `Task`
whatever kind of method the user wrote. `ZurfurMain.g.cs` is generated when the project has any
controls, themes, or `[WorkerMethod]` methods.

The generated code has no locals, so nothing can conflict with method parameters. A parameter
named `cancellationToken` is reported (`ZUI008`), as is a method with more than 8 parameters.

See [Code generation](code-generation.md) for the diagnostics (`ZUI007` to `ZUI009`).

### Source map

Paths are relative to `src/`.

- `ZurfurGui/Workers/Worker.cs`, `WorkerMethodAttribute.cs`, `WorkerException.cs`,
  `WorkerInfo.cs`: public API.
- `ZurfurGui/Workers/WorkerHost.cs`: the handler registry, one instance per worker holding its
  objects, and dispatch. The same on every platform.
- `ZurfurGui/Platform/OsWorker.cs`: the platform interface (`SendAsync` and `DisposeAsync`).
- `ZurfurGui/Generated/ZuiWorkerRuntime.cs`: the calls, registration, and MemoryPack
  serialization used by generated code.
- `ZurfurGui/Generated/ZuiRemoteConnection.cs`: the object handle held by each generated proxy.
- `ZurfurGui.Windows/Workers/ThreadWorker.cs`: the Windows implementation.
- `ZurfurGui.Browser/Workers`: `BrowserWorker`, `WorkerInterop`, and `WorkerEntry`.
- `ZurfurGui.Browser/BrowserStart.js`: the worker boot script and message handling.
- `ZurfurGuiGen/ZuiEmitWorker.cs`: the generator.
- `samples/TestApp/TestApp/FormTestWorker.*` and `WorkerTest.cs`: the manual test form.

## Design decisions and rationale

These were discussed and agreed during design. Read them before changing the approach.

- **The user sees only this library.** The attribute, `Worker`, and `WorkerException` are ours. No
  Blazor or `[JSExport]` appears in application code, and the generated code only calls the hidden
  `ZuiWorkerRuntime`.
- **A worker has no entry point for the user.** The user creates one and calls it like a library.
  Registration is the generated `ZurfurMain.InitializeWorkers`, which `InitializeControls` calls on
  every platform. Only a browser web worker needs an extra call, one line in `Main`. This replaced
  a `[ModuleInitializer]` per worker class plus a reflection scan of the application's assemblies
  in `WorkerHost`, which was hard to reason about and unfriendly to the trimmer. Before that, an
  explicit `InitializeWorkers` was passed to `BrowserStart.Start` by browser applications only.
  Every framework project already has a `ZurfurMain`, so the generator requires one.
- **Workers are explicit.** Creating a browser worker is expensive, so the generator never starts
  one and an application with worker methods but no `Worker.CreateAsync` call creates none.
- **Remote objects, not static methods.** The first version only called static methods on a worker,
  and stateful objects needed a hand-written handle table. Now the object is created in the
  worker and the caller holds a proxy with its id. This gives each object its own state, a
  `Dispose` that runs on the worker, and no static state to share between workers. A static
  method is an error (`ZUI008`), because it would belong to no object. A singleton is one object.
- **A generated `<Class>Proxy`, not extension methods on `Worker`.** The first version put
  `worker.HashAsync(x)` on `Worker` itself, so every method of every class showed up on every
  worker. Now `await HasherProxy.CreateAsync(worker)` returns a proxy that lists only that class's
  methods. The proxy type is a separate class, so the user's class needs no `partial`, and the
  parameter name `worker` is no longer reserved. The `Async` suffix is added because every call is
  asynchronous, and is not doubled when the name already has it. A class must have a parameterless
  constructor (`ZUI007`), because the worker creates it without arguments.
- **The id travels in the request, not the platform interface.** The request is `(long, TArgs)`,
  so `OsWorker`, `BrowserStart.js`, `WorkerInterop`, and the response format didn't change.
  Built-in operations (`$delete`, `$info`, `$disposeAll`) are ordinary handlers with ids that
  can't collide with a class name.
- **One `WorkerHost` per worker.** Handlers are static code, but objects belong to a worker, so
  they are in an instance that `ThreadWorker` or `WorkerEntry` owns. That is how Windows, where a
  worker is a thread in the same process, gets the browser's isolation for free, and an id from
  one worker never reaches an object in another.
- **Deleting cancels locally.** Each proxy has a cancellation source that its calls link to.
  Deleting the object (or disposing the worker) cancels them at once with
  `OperationCanceledException`, then later calls throw `ObjectDisposedException`. The worker is
  not told to stop anything, which keeps the platforms unchanged. A deleted object's `Dispose`
  runs after any synchronous call already running, because the worker takes one request at a
  time.
- **`Dispose()` is fire and forget, `DisposeAsync()` is graceful.** The proxy and the worker both
  have the two forms. `Worker.Dispose()` is the escape hatch for a stuck worker. It stops the
  worker without running object disposals, which is why `Worker.DisposeAsync()` sends
  `$disposeAll` first and then stops the worker in a `finally`, even if a disposal throws.
- **Delete removes first.** `WorkerHost.RemoveAsync` removes the object from the dictionary before
  calling its `Dispose`, so a failing or re-entrant `Dispose` can't leave it reachable or run
  twice, and deleting twice is harmless.
- **Why not `Task.Run` on Windows.** It would run every call on a different pool thread, so a
  worker would not be a single thread. `ThreadWorker` has one thread and a queue so Windows matches
  the browser, where a worker is one runtime that handles one request at a time.
- **Windows goes through serialization too.** The platform interface only moves bytes, so the encode,
  dispatch, decode, and error handling code is shared and can be stepped through on Windows. It
  also gives Windows the browser's copy semantics for arguments and results. It costs a copy per
  call, which is small next to the cost of crossing to another thread. Static fields are still
  shared on Windows, which can't be hidden.
- **Errors are a response status, not an exception through the platform.** A failing method is
  caught in `WorkerHost.Dispatch`, the one place that encodes it, as a status byte plus the type
  name and message. `WorkerHost.Unwrap` is the one place that decodes it into a
  `WorkerException` on the caller. Both platforms just move bytes, so neither needs its own error
  encoding (the browser once used a negative handle, and a rejected promise would lose the type).
  The caller gets the message and `ExceptionType` (the full type name as a string). The stack trace
  and inner exception don't cross the boundary, so both platforms behave the same. A failure of
  the worker itself (disposed, terminated) has the `WorkerException` type name and comes from the
  platform.
- **Platform code lives in the platform assembly.** `ThreadWorker` is the Windows implementation
  of a web worker, so it is in `ZurfurGui.Windows`. The common library has no implementation and
  fails with a clear message until the platform start function installs one.
- **Type checking follows MemoryPack support.** The generator accepts MemoryPack built-in types and
  custom types with `[MemoryPackable]`. MemoryPack's source generator reports invalid annotated
  declarations; there is no separate hand-written codec.
- **Names and ids.** A method's wire id is `Namespace.Class.Method`, which is why overloads and
  generics are errors.
- **Cancellation** is `Task.WaitAsync(token)` in `ZuiWorkerRuntime.Send`, so it is the same on both
  platforms and needs nothing in the worker.

## Verification status

The Windows path was checked by hand with a throwaway console program (since deleted) that ran
`ThreadWorker` through `Worker.PlatformFactory`. It passed these checks:

- Ids start at 1 for each worker, and state is per object.
- `GetInfoAsync().ObjectCount` follows creation and deletion.
- Deleting cancels a pending call at once, and a deleted object can be collected.
- `Dispose` and `DisposeAsync` of the object run on the worker thread.
- A call after delete or after the worker is disposed throws `ObjectDisposedException`, and
  deleting twice is fine.
- `proxy.Dispose()` returns at once and the worker disposes the object later.
- A throwing constructor gives a `WorkerException` and leaves the count unchanged.
- `Worker.DisposeAsync` disposes the remaining objects and still stops the worker when one
  `Dispose` throws. `Worker.Dispose` stops a spinning worker at once.
- A caller's token cancels the wait and leaves the object usable.

The generator's `ZUI007` and `ZUI008` errors were checked with a second throwaway project (static
method, static or abstract class, no accessible parameterless constructor, and the reserved names).

Not done:

- The headless Edge run of the browser sample (create, call, and delete an object in a web
  worker).
- A published AOT and trimmed build. The request is a `ValueTuple<long, TArgs>`, which MemoryPack
  handles with a formatter that it creates by reflection, so this check can fail where the
  Windows one can't.
- Automated tests. There are none yet.

## Implementation notes and pitfalls

- The JavaScript interop generator (SYSLIB1072) can't marshal `Task<byte[]>`, even with
  `JSMarshalAs<Promise<Array<Number>>>`. That is why `Dispatch` returns an `int` handle and
  `TakeResult` returns the bytes. If a later .NET supports it, delete the mailbox. The fallback
  if bytes ever misbehave is base64 in a `Task<string>`.
- `[JSImport]` partial methods with a non-void result need an explicit accessibility modifier
  (CS8796), so make them `private` or `public`, not default.
- `BrowserStart.js` is embedded and evaluated as a string, and the worker boot function
  (`workerBoot`) is stringified into the Blob. It must stay self-contained and can't reference
  anything else in the file.
- A failing method never kills the worker thread, because `WorkerHost.Dispatch` catches it and
  reports it in the response. An `async void` method is rejected by the generator for that
  reason.
- `ThreadWorker`'s synchronization context throws from `Send` when called off the worker thread, so
  blocking calls such as `.Wait()` on a worker task from another thread are not supported.
- `Worker.PlatformFactory` is `internal` and is set by the platform assemblies (they can see the
  library's internals). A browser worker leaves the default (a factory that throws), so workers
  can't be nested.
- The generator uses `ForAttributeWithMetadataName` and keeps only strings in its model, so it stays
  incremental.
- `ZUI006` is already used twice by older generator code (nullable binding and unresolved generic).
  The new diagnostics start at `ZUI007` to avoid adding a third.
- A browser worker always reports managed thread 1, so thread ids can't show which worker ran a
  call. The sample's test methods report `Worker.CurrentName` instead.

## Future improvements

These are not implemented. See also [Future improvements](future-improvements.md).

The feature is complete and working as described above, so everything here is optional. A sensible
order is: automated tests first (they make every later change safer), then the browser and
published-build checks (they can invalidate the codec or the registration).

- **Constructor parameters.** `CreateAsync(worker, args)` could send a constructor's parameters
  as a tuple, the same way methods do. Pick one constructor with an attribute.
- **Cancellable `CreateAsync`.** It takes no token today, so a slow constructor can't be given
  up on.
- **Real cancellation.** Pass a token into the method so a cancelled call stops running. Deleting
  an object could then also stop the calls it has running, instead of waiting for them.
- **Delete that reports failures.** `proxy.Dispose()` drops any failure of the object's
  `Dispose`. It could be logged.
- **Bounded `Worker.DisposeAsync`.** Give it a timeout, then fall back to `Dispose`, so a stuck
  worker doesn't hang it.
- **Remove the result mailboxes.** The two mailboxes (`takeWorkerResult` in JavaScript and
  `WorkerEntry.TakeResult`) exist because the JavaScript interop generator can't marshal
  `Task<byte[]>`. They might go away if a `Task<JSObject>` can carry the `Uint8Array`, or if the
  bytes travel as base64 in a `Task<string>`. Try it, and keep the mailboxes if it isn't clean.
- **Published-build check.** Run the TestApp browser project published with AOT and trimming and
  verify MemoryPack serialization and registration (see Verification status).
- **Automated tests.** The test form is the only coverage. The codec, `WorkerHost`, and the queue,
  interleaving, cancellation, and dispose behavior of `ThreadWorker` are easy to cover with plain
  unit tests.
- **Starting a browser worker without re-running `Main`.** Today the worker runs the application's
  `Main`, which must call `BrowserStart.Start` first and do nothing heavy. Alternatives:
  - Generate a `[JSExport]` method for each worker method in the application, so the worker calls
    it directly with no registry. This needs `AllowUnsafeBlocks` and per-method marshaling.
  - Put a `[JSExport]` entry point on the application's `Program` class that the worker calls
    instead of `Main`.
- **Shared statics on Windows.** Windows now copies arguments and results like the browser, but
  static fields are still shared with the application. Isolating them would need a separate
  `AssemblyLoadContext` per worker.
- **Static detection.** Report a diagnostic when a worker method reads or writes static fields.
- **Transfer instead of copy.** Transfer array buffers to and from the browser worker rather than
  copying them, and reuse the encode buffers.
- **Richer types.** Accept types that MemoryPack supports but the generator's type check doesn't
  recognize yet, such as records.
