// Ravia UI Phase-2 Semantic HTML Binary Patcher, Event Delegator, Responsive/Media Observers,
// Top-Layer Overlays, DOM Virtualize Scroll Sync, HTML5 <video>, and MapLibre GL JS adapter.
// Zero JSON parsing in hot DOM patch path; zero-GC reusable MemoryView scratch buffers.

import {
    KIND_POPOVER,
    KIND_TOOLTIP,
    KIND_DIALOG,
    KIND_BOTTOM_SHEET,
    FLAG_OVERLAY_DISMISS_OUTSIDE,
    EV_CLICK,
    EV_POINTER_DOWN,
    EV_POINTER_MOVE,
    EV_POINTER_UP,
    EV_POINTER_CANCEL,
    EV_FOCUS,
    EV_BLUR,
    EV_KEY_DOWN,
    EV_KEY_UP,
    EV_WHEEL,
    EV_CONTEXT_MENU,
    mapDomKeyCode,
    extractKeyModifiers,
    shouldActivateAriaRoleOnKeyDown,
    createTopLayerManager,
    createDragDropController,
    writeViewportPayload,
    writeMediaPrefsPayload,
    writeRichEventPayload,
    writeDragPayload,
    writeScrollSyncPayload,
    writeLayoutMeasurePayload,
    hasScrollableDescendantForWheel,
    findRaviaTarget,
    syncIconMaskStyle,
    createMapRegistry,
    tryForwardCustomTextKey,
    preserveFocusOnNonFocusableButton,
} from './ravia-web-parity.js';
import {
    syncHtmlCanvas2D,
    cleanupHtmlCanvas2D,
    disposeAllHtmlCanvases,
} from './ravia-web-canvas2d.js';

const decoder = new TextDecoder('utf-8');
const nodes = new Map();
const mapRegistry = createMapRegistry();
const nodeEventMasks = new Map();
const pendingScrollElements = new Set();
const suppressScrollUntilFrame = new WeakSet();
const newlyMountedScrollEls = new Set();
const newlyMountedMeasureEls = new Set();
let capturedPointerEl = null;

let rootEl = null;
let eventHandler = null;
let inboundBinaryHandler = null;
let frameHandler = null;
let rafScheduled = false;
let scrollRafScheduled = false;
let isApplyingPatches = false;
let wheelListenerCount = 0;
let pointerMoveListenerCount = 0;
let wheelAttached = false;
let pointerMoveAttached = false;

let patchScratch = new Uint8Array(32 * 1024);
const inboundScratch = new Uint8Array(64);
const inboundView = new DataView(inboundScratch.buffer);
let inboundPayloadLen = 0;

let resizeObserver = null;
let safeAreaProbeEl = null;
let dprMediaQuery = null;
let dprMediaListener = null;
const mediaCleanups = [];

const RECORD_HEADER_BYTES = 30;
const OP_CREATE = 1;
const OP_REMOVE = 2;
const OP_SET_TEXT = 3;
const OP_SET_CLASS = 4;
const OP_SET_STYLE = 5;
const OP_SET_ATTR = 6;
const OP_SET_INPUT_VALUE = 7;
const OP_SYNC_MAP = 8;
const OP_SYNC_VIDEO = 9;
const OP_SET_THEME = 10;
const OP_MOVE = 11;
const OP_SET_EVENT_SLOT = 12;
const OP_REMOVE_ATTR = 13;
const OP_SET_ENVIRONMENT_PREFS = 14;
const OP_SYNC_OVERLAY = 15;
const OP_SET_SCROLL_OFFSET = 16;
const OP_SYNC_CANVAS = 17;

const KIND_TEXT = 4;
const KIND_BUTTON = 5;
const KIND_TEXT_INPUT = 6;
const KIND_TEXT_AREA = 7;
const KIND_SCROLL_VIEW = 8;
const KIND_IMAGE = 11;
const KIND_ICON = 12;
const KIND_VIDEO = 13;
const KIND_MAP_VIEW = 14;
const KIND_CANVAS = 15;
const KIND_RICH_TEXT = 16;
const KIND_GPU_VIEWPORT = 17;
const KIND_ANCHOR = 19;
const KIND_LINE_BREAK = 22;

const TAG_RICH_EVENT = 1;
const TAG_VIEWPORT = 2;
const TAG_MEDIA_PREFS = 3;
const TAG_SCROLL_SYNC = 4;
const TAG_DRAG_EVENT = 5;
const TAG_LAYOUT_MEASURE = 6;

const EVENT_SPA_LINK_CLICK = 250;
const FLAG_ANCHOR_REPLACE = 0x0200;
const FLAG_ANCHOR_ACTIVE = 0x0400;
const FLAG_ANCHOR_DISABLED = 0x0800;
const FLAG_ANCHOR_SPA_LINK = 0x1000;

let generatedStyleEl = null;

const topLayer = createTopLayerManager(
    () => isApplyingPatches,
    (el) => dispatchRichEvent(el, 13, 0, 0, 0, 0, 0, 0, 0, 0, false)
);

const dragDrop = createDragDropController(
    () => rootEl,
    (dragKind, el, e, rect) => dispatchDragInbound(dragKind, el, e, rect)
);

