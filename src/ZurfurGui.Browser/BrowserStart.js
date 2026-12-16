

console.log("Running startup...");


globalThis.ZurfurGui = {};

globalThis.ZurfurGui.getBrowserWindow = function () { return globalThis.window; }

globalThis.ZurfurGui.getBoundingClientRect = function (canvas) { return canvas.getBoundingClientRect(); }

globalThis.ZurfurGui.getContext = function (canvas, contextId) {

    // NOTE: {alpha: false } makes canvas text rendering clearer
    return canvas.getContext(contextId, { alpha: false});
}

globalThis.ZurfurGui.canvasHasFocus = function (canvas) {
    return globalThis.document.hasFocus() && globalThis.document.activeElement == canvas;
}

globalThis.ZurfurGui.observeCanvasInput = function (canvas, callBack) {
    // The GUI does its own touch panning, so stop the browser from turning touch drags into native
    // scrolling or zooming (which would end the contact with a pointercancel).  Mouse wheel and
    // CTRL-wheel are not affected.
    canvas.style.touchAction = "none";

    // The GUI uses the right mouse button (for example to pan), so don't pop up the browser menu.
    canvas.addEventListener("contextmenu", function (event) { event.preventDefault(); });

    for (const et of ["pointerenter", "pointermove", "pointerleave", "pointerdown", "pointerup",
        "pointercancel", "wheel", "keydown", "keyup", "keypress"]) {
        canvas.addEventListener(et, function (event) {

            // TBD: Probably need to do this on most events, but we want to allow
            //      CTRL-mouse wheel through so browser scales the window
            // event.preventDefault();

            // The GUI consumes the wheel (so the page doesn't scroll), except CTRL-wheel which the browser
            // uses to scale the window.
            if (et === "wheel" && !event.ctrlKey)
                event.preventDefault();

            // Keep receiving pointer events if the contact moves outside the canvas. The browser automatically
            // releases this DOM capture on pointerup or pointercancel, so no explicit release is needed here.
            if (et === "pointerdown") {
                try {
                    canvas.setPointerCapture(event.pointerId);
                }
                catch (e) {
                    console.warn(`Unable to capture pointer ${event.pointerId} on canvas`, e);
                }
            }

            callBack(event);
        });
    }
}

// Stores canvas size (pixels) in canvas.devicePixelWidth and canvas.devicePixelHeight whenever size changes
// https://web.dev/articles/device-pixel-content-box
globalThis.ZurfurGui.observeCanvasDevicePixelSize = function (canvas) {
    try {
        canvas.devicePixelWidth = -1;
        canvas.devicePixelHeight = -1;
        const observer = new ResizeObserver((entries) => {
            try {
                const entry = entries.find((entry) => entry.target === canvas);
                if (entry && entry.devicePixelContentBoxSize) {
                    canvas.devicePixelWidth = entry.devicePixelContentBoxSize[0].inlineSize;
                    canvas.devicePixelHeight = entry.devicePixelContentBoxSize[0].blockSize;
                }
            }
            catch (e) {
                // Not supported
            }
        });
        observer.observe(canvas, { box: ['device-pixel-content-box'] });
    }
    catch (e) {
        // Not supported
    }
}

globalThis.ZurfurGui.measureText = function (context, font, text) {
    context.font = font;
    return context.measureText(text);
}

globalThis.ZurfurGui.getFontMetrics = function (context, font) {
    context.font = font;
    // Measure using a string that has both ascenders and descenders
    var metrics = context.measureText('Éygjpq|');
    return {
        ascent: metrics.fontBoundingBoxAscent,
        descent: metrics.fontBoundingBoxDescent,
        lineHeight: metrics.fontBoundingBoxAscent + metrics.fontBoundingBoxDescent
    };
}

// ---------------------------------------------------------------------------------------------
// String marshaling.  The GUI marshals strings from .NET to JS by storing them in a global array
// ---------------------------------------------------------------------------------------------


