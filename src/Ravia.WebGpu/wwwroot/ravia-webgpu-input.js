// Ravia UI WebGPU <canvas> DOM Pointer, Wheel, Touch, Pinch, Keyboard, Cursor & Gesture Timer Bridge — Lane A5b (M12a.2)

const CURSOR_CSS = [
    'default', 'default', 'pointer', 'text', 'grab', 'grabbing',
    'move', 'crosshair', 'not-allowed', 'ew-resize', 'ns-resize', 'nwse-resize', 'nesw-resize',
];

// Exact match to C# Ravia.KeyCode (src/Ravia/Components/InteractionTypes.cs).
const CODE_TO_KEY = {
    KeyT: 1, KeyQ: 2, Escape: 3, Space: 4, Enter: 5, NumpadEnter: 5, Tab: 6,
    ArrowLeft: 7, ArrowRight: 8, ArrowUp: 9, ArrowDown: 10, Backspace: 11, Delete: 12,
    Home: 13, End: 14, PageUp: 15, PageDown: 16,
    KeyA: 17, KeyC: 18, KeyV: 19, KeyX: 20, KeyZ: 21, BrowserBack: 22, F12: 23,
    KeyB: 24, KeyD: 25, KeyE: 26, KeyF: 27, KeyG: 28, KeyH: 29, KeyI: 30, KeyJ: 31,
    KeyK: 32, KeyL: 33, KeyM: 34, KeyN: 35, KeyO: 36, KeyP: 37, KeyR: 38, KeyS: 39,
    KeyU: 40, KeyW: 41, KeyY: 42,
    Digit0: 43, Digit1: 44, Digit2: 45, Digit3: 46, Digit4: 47,
    Digit5: 48, Digit6: 49, Digit7: 50, Digit8: 51, Digit9: 52,
    F1: 53, F2: 54, F3: 55, F4: 56, F5: 57, F6: 58, F7: 59, F8: 60, F9: 61, F10: 62, F11: 63,
    Minus: 64, Equal: 65, BracketLeft: 66, BracketRight: 67, Semicolon: 68, Quote: 69,
    Comma: 70, Period: 71, Slash: 72, Backslash: 73, Backquote: 74, CapsLock: 75,
};

let boundCanvas = null;
let cbs = null;
let eventScratch = null;
let eventView = null;
let getImeActive = null;
let ensureImeFocused = null;
let getClipboardText = null;
let gestureTimerId = null;
let gestureTimerArmedAt = 0;

// Touch scroll + fling (4-sample ring buffer, 8px slop) & 2-finger pinch state.
const activeTouches = new Map();
const velSamples = [
    { x: 0, y: 0, t: 0 }, { x: 0, y: 0, t: 0 },
    { x: 0, y: 0, t: 0 }, { x: 0, y: 0, t: 0 },
];
let velCount = 0;
let velWrite = 0;
let touchScrolling = false;
let touchStartX = 0;
let touchStartY = 0;
let touchLastX = 0;
let touchLastY = 0;
let pinchActive = false;
let pinchLastDist = 1;
let pinchLastAngle = 0;
let pinchLastFocalX = 0;
let pinchLastFocalY = 0;
let secondaryPointerId = null;
let lastClickTime = 0;
let lastClickX = 0;
let lastClickY = 0;
let clickStreak = 0;
let lastMods = 0;

export function mapKeyCode(code) {
    return CODE_TO_KEY[code] || 0;
}

export function extractModifiers(e) {
    return (e.shiftKey ? 1 : 0) | (e.ctrlKey ? 2 : 0) | (e.altKey ? 4 : 0) | (e.metaKey ? 8 : 0);
}