export function setGeneratedCss(cssText) {
    if (typeof document === 'undefined' || !document.head) return;
    if (!generatedStyleEl || !generatedStyleEl.isConnected) {
        generatedStyleEl = document.getElementById('ravia-generated-css');
        if (!generatedStyleEl) {
            generatedStyleEl = document.createElement('style');
            generatedStyleEl.id = 'ravia-generated-css';
        }
    }
    if (document.head.lastElementChild !== generatedStyleEl) {
        document.head.appendChild(generatedStyleEl);
    }
    generatedStyleEl.textContent = cssText || '';
}

export function setEventCallback(cb) { eventHandler = cb; }
export function setInboundBinaryCallback(cb) { inboundBinaryHandler = cb; }
export function setFrameCallback(cb) { frameHandler = cb; }

export function copyInboundPayload(destView) {
    if (!destView || inboundPayloadLen <= 0) return;
    destView.set(inboundScratch.subarray(0, inboundPayloadLen), 0);
}

export function getViewportSnapshot(destView) {
    fillViewportSnapshotBytes();
    if (destView) {
        destView.set(inboundScratch.subarray(0, 36), 0);
    }
}

export function requestDemandFrame() {
    if (rafScheduled || !frameHandler) return;
    rafScheduled = true;
    requestAnimationFrame(() => {
        rafScheduled = false;
        if (frameHandler) frameHandler();
    });
}

function cleanupRootObserversAndListeners() {
    if (resizeObserver) {
        try { resizeObserver.disconnect(); } catch {}
        resizeObserver = null;
    }
    if (typeof window !== 'undefined') {
        window.removeEventListener('resize', onViewportChanged);
    }
    if (dprMediaQuery && dprMediaListener) {
        try { dprMediaQuery.removeEventListener('change', dprMediaListener); } catch {}
        dprMediaQuery = null;
        dprMediaListener = null;
    }
    while (mediaCleanups.length > 0) {
        const fn = mediaCleanups.pop();
        try { fn(); } catch {}
    }
    if (safeAreaProbeEl && safeAreaProbeEl.parentNode) {
        safeAreaProbeEl.remove();
        safeAreaProbeEl = null;
    }
    if (rootEl) {
        rootEl.removeEventListener('click', onDelegatedClick);
        rootEl.removeEventListener('input', onDelegatedInput);
        rootEl.removeEventListener('change', onDelegatedChange);
        rootEl.removeEventListener('keydown', onDelegatedKeyDown);
        rootEl.removeEventListener('keyup', onDelegatedKeyUp);
        rootEl.removeEventListener('contextmenu', onDelegatedContextMenu);
        rootEl.removeEventListener('pointerdown', onDelegatedPointerDown);
        rootEl.removeEventListener('pointerup', onDelegatedPointerUp);
        rootEl.removeEventListener('pointercancel', onDelegatedPointerCancel);
        rootEl.removeEventListener('focusin', onDelegatedFocusIn);
        rootEl.removeEventListener('focusout', onDelegatedFocusOut);
        rootEl.removeEventListener('scroll', onDelegatedScrollCapture, { capture: true });
        rootEl.removeEventListener('dragstart', dragDrop.onDragStart);
        rootEl.removeEventListener('dragover', dragDrop.onDragOver);
        rootEl.removeEventListener('dragleave', dragDrop.onDragLeave);
        rootEl.removeEventListener('drop', dragDrop.onDrop);
        rootEl.removeEventListener('dragend', dragDrop.onDragEnd);
        if (wheelAttached) {
            rootEl.removeEventListener('wheel', onDelegatedWheel);
            wheelAttached = false;
        }
        if (pointerMoveAttached) {
            rootEl.removeEventListener('pointermove', onDelegatedPointerMove);
            pointerMoveAttached = false;
        }
    }
    wheelListenerCount = 0;
    pointerMoveListenerCount = 0;
    nodeEventMasks.clear();
    pendingScrollElements.clear();
    newlyMountedScrollEls.clear();
    newlyMountedMeasureEls.clear();
    capturedPointerEl = null;
    scrollRafScheduled = false;
    topLayer.resetAll();
    dragDrop.reset();
}

