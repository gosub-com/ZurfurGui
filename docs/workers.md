# Workers

## Overview

A worker runs code in the background so the GUI stays responsive. An application creates a worker
explicitly, then calls static methods marked with `[WorkerMethod]` on it as if the worker were a
library. Workers look the same on every platform:

```csharp
public static partial class WorkerTest
{
	[WorkerMethod]
	public static string Hash(string text) { ... }          // or async Task<string>
}

await using var worker = await Worker.CreateAsync("hasher");
var hash = await worker.HashAsync("hello");
```

Rules the caller can rely on:

- Every call is asynchronous and returns a `Task` or `Task<T>`, even when the method is synchronous.
- The method may return `void`, `T`, `Task`, or `Task<T>`.
- A worker runs one method at a time. A synchronous method blocks the worker until it returns, so
  later calls wait their turn. An asynchronous method lets other calls run while it is awaiting.
- All calls on a worker run on the same thread (Windows) or in the same web worker (browser).
- A worker is only created by `Worker.CreateAsync`. The generated code never creates one, because
  each browser worker is a complete .NET runtime. Call `DisposeAsync` to stop it.
- A failure inside the method is thrown to the caller as a `WorkerException`.

## Declaring worker methods

- The containing class must be a top-level, non-generic `static partial` class. The generator adds
  the other part of the class.
- The method must be `static`, non-generic, not overloaded, and must not end in `Async`. The
  generated extension method is named by adding `Async`, so `Hash` becomes `HashAsync`.
- Parameters and results can use `bool`, the integer types, `float`, `double`, `char`, `string`,
  enums, one dimensional arrays, `List<T>`, and `Dictionary<K, V>`, where contained types are
  supported. Collections can be nested. `ref`, `out`, and `in` are not allowed. Other types, such
  as delegates, events, and controls, are errors.
- Parameters can't be named `worker` or `cancellationToken`.
- Add `using` for the class's namespace to call the extension methods from another namespace.

The generated extension method takes the same parameters plus an optional `CancellationToken`.

## Cancellation

Cancelling the token makes the caller stop waiting and throw `OperationCanceledException`. The
worker is not interrupted. It keeps running the method and the result is ignored. A call that was
already queued behind a long method still runs later.

## Objects with state

Only static methods can be called on a worker, so there are no remote objects built in. To get an
object with memory that lives in a worker, use a handle table. The object is an ordinary class that
only the worker ever touches. A static dictionary in the worker class maps an `int` handle to each
instance. The caller holds only the handle, which passes through the worker codec like any other
integer. A small caller-side class wraps the handle so it looks like an object, and its
`DisposeAsync` releases the instance in the worker.

```csharp
// Worker side. Counter is a normal class and never leaves the worker.
sealed class Counter { public int Value; }

public static partial class CounterWorker
{
    static readonly Dictionary<int, Counter> sObjects = new();
    static int sNextHandle;

    [WorkerMethod]
    public static int Create(int start)
    {
        var handle = ++sNextHandle;
        sObjects[handle] = new Counter { Value = start };
        return handle;
    }

    [WorkerMethod]
    public static int Add(int handle, int amount) => sObjects[handle].Value += amount;

    [WorkerMethod]
    public static void Destroy(int handle) => sObjects.Remove(handle);
}

// Caller side. A thin facade over the generated extension methods.
public sealed class RemoteCounter : IAsyncDisposable
{
    readonly Worker mWorker;
    readonly int mHandle;

    RemoteCounter(Worker worker, int handle) { mWorker = worker; mHandle = handle; }

    public static async Task<RemoteCounter> CreateAsync(Worker worker, int start)
        => new(worker, await worker.CreateAsync(start));

    public Task<int> AddAsync(int amount) => mWorker.AddAsync(mHandle, amount);

    public ValueTask DisposeAsync() => new(mWorker.DestroyAsync(mHandle));
}

// Usage
await using var worker = await Worker.CreateAsync("counter");
await using var counter = await RemoteCounter.CreateAsync(worker, 5);
var total = await counter.AddAsync(3);
```

Why this works:

- All calls on a worker run one at a time on its single thread, so the objects never need locks.
- The table is a static field. That is how the worker keeps memory between calls, and it is the
  only kind of static that a worker method should rely on (see the known gaps below).
- Dispose is explicit. Nothing releases the instance automatically, so a forgotten `DisposeAsync`
  keeps the object alive until its worker is gone.

Rules and pitfalls:

- **Only data crosses the boundary.** A worker method can't return the `Counter` itself, only a
  handle or the supported types. Put any rich result into primitives, strings, or arrays.
- **Use the right worker.** A handle is only meaningful in the worker that created it. In the
  browser, using it on another worker fails with a key-not-found error because each worker has its
  own statics. On Windows statics are shared, so the mistake can silently run on the wrong thread.
  The caller-side class should hold its `Worker` (as `RemoteCounter` does) so it can't be mixed up.
  To check it in the worker, store `Worker.CurrentName` with each instance when creating it, throw
  if it differs on later calls, and give each worker a unique name.
- **Make handles unique across the application.** Use a counter that only goes up (as above) so a
  stale handle never reaches a different object.
- **Disposing the worker discards its objects in the browser**, but on Windows the shared static
  table keeps them. Call `Destroy` for each object first.
- **Never use the object outside the worker.** Create it, call it, and dispose it only through
  worker methods, and keep it in a static field of the worker class where nothing else can reach
  it.

This is the same model Blazor uses for its own interop. `DotNetObjectReference<T>` pins a .NET
object and gives JavaScript an opaque id. `IJSObjectReference` gives .NET an id for a JavaScript
object. Both are disposed explicitly, and neither crosses a runtime boundary as a real object. The
stock .NET worker sample exposes only static `[JSExport]` methods, so it has nothing better to
copy. A generator could produce this pattern for the user (see Future improvements).

## Platform differences and known gaps

- **Static data.** A browser worker is a separate .NET runtime, so every static field is duplicated
  per worker and per the main application. On Windows a worker is a thread in the same process, so
  statics are shared. A method that depends on statics behaves differently on the two platforms and
  is not thread safe on Windows. The generator does not detect this. Worker methods should use only
  their parameters.
- **Memory sharing.** On Windows arguments and results are passed by reference with no copy, so a
  worker can mutate an array the caller still holds. Browser workers always get copies. The
  allowed types keep events, delegates, and controls out, but arrays are still shared on Windows.
- **No GUI on a worker.** Creating a `View` on a worker throws. Do not touch controls from a
  worker method. A browser worker has no canvas.
- **Cost.** Each browser worker downloads and boots its own .NET runtime, which takes a few hundred
  milliseconds. Create few workers, and keep them.
- **Cancellation** only abandons the wait (see above).
- **Browser worker boot.** The worker runs the application's `Main` with the arguments
  `--zurfur-worker <name>`. `Main` must call `BrowserStart.Start` first and do nothing heavy.
- **Nested workers.** A worker can't create another worker in the browser.

## Application setup

A browser application needs two things, and a Windows application needs neither:

- `Program.Main` must pass `ZurfurMain.InitializeWorkers` to
  `BrowserStart.Start(args, ZurfurMain.MainApp, ZurfurMain.InitializeWorkers)`. `Main` runs again
  inside every web worker, so it must call `Start` first and do nothing else heavy.
- `index.html` must set `globalThis.ZurfurGui.dotnetUrl = import.meta.resolve(FRAMEWORK)` after it
  evaluates `GetBrowserStartScript()`. A Blob worker can't see the page's import map, so it needs
  the fingerprinted `dotnet.js` URL. `BrowserStart.js` falls back to `./_framework/dotnet.js` when
  it isn't set. See `samples/TestApp/TestApp.Browser/wwwroot/index.html`.

`BrowserStart.Start` gained the third parameter in this feature, so older applications fail to
compile until they pass it.

<!-- INTERNAL -->

## Implementation Section

### Platform abstraction

`Worker` (public) holds an internal `OsWorker` that does the platform work. `Worker.PlatformFactory`
creates it. The default is `ThreadWorker`, and `BrowserStart.Start` replaces it with
`BrowserWorker.Create`.

