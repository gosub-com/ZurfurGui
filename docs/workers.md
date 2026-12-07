# Workers

## Overview

A worker runs code in the background so the GUI stays responsive. An application creates a worker
explicitly, then calls static methods marked with `[WorkerMethod]` on it through a generated
`Remote<Class>` type, as if the worker were a library. Workers look the same on every platform:

```csharp
public static class Hasher
{
    [WorkerMethod]
    public static string Hash(string text) { ... }          // or async Task<string>
}

await using var worker = await Worker.CreateAsync("hasher");
var hasher = new RemoteHasher(worker);                      // generated
var hash = await hasher.HashAsync("hello");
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

- The containing class must be a top-level, non-generic, `public` or `internal` class. It does not
  need to be `partial` or `static`, because the generator adds a separate class and leaves yours
  alone.
- The method must be `static`, non-generic, not overloaded, and `public` or `internal`.
- The generated class is named `Remote` plus the class name (`Hasher` gives `RemoteHasher`) and is
  in the same namespace. It is `public` when your class is `public`, and `internal` otherwise. It
  is an error if a type with that name already exists.
- Each generated method is named by adding `Async` to the method name, so `Hash` becomes
  `HashAsync`, because every call is asynchronous. A name that already ends in `Async` is kept as
  it is. Two worker methods in one class can't produce the same generated name, so `Hash` and
  `HashAsync` together are an error.
- Parameters and results can use `bool`, the integer types, `float`, `double`, `char`, `string`,
  enums, one dimensional arrays, `List<T>`, and `Dictionary<K, V>`, where contained types are
  supported. Collections can be nested. `ref`, `out`, and `in` are not allowed. Other types, such
  as delegates, events, and controls, are errors.
- A parameter can't be named `cancellationToken`.
- Add `using` for the class's namespace to use the generated class from another namespace.

`new RemoteHasher(worker)` sends nothing to the worker. It is a typed wrapper around the `Worker`
that groups the methods of one class, so you can create as many as you like, and its `Worker`
property returns the worker. Each generated method takes the same parameters as the original plus
an optional `CancellationToken`.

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

public static class CounterWorker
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

// Caller side. A thin facade over the generated RemoteCounterWorker.
public sealed class RemoteCounter : IAsyncDisposable
{
    readonly RemoteCounterWorker mRemote;
    readonly int mHandle;

    RemoteCounter(RemoteCounterWorker remote, int handle) { mRemote = remote; mHandle = handle; }

    public Worker Worker => mRemote.Worker;

    public static async Task<RemoteCounter> CreateAsync(Worker worker, int start)
    {
        var remote = new RemoteCounterWorker(worker);
        return new(remote, await remote.CreateAsync(start));
    }

    public Task<int> AddAsync(int amount) => mRemote.AddAsync(mHandle, amount);

    public ValueTask DisposeAsync() => new(mRemote.DestroyAsync(mHandle));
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
- **Memory sharing.** Arguments and results are copied through the worker codec on every
  platform, so a worker never sees or changes a caller's array, and the caller never sees the
  worker's. Dictionary comparers are not preserved.
- **No GUI on a worker.** Creating a `View` on a worker throws. Do not touch controls from a
  worker method. A browser worker has no canvas.
- **Cost.** Each browser worker downloads and boots its own .NET runtime, which takes a few hundred
  milliseconds. Create few workers, and keep them.
- **Cancellation** only abandons the wait (see above).
- **Browser worker boot.** The worker runs the application's `Main` with the arguments
  `--zurfur-worker <name>`. `Main` must call `BrowserStart.Start` first and do nothing heavy.
- **Nested workers.** A worker can't create another worker in the browser.
- **Where worker methods can live.** In the application's assembly or in any assembly it
  references, directly or indirectly (see Registration). Assemblies whose names start with
  `System` or `Microsoft` are not searched.

## Application setup

A Windows application needs nothing beyond `WinStart.Start`. A browser application needs two things:

- `Program.Main` must call `BrowserStart.Start(args, ZurfurMain.MainApp)` first and do nothing else
  heavy. `Main` runs again inside every web worker, where `Start` creates no GUI and returns.
- `index.html` must set `globalThis.ZurfurGui.dotnetUrl = import.meta.resolve(FRAMEWORK)` after it
  evaluates `GetBrowserStartScript()`. A Blob worker can't see the page's import map, so it needs
  the fingerprinted `dotnet.js` URL. `BrowserStart.js` falls back to `./_framework/dotnet.js` when
  it isn't set. See `samples/TestApp/TestApp.Browser/wwwroot/index.html`.

Worker methods register themselves, so there is no registration call. `BrowserStart.Start` lost its
third parameter (`ZurfurMain.InitializeWorkers`), so applications written for the earlier version
must remove it. An application doesn't need a `ZurfurMain` class for worker methods.

<!-- INTERNAL -->

## Implementation Section

### Platform abstraction

A call goes through the same steps on every platform. Only the middle step is platform specific:

1. `ZuiWorkerRuntime.Call` (a generated `Remote<Class>` method calls it) writes the arguments with
   `WorkerCodec`.
2. `OsWorker.SendAsync(id, request)` moves the bytes to the worker and returns the response bytes.
   This is the only platform code.
3. On the worker's own thread or runtime, `WorkerHost.Dispatch(id, request)` finds the registered
   method, decodes the arguments, runs the method, and encodes the result.
4. `ZuiWorkerRuntime.Call` reads the response with `WorkerCodec`, or throws a `WorkerException`.

So stepping through a call on Windows runs the same encode, dispatch, and decode code as the
browser. A response starts with a status byte: `0` followed by the encoded result, or `1` followed
by the error message. `Dispatch` catches every exception from the method and returns it as an error
response, so neither platform has any error handling of its own beyond infrastructure failures such
as a disposed or crashed worker.

`Worker` (public) holds an internal `OsWorker`. `Worker.PlatformFactory` creates it. It throws until
the platform start function replaces it: `WinStart.Start` sets it to `ThreadWorker.Create` and
`BrowserStart.Start` sets it to `BrowserWorker.Create`. A browser worker never replaces it, so the
default's exception is also what stops a worker from creating another worker.

### Wire format

A request is the arguments written in order with `WorkerCodec`, using `BinaryWriter`, so integers
are little-endian. The method id travels separately, not in the bytes. Every value is one of:

- A primitive, written at its natural size (`bool` and `byte` are one byte, `char` is a
  `BinaryWriter` char, `float` and `double` are 4 and 8 bytes). An enum is an `int64`.
- A `string`, `byte[]`, other array, `List<T>`, or `Dictionary<K,V>`: a `bool` that is false for
  null, then the length or count (an `int`; strings use the `BinaryWriter` string encoding),
  then the elements, or key and value pairs for a dictionary.

A response is a status byte. `0` is followed by the encoded result (nothing for a void method), and
`1` is followed by the error message as a string.

### Registration

The generator emits a static class `Zui_Register<Class>` for each worker class, and marks its
`Register` method as a `[ModuleInitializer]`. It registers the class's methods with `WorkerHost`.
The same code runs on every platform and no application code calls it.

A module initializer runs when the assembly is first used. On Windows the caller has already used
it by creating the generated `Remote<Class>`. A browser web worker only runs `Main`, so it may not
have touched the assembly. When `WorkerHost.Dispatch` doesn't find an id, it runs the module
constructors of the entry assembly and every non-framework assembly it references (once), then looks
again. An id that is still missing is reported as an error response. Assemblies loaded by other
means after that point aren't scanned.

### Windows

`ThreadWorker` (in `ZurfurGui.Windows`) runs one background thread per worker. Requests go on a
`BlockingCollection` and the thread takes one at a time and calls `WorkerHost.Dispatch`. A custom
`SynchronizationContext` posts async continuations back to the same collection, so a method resumes
on the same thread after each `await`. The result task completes with
`RunContinuationsAsynchronously`, so the caller's continuation never runs on the worker thread.
`Task.Run` is never used. `Worker.IsWorkerThread` is checked in the `View` constructor.

`DisposeAsync` completes the collection and fails pending calls. A method that is already running
keeps going until it returns and its result is dropped. Work still queued is never run.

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

### Generated code

For each class with worker methods the generator emits one file, `<Namespace>.<Class>.Worker.g.cs`,
with two types. Your class is not touched.

- `Remote<Class>`, a `sealed` class with a `Worker` property, a constructor that takes the `Worker`
  (and throws on null), and a method per worker method:
  `<Method>Async(..., CancellationToken cancellationToken = default)`. Each calls
  `ZuiWorkerRuntime.Call<T>` or `CallVoid` with `this.Worker`. It is `public` or `internal` to match
  the user's class.
- `Zui_Register<Class>`, an `internal static` class whose `Register` method is a
  `[ModuleInitializer]`. It registers each method with `ZuiWorkerRuntime` by calling the user's
  static method with its fully qualified name. The registered handler reads the arguments and
  returns a `Task` whatever kind of method the user wrote.

The generated lambdas use the locals `zuiWriter` and `zuiReader`, so a parameter with one of those
names breaks the generated code. A parameter named `cancellationToken` is reported (`ZUI008`).

See [Code generation](code-generation.md) for the diagnostics (`ZUI007` to `ZUI009`).

### Source map

Paths are relative to `src/`.

- `ZurfurGui/Workers/Worker.cs`, `WorkerMethodAttribute.cs`, `WorkerException.cs`: public API.
- `ZurfurGui/Workers/WorkerHost.cs`: requests, responses, the registry, and dispatch. The same on
  every platform.
- `ZurfurGui/Workers/WorkerCodec.cs`: the byte encoding.
- `ZurfurGui/Platform/OsWorker.cs`: the platform interface (`SendAsync` and `DisposeAsync`).
- `ZurfurGui/Generated/ZuiWorkerRuntime.cs`: the calls made by generated code.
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
  The registration is a generated module initializer, so there is nothing to call on any platform.
  It replaced an explicit `ZurfurMain.InitializeWorkers` that only browser applications passed to
  `BrowserStart.Start`, which made the two platforms register differently.
- **Workers are explicit.** Creating a browser worker is expensive, so the generator never starts
  one and an application with worker methods but no `Worker.CreateAsync` call creates none.
- **A generated `Remote<Class>`, not extension methods on `Worker`.** The first version put
  `worker.HashAsync(x)` on `Worker` itself, so every method of every class showed up on every
  worker, although each is really a static function of one class run on a worker. Now
  `new RemoteHasher(worker).HashAsync(x)` lists only that class's methods. The remote type is a
  separate class, so the user's class needs no `partial` or `static`, and the parameter name
  `worker` is no longer reserved. The `Async` suffix is added because every call is asynchronous,
  and is not doubled when the name already has it. Static methods taking the worker
  (`Hasher.HashAsync(worker, x)`) were rejected because a remote object needs a handle, so objects
  would have needed a second, different call shape.
- **The remote type does nothing on the worker.** `new Remote<Class>(worker)` only stores the
  worker. Creating one costs nothing, and there is no state to dispose. The same shape is what a
  generated remote object would extend (see Future improvements).
- **Why not `Task.Run` on Windows.** It would run every call on a different pool thread, so a
  worker would not be a single thread. `ThreadWorker` has one thread and a queue so Windows matches
  the browser, where a worker is one runtime that handles one request at a time.
- **Windows goes through the codec too.** The platform interface only moves bytes, so the encode,
  dispatch, decode, and error handling code is shared and can be stepped through on Windows. It
  also gives Windows the browser's copy semantics for arguments and results. It costs a copy per
  call, which is small next to the cost of crossing to another thread. Static fields are still
  shared on Windows, which can't be hidden.
- **Errors travel in the response.** `WorkerHost.Dispatch` turns an exception into an error
  response instead of letting the platform report it, so a method failure looks the same on both
  platforms. The caller gets a `WorkerException` with the message only. The exception type and
  stack trace don't cross the boundary.
- **Platform code lives in the platform assembly.** `ThreadWorker` is the Windows implementation
  of a web worker, so it is in `ZurfurGui.Windows`. The common library has no implementation and
  fails with a clear message until the platform start function installs one.
- **Type checking is a whitelist in the generator.** It is a short list that gives a clear error at
  build time. The codec in `WorkerCodec` is a safety net with the same supported types. Lists and
  dictionaries are copied; dictionary comparers are not preserved.
- **Static methods only, objects by handle.** Keeping the generator simple was the first goal, so
  there are no generated remote objects. Stateful objects are a hand-written handle table (see
  Objects with state), and a generated version is described under Future improvements. The
  `Remote<Class>` naming and shape leave room for it.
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

Verified on Windows with a throwaway console test (after the byte pipe change): sync, async, and
void methods, arrays, lists and dictionaries (copied, not shared), a thrown exception (sync and
async) becoming a `WorkerException` with the worker still alive, one thread for all calls including
after an `await`, `Worker.CurrentName`, cancellation, dispose with a pending call, and a call after
dispose. After the per-class module initializer and `BlockingCollection` changes, a smaller rerun
again passed: async and sync results, one thread across an `await`, an async call interleaving with
a sync call, a sync call blocking the next one, cancellation, dispose failing both a running and a
queued call, a call after dispose, and a second dispose.

Verified in headless Edge after the module initializer change (and again after it moved onto each
worker class), by calling the worker's JavaScript functions directly: a worker whose `Main` only
ran `BrowserStart.Start` registers the methods on the first request, a sync and an async method
return the expected response, statics persist between calls, and an unregistered id and malformed
arguments return an error response.

Verified after the `Remote<Class>` change: on Windows, a smaller rerun passed through a
`RemoteWorkerTest` (the worker property, a null worker rejected, async and sync results, two
remotes sharing one worker, interleaving, cancellation, dispose, and a call after dispose). In
headless Edge the same registration and error checks passed with the new `Zui_Register<Class>`
holder. A throwaway project checked the generator diagnostics: a non-static, non-partial, internal
class works, a parameter named `worker` works, a method already ending in `Async` keeps its name,
and each of these gives the expected error: `Foo` with `FooAsync`, a private method, an existing
`Remote<Class>` type, a `cancellationToken` parameter, a nested class, and an instance method.

To repeat that check without a test framework: start the dev server with
`dotnet run --project samples\TestApp\TestApp.Browser --no-launch-profile --urls http://localhost:52209`,
start Edge with `msedge --headless=new --remote-debugging-port=9222 http://localhost:52209`,
and drive it over the Chrome DevTools Protocol (a PowerShell `ClientWebSocket` works) with
`Runtime.evaluate`. Call `ZurfurGui.createWorker(name)`, then `ZurfurGui.callWorker(worker, id,
bytes)`, then `ZurfurGui.takeWorkerResult(handle)`. Requests are raw bytes, for example four zero
bytes for an `int` argument of 0. The Visual Studio build tool can use a stale source generator, so
build with `dotnet build ZurfurGui.sln` before testing.