export function mountRoot(rootElementId) {
    cleanupRootObserversAndListeners();

    rootEl = document.getElementById(rootElementId);
    if (!rootEl) {
        rootEl = document.createElement('div');
        rootEl.id = rootElementId;
        document.body.appendChild(rootEl);
    }
    rootEl.dataset.raviaTheme = rootEl.dataset.raviaTheme || 'dark';
    rootEl.innerHTML = '';
    nodes.clear();
    mapRegistry.disposeAll();
    disposeAllHtmlCanvases();

    ensureSafeAreaProbe();
    rootEl.addEventListener('click', onDelegatedClick);
    rootEl.addEventListener('input', onDelegatedInput);
    rootEl.addEventListener('change', onDelegatedChange);
    rootEl.addEventListener('keydown', onDelegatedKeyDown);
    rootEl.addEventListener('keyup', onDelegatedKeyUp);
    rootEl.addEventListener('contextmenu', onDelegatedContextMenu);
    rootEl.addEventListener('pointerdown', onDelegatedPointerDown);
    rootEl.addEventListener('pointerup', onDelegatedPointerUp);
    rootEl.addEventListener('pointercancel', onDelegatedPointerCancel);
    rootEl.addEventListener('focusin', onDelegatedFocusIn);
    rootEl.addEventListener('focusout', onDelegatedFocusOut);
    rootEl.addEventListener('scroll', onDelegatedScrollCapture, { capture: true, passive: true });
    rootEl.addEventListener('dragstart', dragDrop.onDragStart);
    rootEl.addEventListener('dragover', dragDrop.onDragOver);
    rootEl.addEventListener('dragleave', dragDrop.onDragLeave);
    rootEl.addEventListener('drop', dragDrop.onDrop);
    rootEl.addEventListener('dragend', dragDrop.onDragEnd);

    if (typeof ResizeObserver === 'function') {
        resizeObserver = new ResizeObserver(() => {
            onViewportChanged();
            measureVisibleScrollContainers();
            measureVisibleLayoutTargets();
        });
        resizeObserver.observe(rootEl);
    }
    if (typeof window !== 'undefined') {
        window.addEventListener('resize', onViewportChanged, { passive: true });
    }
    subscribeDprMedia();
    subscribeMediaPreferences();
    pushViewportSnapshot();
    pushMediaPreferences();
}

export function disposeRoot() {
    cleanupRootObserversAndListeners();
    if (rootEl) {
        rootEl.innerHTML = '';
    }
    nodes.clear();
    mapRegistry.disposeAll();
    disposeAllHtmlCanvases();
    eventHandler = null;
    inboundBinaryHandler = null;
    frameHandler = null;
    rafScheduled = false;
}

export function getViewportWidth() {
    return rootEl ? Math.max(1, rootEl.clientWidth || window.innerWidth) : (typeof window !== 'undefined' ? window.innerWidth : 1280);
}

export function getViewportHeight() {
    return rootEl ? Math.max(1, rootEl.clientHeight || window.innerHeight) : (typeof window !== 'undefined' ? window.innerHeight : 720);
}

function ensureSafeAreaProbe() {
    if (typeof document === 'undefined' || !document.body) return;
    if (!safeAreaProbeEl || !safeAreaProbeEl.isConnected) {
        safeAreaProbeEl = document.createElement('div');
        safeAreaProbeEl.className = 'ravia-safe-area-probe';
        safeAreaProbeEl.setAttribute('aria-hidden', 'true');
        document.body.appendChild(safeAreaProbeEl);
    }
}

function readSafeAreaInsets() {
    if (!safeAreaProbeEl || typeof getComputedStyle !== 'function') {
        return { top: 0, right: 0, bottom: 0, left: 0 };
    }
    const cs = getComputedStyle(safeAreaProbeEl);
    return {
        top: parseFloat(cs.paddingTop) || 0,
        right: parseFloat(cs.paddingRight) || 0,
        bottom: parseFloat(cs.paddingBottom) || 0,
        left: parseFloat(cs.paddingLeft) || 0,
    };
}

function fillViewportSnapshotBytes() {
    const dpr = (typeof window !== 'undefined' && window.devicePixelRatio > 0) ? window.devicePixelRatio : 1;
    const isTouch = typeof window !== 'undefined' && typeof window.matchMedia === 'function' && window.matchMedia('(pointer: coarse)').matches;
    inboundPayloadLen = writeViewportPayload(inboundView, TAG_VIEWPORT, getViewportWidth(), getViewportHeight(), dpr, isTouch, readSafeAreaInsets());
}

function pushViewportSnapshot() {
    if (!inboundBinaryHandler) return;
    fillViewportSnapshotBytes();
    inboundBinaryHandler(36);
}

function onViewportChanged() {
    pushViewportSnapshot();
    topLayer.scheduleRepositionOpenFallbacks();
}

function subscribeDprMedia() {
    if (typeof window === 'undefined' || typeof window.matchMedia !== 'function') return;
    if (dprMediaQuery && dprMediaListener) {
        try { dprMediaQuery.removeEventListener('change', dprMediaListener); } catch {}
    }
    const dpr = window.devicePixelRatio || 1;
    dprMediaQuery = window.matchMedia(`(resolution: ${dpr}dppx)`);
    dprMediaListener = () => {
        subscribeDprMedia();
        pushViewportSnapshot();
    };
    try { dprMediaQuery.addEventListener('change', dprMediaListener); } catch {}
}

function pushMediaPreferences() {
    if (!inboundBinaryHandler || typeof window === 'undefined' || typeof window.matchMedia !== 'function') return;
    let flags = 0;
    if (window.matchMedia('(prefers-color-scheme: dark)').matches) flags |= 1 << 0;
    if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) flags |= 1 << 1;
    if (window.matchMedia('(prefers-reduced-transparency: reduce)').matches) flags |= 1 << 2;
    if (window.matchMedia('(prefers-contrast: more)').matches) flags |= 1 << 3;
    if (window.matchMedia('(inverted-colors: inverted)').matches) flags |= 1 << 4;

    inboundPayloadLen = writeMediaPrefsPayload(inboundView, TAG_MEDIA_PREFS, flags);
    inboundBinaryHandler(inboundPayloadLen);
}

