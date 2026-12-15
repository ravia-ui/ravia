// Ravia UI WebGPU Visually-Hidden Browser IME Proxy & Clipboard Bridge — Lane A5b (M12a.2)
// Keeps UseNativeTextInputOverlay = false so WebGPU paints text, caret, selection, and marked underline,
// while anchoring a hidden <input>/<textarea> at canvasRect + caretRect for CJK/dead-key/mobile IME
// and synchronous copy/cut/paste with zero per-event C# string allocations (MemoryView UTF-8 pull).

import { mapKeyCode, extractModifiers } from './ravia-webgpu-input.js';

const textEncoder = new TextEncoder();
const textDecoder = new TextDecoder('utf-8');
const DUMMY_CHAR = '\u200B';

let boundCanvas = null;
let cbs = null;
let eventView = null;
let inputEl = null;
let textareaEl = null;
let activeEl = null;

let isVisible = false;
let isComposing = false;
let isMultiline = false;
let isPassword = false;
let isReadOnly = false;
let activeComponentId = 0;
let activeStableKey = 0;
let suppressBlur = false;
let handledPasteInBeforeInput = false;
let justEndedComposition = false;
let justEndedCompositionTimerId = null;

function clearJustEndedComposition() {
    justEndedComposition = false;
    if (justEndedCompositionTimerId !== null) {
        clearTimeout(justEndedCompositionTimerId);
        justEndedCompositionTimerId = null;
    }
}

let pendingInputUtf8 = new Uint8Array(4096);
let pendingInputLen = 0;
let clipboardOutUtf8 = new Uint8Array(4096);
let clipboardOutLen = 0;

export function attachImeProxy(canvasEl, callbacks, sharedEventView) {
    if (boundCanvas === canvasEl && canvasEl) {
        cbs = callbacks;
        eventView = sharedEventView;
        return;
    }
    detachImeProxy();
    boundCanvas = canvasEl;
    cbs = callbacks;
    eventView = sharedEventView;
}

export function detachImeProxy() {
    isVisible = false;
    isComposing = false;
    clearJustEndedComposition();
    activeEl = null;
    if (inputEl) { inputEl.remove(); inputEl = null; }
    if (textareaEl) { textareaEl.remove(); textareaEl = null; }
    boundCanvas = null;
    cbs = null;
    eventView = null;
}

export function isImeProxyFocused() {
    return isVisible && activeEl !== null && document.activeElement === activeEl;
}

export function isImeProxyActive() {
    return isVisible && activeEl !== null;
}

export function ensureImeProxyFocused() {
    if (!isVisible || !activeEl || document.activeElement === activeEl) return;
    suppressBlur = true;
    try { activeEl.focus({ preventScroll: true }); } catch { activeEl.focus(); }
    queueMicrotask(() => { suppressBlur = false; });
}

export function readPendingInputUtf8(outView, byteLen) {
    const n = Math.min(pendingInputLen, byteLen | 0);
    if (n <= 0 || !outView || typeof outView.set !== 'function') return 0;
    outView.set(pendingInputUtf8.subarray(0, n), 0);
    return n;
}

export function writeClipboardOutputUtf8(inView, byteLen) {
    const n = Math.max(0, byteLen | 0);
    clipboardOutLen = 0;
    if (n <= 0 || !inView) return;
    if (clipboardOutUtf8.length < n) {
        clipboardOutUtf8 = new Uint8Array(Math.max(n, clipboardOutUtf8.length * 2));
    }
    if (typeof inView.copyTo === 'function') {
        inView.copyTo(clipboardOutUtf8.subarray(0, n));
    } else if (inView.buffer) {
        clipboardOutUtf8.set(new Uint8Array(inView.buffer, inView.byteOffset || 0, n), 0);
    }
    clipboardOutLen = n;
}

export function pullClipboardTextFromHost(isCut) {
    if (!cbs?.onClipboard) return '';
    clipboardOutLen = 0;
    const written = cbs.onClipboard(!!isCut) | 0;
    if (written <= 0 || clipboardOutLen <= 0) return '';
    return textDecoder.decode(clipboardOutUtf8.subarray(0, Math.min(written, clipboardOutLen)));
}