globalThis.ZurfurGui.marshaledStrings = [];

globalThis.ZurfurGui.marshalString = function (str, index) {
    if (str === null) {
        globalThis.ZurfurGui.marshaledStrings[index | 0] = null;
    } else {
        globalThis.ZurfurGui.marshaledStrings[index | 0] = str;
    }
}

// ---------------------------------------------------------------------------------------------
// present with persistent state in closure
// ---------------------------------------------------------------------------------------------

globalThis.ZurfurGui.present = (function () {
    // Persistent font state (private to this closure, like C# BrowserContext instance fields)
    let lastFillStyle = null;
    let lastStrokeStyle = null;
    let lastLineWidth = null;
    let lastFontName = null;
    let lastFontSize = null;


    return function(context, buffer, length) {

        const marshaledStrings = globalThis.ZurfurGui.marshaledStrings;
        let pc = 0; // Program counter

        while (pc < length) {

            // Get command
            const commandHeader = buffer[pc];
            const command = (commandHeader / 0x100000000) | 0; // Shift right 32 bits
            const paramCount = commandHeader & 0xFFFFFFFF;

            switch (command) {
                case 3: { // SetStrokeColorWidth
                    const newStrokeStyle = marshaledStrings[buffer[pc + 1] | 0];
                    if (newStrokeStyle !== lastStrokeStyle) {
                        context.strokeStyle = newStrokeStyle;
                        lastStrokeStyle = newStrokeStyle;
                    }
                    const newLineWidth = buffer[pc + 2];
                    if (newLineWidth !== lastLineWidth) {
                        context.lineWidth = newLineWidth;
                        lastLineWidth = newLineWidth;
                    }
                    break;
                }
                case 4: { // SetFillColor
                    const newFillStyle = marshaledStrings[buffer[pc + 1] | 0];
                    if (newFillStyle !== lastFillStyle) {
                        context.fillStyle = newFillStyle;
                        lastFillStyle = newFillStyle;
                    }
                    break;
                }
                case 5: { // SetFontNameSize
                    const newFontName = marshaledStrings[buffer[pc + 1] | 0];
                    const newFontSize = buffer[pc + 2];
                    if (newFontName !== lastFontName || newFontSize !== lastFontSize) {
                        context.font = newFontSize + "px " + newFontName;
                        lastFontName = newFontName;
                        lastFontSize = newFontSize;
                    }
                    break;
                }
                case 6: { // FillRect
                    const x = buffer[pc + 1];
                    const y = buffer[pc + 2];
                    const width = buffer[pc + 3];
                    const height = buffer[pc + 4];
                    const radius = buffer[pc + 5];
                    if (radius > 0) {
                        context.beginPath();
                        context.roundRect(x, y, width, height, radius);
                        context.fill();
                    } else {
                        context.fillRect(x, y, width, height);
                    }
                    break;
                }
                case 7: { // StrokeRect
                    const x = buffer[pc + 1];
                    const y = buffer[pc + 2];
                    const width = buffer[pc + 3];
                    const height = buffer[pc + 4];
                    const radius = buffer[pc + 5];
                    if (radius > 0) {
                        context.beginPath();
                        context.roundRect(x, y, width, height, radius);
                        context.stroke();
                    } else {
                        context.strokeRect(x, y, width, height);
                    }
                    break;
                }
                case 8: { // FillText
                    const text = marshaledStrings[buffer[pc + 1] | 0];
                    const x = buffer[pc + 2];
                    const y = buffer[pc + 3];
                    context.fillText(text, x, y);
                    break;
                }
                case 9: { // StrokePolyLine
                    if (paramCount < 4)
                        break;
                    context.beginPath();
                    context.moveTo(buffer[pc + 1], buffer[pc + 2]);
                    for (let i = 3; i < paramCount; i = (i + 2) | 0) {
                        context.lineTo(buffer[pc + i], buffer[pc + i + 1]);
                    }
                    context.stroke();
                    break;
                }
                case 10: { // FillPolygon
                    if (paramCount < 6)
                        break;
                    context.beginPath();
                    context.moveTo(buffer[pc + 1], buffer[pc + 2]);
                    for (let i = 3; i < paramCount; i = (i + 2) | 0) {
                        context.lineTo(buffer[pc + i], buffer[pc + i + 1]);
                    }
                    context.closePath();
                    context.fill();
                    break;
                }
                case 11: { // PushClip
                    const x = buffer[pc + 1];
                    const y = buffer[pc + 2];
                    const width = buffer[pc + 3];
                    const height = buffer[pc + 4];
                    context.save();
                    context.beginPath();
                    context.rect(x, y, width, height);
                    context.clip();
                    break;
                }
                case 12: { // PopClip
                    context.restore();
                    lastFillStyle = null;
                    lastStrokeStyle = null;
                    lastFontName = null;
                    lastFontSize = null;
                    lastLineWidth = null;
                    break;
                }
            }
            pc += (paramCount + 1) | 0;
        }
    };
})();