export function attachCanvasInput(canvasEl, callbacks, sharedEventScratch, sharedEventView, isImeActiveFn, ensureImeFocusedFn, pullClipboardTextFn) {
    if (boundCanvas === canvasEl && canvasEl) {
        cbs = callbacks;
        eventScratch = sharedEventScratch;
        eventView = sharedEventView;
        getImeActive = isImeActiveFn;
        ensureImeFocused = ensureImeFocusedFn;
        getClipboardText = pullClipboardTextFn;
        return;
    }
    detachCanvasInput();
    if (!canvasEl) return;
    boundCanvas = canvasEl;
    cbs = callbacks;
    eventScratch = sharedEventScratch;
    eventView = sharedEventView;
    getImeActive = isImeActiveFn;
    ensureImeFocused = ensureImeFocusedFn;
    getClipboardText = pullClipboardTextFn;

    if (!canvasEl.hasAttribute('tabindex')) canvasEl.setAttribute('tabindex', '0');
    canvasEl.style.touchAction = 'none';

    canvasEl.addEventListener('pointerdown', onPointerDown);
    canvasEl.addEventListener('pointermove', onPointerMove);
    canvasEl.addEventListener('pointerup', onPointerUp);
    canvasEl.addEventListener('pointercancel', onPointerCancel);
    canvasEl.addEventListener('pointerleave', onPointerLeave);
    canvasEl.addEventListener('contextmenu', onContextMenu);
    canvasEl.addEventListener('wheel', onWheel, { passive: false });
    canvasEl.addEventListener('keydown', onKeyDown);
    canvasEl.addEventListener('keyup', onKeyUp);
    window.addEventListener('blur', onWindowBlur);
    document.addEventListener('copy', onDocumentCopy);
}

export function detachCanvasInput() {
    cancelGestureTimer();
    if (boundCanvas) {
        boundCanvas.removeEventListener('pointerdown', onPointerDown);
        boundCanvas.removeEventListener('pointermove', onPointerMove);
        boundCanvas.removeEventListener('pointerup', onPointerUp);
        boundCanvas.removeEventListener('pointercancel', onPointerCancel);
        boundCanvas.removeEventListener('pointerleave', onPointerLeave);
        boundCanvas.removeEventListener('contextmenu', onContextMenu);
        boundCanvas.removeEventListener('wheel', onWheel);
        boundCanvas.removeEventListener('keydown', onKeyDown);
        boundCanvas.removeEventListener('keyup', onKeyUp);
    }
    window.removeEventListener('blur', onWindowBlur);
    document.removeEventListener('copy', onDocumentCopy);
    activeTouches.clear();
    touchScrolling = false;
    pinchActive = false;
    secondaryPointerId = null;
    boundCanvas = null;
    cbs = null;
}

export function setCanvasCursor(cursorStyle) {
    if (!boundCanvas) return;
    const css = CURSOR_CSS[cursorStyle | 0] || 'default';
    if (boundCanvas.style.cursor !== css) boundCanvas.style.cursor = css;
}

export function scheduleGestureTimer(delaySeconds) {
    cancelGestureTimer();
    if (delaySeconds < 0 || !Number.isFinite(delaySeconds) || !cbs?.onKeyOrTimer) return;
    gestureTimerArmedAt = performance.now();
    const ms = Math.max(0, Math.round(delaySeconds * 1000));
    gestureTimerId = setTimeout(() => {
        gestureTimerId = null;
        if (!cbs?.onKeyOrTimer || !eventView) return;
        const elapsed = Math.max(0.001, (performance.now() - gestureTimerArmedAt) / 1000);
        eventView.setFloat32(0, elapsed, true);
        cbs.onKeyOrTimer(5, 0, lastMods);
    }, ms);
}

export function cancelGestureTimer() {
    if (gestureTimerId !== null) {
        clearTimeout(gestureTimerId);
        gestureTimerId = null;
    }
}

function canvasLocalPoint(e) {
    const rect = boundCanvas.getBoundingClientRect();
    return { x: e.clientX - rect.left, y: e.clientY - rect.top };
}

function writeXY(x, y) {
    eventView.setFloat32(0, x, true);
    eventView.setFloat32(4, y, true);
}

function pushVelSample(x, y, t) {
    velSamples[velWrite].x = x;
    velSamples[velWrite].y = y;
    velSamples[velWrite].t = t;
    velWrite = (velWrite + 1) & 3;
    if (velCount < 4) velCount++;
}