export function syncImeOverlay(
    visible,
    multiline,
    password,
    readOnly,
    hasMarkedText,
    componentId,
    stableKey,
    caretX,
    caretY,
    caretWidth,
    caretHeight,
    fontSizePx,
) {
    isVisible = !!visible;
    isMultiline = !!multiline;
    isPassword = !!password;
    isReadOnly = !!readOnly;
    activeComponentId = componentId >>> 0;
    activeStableKey = stableKey >>> 0;

    if (!isVisible) {
        isComposing = false;
        if (activeEl) {
            const hadDomFocus = document.activeElement === activeEl;
            suppressBlur = true;
            activeEl.blur();
            activeEl.style.pointerEvents = 'none';
            activeEl.style.left = '-9999px';
            activeEl.style.top = '-9999px';
            activeEl = null;
            if (hadDomFocus && boundCanvas && !document.hidden &&
                (typeof document.hasFocus !== 'function' || document.hasFocus())) {
                try { boundCanvas.focus({ preventScroll: true }); } catch { /* ignore */ }
            }
            queueMicrotask(() => { suppressBlur = false; });
        }
        return;
    }

    const target = ensureProxyElement(isMultiline);
    if (!target) return;

    if (!isMultiline) {
        const wantType = isPassword ? 'password' : 'text';
        if (target.type !== wantType) target.type = wantType;
    }
    target.readOnly = isReadOnly;

    if (boundCanvas) {
        const rect = boundCanvas.getBoundingClientRect();
        const left = Math.round(rect.left + caretX);
        const top = Math.round(rect.top + caretY);
        const isTouch = typeof window !== 'undefined' && window.matchMedia && window.matchMedia('(pointer: coarse)').matches;
        const safeFont = isTouch ? Math.max(16, fontSizePx || 16) : Math.max(12, fontSizePx || 14);
        target.style.left = `${left}px`;
        target.style.top = `${top}px`;
        target.style.width = `${Math.max(2, Math.round(caretWidth || 2))}px`;
        target.style.height = `${Math.max(16, Math.round(caretHeight || 20))}px`;
        target.style.fontSize = `${safeFont}px`;
    }

    if (activeEl && activeEl !== target) {
        suppressBlur = true;
        activeEl.blur();
        activeEl.style.left = '-9999px';
        activeEl.style.top = '-9999px';
        queueMicrotask(() => { suppressBlur = false; });
    }
    activeEl = target;

    if (document.activeElement !== target) {
        suppressBlur = true;
        try { target.focus({ preventScroll: true }); } catch { target.focus(); }
        queueMicrotask(() => { suppressBlur = false; });
    }

    if (!isComposing && !hasMarkedText) {
        resetDummySelection(target);
    }
}

export function discardImeComposition() {
    isComposing = false;
    if (!activeEl) return;
    suppressBlur = true;
    const el = activeEl;
    el.blur();
    el.value = '';
    if (isVisible) {
        try { el.focus({ preventScroll: true }); } catch { el.focus(); }
        resetDummySelection(el);
    }
    queueMicrotask(() => { suppressBlur = false; });
}

function ensureProxyElement(multiline) {
    if (typeof document === 'undefined' || !document.body) return null;
    if (multiline) {
        if (!textareaEl) {
            textareaEl = document.createElement('textarea');
            configureProxyElement(textareaEl);
            document.body.appendChild(textareaEl);
        }
        return textareaEl;
    }
    if (!inputEl) {
        inputEl = document.createElement('input');
        inputEl.type = 'text';
        configureProxyElement(inputEl);
        document.body.appendChild(inputEl);
    }
    return inputEl;
}