Not verified, and the most likely places for the next bug:

- **Collection round trips in the browser.** The codec is the same code that Windows now runs, and
  Windows round trips of lists and dictionaries pass. A browser run of them has not been done.
- **Published browser builds.** The sample browser project has `RunAOTCompilation` and
  `PublishTrimmed` on, but only a Debug build was run. `WorkerCodec` uses reflection
  (`Array.CreateInstance`, `Enum.ToObject`), which AOT and trimming may break for arrays of types the
  linker can't see. The generated `Remote<Class>` methods are direct calls and are safe. If this fails,
  have the generator emit typed read and write code instead of using reflection. A trimmer might
  also drop the module initializer, or `Assembly.Load` of the assemblies that `WorkerHost` scans, so
  check that registration still works in a published build.
- **Worker classes in other places.** Only a worker class in the application's own assembly, in a
  named namespace, was run. These should work but were not tried: a worker class in a referenced
  library assembly (the `WorkerHost` scan is meant to find it, and the generated `Remote<Class>` is
  `internal` there unless the class is `public`), a class in the global namespace (the generator
  omits the `namespace` line), and two worker classes with the same name in different namespaces
  (each generates its own file and its own `Zui_Register<Class>` in its own namespace).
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
- `WorkerHost.Dispatch` catches every exception and returns it in the response, and
  `ThreadWorker.Execute` also guards against anything else, so a failing call never kills the worker
  thread. An `async void` method is rejected by the generator for that reason.