// ---------------------------------------------------------------------------------------------
// Web workers.  Each worker is a second .NET runtime.  The boot script below runs inside the
// worker; it is turned into a Blob URL so no separate .js file has to be deployed.
// ---------------------------------------------------------------------------------------------

// Absolute URL of dotnet.js.  index.html sets this with import.meta.resolve so that fingerprinted
// publish builds work (a Blob worker cannot see the page's import map).
globalThis.ZurfurGui.dotnetUrl = null;
globalThis.ZurfurGui.workers = new Map();
globalThis.ZurfurGui.nextWorkerId = 1;
globalThis.ZurfurGui.nextCallId = 1;
globalThis.ZurfurGui.results = new Map();
globalThis.ZurfurGui.nextResultId = 1;

// Runs inside the worker.  Must be self contained because its source text is sent to the worker.
globalThis.ZurfurGui.workerBoot = function () {
    let dispatch = null;
    let takeResult = null;
    let audioExports = null;    // AudioEntry: Attach, Detach, Fill, MissedDeadline
    let audio = null;           // The attached audio device: { port, gen, bufferLength, queueSize }
    let heapViewF32 = null;     // api.localHeapViewF32: a view of the .NET heap (see audioFillBuffer)
    let audioFilling = false;
    let pendingAudioConfig = null;

    // One message and one transfer list for every buffer that goes to the worklet.  postMessage
    // serializes them during the call, so they can be reused without allocating.
    const bufferMessage = { type: "buffer", gen: 0, data: null };
    const bufferTransfer = [null];

    // Functions that .NET running in this worker calls through [JSImport].  The worker has no
    // other ZurfurGui object.
    self.ZurfurGui = {
        // The synthesizer changed the queue size.  Tell the worklet and start a new pool.
        audioSetQueueSize: function (bufferLength, queueSize) {
            if (bufferLength < 128 || bufferLength % 128 !== 0)
                throw new RangeError("The buffer length must be at least 128 and a multiple of 128");
            if (audio === null)
                return;
            if (audioFilling) {
                // Post the buffer currently being filled before changing generations.
                pendingAudioConfig = { bufferLength: bufferLength, queueSize: queueSize };
                return;
            }
            audioApplyQueueSize(bufferLength, queueSize);
        }
    };

    // Asks .NET to fill its scratch block, and copies it into the buffer that will be
    // transferred.  Both hold the left channel first and the right channel second, so this is one
    // native copy of the whole block, and the worklet copies each half with one TypedArray.set.
    // The block is unmanaged memory in the WebAssembly memory, and a buffer can't be transferred
    // out of that memory, so this copy is the only one.
    function audioFillBuffer(data) {
        audioFilling = true;
        try {
            const start = audioExports.Fill() >>> 2;
            const heap = heapViewF32(); // After Fill, because the synthesizer can grow the memory
            data.set(heap.subarray(start, start + data.length));
        }
        finally {
            audioFilling = false;
        }
    }

    // Start the new generation after any buffer already in FillBuffer has been posted.
    function audioApplyQueueSize(bufferLength, queueSize) {
        if (audio === null)
            return;
        audio.gen++;
        audio.bufferLength = bufferLength;
        audio.queueSize = queueSize;
        audio.port.postMessage({
            type: "config",
            gen: audio.gen,
            bufferLength: bufferLength,
            queueSize: queueSize
        });
        audioSendPool();
    }

    // Apply the latest reconfiguration requested from inside the synthesizer's FillBuffer call.
    function audioApplyPendingQueueSize() {
        if (pendingAudioConfig === null)
            return false;
        const config = pendingAudioConfig;
        pendingAudioConfig = null;
        audioApplyQueueSize(config.bufferLength, config.queueSize);
        return true;
    }

    // Sends a filled buffer to the worklet, giving up ownership of it
    function audioPostBuffer(port, gen, data) {
        bufferMessage.gen = gen;
        bufferMessage.data = data;
        bufferTransfer[0] = data.buffer;
        port.postMessage(bufferMessage, bufferTransfer);
        bufferMessage.data = null;
        bufferTransfer[0] = null;
    }

    // Allocates the buffers of the current generation, fills them, and sends them to the worklet.
    // This is the only place a buffer is allocated, so buffers circulate without garbage.
    function audioSendPool() {
        const targetAudio = audio;
        if (targetAudio === null)
            return;
        const generation = targetAudio.gen;
        const bufferLength = targetAudio.bufferLength;
        const queueSize = targetAudio.queueSize;
        for (let i = 0; i < queueSize; i++) {
            const data = new Float32Array(2 * bufferLength);
            audioFillBuffer(data);
            audioPostBuffer(targetAudio.port, generation, data);
            if (audio !== targetAudio || targetAudio.gen !== generation)
                return;
            if (audioApplyPendingQueueSize())
                return;
        }
    }

    // The worklet has used up a buffer: refill it and send it back.  Or it reports misses.
    function audioPortMessage(port, e) {
        if (audio === null || audio.port !== port)
            return;
        const message = e.data;
        try {
            if (message.type === "buffer") {
                // A returned old-generation buffer has played; don't reuse its old size.
                if (message.gen === audio.gen) {
                    audioFillBuffer(message.data);
                    audioPostBuffer(port, message.gen, message.data);
                    audioApplyPendingQueueSize();
                }
            }
            else if (message.type === "missed") {
                audioExports.MissedDeadline(message.count);
            }
        }
        catch (err) {
            console.error("Audio pump failed: " + (err?.message ?? String(err)));
        }
    }

    function audioAttach(message) {
        if (audio !== null)
            audio.port.close();
        pendingAudioConfig = null;
        const port = message.port;
        audio = { port: port, gen: 1, bufferLength: message.bufferLength, queueSize: message.queueSize };
        port.onmessage = (e) => audioPortMessage(port, e);
        audioExports.Attach(message.sampleRate, message.bufferLength, message.queueSize);
        audioSendPool();
    }

    function audioDetach() {
        if (audio === null)
            return;
        audio.port.close();
        audio = null;
        pendingAudioConfig = null;
        audioExports.Detach();
    }

    self.onmessage = async (e) => {
        const message = e.data;
        if (message.type === "init") {
            try {
                const { dotnet } = await import(message.dotnetUrl);
                const api = await dotnet.create();

                // Run the application's Main in worker mode.  It creates no GUI and returns.
                await api.runMain(api.getConfig().mainAssemblyName, ["--zurfur-worker", message.name]);

                const exports = await api.getAssemblyExports("ZurfurGui.Browser");
                dispatch = exports.ZurfurGui.Browser.WorkerEntry.Dispatch;
                takeResult = exports.ZurfurGui.Browser.WorkerEntry.TakeResult;
                audioExports = exports.ZurfurGui.Browser.AudioEntry;
                heapViewF32 = () => api.localHeapViewF32();
                self.postMessage({ type: "ready" });
            }
            catch (err) {
                self.postMessage({ type: "initError", error: err?.message ?? String(err) });
            }
            return;
        }

        if (message.type === "audioAttach") {
            try {
                audioAttach(message);
            }
            catch (err) {
                console.error("Audio attach failed: " + (err?.message ?? String(err)));
            }
            return;
        }

        if (message.type === "audioDetach") {
            audioDetach();
            return;
        }

        if (message.type === "call") {
            // Each call is handled independently, so async handlers interleave and a sync
            // handler blocks everything behind it (this is a single thread).
            try {
                if (dispatch === null)
                    throw new Error("The worker is not initialized");
                const handle = await dispatch(message.method, message.args);
                const result = takeResult(handle);
                self.postMessage({ type: "result", callId: message.callId, result: result });
            }
            catch (err) {
                self.postMessage({ type: "result", callId: message.callId, error: err?.message ?? String(err) });
            }
        }
    };
}