function configureProxyElement(el) {
    el.setAttribute('aria-hidden', 'true');
    el.setAttribute('autocomplete', 'off');
    el.setAttribute('autocorrect', 'off');
    el.setAttribute('autocapitalize', 'off');
    el.setAttribute('spellcheck', 'false');
    el.tabIndex = -1;
    Object.assign(el.style, {
        position: 'fixed',
        left: '-9999px',
        top: '-9999px',
        width: '2px',
        height: '20px',
        opacity: '0',
        padding: '0',
        margin: '0',
        border: 'none',
        outline: 'none',
        background: 'transparent',
        color: 'transparent',
        caretColor: 'transparent',
        pointerEvents: 'none',
        overflow: 'hidden',
        resize: 'none',
        zIndex: '-1',
    });

    el.addEventListener('compositionstart', onCompositionStart);
    el.addEventListener('compositionupdate', onCompositionUpdate);
    el.addEventListener('compositionend', onCompositionEnd);
    el.addEventListener('beforeinput', onBeforeInput);
    el.addEventListener('input', onInput);
    el.addEventListener('keydown', onProxyKeyDown);
    el.addEventListener('keyup', onProxyKeyUp);
    el.addEventListener('copy', onProxyCopy);
    el.addEventListener('cut', onProxyCut);
    el.addEventListener('paste', onProxyPaste);
    el.addEventListener('blur', onProxyBlur);
}

function resetDummySelection(el) {
    if (el.value !== DUMMY_CHAR) el.value = DUMMY_CHAR;
    try { el.setSelectionRange(0, 1); } catch { /* ignore */ }
}

function stageUtf8(str) {
    const encoded = textEncoder.encode(str);
    if (pendingInputUtf8.length < encoded.byteLength) {
        pendingInputUtf8 = new Uint8Array(Math.max(encoded.byteLength, pendingInputUtf8.length * 2));
    }
    pendingInputUtf8.set(encoded, 0);
    pendingInputLen = encoded.byteLength;
    return pendingInputLen;
}

function onCompositionStart() {
    isComposing = true;
    clearJustEndedComposition();
}

function onCompositionUpdate(e) {
    if (!cbs?.onIme) return;
    isComposing = true;
    const text = e.data || '';
    const len = stageUtf8(text);
    cbs.onIme(1, len, text.length);
}

function onCompositionEnd(e) {
    isComposing = false;
    clearJustEndedComposition();
    justEndedComposition = true;
    justEndedCompositionTimerId = setTimeout(clearJustEndedComposition, 0);
    if (!cbs?.onIme) return;
    const text = e.data || '';
    if (text.length > 0) {
        const len = stageUtf8(text);
        cbs.onIme(2, len, 0);
    } else {
        cbs.onIme(4, 0, 0);
    }
    if (activeEl) resetDummySelection(activeEl);
}

function onBeforeInput(e) {
    if (!cbs || isComposing) return;
    const t = e.inputType || '';
    if (t === 'deleteContentBackward') {
        e.preventDefault();
        if (cbs.onKeyOrTimer) cbs.onKeyOrTimer(0, 11, 0);
        if (activeEl) resetDummySelection(activeEl);
    } else if (t === 'deleteContentForward') {
        e.preventDefault();
        if (cbs.onKeyOrTimer) cbs.onKeyOrTimer(0, 12, 0);
        if (activeEl) resetDummySelection(activeEl);
    } else if (t === 'insertLineBreak' || t === 'insertParagraph') {
        e.preventDefault();
        if (isMultiline) {
            if (cbs.onKeyOrTimer) cbs.onKeyOrTimer(0, 5, 0);
        } else if (cbs.onIme && eventView) {
            eventView.setUint32(0, activeComponentId, true);
            eventView.setUint32(4, activeStableKey, true);
            cbs.onIme(7, 0, 0);
        }
        if (activeEl) resetDummySelection(activeEl);
    } else if (t === 'insertFromPaste' && e.dataTransfer) {
        const pasted = e.dataTransfer.getData('text/plain');
        if (pasted) {
            e.preventDefault();
            handledPasteInBeforeInput = true;
            const len = stageUtf8(pasted);
            if (cbs.onIme) cbs.onIme(5, len, 0);
            if (activeEl) resetDummySelection(activeEl);
            queueMicrotask(() => { handledPasteInBeforeInput = false; });
        }
    }
}