function subscribeMediaPreferences() {
    if (typeof window === 'undefined' || typeof window.matchMedia !== 'function') return;
    const queries = [
        '(prefers-color-scheme: dark)',
        '(prefers-reduced-motion: reduce)',
        '(prefers-reduced-transparency: reduce)',
        '(prefers-contrast: more)',
        '(inverted-colors: inverted)',
    ];
    for (const q of queries) {
        const mq = window.matchMedia(q);
        const fn = () => pushMediaPreferences();
        try {
            mq.addEventListener('change', fn);
            mediaCleanups.push(() => mq.removeEventListener('change', fn));
        } catch {}
    }
    const coarseMq = window.matchMedia('(pointer: coarse)');
    const coarseFn = () => pushViewportSnapshot();
    try {
        coarseMq.addEventListener('change', coarseFn);
        mediaCleanups.push(() => coarseMq.removeEventListener('change', coarseFn));
    } catch {}
}

function updateNodeEventMaskRefCounts(domId, nextMask) {
    const prevMask = nodeEventMasks.get(domId) || 0;
    if (prevMask === nextMask) return;
    if (nextMask === 0) nodeEventMasks.delete(domId);
    else nodeEventMasks.set(domId, nextMask);

    const hadWheel = (prevMask & EV_WHEEL) !== 0;
    const hasWheel = (nextMask & EV_WHEEL) !== 0;
    if (hadWheel !== hasWheel) {
        wheelListenerCount = Math.max(0, wheelListenerCount + (hasWheel ? 1 : -1));
        syncConditionalRootListeners();
    }

    const hadMove = (prevMask & EV_POINTER_MOVE) !== 0;
    const hasMove = (nextMask & EV_POINTER_MOVE) !== 0;
    if (hadMove !== hasMove) {
        pointerMoveListenerCount = Math.max(0, pointerMoveListenerCount + (hasMove ? 1 : -1));
        syncConditionalRootListeners();
    }
}

function syncConditionalRootListeners() {
    if (!rootEl) return;
    if (wheelListenerCount > 0 && !wheelAttached) {
        rootEl.addEventListener('wheel', onDelegatedWheel, { passive: false });
        wheelAttached = true;
    } else if (wheelListenerCount === 0 && wheelAttached) {
        rootEl.removeEventListener('wheel', onDelegatedWheel);
        wheelAttached = false;
    }

    if (pointerMoveListenerCount > 0 && !pointerMoveAttached) {
        rootEl.addEventListener('pointermove', onDelegatedPointerMove, { passive: true });
        pointerMoveAttached = true;
    } else if (pointerMoveListenerCount === 0 && pointerMoveAttached) {
        rootEl.removeEventListener('pointermove', onDelegatedPointerMove);
        pointerMoveAttached = false;
    }
}

export function applyBinaryPatches(memoryView) {
    if (!rootEl || !memoryView || memoryView.byteLength < 4) {
        return;
    }
    const byteLen = memoryView.byteLength;
    let bytes;
    if (typeof memoryView.copyTo === 'function') {
        if (patchScratch.byteLength < byteLen) {
            let next = patchScratch.byteLength * 2;
            while (next < byteLen) next *= 2;
            patchScratch = new Uint8Array(next);
        }
        memoryView.copyTo(patchScratch);
        bytes = patchScratch.subarray(0, byteLen);
    } else {
        bytes = memoryView.slice ? memoryView.slice() : new Uint8Array(memoryView.buffer, memoryView.byteOffset, byteLen);
    }

    const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    const count = view.getUint32(0, true);
    let offset = 4;

    isApplyingPatches = true;
    try {
        for (let i = 0; i < count && offset + RECORD_HEADER_BYTES <= bytes.byteLength; i++) {
            const op = bytes[offset];
            const domId = view.getUint32(offset + 1, true);
            const parentId = view.getUint32(offset + 5, true);
            const kind = bytes[offset + 9];
            const componentId = view.getUint32(offset + 10, true);
            const stableKey = view.getUint32(offset + 14, true);
            const eventSlotId = view.getUint16(offset + 18, true);
            const flags = view.getUint16(offset + 20, true);
            const p1Len = view.getUint16(offset + 22, true);
            const p2Len = view.getUint16(offset + 24, true);
            const beforeDomId = view.getUint32(offset + 26, true);
            offset += RECORD_HEADER_BYTES;

            if (offset + p1Len + p2Len > bytes.byteLength) break;
            if (op === OP_SYNC_CANVAS) {
                const rawP1 = p1Len > 0 ? bytes.subarray(offset, offset + p1Len) : null;
                offset += p1Len + p2Len;
                const el = nodes.get(domId);
                if (el) syncHtmlCanvas2D(el, rawP1);
                continue;
            }
            const p1 = p1Len > 0 ? decoder.decode(bytes.subarray(offset, offset + p1Len)) : '';
            offset += p1Len;
            const p2 = p2Len > 0 ? decoder.decode(bytes.subarray(offset, offset + p2Len)) : '';
            offset += p2Len;

            applyPatch(op, domId, parentId, beforeDomId, kind, componentId, stableKey, eventSlotId, flags, p1, p2);
        }
    } finally {
        isApplyingPatches = false;
    }

    if (newlyMountedScrollEls.size > 0 || newlyMountedMeasureEls.size > 0) {
        requestAnimationFrame(() => {
            for (const el of newlyMountedScrollEls) {
                if (el.isConnected) pushScrollMetrics(el);
            }
            newlyMountedScrollEls.clear();
            for (const el of newlyMountedMeasureEls) {
                if (el.isConnected) pushLayoutMeasure(el);
            }
            newlyMountedMeasureEls.clear();
        });
    }
}