// Creates a worker and resolves with its id once .NET is running inside it.
globalThis.ZurfurGui.createWorker = function (name) {
    const zg = globalThis.ZurfurGui;
    const dotnetUrl = zg.dotnetUrl ?? new URL("./_framework/dotnet.js", document.baseURI).href;
    const source = "(" + zg.workerBoot.toString() + ")();";
    const blobUrl = URL.createObjectURL(new Blob([source], { type: "text/javascript" }));
    const worker = new Worker(blobUrl, { type: "module", name: name });
    const id = zg.nextWorkerId++;
    const entry = { worker: worker, pending: new Map() };
    zg.workers.set(id, entry);

    return new Promise((resolve, reject) => {
        worker.onmessage = (e) => {
            const message = e.data;
            if (message.type === "ready") {
                resolve(id);
            }
            else if (message.type === "initError") {
                zg.terminateWorker(id);
                reject(new Error(message.error));
            }
            else if (message.type === "result") {
                const call = entry.pending.get(message.callId);
                if (call) {
                    entry.pending.delete(message.callId);
                    if (message.error !== undefined) {
                        call.reject(new Error(message.error));
                    }
                    else {
                        // Park the bytes; .NET collects them with takeWorkerResult (it can't marshal
                        // Task<byte[]>).
                        const handle = zg.nextResultId++;
                        zg.results.set(handle, message.result);
                        call.resolve(handle);
                    }
                }
            }
        };
        worker.onerror = (e) => {
            const text = e.message || "Worker error";
            reject(new Error(text));
            for (const call of entry.pending.values())
                call.reject(new Error(text));
            entry.pending.clear();
        };
        worker.postMessage({ type: "init", dotnetUrl: dotnetUrl, name: name });
    }).finally(() => URL.revokeObjectURL(blobUrl));
}