`OsWorker.CallAsync<T>(id, local, encode, decode)` receives both a way to run the method in this
process (`local`) and a way to send it to another runtime (`encode` and `decode`). Each platform
uses the part it needs.

### Windows

`ThreadWorker` runs one background thread per worker. Calls go on a queue and the thread takes one
at a time. A custom `SynchronizationContext` posts async continuations back to the queue, so a
method resumes on the same thread after each `await`. The result task completes with
`RunContinuationsAsynchronously`, so the caller's continuation never runs on the worker thread.
`Task.Run` is never used. `ThreadWorker.IsWorkerThread` is checked in the `View` constructor.

`DisposeAsync` closes the queue and fails pending calls. A method that is already running keeps
going until it returns and its result is dropped.

### Browser

`BrowserWorker` calls JavaScript in `BrowserStart.js`. `createWorker` builds a module worker from a
Blob URL (so no extra file is deployed), imports `dotnet.js`, creates the runtime, and calls
`runMain` with `--zurfur-worker <name>`. `Main` calls `BrowserStart.Start`, which sets
`Worker.CurrentName`, runs the generated `ZurfurMain.InitializeWorkers()` to register the methods,
and returns. The page's `index.html` sets `globalThis.ZurfurGui.dotnetUrl` to the resolved
`dotnet.js` URL because a Blob worker can't see the page's import map.