function onPointerDown(e) {
    if (!cbs?.onPointer || !boundCanvas) return;
    const { x, y } = canvasLocalPoint(e);
    const mods = extractModifiers(e);
    lastMods = mods;

    if (e.pointerType === 'touch') {
        activeTouches.set(e.pointerId, { x, y });
        try { boundCanvas.setPointerCapture(e.pointerId); } catch { /* ignore */ }
        if (activeTouches.size === 1) {
            touchScrolling = false;
            touchStartX = touchLastX = x;
            touchStartY = touchLastY = y;
            velCount = 0; velWrite = 0;
            pushVelSample(x, y, performance.now());
            writeXY(x, y);
            if (cbs.onTouchOrPinch) cbs.onTouchOrPinch(1, 0, mods);
            writeXY(x, y);
            cbs.onPointer(0, mods, 1);
            if (getImeActive && getImeActive() && ensureImeFocused) ensureImeFocused();
        } else if (activeTouches.size === 2) {
            beginPinch(mods);
        }
        return;
    }

    if (e.button === 2 || (e.button === 0 && e.ctrlKey && navigator.platform?.includes('Mac'))) {
        secondaryPointerId = e.pointerId;
        writeXY(x, y);
        cbs.onPointer(5, mods, 1);
        return;
    }

    if (e.button !== 0) return;
    if (e.pointerId === secondaryPointerId) secondaryPointerId = null;
    try { boundCanvas.setPointerCapture(e.pointerId); } catch { /* ignore */ }

    const now = performance.now();
    if (now - lastClickTime < 400 && Math.hypot(x - lastClickX, y - lastClickY) <= 6) {
        clickStreak = Math.min(3, clickStreak + 1);
    } else {
        clickStreak = 1;
    }
    lastClickTime = now; lastClickX = x; lastClickY = y;

    writeXY(x, y);
    cbs.onPointer(0, mods, Math.max(e.detail || 1, clickStreak));
    if (getImeActive && getImeActive()) {
        // Prevent compatibility mousedown on tabindex="0" canvas from stealing focus away from hidden IME proxy.
        e.preventDefault();
        if (ensureImeFocused) ensureImeFocused();
    } else {
        try { boundCanvas.focus({ preventScroll: true }); } catch { /* ignore */ }
    }
}

function onPointerMove(e) {
    if (!cbs?.onPointer || !boundCanvas) return;
    const { x, y } = canvasLocalPoint(e);
    const mods = extractModifiers(e);
    lastMods = mods;

    if (e.pointerType === 'touch' && activeTouches.has(e.pointerId)) {
        activeTouches.set(e.pointerId, { x, y });
        if (pinchActive && activeTouches.size >= 2) {
            updatePinch(mods);
            return;
        }
        if (activeTouches.size === 1) {
            const dxTotal = x - touchStartX;
            const dyTotal = y - touchStartY;
            if (!touchScrolling && Math.hypot(dxTotal, dyTotal) > 8) {
                touchScrolling = true;
                cbs.onPointer(3, mods, 0);
                if (cbs.onWheel) {
                    emitTouchScrollPhase(x, y, 0, 0, 1, mods);
                }
            }
            if (touchScrolling && cbs.onWheel) {
                const dx = x - touchLastX;
                const dy = y - touchLastY;
                touchLastX = x; touchLastY = y;
                pushVelSample(x, y, performance.now());
                emitTouchScrollPhase(x, y, dx, dy, 2, mods);
                return;
            }
        }
    }

    writeXY(x, y);
    cbs.onPointer(1, mods, 0);
}

function onPointerUp(e) {
    if (!cbs?.onPointer || !boundCanvas) return;
    const { x, y } = canvasLocalPoint(e);
    const mods = extractModifiers(e);
    lastMods = mods;

    if (e.pointerType === 'touch') {
        activeTouches.delete(e.pointerId);
        if (pinchActive && activeTouches.size < 2) {
            endPinch(3, mods);
            return;
        }
        if (touchScrolling && activeTouches.size === 0) {
            touchScrolling = false;
            if (cbs.onWheel) emitTouchScrollPhase(x, y, 0, 0, 3, mods);
            emitTouchFling(x, y, mods);
            return;
        }
        writeXY(x, y);
        cbs.onPointer(2, mods, 1);
        if (getImeActive && getImeActive() && ensureImeFocused) ensureImeFocused();
        return;
    }

    if (e.pointerId === secondaryPointerId || e.button === 2) {
        if (e.pointerId === secondaryPointerId) secondaryPointerId = null;
        writeXY(x, y);
        cbs.onPointer(6, mods, 1);
        return;
    }
    if (e.button !== 0) return;
    try { if (boundCanvas.hasPointerCapture(e.pointerId)) boundCanvas.releasePointerCapture(e.pointerId); } catch { /* ignore */ }
    writeXY(x, y);
    cbs.onPointer(2, mods, 1);
}