// Sends a request to a worker.  Resolves with the response bytes.
globalThis.ZurfurGui.callWorker = function (workerId, method, args) {
    const zg = globalThis.ZurfurGui;
    const entry = zg.workers.get(workerId);
    if (!entry)
        return Promise.reject(new Error(`Worker ${workerId} does not exist`));
    return new Promise((resolve, reject) => {
        const callId = zg.nextCallId++;
        entry.pending.set(callId, { resolve: resolve, reject: reject });
        entry.worker.postMessage({ type: "call", callId: callId, method: method, args: args });
    });
}

// Returns (and releases) the response bytes of a completed call.
globalThis.ZurfurGui.takeWorkerResult = function (handle) {
    const zg = globalThis.ZurfurGui;
    const result = zg.results.get(handle);
    zg.results.delete(handle);
    return result;
}

// Terminates a worker and fails the calls that are still waiting for it.
globalThis.ZurfurGui.terminateWorker = function (workerId) {
    const zg = globalThis.ZurfurGui;
    const entry = zg.workers.get(workerId);
    if (!entry)
        return;
    zg.workers.delete(workerId);
    entry.worker.terminate();
    for (const call of entry.pending.values())
        call.reject(new Error("Worker terminated"));
    entry.pending.clear();
}

// ---------------------------------------------------------------------------------------------
// Audio.  The main thread creates the AudioContext, the worklet node, and a message channel, and
// gives one end of the channel to the worklet and the other to the worker.  After that the audio
// buffers travel between the worker and the worklet without the main thread.  The worker side
// of this is in workerBoot above, and the worklet is audioWorkletSource below.
// ---------------------------------------------------------------------------------------------