function insertOrdered(parent, el, beforeDomId) {
    const refNode = beforeDomId !== 0 ? nodes.get(beforeDomId) : null;
    if (refNode && refNode.parentNode === parent) {
        parent.insertBefore(el, refNode);
    } else {
        parent.appendChild(el);
    }
}

function applyEnvironmentPrefs(flags, themeText) {
    if (!rootEl) return;
    rootEl.dataset.raviaTheme = (flags & 1) !== 0 || themeText === 'dark' ? 'dark' : 'light';
    setOrDeleteDatasetFlag(rootEl, 'raviaReducedMotion', (flags & 2) !== 0);
    setOrDeleteDatasetFlag(rootEl, 'raviaReducedTransparency', (flags & 4) !== 0);
    setOrDeleteDatasetFlag(rootEl, 'raviaHighContrast', (flags & 8) !== 0);
    setOrDeleteDatasetFlag(rootEl, 'raviaInvertColors', (flags & 16) !== 0);
}

function setOrDeleteDatasetFlag(el, key, enabled) {
    if (enabled) el.dataset[key] = '1';
    else delete el.dataset[key];
}

function applyPatch(op, domId, parentId, beforeDomId, kind, componentId, stableKey, eventSlotId, flags, p1, p2) {
    switch (op) {
        case OP_SET_THEME:
            if (rootEl) rootEl.dataset.raviaTheme = p1 === 'light' ? 'light' : 'dark';
            return;

        case OP_SET_ENVIRONMENT_PREFS:
            applyEnvironmentPrefs(flags, p1);
            return;

        case OP_CREATE: {
            const el = createDomElement(kind, flags);
            el.dataset.raviaComp = String(componentId);
            el.dataset.raviaKey = String(stableKey);
            el.dataset.raviaSlot = String(eventSlotId);
            if (p1) el.className = p1;
            if (p2) el.style.cssText = p2;
            const parent = parentId === 0 ? rootEl : nodes.get(parentId);
            if (parent) {
                insertOrdered(parent, el, beforeDomId);
            }
            if (kind === KIND_SCROLL_VIEW) {
                newlyMountedScrollEls.add(el);
            }
            nodes.set(domId, el);
            return;
        }

        case OP_REMOVE: {
            const el = nodes.get(domId);
            if (el) {
                updateNodeEventMaskRefCounts(domId, 0);
                topLayer.cleanupRemovedOverlay(el);
                pendingScrollElements.delete(el);
                newlyMountedScrollEls.delete(el);
                newlyMountedMeasureEls.delete(el);
                if (capturedPointerEl === el) capturedPointerEl = null;
                mapRegistry.remove(domId);
                cleanupHtmlCanvas2D(el);
                el.remove();
                nodes.delete(domId);
            }
            return;
        }

        case OP_MOVE: {
            const el = nodes.get(domId);
            const parent = parentId === 0 ? rootEl : nodes.get(parentId);
            if (el && parent) insertOrdered(parent, el, beforeDomId);
            return;
        }

        case OP_SET_EVENT_SLOT: {
            const el = nodes.get(domId);
            if (el) el.dataset.raviaSlot = String(eventSlotId);
            return;
        }

        case OP_SET_TEXT: {
            const el = nodes.get(domId);
            if (el) el.textContent = p1;
            return;
        }

        case OP_SET_CLASS: {
            const el = nodes.get(domId);
            if (el) {
                el.className = p1;
                syncIconMaskStyle(el);
            }
            return;
        }

        case OP_SET_STYLE: {
            const el = nodes.get(domId);
            if (el) {
                el.style.cssText = p1;
                syncIconMaskStyle(el);
                if (el.dataset.raviaAnchorFallback === '1') {
                    topLayer.repositionFallback(el);
                }
            }
            return;
        }

        case OP_SET_ATTR: {
            const el = nodes.get(domId);
            if (el && p1) {
                el.setAttribute(p1, p2);
                if (p1 === 'data-ravia-icon-src') syncIconMaskStyle(el);
                else if (p1 === 'data-ravia-ev') updateNodeEventMaskRefCounts(domId, Number(p2) || 0);
                else if (p1 === 'data-ravia-scroll' && p2 === '1') newlyMountedScrollEls.add(el);
                else if (p1 === 'data-ravia-measure' && p2 === '1') newlyMountedMeasureEls.add(el);
            }
            return;
        }

        case OP_REMOVE_ATTR: {
            const el = nodes.get(domId);
            if (el && p1) {
                el.removeAttribute(p1);
                if (p1 === 'data-ravia-icon-src') syncIconMaskStyle(el);
                else if (p1 === 'data-ravia-ev') updateNodeEventMaskRefCounts(domId, 0);
            }
            return;
        }

        case OP_SET_INPUT_VALUE: {
            const el = nodes.get(domId);
            if (el && el.value !== p1) el.value = p1;
            return;
        }

        case OP_SYNC_VIDEO: {
            const el = nodes.get(domId);
            if (el && el.tagName === 'VIDEO') {
                if (p1 && el.getAttribute('src') !== p1) el.setAttribute('src', p1);
                el.controls = (flags & 0x04) !== 0;
                el.autoplay = (flags & 0x08) !== 0;
                el.muted = (flags & 0x10) !== 0;
                el.loop = (flags & 0x20) !== 0;
            }
            return;
        }

        case OP_SYNC_MAP: {
            const el = nodes.get(domId);
            if (el) mapRegistry.sync(domId, el, p1);
            return;
        }

        case OP_SYNC_OVERLAY: {
            const el = nodes.get(domId);
            if (el) topLayer.syncOverlay(el, kind, flags, p1, p2);
            return;
        }

        case OP_SET_SCROLL_OFFSET: {
            const el = nodes.get(domId);
            if (el && p1) {
                const sep = p1.indexOf('|');
                if (sep > 0) {
                    const sx = parseFloat(p1.slice(0, sep)) || 0;
                    const sy = parseFloat(p1.slice(sep + 1)) || 0;
                    suppressScrollUntilFrame.add(el);
                    el.scrollLeft = sx;
                    el.scrollTop = sy;
                    requestAnimationFrame(() => suppressScrollUntilFrame.delete(el));
                }
            }
            return;
        }
    }
}