function onPointerCancel(e) {
    if (!cbs?.onPointer) return;
    const mods = extractModifiers(e);
    if (e.pointerId === secondaryPointerId) secondaryPointerId = null;
    if (e.pointerType === 'touch') {
        activeTouches.delete(e.pointerId);
        if (pinchActive) endPinch(4, mods);
        if (touchScrolling) {
            touchScrolling = false;
            if (cbs.onWheel) emitTouchScrollPhase(touchLastX, touchLastY, 0, 0, 4, mods);
        }
    }
    writeXY(0, 0);
    cbs.onPointer(3, mods, 0);
}

function onPointerLeave(e) {
    if (!cbs?.onPointer || e.pointerType === 'touch') return;
    writeXY(0, 0);
    cbs.onPointer(4, extractModifiers(e), 0);
}

function onContextMenu(e) {
    e.preventDefault();
}

function onWheel(e) {
    if (!boundCanvas || !cbs) return;
    const { x, y } = canvasLocalPoint(e);
    const mods = extractModifiers(e);
    lastMods = mods;

    let dx = e.deltaX;
    let dy = e.deltaY;
    if (e.deltaMode === 1) { dx *= 16; dy *= 16; }
    else if (e.deltaMode === 2) {
        const rect = boundCanvas.getBoundingClientRect();
        dx *= Math.max(100, rect.width);
        dy *= Math.max(100, rect.height);
    }

    // Trackpad pinch-to-zoom reports ctrlKey + wheel in Chromium/Safari/Firefox.
    if (e.ctrlKey && cbs.onTouchOrPinch) {
        const scale = Math.exp(-dy * 0.01);
        writePinchPayload(x, y, 1, 0, 0, 0);
        const h1 = !!cbs.onTouchOrPinch(2, 1, mods);
        writePinchPayload(x, y, scale, 0, 0, 0);
        const h2 = !!cbs.onTouchOrPinch(2, 2, mods);
        writePinchPayload(x, y, 1, 0, 0, 0);
        const h3 = !!cbs.onTouchOrPinch(2, 3, mods);
        if (h1 || h2 || h3) e.preventDefault();
        return;
    }

    if (!cbs.onWheel) return;
    const precise = e.deltaMode === 0 && (Math.abs(dy) < 40 || !Number.isInteger(dy));
    eventView.setFloat32(0, x, true);
    eventView.setFloat32(4, y, true);
    eventView.setFloat32(8, -dx, true);
    eventView.setFloat32(12, -dy, true);
    if (cbs.onWheel(0, mods, precise)) {
        e.preventDefault();
    }
}

function onKeyDown(e) {
    if (!cbs?.onKeyOrTimer) return;
    if (getImeActive && getImeActive()) return; // IME proxy handles keyboard when a text field is focused.
    const mods = extractModifiers(e);
    lastMods = mods;
    const keyCode = mapKeyCode(e.code);
    if (keyCode === 0) {
        cbs.onKeyOrTimer(3, 0, mods);
        return;
    }
    // Never forward Cmd/Ctrl+C to DispatchKeyDown so browser 'copy' fires cleanly for <SelectionArea>.
    if ((e.metaKey || e.ctrlKey) && (keyCode === 18 || keyCode === 19 || keyCode === 20)) return;
    const handled = cbs.onKeyOrTimer(e.repeat ? 1 : 0, keyCode, mods);
    if (handled || keyCode === 6 || keyCode === 3 || keyCode === 4 || (keyCode >= 7 && keyCode <= 10)) {
        e.preventDefault();
    }
}

function onKeyUp(e) {
    if (!cbs?.onKeyOrTimer) return;
    const mods = extractModifiers(e);
    lastMods = mods;
    const keyCode = mapKeyCode(e.code);
    if (keyCode !== 0) cbs.onKeyOrTimer(2, keyCode, mods);
    else cbs.onKeyOrTimer(3, 0, mods);
}