globalThis.ZurfurGui.audios = new Map();
globalThis.ZurfurGui.nextAudioId = 1;

// Runs inside the audio worklet.  Must be self contained because its source text is loaded as a
// module in the audio thread.  The processor plays buffers of stereo samples that arrive from the
// worker (the left channel in the first half and the right channel in the second half, so each
// channel is copied with one TypedArray.set), and sends each buffer back for reuse the moment its
// last sample has been copied.  When no buffer is available it plays silence and reports a missed
// deadline, using the same episode rules as WindowsAudio:
//   1. The first missed quantum of an episode is reported at once as 1.
//   2. If the next quantum is fully supplied, the episode is over and nothing more is said.
//   3. Otherwise further missed quanta are counted, and reported when the next quantum is
//      fully supplied.
// A quantum is one process() call (normally 128 frames, 2.7 ms at 48 kHz).  The counts of an
// episode add up to its total.
globalThis.ZurfurGui.audioWorkletSource = function () {
    class ZurfurAudioProcessor extends AudioWorkletProcessor {
        constructor() {
            super();
            this.audioPort = null;      // The channel to the worker
            this.detached = false;
            this.queue = [];            // Ready buffers, kept in generation order
            this.queueGenerations = []; // Generation for each buffer at the same queue index
            this.current = null;        // The buffer being played and the frame to play next
            this.currentGen = 0;        // Generation of current (which may outlive a config)
            this.position = 0;
            this.gen = 1;               // Changes when the worker changes the queue size
            this.queueSize = 1;
            this.primed = false;        // True once queueSize buffers of this generation have arrived
            this.primingBuffers = 0;    // Only buffers of the current generation count toward priming
            this.missing = false;       // The previous quantum was missed
            this.pending = 0;           // Quanta missed in this episode and not yet reported

            // One message and one transfer list for every buffer that goes back to the worker.
            // postMessage serializes them during the call, so they can be reused.
            this.returnMessage = { type: "buffer", gen: 0, data: null };
            this.returnTransfer = [null];
            this.missMessage = { type: "missed", count: 0 };

            // The main thread attaches the channel through the node's own port
            this.port.onmessage = (e) => {
                const message = e.data;
                if (message.type === "attach") {
                    this.queueSize = message.queueSize;
                    this.audioPort = message.port;
                    this.audioPort.onmessage = (e2) => this.onAudioMessage(e2.data);
                }
                else if (message.type === "detach") {
                    this.port.onmessage = null;
                    this.detached = true;
                    if (this.audioPort !== null) {
                        this.audioPort.onmessage = null;
                        this.audioPort.close();
                    }
                    this.audioPort = null;
                    this.queue.length = 0;
                    this.queueGenerations.length = 0;
                    this.current = null;
                }
            };
        }

        // A message from the worker.  Must not do heavy work.
        onAudioMessage(message) {
            if (message.type === "buffer") {
                // Keep generated audio from retired pools; only an impossible future gen is stale.
                if (message.gen > this.gen)
                    return;
                this.queue.push(message.data);
                this.queueGenerations.push(message.gen);
                if (message.gen === this.gen && !this.primed) {
                    this.primingBuffers++;
                    if (this.primingBuffers >= this.queueSize)
                        this.primed = true;
                }
            }
            else if (message.type === "config") {
                // Keep old audio in the FIFO; only reset priming for the newly allocated pool.
                this.gen = message.gen;
                this.queueSize = message.queueSize;
                this.primed = false;
                this.primingBuffers = 0;
                this.missing = false;
                this.pending = 0;
            }
        }

        // Called for each render quantum.  Allocates nothing but the small view objects that
        // subarray makes, and the message that returns a buffer (which can't be avoided).
        process(inputs, outputs) {
            if (this.detached)
                return false;

            const output = outputs[0];
            if (!output || output.length === 0)
                return true;
            const left = output[0];
            if (!left || left.length === 0)
                return true;
            const right = output.length > 1 ? output[1] || null : null;
            const length = left.length;

            let i = 0;
            if (this.current !== null || this.queue.length > 0) {
                while (i < length) {
                    if (this.current === null) {
                        if (this.queue.length === 0)
                            break;
                        if (this.queueGenerations[0] === this.gen && !this.primed)
                            break;
                        this.current = this.queue.shift();
                        this.currentGen = this.queueGenerations.shift();
                        this.position = 0;
                    }
                    const data = this.current;
                    const frames = data.length >> 1;
                    const count = Math.min(length - i, frames - this.position);

                    const start = this.position;
                    for (let j = 0; j < count; j++)
                        left[i + j] = data[start + j];
                    if (right !== null) {
                        for (let j = 0; j < count; j++)
                            right[i + j] = data[frames + start + j];
                    }
                    i += count;
                    this.position += count;

                    // This is what gives a queue size of 1 a full quantum for the worker to
                    // return the next buffer: the buffer goes back the moment it is used up.
                    if (this.position >= frames) {
                        this.current = null;
                        this.returnMessage.gen = this.currentGen;
                        this.returnMessage.data = data;
                        this.returnTransfer[0] = data.buffer;
                        this.audioPort.postMessage(this.returnMessage, this.returnTransfer);
                        this.returnMessage.data = null;
                        this.returnTransfer[0] = null;
                        this.currentGen = 0;
                    }
                }
            }

            if (i < length) {
                // Out of data, so this plays silence.  That means the deadline was missed.
                // Silence is the simplest thing to play and not the best one, and this should
                // be improved in the future.
                left.fill(0, i);
                if (right !== null)
                    right.fill(0, i);
                if (this.primed)
                    this.countMiss();
            }
            else if (this.missing) {
                // The episode is over.  The first miss was already reported.
                this.missing = false;
                if (this.pending > 0) {
                    this.missMessage.count = this.pending;
                    this.audioPort.postMessage(this.missMessage);
                }
                this.pending = 0;
            }
            return true;
        }

        // A quantum was missed (see the rules above)
        countMiss() {
            if (!this.missing) {
                this.missing = true;
                this.missMessage.count = 1;
                this.audioPort.postMessage(this.missMessage);
            }
            else {
                this.pending++;
            }
        }
    }
    registerProcessor("zurfur-audio", ZurfurAudioProcessor);
};