function onInput(e) {
    if (justEndedComposition) {
        clearJustEndedComposition();
        if (activeEl) resetDummySelection(activeEl);
        return;
    }
    if (isComposing || e.isComposing ||
        (e.inputType && e.inputType.includes('Composition')) || !cbs?.onIme) {
        return;
    }
    const raw = (e.data != null ? e.data : (activeEl ? activeEl.value : '')).replaceAll(DUMMY_CHAR, '');
    if (raw.length > 0) {
        const len = stageUtf8(raw);
        // Route non-composing input -> DispatchTextInput (kind 0) so IsPassword works!
        cbs.onIme(0, len, 0);
    }
    if (activeEl) resetDummySelection(activeEl);
}

function onProxyKeyDown(e) {
    if (isComposing || e.isComposing || e.keyCode === 229) return;
    clearJustEndedComposition();
    const mods = extractModifiers(e);
    const keyCode = mapKeyCode(e.code);
    // Never forward Cmd/Ctrl+C/X/V to DispatchKeyDown so browser synchronous copy/cut/paste runs cleanly!
    if ((e.metaKey || e.ctrlKey) && (keyCode === 18 || keyCode === 19 || keyCode === 20)) return;

    if (keyCode === 0) return;
    // Control/navigation/shortcut keys forward to Ravia; printable keys (including Option/AltGr chars) let 'input' fire.
    const isNavOrEditKey =
        keyCode === 3 || keyCode === 5 || keyCode === 6 ||
        (keyCode >= 7 && keyCode <= 16) ||
        (keyCode >= 53 && keyCode <= 63) || keyCode === 23;
    const isAltGraph = typeof e.getModifierState === 'function' && e.getModifierState('AltGraph');
    const isMetaOrCtrlShortcut = (e.metaKey || e.ctrlKey) && !isAltGraph;
    if (!isMetaOrCtrlShortcut && !isNavOrEditKey) return;

    e.preventDefault();
    if (cbs?.onKeyOrTimer) cbs.onKeyOrTimer(e.repeat ? 1 : 0, keyCode, mods);
    if (activeEl && !isComposing) resetDummySelection(activeEl);
}

function onProxyKeyUp(e) {
    if (isComposing || !cbs?.onKeyOrTimer) return;
    const keyCode = mapKeyCode(e.code);
    if (keyCode !== 0) cbs.onKeyOrTimer(2, keyCode, extractModifiers(e));
}

function onProxyCopy(e) {
    const text = pullClipboardTextFromHost(false);
    if (text && e.clipboardData) {
        e.clipboardData.setData('text/plain', text);
        e.preventDefault();
    }
    if (activeEl && !isComposing) resetDummySelection(activeEl);
}

function onProxyCut(e) {
    const text = pullClipboardTextFromHost(true);
    if (text && e.clipboardData) {
        e.clipboardData.setData('text/plain', text);
        e.preventDefault();
    }
    if (activeEl && !isComposing) resetDummySelection(activeEl);
}

function onProxyPaste(e) {
    if (handledPasteInBeforeInput) { e.preventDefault(); return; }
    const pasted = e.clipboardData?.getData('text/plain') || '';
    if (pasted && cbs?.onIme) {
        e.preventDefault();
        const len = stageUtf8(pasted);
        cbs.onIme(5, len, 0);
    }
    if (activeEl && !isComposing) resetDummySelection(activeEl);
}

function onProxyBlur() {
    if (suppressBlur || !isVisible || !cbs?.onIme) return;
    const compId = activeComponentId;
    const key = activeStableKey;
    // Microtask guard: if canvas stole focus back while IME is active, restore focus to proxy instead of blurring.
    queueMicrotask(() => {
        if (suppressBlur || !isVisible || document.activeElement === activeEl) {
            return;
        }
        if (document.activeElement === boundCanvas) {
            ensureImeProxyFocused();
            return;
        }
        if (cbs?.onIme && eventView) {
            eventView.setUint32(0, compId, true);
            eventView.setUint32(4, key, true);
            cbs.onIme(6, 0, 0);
        }
    });
}