function onWindowBlur() {
    secondaryPointerId = null;
    activeTouches.clear();
    touchScrolling = false;
    pinchActive = false;
    if (!cbs?.onKeyOrTimer) return;
    lastMods = 0;
    cbs.onKeyOrTimer(4, 0, 0);
}

function onDocumentCopy(e) {
    if (!getClipboardText || (getImeActive && getImeActive())) return;
    const text = getClipboardText(false);
    if (text && e.clipboardData) {
        e.clipboardData.setData('text/plain', text);
        e.preventDefault();
    }
}

function emitTouchScrollPhase(x, y, dx, dy, phase, mods) {
    eventView.setFloat32(0, x, true);
    eventView.setFloat32(4, y, true);
    eventView.setFloat32(8, dx, true);
    eventView.setFloat32(12, dy, true);
    cbs.onWheel(phase, mods, true);
}

function emitTouchFling(x, y, mods) {
    if (!cbs?.onTouchOrPinch || velCount < 2) return;
    const oldest = velSamples[(velWrite - velCount + 4) & 3];
    const newest = velSamples[(velWrite - 1 + 4) & 3];
    const dt = (newest.t - oldest.t) / 1000;
    if (dt <= 0.004 || dt > 0.25) return;
    const vx = (oldest.x - newest.x) / dt;
    const vy = (oldest.y - newest.y) / dt;
    if (Math.hypot(vx, vy) < 60) return;
    eventView.setFloat32(0, x, true);
    eventView.setFloat32(4, y, true);
    eventView.setFloat32(8, vx, true);
    eventView.setFloat32(12, vy, true);
    cbs.onTouchOrPinch(0, 0, mods);
}

function beginPinch(mods) {
    const pts = Array.from(activeTouches.values());
    if (pts.length < 2 || !cbs?.onTouchOrPinch) return;
    if (touchScrolling) {
        touchScrolling = false;
        if (cbs.onWheel) emitTouchScrollPhase(touchLastX, touchLastY, 0, 0, 4, mods);
    }
    pinchActive = true;
    pinchLastDist = Math.max(1, Math.hypot(pts[1].x - pts[0].x, pts[1].y - pts[0].y));
    pinchLastAngle = Math.atan2(pts[1].y - pts[0].y, pts[1].x - pts[0].x);
    pinchLastFocalX = (pts[0].x + pts[1].x) * 0.5;
    pinchLastFocalY = (pts[0].y + pts[1].y) * 0.5;
    writePinchPayload(pinchLastFocalX, pinchLastFocalY, 1, 0, 0, 0);
    cbs.onTouchOrPinch(2, 1, mods);
}

function updatePinch(mods) {
    const pts = Array.from(activeTouches.values());
    if (pts.length < 2 || !cbs?.onTouchOrPinch) return;
    const dist = Math.max(1, Math.hypot(pts[1].x - pts[0].x, pts[1].y - pts[0].y));
    const angle = Math.atan2(pts[1].y - pts[0].y, pts[1].x - pts[0].x);
    const fx = (pts[0].x + pts[1].x) * 0.5;
    const fy = (pts[0].y + pts[1].y) * 0.5;
    let dAngle = angle - pinchLastAngle;
    if (dAngle > Math.PI) dAngle -= Math.PI * 2;
    else if (dAngle < -Math.PI) dAngle += Math.PI * 2;
    writePinchPayload(fx, fy, dist / Math.max(1, pinchLastDist), dAngle, fx - pinchLastFocalX, fy - pinchLastFocalY);
    pinchLastDist = dist; pinchLastAngle = angle;
    pinchLastFocalX = fx; pinchLastFocalY = fy;
    cbs.onTouchOrPinch(2, 2, mods);
}

function endPinch(phase, mods) {
    if (!pinchActive) return;
    pinchActive = false;
    if (cbs?.onTouchOrPinch) {
        writePinchPayload(pinchLastFocalX, pinchLastFocalY, 1, 0, 0, 0);
        cbs.onTouchOrPinch(2, phase, mods);
    }
}

function writePinchPayload(fx, fy, scale, rot, dx, dy) {
    eventView.setFloat32(0, fx, true);
    eventView.setFloat32(4, fy, true);
    eventView.setFloat32(8, scale, true);
    eventView.setFloat32(12, rot, true);
    eventView.setFloat32(16, dx, true);
    eventView.setFloat32(20, dy, true);
}