function createDomElement(kind, flags) {
    switch (kind) {
        case KIND_TEXT:
        case KIND_ICON:
            return document.createElement('span');
        case KIND_LINE_BREAK:
            return document.createElement('br');
        case KIND_BUTTON: {
            const btn = document.createElement('button');
            btn.type = 'button';
            return btn;
        }
        case KIND_TEXT_INPUT: {
            const inp = document.createElement('input');
            inp.type = (flags & 0x01) !== 0 ? 'password' : 'text';
            if ((flags & 0x02) !== 0) inp.readOnly = true;
            return inp;
        }
        case KIND_TEXT_AREA: {
            const ta = document.createElement('textarea');
            if ((flags & 0x02) !== 0) ta.readOnly = true;
            return ta;
        }
        case KIND_POPOVER: {
            const pop = document.createElement('div');
            pop.setAttribute('popover', (flags & FLAG_OVERLAY_DISMISS_OUTSIDE) !== 0 ? 'auto' : 'manual');
            return pop;
        }
        case KIND_TOOLTIP: {
            const tip = document.createElement('div');
            tip.setAttribute('role', 'tooltip');
            return tip;
        }
        case KIND_DIALOG:
        case KIND_BOTTOM_SHEET:
            return document.createElement('dialog');
        case KIND_IMAGE:
            return document.createElement('img');
        case KIND_VIDEO: {
            const v = document.createElement('video');
            v.playsInline = true;
            return v;
        }
        case KIND_MAP_VIEW: {
            const m = document.createElement('div');
            m.dataset.raviaMap = '1';
            return m;
        }
        case KIND_CANVAS:
        case KIND_GPU_VIEWPORT:
            return document.createElement('canvas');
        case KIND_RICH_TEXT:
            return document.createElement('p');
        case KIND_ANCHOR: {
            const a = document.createElement('a');
            if ((flags & FLAG_ANCHOR_SPA_LINK) !== 0) a.dataset.raviaLink = '1';
            if ((flags & FLAG_ANCHOR_REPLACE) !== 0) a.dataset.raviaReplace = '1';
            if ((flags & FLAG_ANCHOR_ACTIVE) !== 0) a.setAttribute('aria-current', 'page');
            if ((flags & FLAG_ANCHOR_DISABLED) !== 0) {
                a.setAttribute('aria-disabled', 'true');
                a.setAttribute('tabindex', '-1');
            }
            return a;
        }
        default:
            return document.createElement('div');
    }
}

function toRootCoords(clientX, clientY) {
    if (!rootEl || typeof rootEl.getBoundingClientRect !== 'function') {
        return { x: clientX || 0, y: clientY || 0 };
    }
    const r = rootEl.getBoundingClientRect();
    return { x: (clientX || 0) - r.left, y: (clientY || 0) - r.top };
}

function emitDelegatedEvent(el, kind, value) {
    if (!eventHandler || !el || !el.dataset) return;
    const meta = `${el.dataset.raviaComp || '0'}|${el.dataset.raviaKey || '0'}|${el.dataset.raviaSlot || '0'}|${kind}`;
    eventHandler(meta, value || '');
}

function dispatchRichEvent(el, kind, keyCode, modifiers, px, py, sdx, sdy, dx, dy, isRepeat) {
    if (!inboundBinaryHandler || !el || !el.dataset) return false;
    inboundPayloadLen = writeRichEventPayload(inboundView, TAG_RICH_EVENT, el, kind, keyCode, modifiers, px, py, sdx, sdy, dx, dy, isRepeat);
    return !!inboundBinaryHandler(inboundPayloadLen);
}

