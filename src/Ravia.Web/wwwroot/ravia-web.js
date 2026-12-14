// Ravia UI Phase-2 Semantic HTML Binary Patcher, Event Delegator, HTML5 <video>,
// CSS Anchor Positioning popover helper, and declarative MapLibre GL JS adapter.
// Zero JSON parsing in hot DOM patch path; consumes Span<byte> MemoryView directly.

const decoder = new TextDecoder('utf-8');
const nodes = new Map();
const maps = new Map();
let rootEl = null;
let eventHandler = null;
let frameHandler = null;
let rafScheduled = false;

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

const KIND_TEXT = 4;
const KIND_BUTTON = 5;
const KIND_TEXT_INPUT = 6;
const KIND_TEXT_AREA = 7;
const KIND_POPOVER = 9;
const KIND_TOOLTIP = 10;
const KIND_IMAGE = 11;
const KIND_ICON = 12;
const KIND_VIDEO = 13;
const KIND_MAP_VIEW = 14;
const KIND_CANVAS = 15;
const KIND_RICH_TEXT = 16;
const KIND_GPU_VIEWPORT = 17;
const KIND_ANCHOR = 19;

const EVENT_SPA_LINK_CLICK = 250;
const FLAG_ANCHOR_REPLACE = 0x0200;
const FLAG_ANCHOR_ACTIVE = 0x0400;
const FLAG_ANCHOR_DISABLED = 0x0800;
const FLAG_ANCHOR_SPA_LINK = 0x1000;

let generatedStyleEl = null;

export function setGeneratedCss(cssText) {
    if (typeof document === 'undefined' || !document.head) return;
    if (!generatedStyleEl || !generatedStyleEl.isConnected) {
        generatedStyleEl = document.getElementById('ravia-generated-css');
        if (!generatedStyleEl) {
            generatedStyleEl = document.createElement('style');
            generatedStyleEl.id = 'ravia-generated-css';
        }
    }
    // Always keep generated CSS after ravia-web.css at the end of <head>.
    if (document.head.lastElementChild !== generatedStyleEl) {
        document.head.appendChild(generatedStyleEl);
    }
    generatedStyleEl.textContent = cssText || '';
}

export function setEventCallback(cb) {
    eventHandler = cb;
}

export function setFrameCallback(cb) {
    frameHandler = cb;
}

export function requestDemandFrame() {
    if (rafScheduled || !frameHandler) return;
    rafScheduled = true;
    requestAnimationFrame(() => {
        rafScheduled = false;
        if (frameHandler) frameHandler();
    });
}

export function mountRoot(rootElementId) {
    rootEl = document.getElementById(rootElementId);
    if (!rootEl) {
        rootEl = document.createElement('div');
        rootEl.id = rootElementId;
        document.body.appendChild(rootEl);
    }
    rootEl.dataset.raviaTheme = rootEl.dataset.raviaTheme || 'dark';
    rootEl.innerHTML = '';
    nodes.clear();
    disposeMaps();

    rootEl.addEventListener('click', onDelegatedClick);
    rootEl.addEventListener('input', onDelegatedInput);
    rootEl.addEventListener('change', onDelegatedChange);
    rootEl.addEventListener('keydown', onDelegatedKeyDown);
}

export function disposeRoot() {
    if (rootEl) {
        rootEl.removeEventListener('click', onDelegatedClick);
        rootEl.removeEventListener('input', onDelegatedInput);
        rootEl.removeEventListener('change', onDelegatedChange);
        rootEl.removeEventListener('keydown', onDelegatedKeyDown);
        rootEl.innerHTML = '';
    }
    nodes.clear();
    disposeMaps();
    eventHandler = null;
    frameHandler = null;
    rafScheduled = false;
}

export function getViewportWidth() {
    return rootEl ? Math.max(1, rootEl.clientWidth || window.innerWidth) : window.innerWidth;
}

export function getViewportHeight() {
    return rootEl ? Math.max(1, rootEl.clientHeight || window.innerHeight) : window.innerHeight;
}

