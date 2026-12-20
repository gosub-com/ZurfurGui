# Audio

Stereo audio output that works the same way on Windows and in a browser. A synthesizer lives on a
[worker](workers.md) and fills buffers of samples. The library plays them. The samples never pass
through the UI thread.

The contract mirrors the browser's AudioWorklet model, because the browser is the primary target:
fixed size buffers circulate between the synthesizer and the device, and a buffer goes back for
reuse as soon as the device has copied its last sample. Windows follows the same model, so a
synthesizer behaves the same on both.

## Quick start

```csharp
// The synthesizer is a worker object, so it has a generated proxy (see Workers)
public sealed class Synthesizer : IAudioSource, IDisposable
{
    public Synthesizer() => AudioSource.Set(this);     // runs on the worker
    public void FillBuffer(Span<float> left, Span<float> right) { /* one channel each */ }
    public void MissedDeadline(int count) { }
    public void Dispose() => AudioSource.Set(null);

    [WorkerMethod] public void StartBeep() { /* ... */ }
}

// 1. Create the worker and the synthesizer early, for example when the form is created, and
//    not in the click handler (see Browser requirements).
_worker = await Worker.CreateAsync("synth");
_synth = await SynthesizerProxy.CreateAsync(_worker);

// 2. In the click handler, OpenAsync must be called before the handler's first await.
void ButtonStart_Click()
{
    var openTask = AudioDevice.OpenAsync(_worker, 48000, 256, 4);
    // ... await openTask later, and keep the device
}

// 3. Dispose the device before its worker
await _device.DisposeAsync();
```

`samples/TestApp/TestApp/Synthesizer.cs` and `FormTestSynthesizer.Control.cs` are a complete
example that can be run on both platforms.

## The API

All audio types are in the `ZurfurGui.Audio` namespace.

| Type | Side | Purpose |
|---|---|---|
| `IAudioSource` | worker | Implemented by the synthesizer: `FillBuffer` and `MissedDeadline`. |
| `AudioSource` | worker | `Set`, `SampleRate`, `BufferLength`, `QueueSize`, `SetQueueSize`. |
| `AudioDevice` | UI | `OpenAsync(worker, sampleRate, bufferLength, queueSize)` and `DisposeAsync`. |

`FillBuffer(Span<float> left, Span<float> right)` must fill both spans completely. Each has
`AudioSource.BufferLength` samples (one per frame), and their contents on entry are undefined. The
two spans are usually the two halves of one block of memory, which the platform owns and recycles,
so they can't be kept (a `Span` can't be stored in a field anyway).

`MissedDeadline(int count)` says that the device ran out of data and played silence (see Missed
deadlines).

Rules the caller can rely on:

- `FillBuffer` and `MissedDeadline` are only called on the worker that was passed to `OpenAsync`,
  one at a time, and never in the middle of a synchronous worker method. The synthesizer needs no
  locks, even though `StartBeep` and `FillBuffer` change the same fields. This is the same on
  every platform.
- The sample rate is 48000. `OpenAsync` throws `ArgumentOutOfRangeException` for any other rate.
  Read `AudioSource.SampleRate` in `FillBuffer`, not in the constructor, because the device may
  not be open yet.
- The buffer length (frames per buffer) must be 128, 256, 384, 512, 768, or 1024. The queue size
  (buffers in circulation) must be 1 to 16. Anything else throws
  `ArgumentOutOfRangeException`.
- Latency is roughly `queueSize * bufferLength / sampleRate` plus the platform's own latency. For
  example 4 buffers of 256 frames is about 21 ms, and 16 buffers of 1024 frames is 341 ms. A bigger
  queue gives the synthesizer more time to deliver a buffer before a deadline is missed, at the
  cost of latency. With a queue size of 1 the synthesizer still has one render quantum (128 frames,
  2.7 ms) to return the next buffer.