function dispatchDragInbound(dragKind, el, e, rect) {
    if (!inboundBinaryHandler || !el || !el.dataset) return false;
    const rootRect = rootEl && typeof rootEl.getBoundingClientRect === 'function' ? rootEl.getBoundingClientRect() : null;
    inboundPayloadLen = writeDragPayload(inboundView, TAG_DRAG_EVENT, dragKind, el, e, rect, rootRect);
    return !!inboundBinaryHandler(inboundPayloadLen);
}

function pushScrollMetrics(el) {
    if (!inboundBinaryHandler || !el || !el.dataset) return;
    inboundPayloadLen = writeScrollSyncPayload(inboundView, TAG_SCROLL_SYNC, el);
    inboundBinaryHandler(inboundPayloadLen);
}

function measureVisibleScrollContainers() {
    if (!rootEl) return;
    const list = rootEl.querySelectorAll('[data-ravia-scroll="1"]');
    for (let i = 0; i < list.length; i++) {
        pushScrollMetrics(list[i]);
    }
}

function pushLayoutMeasure(el) {
    if (!inboundBinaryHandler || !el || !el.dataset || typeof el.getBoundingClientRect !== 'function') return;
    const rootRect = rootEl && typeof rootEl.getBoundingClientRect === 'function' ? rootEl.getBoundingClientRect() : null;
    inboundPayloadLen = writeLayoutMeasurePayload(inboundView, TAG_LAYOUT_MEASURE, el, rootRect);
    inboundBinaryHandler(inboundPayloadLen);
}

function measureVisibleLayoutTargets() {
    if (!rootEl) return;
    const list = rootEl.querySelectorAll('[data-ravia-measure="1"]');
    for (let i = 0; i < list.length; i++) {
        pushLayoutMeasure(list[i]);
    }
}

function onDelegatedScrollCapture(e) {
    const el = e.target;
    if (!el || !el.getAttribute || el.getAttribute('data-ravia-scroll') !== '1') return;
    if (suppressScrollUntilFrame.has(el)) return;
    pendingScrollElements.add(el);
    topLayer.scheduleRepositionOpenFallbacks();
    if (!scrollRafScheduled) {
        scrollRafScheduled = true;
        requestAnimationFrame(() => {
            scrollRafScheduled = false;
            for (const target of pendingScrollElements) {
                if (target.isConnected) pushScrollMetrics(target);
            }
            pendingScrollElements.clear();
            if (rafScheduled && frameHandler) {
                rafScheduled = false;
                frameHandler();
            }
        });
    }
}

function onDelegatedClick(e) {
    const targetEl = e.target instanceof Element
        ? e.target
        : (e.target && e.target.parentElement ? e.target.parentElement : null);

    if (targetEl && rootEl) {
        const anchor = targetEl.closest('a[href]');
        if (anchor && rootEl.contains(anchor) && anchor.dataset.raviaLink === '1') {
            const nestedInteractive = targetEl.closest('button, input, textarea, select');
            if (!nestedInteractive || !anchor.contains(nestedInteractive)) {
                if (anchor.getAttribute('aria-disabled') === 'true') {
                    e.preventDefault();
                    return;
                }
                if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey || anchor.hasAttribute('download')) {
                    return;
                }
                const targetAttr = (anchor.getAttribute('target') || '').toLowerCase();
                if (targetAttr && targetAttr !== '_self') return;
                let resolved;
                try { resolved = new URL(anchor.getAttribute('href'), window.location.href); } catch { return; }
                if (resolved.origin !== window.location.origin) return;

                e.preventDefault();
                const replaceBit = anchor.dataset.raviaReplace === '1' ? '1' : '0';
                const targetPath = `${resolved.pathname}${resolved.search}${resolved.hash}`;
                emitDelegatedEvent(anchor, EVENT_SPA_LINK_CLICK, `${targetPath}|${replaceBit}`);
                return;
            }
        }
    }

    const el = findRaviaTarget(rootEl, targetEl || e.target, EV_CLICK, true);
    if (el) {
        if (inboundBinaryHandler) {
            const pt = toRootCoords(e.clientX, e.clientY);
            dispatchRichEvent(el, 1, 0, extractKeyModifiers(e), pt.x, pt.y, 0, 0, 0, 0, false);
        } else {
            emitDelegatedEvent(el, 1, '');
        }
    }
}

