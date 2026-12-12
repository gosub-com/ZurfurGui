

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
                self.postMessage({ type: "ready" });
            }
            catch (err) {
                self.postMessage({ type: "initError", error: err?.message ?? String(err) });
            }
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