// Opens the audio device for a worker and resolves with an id for closeAudio.  Everything up to
// the first await runs inside the caller's user gesture (a browser only lets a page start audio
// from one, and Safari wants it in the handler itself): the AudioContext is created and resumed
// there.  What follows doesn't need the gesture.
globalThis.ZurfurGui.openAudio = async function (workerId, sampleRate, bufferLength, queueSize) {
    if (bufferLength < 128 || bufferLength % 128 !== 0)
        throw new RangeError("The buffer length must be at least 128 and a multiple of 128");
    const zg = globalThis.ZurfurGui;
    const AudioContextClass = globalThis.AudioContext ?? globalThis.webkitAudioContext;
    if (!AudioContextClass)
        throw new Error("This browser doesn't support Web Audio (AudioContext is missing)");
    if (typeof AudioWorkletNode === "undefined" || globalThis.isSecureContext === false)
        throw new Error("Audio needs AudioWorklet, which is only available in a secure context. "
            + "Use HTTPS or localhost (this page is not secure, so the browser has no audioWorklet).");
    const entry = zg.workers.get(workerId);
    if (!entry)
        throw new Error(`Worker ${workerId} does not exist`);

    const context = new AudioContextClass({ sampleRate: sampleRate, latencyHint: "interactive" });
    let resumeListener = null;
    // Not awaited: in a browser that blocks audio this promise stays pending until a gesture
    context.resume().catch(() => { });
    try {
        if (context.sampleRate !== sampleRate)
            throw new Error(`The browser gave an audio rate of ${context.sampleRate} Hz instead of ${sampleRate} Hz`);
        if (!context.audioWorklet)
            throw new Error("This page is not in a secure context (HTTPS or localhost), so the browser has no audioWorklet");

        const source = "(" + zg.audioWorkletSource.toString() + ")();";
        const blobUrl = URL.createObjectURL(new Blob([source], { type: "text/javascript" }));
        try {
            await context.audioWorklet.addModule(blobUrl);
        }
        finally {
            URL.revokeObjectURL(blobUrl);
        }

        const node = new AudioWorkletNode(context, "zurfur-audio",
            { numberOfInputs: 0, numberOfOutputs: 1, outputChannelCount: [2] });
        const channel = new MessageChannel();
        entry.worker.postMessage({
            type: "audioAttach", port: channel.port1, sampleRate: sampleRate,
            bufferLength: bufferLength, queueSize: queueSize
        }, [channel.port1]);
        node.port.postMessage({
            type: "attach", port: channel.port2, bufferLength: bufferLength, queueSize: queueSize
        }, [channel.port2]);
        node.connect(context.destination);

        // Safety net: a context that isn't running yet (the browser didn't count this as a user
        // gesture) is resumed by the next press anywhere on the page.
        if (context.state !== "running") {
            console.warn(`Audio context is ${context.state}.  It will start at the next key or pointer press.`);
            resumeListener = () => {
                document.removeEventListener("pointerdown", resumeListener, true);
                document.removeEventListener("keydown", resumeListener, true);
                resumeListener = null;
                context.resume().catch(() => { });
            };
            document.addEventListener("pointerdown", resumeListener, true);
            document.addEventListener("keydown", resumeListener, true);
        }

        const id = zg.nextAudioId++;
        zg.audios.set(id, {
            context: context, node: node, workerId: workerId, resumeListener: resumeListener
        });
        return id;
    }
    catch (err) {
        if (resumeListener !== null) {
            document.removeEventListener("pointerdown", resumeListener, true);
            document.removeEventListener("keydown", resumeListener, true);
        }
        context.close().catch(() => { });
        throw err;
    }
}

// Stops the audio device: detaches the worker (if it still exists) and the worklet, and closes
// the context.
globalThis.ZurfurGui.closeAudio = async function (audioId) {
    const zg = globalThis.ZurfurGui;
    const audio = zg.audios.get(audioId);
    if (!audio)
        return;
    if (audio.resumeListener !== null) {
        document.removeEventListener("pointerdown", audio.resumeListener, true);
        document.removeEventListener("keydown", audio.resumeListener, true);
        audio.resumeListener = null;
    }
    zg.audios.delete(audioId);
    const entry = zg.workers.get(audio.workerId);
    if (entry)
        entry.worker.postMessage({ type: "audioDetach" });
    audio.node.port.postMessage({ type: "detach" });
    audio.node.disconnect();
    await audio.context.close();
}


