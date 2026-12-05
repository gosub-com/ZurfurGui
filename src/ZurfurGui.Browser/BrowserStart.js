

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


globalThis.ZurfurGui.marshaledStrings = [];

globalThis.ZurfurGui.marshalString = function (str, index) {
    if (str === null) {
        globalThis.ZurfurGui.marshaledStrings[index | 0] = null;
    } else {
        globalThis.ZurfurGui.marshaledStrings[index | 0] = str;
    }
}

// present with persistent state in closure
globalThis.ZurfurGui.present = (function() {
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