- `ThreadWorker`'s synchronization context throws from `Send` when called off the worker thread, so
  blocking calls such as `.Wait()` on a worker task from another thread are not supported.
- `Worker.PlatformFactory` is `internal` and is set by the platform assemblies (they can see the
  library's internals). A browser worker leaves the default (a factory that throws), so workers
  can't be nested.
- The generator uses `ForAttributeWithMetadataName` and keeps only strings in its model, so it stays
  incremental.
- `ZUI006` is already used twice by older generator code (nullable binding and unresolved generic).
  The new diagnostics start at `ZUI007` to avoid adding a third.
- The sample form logs the UI thread id, but a browser worker always reports thread 1. Use the
  worker name and the static call count as the evidence of which worker ran a call.

## Future improvements

These are not implemented. See also [Future improvements](future-improvements.md).

The feature is complete and working as described above, so everything here is optional. A sensible
order is: automated tests first (they make every later change safer), then the published-build
check (it can invalidate the codec or the registration), then generated remote objects.

- **Generated remote objects.** Generate the handle-table pattern from Objects with state so the
  user only writes the worker-side class. The generated `Remote<Class>` type, the registration
  class, and the wire format were designed so this is an extension of what exists. It is not
  implemented. Here is what it would take.
  - *Declaration.* A new `[WorkerObject]` attribute goes on an ordinary class (not static,
    top-level, non-generic, `public` or `internal`) with `[WorkerMethod]` on its instance methods.
    `Analyze` already finds the methods, so it would also read the class's attributes, and an
    instance `[WorkerMethod]` in a class without `[WorkerObject]` stays a `ZUI008` error. Mixing
    static methods into a `[WorkerObject]` class should be an error at first. The class needs
    exactly one `public` or `internal` constructor whose parameters have supported types, so there
    are no constructor overloads. The same type rules (`ZUI009`) apply, and the new class-shape
    errors need new ids (`ZUI010` and up). The class can implement `IDisposable` or
    `IAsyncDisposable`, and the generated destroy calls it.
  - *Caller side.* The same `Remote<Class>` name and file, but with a handle. It has a private
    constructor taking the `Worker` and an `int` handle, `static async Task<Remote<Class>>
    CreateAsync(Worker worker, <constructor parameters>, CancellationToken ct = default)`, a
    `DisposeAsync` that is safe to call twice, and the usual `<Method>Async(..., ct)` methods that
    write the handle first. `EmitProxy` gets a flag for "write the handle first", and the rest
    (`Call`, `CallVoid`, the codec, the platform pipe) does not change. It is the `RemoteCounter`
    of the hand-written example, generated, so `Remote<Class>` means "the thing you call" for both
    static classes and objects.
  - *Worker side.* `Zui_Register<Class>.Register` registers three kinds of handler with the wire
    ids `Namespace.Class..ctor`, `Namespace.Class.Method`, and `Namespace.Class..dispose`. The
    constructor handler reads the arguments, creates the instance, and returns its handle (a
    `Register<int>`). A method handler reads the handle as its first argument, looks up the
    instance, and calls it. The dispose handler removes the instance and disposes it, awaiting
    `IAsyncDisposable`. All of it uses the existing `ZuiWorkerRuntime.Register`, `RegisterVoid`,
    `Read`, and `Write`.
  - *Library support.* A hidden `ZuiWorkerObjects` class in the `ZurfurGui.Generated` namespace
    with `int Add(object)`, `T Get<T>(int)`, and `Remove(int)`. The table must be thread safe
    (a `ConcurrentDictionary` and an `Interlocked` counter that only goes up), because on Windows
    all workers share the same statics. It records which worker created each instance and throws a
    clear error when a call arrives from another worker, which fixes the silent wrong-thread case
    on Windows. `Worker.CurrentName` is only for diagnostics and may repeat, so use a unique id per
    worker. `ThreadWorker` and `BrowserStart` would set it, for example as a `Worker.CurrentId`
    that `ThreadWorker.Create` takes from a counter and the browser passes after the worker name.
  - *Same thread.* Create, calls, and dispose all go through the worker's queue, so nothing new is
    needed for thread safety on either platform.
  - *Lifetime.* Dispose is explicit. A debug-only finalizer on the remote type could log a leak,
    but it can't release the instance because that needs an async call. Disposing a worker should
    dispose and clear its instances on Windows, where the shared static table would otherwise keep
    them. That cleanup has to run on the worker thread (queue it in `ThreadWorker.DisposeAsync`
    before the collection is completed, for example a `ZuiWorkerObjects.RemoveWorker` call), so
    the instances' `Dispose` methods run where they were created. The browser discards the
    objects with the runtime, and their `Dispose` methods never run.
  - *Failure cases.* A constructor that throws returns an error response and adds no handle. Handles
    start at 1, so 0 is never valid. A call with an unknown or disposed handle should fail with a
    clear message (it arrives as a `WorkerException`). Disposing twice is a no-op on the caller (an
    `Interlocked` flag) and an unknown handle in the dispose handler is also a no-op.
  - *Re-entrancy.* An async method on an object lets other calls to the same object run while it
    is awaiting, because the worker handles the next request then. No locks are needed, but the
    object's state can change across an `await`. This is the same rule as for any async code on a
    single thread, and it belongs in the user documentation for remote objects.
  - *Open questions.* Whether a `Remote<Class>` can be passed as an argument to another call on the
    same worker (it would be written as its handle and checked against the worker; a shared
    internal interface that exposes the `Worker` and handle would help the generator). Whether
    properties become methods. How to name generated types if two classes in different
    namespaces share a name, which the `Remote<Class>` name already reports as an error.
  - *Returning and passing objects.* A method can't return a `Counter` because only data crosses,
    but a generated version could allow a worker method to create and return another
    `[WorkerObject]`. The worker handler would write the handle (after `ZuiWorkerObjects.Add`) and
    the caller would wrap it in a new `Remote<Other>(worker, handle)`. Passing a remote as an
    argument is the reverse, written as its handle. That needs `IsSupportedType` to accept
    `[WorkerObject]` types, and the remote constructor taking a handle to be `internal` instead of
    `private`. Leave it for a second step after create, call, and dispose work.
  - *Generator changes.* `Analyze` runs per method via `ForAttributeWithMetadataName` on
    `WorkerMethodAttribute`. For objects, read `cls.GetAttributes()` for `[WorkerObject]` and the
    constructor from the class symbol, and carry them in `WorkerMethodInfo` as strings (add
    `IsObject` and the constructor's parameter list, and keep symbols out of the model). A class
    with `[WorkerObject]` and no `[WorkerMethod]` methods generates nothing but still needs a
    constructor, so the pipeline should also trigger on the class attribute. `Generate` groups by
    class already. `EmitProxy` and `EmitRegistration` get the handle flag, and the constructor and
    dispose handlers are new emit methods.
  - *Size.* About one more emit path in `ZuiEmitWorker.cs` for the constructor, handle, and
    dispose pieces, one new library class, and a few diagnostics. The wire format, the browser
    code, and the platform interface do not change.
  - *Suggested order.* First write `ZuiWorkerObjects` and prove it with the hand-written `Counter`
    of Objects with state (extend the sample form). Then write by hand the code the generator
    should emit for that `Counter`. Then add the attribute, the analysis, and the emit methods
    until the generated code matches. Add the new diagnostics last.
  - *How to verify.* Reuse the earlier approach (a throwaway Windows console test, and headless
    Edge over the DevTools Protocol, see Verification status), or write the automated tests first.
    Cases: create, call twice (state is kept), two objects are independent, call after dispose
    fails with a `WorkerException`, double dispose is fine, a constructor that throws leaves no
    object, a handle used on another worker fails with the clear error, and disposing the worker
    disposes its objects on Windows.
  - *Documentation.* When it is done, move the hand-written pattern in Objects with state into a
    short note for people who need something the generator doesn't do, put the new rules in the
    user section above the `INTERNAL` marker, and update section 4 and the diagnostics table of
    [Code generation](code-generation.md).

- **Simpler registration.** Put the assembly name in the wire id
  (`Assembly/Namespace.Class.Method`). On a miss, `Assembly.Load(name)` and `RunModuleConstructor`
  replace most of `WorkerHost`'s scanning code (the scan, the framework-name filter, and the
  visited set), and a missing assembly gives a precise error. Not done yet because the scan works
  and is verified.
- **Remove the result mailboxes.** The two mailboxes (`takeWorkerResult` in JavaScript and
  `WorkerEntry.TakeResult`) exist because the JavaScript interop generator can't marshal
  `Task<byte[]>`. They might go away if a `Task<JSObject>` can carry the `Uint8Array`, or if the
  bytes travel as base64 in a `Task<string>`. Try it, and keep the mailboxes if it isn't clean.
- **Typed codec.** Have the generator emit typed read and write code instead of the reflection in
  `WorkerCodec`. Do this only if the published AOT and trimming check needs it.
- **Published-build check.** Run the TestApp browser project published with AOT and trimming and
  fix the codec if needed (see Verification status).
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
- **Real cancellation.** Pass a token into the method so a cancelled call stops running.
- **Transfer instead of copy.** Transfer array buffers to and from the browser worker rather than
  copying them, and reuse the encode buffers.
- **Richer types.** Support records and other data types beyond primitives, arrays, lists, and
  dictionaries.