export function applyBinaryPatches(memoryView) {
    if (!rootEl || !memoryView || memoryView.byteLength < 4) {
        return;
    }
    const bytes = memoryView.slice ? memoryView.slice() : new Uint8Array(memoryView.buffer, memoryView.byteOffset, memoryView.byteLength);
    const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    const count = view.getUint32(0, true);
    let offset = 4;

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

        if (offset + p1Len + p2Len > bytes.byteLength) {
            break;
        }
        const p1 = p1Len > 0 ? decoder.decode(bytes.subarray(offset, offset + p1Len)) : '';
        offset += p1Len;
        const p2 = p2Len > 0 ? decoder.decode(bytes.subarray(offset, offset + p2Len)) : '';
        offset += p2Len;

        applyPatch(op, domId, parentId, beforeDomId, kind, componentId, stableKey, eventSlotId, flags, p1, p2);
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

function applyPatch(op, domId, parentId, beforeDomId, kind, componentId, stableKey, eventSlotId, flags, p1, p2) {
    switch (op) {
        case OP_SET_THEME:
            if (rootEl) rootEl.dataset.raviaTheme = p1 === 'light' ? 'light' : 'dark';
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
                if (kind === KIND_POPOVER && typeof el.showPopover === 'function') {
                    try { el.showPopover(); } catch {}
                }
            }
            nodes.set(domId, el);
            return;
        }

        case OP_REMOVE: {
            const el = nodes.get(domId);
            if (el) {
                if (typeof el.hidePopover === 'function') {
                    try { el.hidePopover(); } catch {}
                }
                const mapEntry = maps.get(domId);
                if (mapEntry) {
                    if (mapEntry.instance && mapEntry.instance.remove) mapEntry.instance.remove();
                    maps.delete(domId);
                }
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
            }
            return;
        }

        case OP_SET_ATTR: {
            const el = nodes.get(domId);
            if (el && p1) {
                el.setAttribute(p1, p2);
                if (p1 === 'data-ravia-icon-src') {
                    syncIconMaskStyle(el);
                }
            }
            return;
        }

        case OP_REMOVE_ATTR: {
            const el = nodes.get(domId);
            if (el && p1) {
                el.removeAttribute(p1);
                if (p1 === 'data-ravia-icon-src') {
                    syncIconMaskStyle(el);
                }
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
            if (el) syncDeclarativeMap(domId, el, p1);
            return;
        }
    }
}