- `AudioSource.SetQueueSize(bufferLength, queueSize)` is for the synthesizer, on its worker
  (typically from `MissedDeadline`, or from a worker method like the sample's `SetQueueSize`). The
  active platform applies the change, and handling of already-generated buffers is platform-specific.
  It throws `InvalidOperationException` if no device is open. It is not on `AudioDevice`, because
  the synthesizer decides what latency it can sustain.
- The synthesizer and the device can be created in either order. Until both exist, the output is
  silence. `MissedDeadline` does nothing when no source is set.
- Only one device can be open at a time in an application. `OpenAsync` throws
  `InvalidOperationException` if one is already open. Disposing the device allows opening another.
- Dispose the device before its worker. If the worker is disposed first, the device closes itself.
- A synchronous worker method that runs long (or any code that blocks the worker) stops buffers
  from being refilled, so deadlines are missed and the output is silent for a while. This is
  expected. A loop that awaits `Task.Yield()` is not a cure in a browser worker: it still missed many
  deadlines in the test (see Verification status).
- A synthesizer must not throw from `FillBuffer`. If it does, both channels are replaced with
  silence and the error is logged (at most once per second).
- When the device runs out of data it plays silence, which is the simplest option and not the
  best. This is expected to be improved.

### Missed deadlines

A deadline is missed when the device needs data and the queue has none. The count is in render
quanta: one quantum is 128 frames, 2.7 ms at 48 kHz, which is what a browser asks for each time.
On Windows the device asks for any number of frames, so the silent frames are rounded up to quanta.

- The first missed quantum of an episode is reported at once, as `MissedDeadline(1)`, so there is
  quick feedback.
- If the next quantum is supplied, that is all.
- If the episode lasts longer, the further missed quanta are counted and reported in one call
  when data is available again.
- The counts of one episode add up to its total. A synthesizer that wants the total adds them up.
  One that wants to react quickly (for example by making the queue bigger) can do so on the first
  call.
- Nothing is reported until the queue has been filled for the first time after opening, or after a
  queue size change. An episode that is still going when the queue size changes or the device closes
  is not reported any further.
- A one second `Spin` on the worker is about 375 quanta. While the worker is blocked the messages
  wait in its queue, so they arrive after it is free again.

### Browser requirements

- `AudioDevice.OpenAsync` must be called from a user gesture (a click or key handler), and before
  the handler's first `await`. A browser only lets a page start audio from a gesture. Chrome and
  Edge accept any time after the user has interacted with the page, but Safari is believed to
  require the call to be in the gesture's own call stack, so the rule is written for the strictest
  browser. Only the creation and `resume()` of the audio context have to be in the gesture. The
  rest of the open (loading the worklet, connecting the nodes) is asynchronous, and the context
  stays running through it.
- Because `OpenAsync` takes a `Worker`, the worker (and the synthesizer) must already exist when
  the click arrives. Create them earlier, for example when the form is created. Awaiting
  `Worker.CreateAsync` inside the click handler uses up the gesture. Disable the Start button until
  they are ready (`IsEnabled` in `SetGuiState`), and have the click handler ignore (and log) an
  early click anyway, as the sample does. `Button` runs the handler synchronously, so the handler
  can call `OpenAsync` before its first `await`.
- If the context isn't allowed to start, it is created suspended and nothing is heard. As a safety
  net the library resumes it at the next key press or pointer press anywhere on the page.
- AudioWorklet is only available in a secure context: HTTPS, or `localhost`. On plain HTTP the
  browser doesn't define `audioWorklet`, and `OpenAsync` throws an exception that says so.
  Remember this when hosting the sample.
- 48 kHz is supported by all modern browsers. If the browser gives a different rate the open
  fails with an exception.

## Known gaps

- Underruns play silence.
- Only 48 kHz, stereo, and output. No input, no device selection, and no volume control.
- One device at a time and one source per worker.
- Windows latency is about 100 ms from WinMM on top of the queue, and isn't tuned.
- Safari and iOS haven't been tested.

<!-- INTERNAL -->

## Implementation Section

### Source map

| File | Purpose |
|---|---|
| `ZurfurGui/Audio/IAudioSource.cs` | The synthesizer interface. |
| `ZurfurGui/Audio/AudioSource.cs` | `[ThreadStatic]` source and configuration, plus the internal `Configure`, `Reset`, `Fill` (two spans), `Missed`, and `Validate` that the platforms use. |
| `ZurfurGui/Audio/AudioDevice.cs` | `OpenAsync`, the one device check, validation, and the worker disposal link. |
| `ZurfurGui/Platform/OsAudio.cs` | Internal interface with `DisposeAsync` only. Opening is the factory, and reconfiguring is `AudioSource.PlatformSetQueueSize`. |
| `ZurfurGui.Browser/Audio/BrowserAudio.cs` | `OsAudio` for the browser, and the factory `Create`. |
| `ZurfurGui.Browser/Audio/AudioEntry.cs` | `[JSExport]` entry points called by the worker's JavaScript, and the unmanaged scratch block that `Fill` shares with it. |
| `ZurfurGui.Browser/Audio/AudioInterop.cs` | `[JSImport]` declarations (`openAudio`, `closeAudio`, `audioSetQueueSize`). |
| `ZurfurGui.Browser/BrowserStart.js` | `openAudio`, `closeAudio`, the worklet source, and the pump inside `workerBoot`. |
| `ZurfurGui.Windows/Audio/WindowsAudio.cs` | `OsAudio` for Windows (NAudio WinMM). |
| `samples/TestApp/TestApp/Synthesizer.cs` and `FormTestSynthesizer.*` | The sample synthesizer and the manual test form. |

### Architecture

Two things are kept apart: who owns the device, and who produces the samples.

```text
Main thread (UI)                 Synth worker                     Audio thread (browser only)
----------------                 ------------                     ---------------------------
AudioDevice.OpenAsync(worker)
  JS: new AudioContext
      addModule(worklet blob)
      new AudioWorkletNode
      new MessageChannel
      port1 -> worker  ----------> worker JS keeps port1
      port2 -> node.port ----------------------------------------> worklet keeps port2

                                 worker JS: buffer <-> .NET Fill
                                 port1 <================ Float32Array buffers ============> port2
                                 port1 <---- "missed" ---------------------------------------- port2
```

The main thread creates the context, the node, and the channel, hands out the two ports, and then
is no longer involved. Audio messages go straight between the worker and the worklet. C# never
sees a port, a node, or a channel. It only sees `FillBuffer` and `MissedDeadline`, on the worker.

The synthesizer is one remote object with no local half. The generated
`SynthesizerProxy.CreateAsync(worker)` creates it with its parameterless constructor on the
worker, and the constructor registers it with `AudioSource.Set(this)`. The UI side never holds an
`IAudioSource`. The device is opened for the worker, and the worker decides what is being played.

### Browser

`BrowserAudio.Create` (the factory) is not `async`. It calls the `openAudio` import before it
returns, so the JavaScript runs inside the user gesture. `AudioDevice.OpenAsync` is not `async`
either, for the same reason.

`ZurfurGui.openAudio(workerId, sampleRate, bufferLength, queueSize)` (main thread):

1. Fail with a clear error if `AudioContext` or `AudioWorkletNode` is missing, or the page is not
   a secure context.
2. Create `new AudioContext({ sampleRate, latencyHint: "interactive" })` and call `resume()`
   without awaiting it (in Chrome the promise stays pending until audio is allowed). These two
   calls are the only ones that need the gesture, and they happen before the first `await`.
   Check `context.sampleRate` right away and fail (closing the context) if it differs.
3. `await audioWorklet.addModule(blobUrl)`. The processor source is a function in
   `BrowserStart.js`, stringified into a Blob like `workerBoot`.
4. Create the `AudioWorkletNode` (no inputs, one stereo output) and a `MessageChannel`. Post
   `audioAttach` with `port1` to the worker and `attach` with `port2` to the node.
5. Connect to the destination. If the context isn't `"running"` yet, log a warning and add a
   one time `pointerdown` and `keydown` listener that resumes it. Store the context and node under
   an audio id and resolve with the id.

`closeAudio` posts `audioDetach` to the worker (ignoring a worker that is gone) and `detach` to
the node, disconnects, and awaits `context.close()`.

| Direction | Message | Notes |
|---|---|---|
| main to worker | `audioAttach` | transfers `port1`, carries the initial configuration |
| main to worker | `audioDetach` | stop the pump, close the port, reset `AudioSource` |
| main to node | `attach`, `detach` | transfers `port2`; `detach` closes it |
| worker to worklet | `config` | `{ gen, bufferLength, queueSize }`, starts a new pool without clearing queued audio |
| worker to worklet | `buffer` | `{ gen, data }`, a `Float32Array` of `2 * bufferLength`, transferred. The left channel is the first half and the right channel is the second half (not interleaved) |
| worklet to worker | `buffer` | the same array coming back after it was fully copied |
| worklet to worker | `missed` | `{ count }`, at the start (1) and end (further misses) of an episode |

Buffers are transferred, never copied, so they circulate without allocation. A pool of buffers is
only allocated when the worker attaches or changes the queue size. Each side also reuses one
message object and one transfer list for every `postMessage`, because `postMessage` serializes them
during the call.

The worklet (`audioWorkletSource`, registered as `"zurfur-audio"`) keeps a queue of ready buffers,
the current buffer and read position, a generation number, a primed flag, and the episode state.
Each `process()` call copies as many frames as the output array has (not assuming 128), across
buffers. Because a buffer is planar, each channel is one native `TypedArray.set` of a `subarray`
(and silence is `fill(0)`), with no per sample loop in JavaScript. If the output has only one
channel, only the left channel is written. The moment the last frame of a buffer is copied it is
posted back to the worker, which is what gives a queue size of 1 a full quantum for the worker to
return the next buffer.

A `config` message preserves the current buffer and FIFO, so every already-generated buffer plays in
order, even across repeated changes. Only buffers from the latest generation count toward priming
its configured queue size; older queued audio does not count toward the new pool. A completed buffer
is returned with its own generation. The worker refills it only if that generation is still current,
so old-size buffers are discarded only after their audio has played. `process()` always returns
`true` until detached.

The worker pump is inside `workerBoot`. It handles `audioAttach` and `audioDetach`, fills a
returned buffer through `AudioEntry.Fill`, and posts it back. It defines
`self.ZurfurGui = { audioSetQueueSize }` so .NET running on the worker can call JavaScript.
`AudioSource.SetQueueSize` calls `audioSetQueueSize`, which increments the generation, posts
`config`, and allocates a new pool.

How .NET hands its samples to JavaScript: `AudioEntry.Fill` keeps one block of unmanaged memory
(`NativeMemory.AlignedAlloc`) of `2 * BufferLength` floats. The left channel is the first half and
the right channel is the second half, and `AudioSource.Fill` passes the two halves to the
synthesizer as `Span<float>`. `Fill` returns the block's address as an `int`, and no marshalling
happens (the call only passes an `int`). JavaScript then copies the whole block with one native
`data.set(heap.subarray(start, start + data.length))` (the heap is `api.localHeapViewF32()`) into
the `Float32Array` it is about to transfer. That `memcpy` is the one copy per buffer, and there is
no loop anywhere. The heap view is fetched after `Fill` returns, because the synthesizer may have
grown the memory, which replaces the view. The copy can't be removed, because a buffer that is
transferred to the worklet can't be a view of the WebAssembly memory. The block is freed and
replaced when the buffer length changes, and freed in `Detach`.

Why one planar buffer and not two: the hardware wants separate channels, so the whole pipeline
is planar, from the synthesizer's two spans to the worklet's two output arrays. One buffer with the
left channel first and the right channel second is one allocation, one transfer, and one message
per buffer, and one `memcpy`. Two buffers would double the messages and transfers for no gain, and
the halves are just as cheap to `subarray`. `Span<float>` was chosen over `float[]` because the
two channels can then be views of the same block (an array can't be sliced without a copy), the
synthesizer can't keep a reference to memory that is recycled, and the browser's block is
unmanaged and so has no array at all.

### Windows

`WindowsAudio` (installed by `WinStart.Start` as `AudioDevice.PlatformFactory`) uses NAudio 3.x
(`NAudio.WinMM`). `WaveOutEvent` is obsolete in NAudio 3, so it uses `WaveOut` with
`BufferMilliseconds = 50` and `NumberOfBuffers = 2`, and `SampleToWaveProvider16`, which is the most
widely supported format.

It mirrors the browser. A lock protected queue of ready `float[]` buffers is read by the NAudio
thread. Each buffer is planar (`2 * bufferLength` floats, left channel first), so `Read`
interleaves it into the span that NAudio supplies, which is the only place Windows copies
samples. When a buffer is used up it is handed back with `ThreadWorker.Post(Refill)`, which runs
on the worker thread, calls `AudioSource.Fill` with the two halves, and queues it.
`AudioSource.Configure` and `Reset` also run on the worker thread, which is why the
`[ThreadStatic]` state works (a worker is a thread). `AudioSource.PlatformSetQueueSize` reaches
the open `WindowsAudio` through a static, because there is one device.

WinMM asks for chunks of about 50 ms, which can be more than a small queue holds. Rather than play
silence at once, `Read` waits up to 20 ms (`WAIT_BUDGET_MS`) per chunk for the worker to refill, and
then zero fills. The missed deadlines use the same rules as the worklet, with silent frames rounded
up to quanta of 128.

### Decisions and rationale

- **The main thread creates the AudioContext and the worklet.** An AudioWorkletNode can only be
  created from the main thread's context. It also keeps the user gesture, because `OpenAsync` makes
  the JavaScript call before its first `await`.
- **The worker must exist before `OpenAsync`.** Creating a worker boots a .NET runtime and is
  asynchronous, so it can't be done in the same click without losing the gesture. Rejected: a
  `Task<Worker>` argument, or a separate "unlock" call.
- **The channel is created in one JavaScript function.** `openAudio` posts the ports straight to
  the worker that `createWorker` tracks, and the node. No change to the generator or to the call
  and result traffic was needed.
- **The synthesizer registers itself.** Being a remote object it can't take an `IAudioSource` in a
  constructor. It calls `AudioSource.Set(this)`, and `AudioSource` is `[ThreadStatic]`, so it is one
  source per worker.
- **The worker owns the configuration.** Main passes the initial values at open, and after that the
  worker sends `config` messages. Each has a generation number, and buffers carry theirs, so stale
  ones are dropped on both sides.
- **`SetQueueSize` is worker only,** so the form changes it through a worker method, which
  exercises the same path as a real synthesizer, and in the browser the change never passes through
  the main thread.
- **`FillBuffer(Span<float> left, Span<float> right)`, planar.** The hardware (and the worklet)
  use separate channels, so the whole pipeline does too, and the only place the channels are
  interleaved is `WindowsAudio.Read`, because WinMM wants interleaved samples. The spans are views of
  memory that the platform recycles, so there is no garbage and no reference to keep.
- **Windows mirrors the browser.** It could call the synthesizer straight from the audio thread,
  but then a synthesizer would need locks and behave differently. The extra copying is accepted.
- **Misses are suppressed until the queue is primed,** or every start and reconfiguration would
  report one while the first buffers travel to the worker and back.
- **All audio JavaScript is in `BrowserStart.js`,** so nothing new has to be deployed.
- **A browser worker can't open a device.** `AudioDevice.PlatformFactory` throws by default, and a
  worker never replaces it, like `Worker.PlatformFactory`.

### Verification status

Browser: tested in headless Chrome, with the Debug dev server and with the published AOT and
trimmed build, by clicking the canvas and reading the audio output through an `AnalyserNode`
(`ZurfurGui.audios` holds the context and node):

- The context is created from the click and is `"running"` at 48000 Hz. The idle output is zero,
  and Start Beep gives a peak of 0.2, which also confirms the copy from .NET to the worklet.
- Spin 1000 silences the output and reports 1 and then about 371 missed quanta. Further short
  episodes can follow while the worker catches up.
- Yield 1000 does not keep the audio running, in both builds: there are many episodes of about 8 to
  9 quanta (about 24 ms) for the whole second. A loop that awaits `Task.Yield()` starves the
  worker's message handling, so yielding doesn't help a browser worker keep up with audio. The
  cause hasn't been investigated.
- Changing the queue size and the buffer length while playing continues the tone with no missed
  deadlines. Stop Audio Device closes the context (`audios.size` is 0) and a new device can be
  started with the new values.

Windows: run from a console harness (without the UI) that set the platform factories and used the
sample synthesizer. The sample count advances at 48000 frames per second, a 1000 ms Spin reports 1
and then 372 missed quanta (the same as the browser), a queue size change keeps playing with no
misses, a second open is rejected, disposing stops the output, and the device can be reopened. The
sound itself wasn't listened to.

Not tested: Firefox, Safari, iOS, touch and keyboard gestures, a plain HTTP page, a worker
disposed while the device is open, a synthesizer that throws, and Yield on Windows.

The results above are for the first version of the copy path (a `Span<byte>` `MemoryView` copied
with `copyTo`, and interleaved buffers). The current path (planar `FillBuffer`, unmanaged scratch
block copied with one `set`, planar buffers, `TypedArray.set` in the worklet) compiles, and an
earlier planar version (a pinned array and a JavaScript loop) worked in Chrome, but on an iPad it
failed with the error "Sequence reached end, reader cannot..." that has not been traced. The
current path has not been run in a browser yet. It needs the same check: the beep peak of 0.2 in
both channels, no missed deadlines while idle, queue size and buffer length changes, the
published AOT build, and Safari on an iPad. Windows has not been run with the planar `Read`
either.

### Pitfalls

- `AudioDevice.OpenAsync` and the browser factory must stay non-`async`, and the click handler must
  call `OpenAsync` before any `await`. An `async` wrapper would still run synchronously up to the
  first `await`, but it is easy to break.
- Never `await` the `resume()` promise in `openAudio`. Chrome leaves it pending until audio is
  allowed, which would hang the open.
- A JavaScript import that returns a value needs an explicit accessibility modifier (CS8796).
- The scratch block is unmanaged memory, because JavaScript reads it by address after `Fill` has
  returned, and unmanaged memory is the one thing that can never move or be collected (an earlier
  version used a pinned array, and it is not known whether that was involved in the iPad error).
  JavaScript must read the block before it calls into .NET again, and must get the heap view after
  `Fill` (growing the memory replaces the view).
- `postMessage` still allocates inside the browser, even though the message object is reused, and
  `subarray` allocates two small views per `process()` call. The buffers themselves are never
  allocated after the pool is created.

### Future improvements

- A better underrun strategy than silence, such as repeating the last buffer or fading out.
- Writing straight into the transferred buffer would remove the last copy. It needs a
  `SharedArrayBuffer` heap (a threaded runtime with cross-origin isolation).
- Avoid the `subarray` allocations in the worklet by caching the left and right views when a
  buffer arrives, and use `set` of a whole view when a quantum covers a whole buffer.
- Measure the copy path (worker fill time per buffer, worklet `process()` time) and compare it with
  the old `copyTo` version.
- Avoid the per buffer work on Windows.
- Lower latency on Windows (WASAPI) and device selection.
- Other sample rates and microphone input.
- More than one source per worker, or more than one device.
- Automated tests for the Windows queue logic.


## Implementation record

This section was written after the code was finished. It records how the port went, what went
wrong, and where the result differs from the plan above. Everything above is the plan as it was
accepted, and the text was not rewritten to match the code.

#### Summary

The whole plan was implemented: the core types, the browser and Windows platforms, the sample
form, and `audio.md`. The solution builds, and the sample works in Chrome (Debug dev server and
the published AOT and trimmed build) and on Windows (counted, not listened to). The work followed
the work order, except that there was no separate throwaway interop spike. The first working form
of the interop was tested in both browser builds, and it held up.

Files are as listed in Files above. The only additions are `AudioDevice.cs` internals
(`FinishOpenAsync` and the one device lock), and the `AudioSource` internal members
(`PlatformSetQueueSize`, `Validate`, `Configure`, `Reset`, `Fill`, `Missed`).


#### Problems and how they were solved

- **`Span<byte>` in a `[JSImport]`.** The first build of the browser project failed with a long
  list of errors. The first one was that a `Span<byte>` parameter needs
  `[JSMarshalAs<JSType.MemoryView>]`. The remaining errors cascaded from it. Related: an import that
  returns a value needs an explicit accessibility modifier (CS8796), as the plan already said.
- **How JavaScript reads the scratch array.** None of the three options in the plan was used
  exactly. The scratch `float[]` is viewed as bytes with `MemoryMarshal.AsBytes` and passed to
  `AudioInterop.CopyOut` (a `[JSImport]` taking a `Span<byte>` as a `MemoryView`) from inside
  `AudioEntry.Fill`. JavaScript copies the view into the `Float32Array` that it is about to
  transfer (`audioCopyOut` in `workerBoot`). This is one copy per buffer, as planned. It needed no
  pinning or heap arithmetic. The peak of the beep (0.2) came out right in both the Debug and the
  AOT build, so the bytes arrive intact.
- **Worker methods were not found in the Windows harness.** `[WorkerMethod]` proxies are registered
  by `ZurfurMain.InitializeWorkers()`. The browser `Program.cs` calls it, and so does the app's
  `MainApp` on Windows, but a bare console harness has to call it explicitly. Proxy methods take
  an optional `CancellationToken`, and void methods return `Task`.
- **A sample rate that doesn't match.** The plan checked `context.sampleRate` after the first
  `await`. It is checked right after the context is created instead (and the context is closed if
  it is wrong), so a wrong rate is rejected before any more work is done.
- **A second open and a failed open.** The one device lock is taken before the factory runs and
  released if opening fails, so a failure doesn't leave the application unable to open a device.
- **Disabled state on `Button`.** `Button` had no disabled state when audio was written, so the form
  ignored early clicks and wrote a line to the log. The form now also disables Start in
  `SetGuiState` while the device is opening or open, and keeps the check as a safety net.
- **Tabs.** `audio.md` was first written with tabs in a code sample. They were replaced with
  spaces, as the repository requires.

#### Deviations from the plan

| Plan | What was done | Why |
|---|---|---|
| NAudio `WaveOutEvent` | `WaveOut` from `NAudio.WinMM` 3.3.0 | NAudio 3 has no `WaveOutEvent` in the packages that were checked, and `WaveOut` is the equivalent |
| About 100 ms latency, default buffers | `BufferMilliseconds` 50, `NumberOfBuffers` 2, which is also about 100 ms | `WaveOut` takes explicit sizes. Same latency as planned and not tuned |
| `Read` zero fills as soon as the queue is empty | `Read` waits up to 20 ms (`WAIT_BUDGET_MS`) for the worker to refill, then zero fills | WinMM asks for a large chunk at once (about half the latency), far more than a small queue holds, so the device thread waits for the worker to return buffers before it plays silence |
| Disable Start while open | Early clicks are ignored and logged, and Start is now also disabled by `SetGuiState` | `Button` had no disabled state when this was written |
| Sample rate checked after the first `await` | Checked right after the context is created | Reject early |
| Worklet "never allocates" | Buffers and the queue don't allocate, but `postMessage` allocates small message objects | Can't be avoided with `MessagePort` |
| `ArraySegment<float>`, pointer, or `float[]` return for the scratch array | `Span<byte>` as a `MemoryView` copy target | See Problems above |
| About 375 missed quanta for a 1 second `Spin` | About 372 on both platforms (1 and then about 371 in Chrome, 1 and 372 on Windows) | Measured. The difference from 375 is the time the worker needs to get back to the pump |

Also in `audio.md` are the exact rules, and a few small details that the plan didn't mention, such
as `ThreadWorker.Post` becoming internal, `BrowserWorker.WorkerId` being exposed, and
`WinStart.cs` and `BrowserStart.cs` wiring `AudioDevice.PlatformFactory` and
`AudioSource.PlatformSetQueueSize`.

#### Findings worth knowing

- **Yield doesn't help in a browser worker.** A loop that awaits `Task.Yield()` for a second still
  produced many repeating miss episodes of about 4 to 9 quanta, in Debug and in AOT. So it is not
  an interpreter effect. Most likely the yield doesn't return to the worker's JavaScript event
  loop in time for the returned buffers to be handled, but the cause was not investigated. Long
  work in a synthesizer has to be split by something that really returns to the event loop, or
  moved elsewhere.
- **A busy worker costs the same on both platforms.** A 1000 ms `Spin` is about 372 quanta in
  Chrome and on Windows, because both mirror the same queue rules.
- **A 404 in the browser console.** A resource load that fails appears after the first worker call.
  It looks unrelated to audio and was not investigated.
- **Misses before the queue is primed are not reported.** If the worker never delivers the first
  buffers, the audio stays silent with no miss count. This was accepted in the plan and is
  unchanged.

#### Later change: the copy path

The text above (Problems and Deviations) describes the first version, which copied a `Span<byte>`
`MemoryView` into the transfer buffer with `copyTo` through `AudioInterop.CopyOut`, and played
interleaved buffers with a per sample loop in the worklet. That was replaced to cut the work per
buffer:

- `AudioInterop.CopyOut` and `audioCopyOut` are gone. `AudioEntry.Fill` returns the address of a
  scratch block, and the worker JavaScript copies it out of the WebAssembly memory with one `set`.
- The whole pipeline is planar. `IAudioSource.FillBuffer` takes `Span<float> left, Span<float>
  right`, which are the two halves of the scratch block (unmanaged memory, as a precaution after
  the first planar version, which used a pinned array, failed on an iPad for an unknown reason),
  and the transferred buffer is the
  same block copied (left half, then right half). The worklet uses `TypedArray.set` and `fill(0)`
  per channel instead of a loop. Windows interleaves in `Read`.
- One message object and transfer list are reused for every `postMessage` on both sides.
- Mono output (one channel) no longer writes the right channel over the left.

The result compiles, but it has not been run (see Verification status).

#### Notes for whoever continues

- To rerun the browser check: publish or run `samples\TestApp\TestApp.Browser`
  (`dotnet run --no-launch-profile --urls http://localhost:5199` for the dev server), open the
  Synthesizer window, and press Start Audio Device then Start Beep. The sample form has a
  readout of the sample count and missed quanta, and buttons for Spin, Yield, and Clear Missed.
  A headless test can click the canvas by coordinates, and read the output through
  `ZurfurGui.audios`. The published AOT build is the one that counts, because the trimmer can
  remove interop that works in Debug.
- Python and Node are not installed on the development machine. The .NET SDK with the
  `wasm-tools` workload, Chrome, and Edge are. A Playwright (.NET) project worked for driving
  Chrome.
- A browser worker can't open a device. `AudioDevice.PlatformFactory` throws there by default,
  like `Worker.PlatformFactory`.
- The audio JavaScript is all in `BrowserStart.js` (the worker pump in `workerBoot`, and
  `openAudio`, `closeAudio`, and `audioWorkletSource` after `terminateWorker`), so there is no new
  file to deploy.
- The best next steps are, in order: try Safari and iOS (the gesture rule), try Firefox, find out
  why `Task.Yield()` starves the pump, then work on the underrun strategy and the other items in
  Future improvements.