Requests and responses are byte arrays written with `BinaryWriter`, sent with `postMessage`.
`WorkerEntry.Dispatch` (called from the worker's JavaScript) runs the registered handler. The
JavaScript interop generator can't marshal `Task<byte[]>`, so `Dispatch` completes with an integer
handle and JavaScript collects the bytes with `WorkerEntry.TakeResult`.

### Generated code

For each class with worker methods the generator emits another part of the class in
`<Namespace>.<Class>.Worker.g.cs` with:

- `<Method>Async(this Worker worker, ..., CancellationToken cancellationToken = default)`, which
  calls `ZuiWorkerRuntime.Call` or `CallVoid`.
- `Zui_<Method>_Local`, which makes any kind of method look like a `Task`.
- `Zui_RegisterWorkerMethods`, which registers each method's decoder with `ZuiWorkerRuntime`.

`ZurfurWorkers.g.cs` adds `ZurfurMain.InitializeWorkers()`, which calls every
`Zui_RegisterWorkerMethods`. It is emitted whenever the project has a `ZurfurMain` class. Browser
projects pass it to `BrowserStart.Start`; Windows projects ignore it.

See [Code generation](code-generation.md) for the diagnostics (`ZUI007` to `ZUI009`).

### Source map

Paths are relative to `src/`.

- `ZurfurGui/Workers/Worker.cs`, `WorkerMethodAttribute.cs`, `WorkerException.cs`: public API.
- `ZurfurGui/Workers/ThreadWorker.cs`: the Windows implementation.
- `ZurfurGui/Workers/WorkerCodec.cs`: the byte encoding used by browser workers.
- `ZurfurGui/Platform/OsWorker.cs`: the platform interface.
- `ZurfurGui/Generated/ZuiWorkerRuntime.cs`: the calls made by generated code.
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
  Only the browser runtime needs an entry point, to re-register methods in the new .NET runtime.
  That is `InitializeWorkers` (startup option A). It was chosen because it has the fewest unknowns.
  Options B to D are under Future improvements.
- **Workers are explicit.** Creating a browser worker is expensive, so the generator never starts
  one and an application with worker methods but no `Worker.CreateAsync` call creates none.
- **Extension methods, not a proxy class.** `worker.HashAsync(x)` is an extension method generated
  into the user's own `static partial` class, so no per-class worker type is needed and the call
  reads like a library call. That's why the class must be static, top-level, non-generic, and
  partial. The `Async` suffix is kept deliberately, because the call is always async.
- **Why not `Task.Run` on Windows.** It would run every call on a different pool thread, so a
  worker would not be a single thread. `ThreadWorker` has one thread and a queue so Windows matches
  the browser, where a worker is one runtime that handles one request at a time.
- **No isolation on Windows.** Arguments and results aren't serialized there. This was a conscious
  decision to keep the first version simple. The type whitelist keeps events, delegates, and
  controls out cheaply.
- **Both `local` and `encode`/`decode` are passed to `OsWorker.CallAsync`.** The generator doesn't
  know the platform, and the library picks the path at run time. This keeps the generator output
  identical for every platform.
- **Type checking is a whitelist in the generator.** It is a short list that gives a clear error at
  build time. The codec in `WorkerCodec` is a safety net with the same supported types. Lists and
  dictionaries are copied by the browser codec; dictionary comparers are not preserved. Windows
  still passes values by reference, so mutations to a collection can be visible to the caller.
- **Static methods only, objects by handle.** Keeping the generator simple was the first goal, so
  there are no generated remote objects. Stateful objects are a hand-written handle table (see
  Objects with state), and a generated version is described under Future improvements.
- **Names and ids.** A method's wire id is `Namespace.Class.Method`, which is why overloads and
  generics are errors.
- **Cancellation** is `Task.WaitAsync(token)` in `ZuiWorkerRuntime.Call`, so it is the same on both
  platforms and needs nothing in the worker.

## Verification status

All testing so far was manual. There are no automated tests yet.

Verified in headless Edge with a Debug build (the TestApp browser project, dev server):

- A Blob-URL module worker boots .NET with `dotnet.create` and `runMain`, and stays callable after
  `Main` returns. A worker takes about 300 ms to be ready.
- A sync method blocks the worker and queues the next call. Async calls interleave.
- Statics persist within a worker and are separate between workers.
- Errors (a thrown exception, an unregistered id), a 1 MB `byte[]` round trip, dispose, and
  cancellation all behave as described above.
- The hot reload settings warning in the worker's console ("Unable to read Hot Reload browser tools
  settings ... Failed to parse URL") is harmless and appears only in development.

Verified on Windows with a throwaway console test: one thread for all calls, queueing, interleaving,
`WorkerException`, cancellation, dispose, and the codec round trip.

Not verified, and the most likely places for the next bug:

- **Collection round trips.** List and dictionary generator acceptance was compile-checked, but
  browser serialization and deserialization have not been manually verified.
- **Published browser builds.** The sample browser project has `RunAOTCompilation` and
  `PublishTrimmed` on, but only a Debug build was run. `WorkerCodec` uses reflection
  (`Array.CreateInstance`, `Enum.ToObject`), which AOT and trimming may break for arrays of types the
  linker can't see. The generated proxies themselves are direct calls and are safe. If this fails,
  have the generator emit typed read and write code instead of using reflection.
- **Hosting variations.** A non-root base path, a content security policy that blocks `blob:`
  workers, and other browsers (only Edge was run).
- **The Windows and WinForms test form.** `FormTestWorker` was built but not run by hand.
- **Many workers or very large messages.** Messages are copied with `postMessage` and never
  transferred.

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
- `ThreadWorker.Execute` catches every exception and wraps it in `WorkerException`, so a failing call
  never kills the worker thread. An `async void` method is rejected by the generator for that
  reason.
- `ThreadWorker`'s synchronization context throws from `Send` when called off the worker thread, so
  blocking calls such as `.Wait()` on a worker task from another thread are not supported.
- `Worker.PlatformFactory` is settable so a host can supply its own `OsWorker`. A browser worker
  sets it to a throwing factory, so workers can't be nested.
- The generator uses `ForAttributeWithMetadataName` and keeps only strings in its model, so it stays
  incremental. It finds `ZurfurMain` by name, the same as `ZuiEmitMain`.
- `ZUI006` is already used twice by older generator code (nullable binding and unresolved generic).
  The new diagnostics start at `ZUI007` to avoid adding a third.
- The sample form logs the UI thread id, but a browser worker always reports thread 1. Use the worker
  name and the static call count as the evidence of which worker ran a call.

## Future improvements

These are not implemented. See also [Future improvements](future-improvements.md).

- **Generated remote objects.** Generate the handle-table pattern from Objects with state so the
  user only writes the worker-side class. The design below reuses the existing machinery.
  - *Declaration.* A new `[WorkerObject]` attribute goes on an ordinary class (not static, no
    `partial` needed, top-level, non-generic) with `[WorkerMethod]` on its public instance methods.
    The same type and shape rules apply (diagnostics `ZUI007` to `ZUI009`, plus a new one for a
    bad class shape). One public constructor with supported parameter types is the way to create
    it, so there are no constructor overloads. The class can implement `IDisposable` or
    `IAsyncDisposable`, and the generated destroy calls it.
  - *Caller-side proxy.* The generator emits a separate `Remote<Class>` class, so the user never has
    a real instance on the caller side. It holds the `Worker` and the `int` handle, has
    `static Task<Remote<Class>> CreateAsync(Worker worker, <constructor parameters>)`, one
    `<Method>Async(..., CancellationToken)` per worker method, and `DisposeAsync`. It is the
    `RemoteCounter` of the hand-written example, generated.
  - *Worker-side registration.* `Zui_RegisterWorkerMethods` registers three kinds of handler with
    the wire ids `Namespace.Class..ctor`, `Namespace.Class.Method`, and `Namespace.Class..dispose`.
    Method handlers read the handle as their first argument, look up the instance, and call it.
    This reuses `ZuiWorkerRuntime.Register`, `RegisterVoid`, and the codec, so the browser
    transport does not change.
  - *Library support.* Add a hidden `ZuiWorkerObjects` class in the `ZurfurGui.Generated`
    namespace with `int Add(object)`, `T Get<T>(int)`, and `Remove(int)`. It numbers handles with a
    counter that
    only goes up and records `Worker.CurrentName` for each instance, throwing a clear error when a
    call arrives on another worker. That fixes the silent wrong-thread case on Windows with no
    extra code in the generator.
  - *Same thread.* Create, calls, and dispose all go through the worker's queue, so
    nothing new is needed for thread safety on either platform.
  - *Lifetime.* Dispose is explicit. A debug-only finalizer on the proxy could log a leak, but it
    can't release the instance because that needs an async call. Disposing a worker should clear its
    table on both platforms.
  - *Open questions.* Whether a `Remote<Class>` can be passed as an argument to another call on the
    same worker (it would be written as its handle and checked against the worker). Whether
    properties become methods. How to name generated types if two classes in different
    namespaces share a name.
  - *Size.* About one more emit method in `ZuiEmitWorker.cs` for the proxy class, a few more lines in
    the registration emit, one new library class, and one diagnostic. The wire format, the browser
    code, and the platform interface do not change.

- **Published-build check.** Run the TestApp browser project published with AOT and trimming and
  fix the codec if needed (see Verification status).
- **Automated tests.** The test form is the only coverage. The queue, interleaving, cancellation,
  and dispose behavior of `ThreadWorker` is easy to cover with plain unit tests.
- **Other ways to start a worker.** Today the application passes `ZurfurMain.InitializeWorkers` to
  `BrowserStart.Start` and the worker re-runs `Main`. Alternatives, in order of increasing effort:
  - Find the registrations by reflection on the delegate passed as `mainAppEntry`, so `Start` needs
	no extra argument.
  - Generate a `[JSExport]` method for each worker method in the application, so the worker calls
	it directly with no registry. This needs `AllowUnsafeBlocks` and per-method marshaling.
  - Put a `[JSExport]` entry point on the application's `Program` class that the worker calls
	instead of `Main`.
- **Isolation on Windows.** Serialize arguments and results on Windows too so both platforms behave
  the same, including statics and shared arrays.
- **Static detection.** Report a diagnostic when a worker method reads or writes static fields.
- **Real cancellation.** Pass a token into the method so a cancelled call stops running.
- **Transfer instead of copy.** Transfer array buffers to and from the browser worker rather than
  copying them, and reuse the encode buffers.
- **Richer types.** Support records and other data types beyond primitives, arrays, lists, and
  dictionaries.