function createDomElement(kind, flags) {
    switch (kind) {
        case KIND_TEXT:
        case KIND_ICON:
            return document.createElement('span');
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
            pop.setAttribute('popover', 'manual');
            return pop;
        }
        case KIND_TOOLTIP: {
            const tip = document.createElement('div');
            tip.setAttribute('role', 'tooltip');
            return tip;
        }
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

function isSafeIconUrl(url) {
    if (!url || typeof url !== 'string') return false;
    const trimmed = url.trim();
    if (!trimmed) return false;
    const lower = trimmed.toLowerCase();
    if (lower.startsWith('javascript:') || lower.startsWith('vbscript:')) return false;
    if (lower.startsWith('data:')) {
        let payload = null;
        if (lower.startsWith('data:image/svg+xml;utf8,')) {
            payload = trimmed.slice('data:image/svg+xml;utf8,'.length);
        } else if (lower.startsWith('data:image/svg+xml;base64,')) {
            payload = trimmed.slice('data:image/svg+xml;base64,'.length);
        } else if (lower.startsWith('data:image/svg+xml,')) {
            payload = trimmed.slice('data:image/svg+xml,'.length);
        } else {
            return false;
        }
        if (!payload || /[\u0000-\u001f"'\\);]/.test(payload)) return false;
        return true;
    }
    if (/[\u0000-\u001f"'\\);]/.test(trimmed)) return false;
    return true;
}

function syncIconMaskStyle(el) {
    if (!el || !el.getAttribute) return;
    const iconSrc = el.getAttribute('data-ravia-icon-src');
    const trimmed = typeof iconSrc === 'string' ? iconSrc.trim() : '';
    if (trimmed && isSafeIconUrl(trimmed)) {
        el.style.setProperty('--ravia-icon-url', `url("${trimmed}")`);
        el.classList.add('ravia-icon-mask');
    } else {
        el.style.removeProperty('--ravia-icon-url');
        el.classList.remove('ravia-icon-mask');
    }
}

function syncDeclarativeMap(domId, container, payloadJson) {
    if (!payloadJson) return;
    let spec;
    try {
        spec = JSON.parse(payloadJson);
    } catch {
        return;
    }

    if (globalThis.maplibregl && typeof globalThis.maplibregl.Map === 'function') {
        let entry = maps.get(domId);
        if (!entry) {
            const instance = new globalThis.maplibregl.Map({
                container,
                style: spec.styleUrl || 'https://tiles.openfreemap.org/styles/liberty',
                center: [spec.lon || 0, spec.lat || 0],
                zoom: spec.zoom || 10,
                bearing: spec.bearing || 0,
                pitch: spec.pitch || 0,
            });
            entry = { instance, markers: [] };
            maps.set(domId, entry);
        } else {
            entry.instance.jumpTo({
                center: [spec.lon || 0, spec.lat || 0],
                zoom: spec.zoom || 10,
                bearing: spec.bearing || 0,
                pitch: spec.pitch || 0,
            });
        }
        for (const m of entry.markers) m.remove();
        entry.markers = [];
        for (const m of spec.markers || []) {
            const el = document.createElement('div');
            el.className = 'ravia-map-marker';
            el.textContent = m.label || '';
            const marker = new globalThis.maplibregl.Marker({ element: el })
                .setLngLat([m.lon, m.lat])
                .addTo(entry.instance);
            entry.markers.push(marker);
        }
        return;
    }

    container.dataset.mapSync = payloadJson;
    container.innerHTML = '';
    const hdr = document.createElement('div');
    hdr.className = 'ravia-map-fallback-hud';
    hdr.textContent = `MapLibre (${(spec.lat || 0).toFixed(4)}, ${(spec.lon || 0).toFixed(4)}) z=${(spec.zoom || 10).toFixed(1)}`;
    container.appendChild(hdr);
    for (const m of spec.markers || []) {
        const pin = document.createElement('span');
        pin.className = 'ravia-map-marker';
        pin.textContent = m.label || 'Marker';
        container.appendChild(pin);
    }
}

function disposeMaps() {
    for (const entry of maps.values()) {
        if (entry.instance && entry.instance.remove) entry.instance.remove();
    }
    maps.clear();
}

function findRaviaTarget(target) {
    let cur = target;
    while (cur && cur !== rootEl) {
        if (cur.dataset && cur.dataset.raviaSlot && cur.dataset.raviaSlot !== '0') {
            return cur;
        }
        cur = cur.parentElement;
    }
    return null;
}

function emitDelegatedEvent(el, kind, value) {
    if (!eventHandler || !el || !el.dataset) return;
    const meta = `${el.dataset.raviaComp || '0'}|${el.dataset.raviaKey || '0'}|${el.dataset.raviaSlot || '0'}|${kind}`;
    eventHandler(meta, value || '');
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
                if (targetAttr && targetAttr !== '_self') {
                    return;
                }

                let resolved;
                try {
                    resolved = new URL(anchor.getAttribute('href'), window.location.href);
                } catch {
                    return;
                }

                if (resolved.origin !== window.location.origin) {
                    return;
                }

                e.preventDefault();
                const replaceBit = anchor.dataset.raviaReplace === '1' ? '1' : '0';
                const targetPath = `${resolved.pathname}${resolved.search}${resolved.hash}`;
                emitDelegatedEvent(anchor, EVENT_SPA_LINK_CLICK, `${targetPath}|${replaceBit}`);
                return;
            }
        }
    }

    const el = findRaviaTarget(targetEl || e.target);
    if (el) emitDelegatedEvent(el, 1, '');
}

function onDelegatedInput(e) {
    const el = findRaviaTarget(e.target);
    if (el) emitDelegatedEvent(el, 10, el.value || '');
}

function onDelegatedChange(e) {
    const el = findRaviaTarget(e.target);
    if (el) emitDelegatedEvent(el, 11, el.value || '');
}

function onDelegatedKeyDown(e) {
    const el = findRaviaTarget(e.target);
    if (el && e.key === 'Enter') emitDelegatedEvent(el, 12, el.value || '');
}