function isDirectFormControl(target) {
    return target instanceof Element &&
        (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA' || target.tagName === 'SELECT') &&
        !!(target.dataset && target.dataset.raviaSlot && target.dataset.raviaSlot !== '0');
}

function onDelegatedInput(e) {
    if (isDirectFormControl(e.target)) emitDelegatedEvent(e.target, 10, e.target.value || '');
}

function onDelegatedChange(e) {
    if (isDirectFormControl(e.target)) emitDelegatedEvent(e.target, 11, e.target.value || '');
}

function onDelegatedKeyDown(e) {
    if (topLayer.handleTrapKeyDown(e)) return;
    const roleEl = findRaviaTarget(rootEl, e.target, EV_CLICK | EV_KEY_DOWN, true);
    if (roleEl && shouldActivateAriaRoleOnKeyDown(roleEl, e)) {
        dispatchRichEvent(roleEl, 1, mapDomKeyCode(e), extractKeyModifiers(e), 0, 0, 0, 0, 0, 0, false);
        return;
    }
    if (isDirectFormControl(e.target) && e.target.tagName === 'INPUT' && e.key === 'Enter') {
        emitDelegatedEvent(e.target, 12, e.target.value || '');
    }
    const el = findRaviaTarget(rootEl, e.target, EV_KEY_DOWN, true);
    if (!el) return;
    if (!isDirectFormControl(e.target) && tryForwardCustomTextKey(el, e, emitDelegatedEvent)) return;
    const kc = mapDomKeyCode(e);
    if (kc !== 0 || el.hasAttribute('data-ravia-ev')) {
        dispatchRichEvent(el, 8, kc, extractKeyModifiers(e), 0, 0, 0, 0, 0, 0, !!e.repeat);
    }
}

function onDelegatedKeyUp(e) {
    const el = findRaviaTarget(rootEl, e.target, EV_KEY_UP, true);
    if (!el) return;
    const kc = mapDomKeyCode(e);
    if (kc !== 0) {
        dispatchRichEvent(el, 25, kc, extractKeyModifiers(e), 0, 0, 0, 0, 0, 0, false);
    }
}

function onDelegatedWheel(e) {
    const el = findRaviaTarget(rootEl, e.target, EV_WHEEL, false);
    if (!el) return;
    const pt = toRootCoords(e.clientX, e.clientY);
    if (dispatchRichEvent(el, 41, 0, extractKeyModifiers(e), pt.x, pt.y, e.deltaX, e.deltaY, 0, 0, false) &&
        !hasScrollableDescendantForWheel(el, e.target, e.deltaX, e.deltaY)) {
        e.preventDefault();
    }
}

function onDelegatedContextMenu(e) {
    const el = findRaviaTarget(rootEl, e.target, EV_CONTEXT_MENU, false);
    if (!el) return;
    const pt = toRootCoords(e.clientX, e.clientY);
    if (dispatchRichEvent(el, 24, 0, extractKeyModifiers(e), pt.x, pt.y, 0, 0, 0, 0, false)) {
        e.preventDefault();
    }
}

function onDelegatedPointerDown(e) {
    const el = findRaviaTarget(rootEl, e.target, EV_POINTER_DOWN, true);
    if (!el) return;
    const mask = Number(el.getAttribute('data-ravia-ev')) || 0;
    preserveFocusOnNonFocusableButton(el, mask, e);
    if ((mask & EV_POINTER_MOVE) !== 0) {
        capturedPointerEl = el;
        if (typeof el.setPointerCapture === 'function') {
            try { el.setPointerCapture(e.pointerId); } catch {}
        }
    }
    const pt = toRootCoords(e.clientX, e.clientY);
    dispatchRichEvent(el, 4, 0, extractKeyModifiers(e), pt.x, pt.y, 0, 0, 0, 0, false);
}

function onDelegatedPointerMove(e) {
    const el = (capturedPointerEl && capturedPointerEl.isConnected)
        ? capturedPointerEl
        : findRaviaTarget(rootEl, e.target, EV_POINTER_MOVE, false);
    if (!el) return;
    const pt = toRootCoords(e.clientX, e.clientY);
    dispatchRichEvent(el, 16, 0, extractKeyModifiers(e), pt.x, pt.y, 0, 0, e.movementX || 0, e.movementY || 0, false);
}

function onDelegatedPointerUp(e) {
    const el = (capturedPointerEl && capturedPointerEl.isConnected)
        ? capturedPointerEl
        : findRaviaTarget(rootEl, e.target, EV_POINTER_UP, true);
    capturedPointerEl = null;
    if (!el) return;
    const pt = toRootCoords(e.clientX, e.clientY);
    dispatchRichEvent(el, 5, 0, extractKeyModifiers(e), pt.x, pt.y, 0, 0, 0, 0, false);
}

function onDelegatedPointerCancel(e) {
    const el = (capturedPointerEl && capturedPointerEl.isConnected)
        ? capturedPointerEl
        : findRaviaTarget(rootEl, e.target, EV_POINTER_CANCEL, true);
    capturedPointerEl = null;
    if (!el) return;
    const pt = toRootCoords(e.clientX, e.clientY);
    dispatchRichEvent(el, 23, 0, extractKeyModifiers(e), pt.x, pt.y, 0, 0, 0, 0, false);
}

function onDelegatedFocusIn(e) {
    const el = findRaviaTarget(rootEl, e.target, EV_FOCUS, true);
    if (el) dispatchRichEvent(el, 6, 0, 0, 0, 0, 0, 0, 0, 0, false);
}

function onDelegatedFocusOut(e) {
    const el = findRaviaTarget(rootEl, e.target, EV_BLUR, true);
    if (el) dispatchRichEvent(el, 7, 0, 0, 0, 0, 0, 0, 0, 0, false);
}
