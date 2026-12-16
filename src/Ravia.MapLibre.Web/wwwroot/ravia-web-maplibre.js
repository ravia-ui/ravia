// Ravia.MapLibre.Web — Lazy ESM maplibre-gl bridge implementing Ravia.MapLibre IMapLibreEngine (M5c.3 parity),
// ResizeObserver viewport metrics, transformRequest hooks, and zero-GC MemoryView camera/pointer snapshots.

import { createOverlayManager } from './ravia-web-maplibre-overlays.js';

const DEFAULT_MAPLIBRE_CDN_JS = 'https://cdn.jsdelivr.net/npm/maplibre-gl@5.2.0/dist/maplibre-gl.mjs';
const DEFAULT_MAPLIBRE_CDN_CSS = 'https://cdn.jsdelivr.net/npm/maplibre-gl@5.2.0/dist/maplibre-gl.css';

// Lifecycle event codes matching WebMapLibreLifecycleEvents
const LIFE_STYLE_LOADED = 0;
const LIFE_STYLE_FAILED = 1;
const LIFE_MAP_IDLE = 2;
const LIFE_ERROR = 3;
const LIFE_MAP_LOADED = 4;
const LIFE_CAMERA_WILL_CHANGE = 5;
const LIFE_CAMERA_DID_CHANGE = 6;
const LIFE_STYLE_IMAGE_MISSING = 7;
const LIFE_SOURCE_DATA = 8;

// Camera / pointer / resize event codes matching WebMapLibreRealtimeEvents
const RT_CAMERA_UPDATE = 1;
const RT_RESIZE = 2;
const RT_CLICK = 3;
const RT_DBLCLICK = 4;
const RT_CONTEXTMENU = 5;
const RT_MOUSEMOVE = 6;
const RT_MOUSEENTER = 7;
const RT_MOUSELEAVE = 8;
const RT_DRAGSTART = 9;
const RT_DRAG = 10;
const RT_DRAGEND = 11;

const maps = new Map();
const cameraScratch = new Float64Array(10);
const pointerScratch = new Float64Array(6);
const viewportScratch = new Float64Array(3);

let onLifecycle = null;
let onRealtime = null;
let mapLibrePromise = null;
let cssInjected = false;
let pageHideAttached = false;

export function registerCallbacks(lifecycleCb, realtimeCb) {
    onLifecycle = lifecycleCb || null;
    onRealtime = realtimeCb || null;
}

function ensurePageHideCleanup() {
    if (pageHideAttached || typeof window === 'undefined') return;
    pageHideAttached = true;
    window.addEventListener('pagehide', () => {
        for (const id of Array.from(maps.keys())) {
            destroyMap(id);
        }
    });
}

function ensureCssLoaded(cssUrl) {
    if (cssInjected || !cssUrl || typeof document === 'undefined' || !document.head) return;
    cssInjected = true;
    const link = document.createElement('link');
    link.rel = 'stylesheet';
    link.href = cssUrl;
    document.head.appendChild(link);
}

async function resolveMapLibre(moduleUrl, cssUrl, allowCdnFallback) {
    if (globalThis.maplibregl && typeof globalThis.maplibregl.Map === 'function') {
        return globalThis.maplibregl;
    }
    const resolvedJs = (moduleUrl && moduleUrl.length > 0)
        ? moduleUrl
        : (allowCdnFallback ? DEFAULT_MAPLIBRE_CDN_JS : null);
    const resolvedCss = (cssUrl && cssUrl.length > 0)
        ? cssUrl
        : (allowCdnFallback ? DEFAULT_MAPLIBRE_CDN_CSS : null);
    if (resolvedCss) ensureCssLoaded(resolvedCss);
    if (!resolvedJs) return null;

    if (!mapLibrePromise) {
        mapLibrePromise = import(resolvedJs)
            .then((mod) => mod?.default || mod || globalThis.maplibregl || null)
            .catch(() => {
                mapLibrePromise = null;
                return null;
            });
    }
    return mapLibrePromise;
}

function findMapContainer(cid, skey, sessionToken) {
    if (typeof document === 'undefined') return null;
    const selector = `div[data-ravia-map="1"][data-ravia-comp="${cid}"][data-ravia-key="${skey}"]`;
    const list = document.querySelectorAll(selector);
    for (let i = 0; i < list.length; i++) {
        const el = list[i];
        if (!el._raviaBoundSession || el._raviaBoundSession === sessionToken) {
            return el;
        }
    }
    return null;
}

function mapResourceTypeToInt(rt) {
    switch (rt) {
        case 'Style': return 1;
        case 'Source': return 2;
        case 'Tile': return 3;
        case 'Glyphs': return 4;
        case 'SpriteImage': return 5;
        case 'SpriteJSON': return 6;
        case 'Image': return 7;
        default: return 0;
    }
}

function matchGlob(pattern, value) {
    if (!pattern) return false;
    let re = '^';
    for (let i = 0; i < pattern.length; i++) {
        const c = pattern[i];
        if (c === '*' && pattern[i + 1] === '*') {
            re += '.*';
            i++;
        } else if (c === '*') {
            re += '[^/]*';
        } else if (c === '?') {
            re += '[^/]';
        } else if ('\\.^$+{}[]()|'.includes(c)) {
            re += `\\${c}`;
        } else {
            re += c;
        }
    }
    re += '$';
    try {
        return new RegExp(re).test(value);
    } catch {
        return false;
    }
}

function runTransformRequest(entry, url, resourceType) {
    const kind = mapResourceTypeToInt(resourceType);
    const kindBit = 1 << kind;
    let nextUrl = url;
    let headers = null;

    if (entry.queryRules && entry.queryRules.length > 0) {
        for (const r of entry.queryRules) {
            if (r.kinds !== 0 && (r.kinds & kindBit) === 0) continue;
            const matched = r.exact ? (nextUrl === r.pattern) : matchGlob(r.pattern, nextUrl);
            if (!matched) continue;
            const sep = nextUrl.includes('?') ? '&' : '?';
            const qs = (r.params || []).map((p) => `${encodeURIComponent(p.name)}=${encodeURIComponent(p.value)}`).join('&');
            if (qs) nextUrl = `${nextUrl}${sep}${qs}`;
            break;
        }
    }

    if (entry.headerRules && entry.headerRules.length > 0) {
        for (const r of entry.headerRules) {
            if (r.kinds !== 0 && (r.kinds & kindBit) === 0) continue;
            const matched = r.exact ? (nextUrl === r.pattern) : matchGlob(r.pattern, nextUrl);
            if (!matched) continue;
            headers = {};
            for (const h of r.headers || []) headers[h.name] = h.value;
            break;
        }
    }

    if (entry.dynamicTransform) {
        try {
            const raw = entry.dynamicTransform(nextUrl, kind);
            if (raw && raw.length > 0) {
                const parsed = JSON.parse(raw);
                if (parsed.url) nextUrl = parsed.url;
                if (parsed.headers) headers = Object.assign(headers || {}, parsed.headers);
            }
        } catch {}
    }

    return headers ? { url: nextUrl, headers } : { url: nextUrl };
}

function captureCamera(entry) {
    const m = entry.map;
    if (!m) return;
    const c = m.getCenter();
    const pad = typeof m.getPadding === 'function' ? m.getPadding() : { top: 0, right: 0, bottom: 0, left: 0 };
    entry.camera = [
        c.lat,
        c.lng,
        m.getZoom(),
        m.getPitch(),
        m.getBearing(),
        entry.projectionKind,
        pad.top || 0,
        pad.right || 0,
        pad.bottom || 0,
        pad.left || 0,
    ];
}

function pushViewportSize(entry) {
    const el = entry.container;
    if (!el || !el.isConnected) return;
    const rect = el.getBoundingClientRect ? el.getBoundingClientRect() : null;
    const w = rect && rect.width > 0 ? rect.width : (el.clientWidth || 0);
    const h = rect && rect.height > 0 ? rect.height : (el.clientHeight || 0);
    const dpr = (typeof window !== 'undefined' && window.devicePixelRatio > 0) ? window.devicePixelRatio : 1;
    if (w <= 0 || h <= 0) return;
    entry.viewport[0] = w;
    entry.viewport[1] = h;
    entry.viewport[2] = dpr;
    if (entry.map && typeof entry.map.resize === 'function') {
        try { entry.map.resize(); } catch {}
    }
    entry.overlays.projectAll(entry.map, entry.container);
    if (onRealtime) onRealtime(entry.mapId | 0, RT_RESIZE, 0);
}

function emitPointer(entry, rtKind, e) {
    const pt = e?.point || { x: 0, y: 0 };
    const ll = e?.lngLat || { lat: 0, lng: 0 };
    const orig = e?.originalEvent;
    let mods = 0;
    if (orig?.shiftKey) mods |= 1;
    if (orig?.ctrlKey) mods |= 2;
    if (orig?.altKey) mods |= 4;
    if (orig?.metaKey) mods |= 8;
    entry.pointer = [ll.lat, ll.lng, pt.x, pt.y, orig?.buttons || 0, mods];
    if (onRealtime) onRealtime(entry.mapId | 0, rtKind, mods);
}

function renderFallbackHud(entry, reason) {
    const el = entry.container;
    if (!el || !el.isConnected) return;
    el.innerHTML = '';
    const hud = document.createElement('div');
    hud.className = 'ravia-map-fallback-hud';
    hud.textContent = reason || 'MapLibre GL JS unavailable (configure MapLibreModuleUrl or AllowDefaultCdnFallback)';
    el.appendChild(hud);
}

function wireMapEvents(entry, map) {
    map.on('style.load', () => {
        entry.styleLoaded = true;
        if (entry.projectionKind === 1 && typeof map.setProjection === 'function') {
            try { map.setProjection({ type: 'globe' }); } catch {}
        }
        captureCamera(entry);
        entry.overlays.projectAll(map, entry.container);
        if (onLifecycle) onLifecycle(entry.mapId | 0, LIFE_STYLE_LOADED, '');
    });
    map.on('load', () => {
        captureCamera(entry);
        entry.overlays.projectAll(map, entry.container);
        if (onLifecycle) onLifecycle(entry.mapId | 0, LIFE_MAP_LOADED, '');
    });
    map.on('idle', () => {
        captureCamera(entry);
        if (onLifecycle) onLifecycle(entry.mapId | 0, LIFE_MAP_IDLE, '');
    });
    map.on('error', (e) => {
        const msg = e?.error?.message || e?.message || 'MapLibre error';
        if (onLifecycle) onLifecycle(entry.mapId | 0, entry.styleLoaded ? LIFE_ERROR : LIFE_STYLE_FAILED, String(msg));
    });
    map.on('movestart', (e) => {
        captureCamera(entry);
        if (onLifecycle) onLifecycle(entry.mapId | 0, LIFE_CAMERA_WILL_CHANGE, e?.originalEvent ? '0' : '1');
    });
    map.on('move', () => {
        captureCamera(entry);
        entry.overlays.projectAll(map, entry.container);
        if (onRealtime) onRealtime(entry.mapId | 0, RT_CAMERA_UPDATE, 0);
    });
    map.on('moveend', () => {
        captureCamera(entry);
        entry.overlays.projectAll(map, entry.container);
        if (onRealtime) onRealtime(entry.mapId | 0, RT_CAMERA_UPDATE, 1);
        if (onLifecycle) onLifecycle(entry.mapId | 0, LIFE_CAMERA_DID_CHANGE, '');
    });
    map.on('styleimagemissing', (e) => {
        if (e?.id && onLifecycle) onLifecycle(entry.mapId | 0, LIFE_STYLE_IMAGE_MISSING, String(e.id));
    });
    map.on('sourcedata', (e) => {
        if (e?.sourceId && e?.isSourceLoaded && onLifecycle) {
            onLifecycle(entry.mapId | 0, LIFE_SOURCE_DATA, String(e.sourceId));
        }
    });
    map.on('click', (e) => emitPointer(entry, RT_CLICK, e));
    map.on('dblclick', (e) => emitPointer(entry, RT_DBLCLICK, e));
    map.on('contextmenu', (e) => emitPointer(entry, RT_CONTEXTMENU, e));
    map.on('mousemove', (e) => emitPointer(entry, RT_MOUSEMOVE, e));
    map.on('mouseover', (e) => emitPointer(entry, RT_MOUSEENTER, e));
    map.on('mouseout', (e) => emitPointer(entry, RT_MOUSELEAVE, e));
    map.on('dragstart', (e) => emitPointer(entry, RT_DRAGSTART, e));
    map.on('drag', (e) => emitPointer(entry, RT_DRAG, e));
    map.on('dragend', (e) => emitPointer(entry, RT_DRAGEND, e));
}

function mountMapIntoContainer(entry, el) {
    entry.container = el;
    el._raviaBoundSession = entry.sessionToken;

    if (typeof ResizeObserver === 'function') {
        entry.resizeObserver = new ResizeObserver(() => pushViewportSize(entry));
        entry.resizeObserver.observe(el);
    }
    pushViewportSize(entry);

    resolveMapLibre(entry.opts.moduleUrl, entry.opts.cssUrl, entry.opts.allowCdnFallback).then((ml) => {
        if (entry.disposed || !entry.container || !entry.container.isConnected) return;
        if (!ml || typeof ml.Map !== 'function') {
            renderFallbackHud(entry, 'MapLibre GL JS module not loaded');
            return;
        }
        entry.container.innerHTML = '';
        const styleSpec = entry.pendingStyleJson
            ? JSON.parse(entry.pendingStyleJson)
            : (entry.pendingStyleUrl || { version: 8, sources: {}, layers: [] });
        const map = new ml.Map({
            container: entry.container,
            style: styleSpec,
            center: [entry.camera[1], entry.camera[0]],
            zoom: entry.camera[2],
            pitch: entry.camera[3],
            bearing: entry.camera[4],
            padding: {
                top: entry.camera[6] || 0,
                right: entry.camera[7] || 0,
                bottom: entry.camera[8] || 0,
                left: entry.camera[9] || 0,
            },
            attributionControl: !!entry.opts.showAttributionControl,
            preserveDrawingBuffer: !!entry.opts.preserveDrawingBuffer,
            transformRequest: (url, rt) => runTransformRequest(entry, url, rt),
        });
        entry.map = map;
        wireMapEvents(entry, map);
        applyInteractionFlags(entry);
        if (entry.pendingBoundsJson) {
            const pending = entry.pendingBoundsJson;
            entry.pendingBoundsJson = null;
            applyBounds(map, pending);
        }
        pushViewportSize(entry);
    });
}

function resolveContainer(entry, attempt = 0) {
    if (entry.disposed) return;
    if (entry.container && entry.container.isConnected) return;
    const el = findMapContainer(entry.cid, entry.skey, entry.sessionToken);
    if (el) {
        mountMapIntoContainer(entry, el);
        return;
    }
    if (attempt === 0) {
        queueMicrotask(() => resolveContainer(entry, 1));
    } else if (attempt === 1 && typeof requestAnimationFrame === 'function') {
        requestAnimationFrame(() => resolveContainer(entry, 2));
    }
}

function applyInteractionFlags(entry) {
    const m = entry.map;
    if (!m || !entry.interaction) return;
    const toggle = (handler, enabled) => {
        if (!handler) return;
        if (enabled) handler.enable();
        else handler.disable();
    };
    const cfg = entry.interaction;
    toggle(m.dragPan, cfg.interactive && cfg.dragPan);
    toggle(m.scrollZoom, cfg.interactive && cfg.scrollZoom);
    toggle(m.dragRotate, cfg.interactive && cfg.dragRotate);
    toggle(m.doubleClickZoom, cfg.interactive && cfg.doubleClickZoom);
    toggle(m.touchZoomRotate, cfg.interactive && cfg.touchZoomRotate);
    toggle(m.keyboard, cfg.interactive && cfg.keyboard);
}

export function createMap(mapId, compId, surfaceKey, optionsJson) {
    ensurePageHideCleanup();
    const cid = compId >>> 0;
    const skey = surfaceKey >>> 0;
    let opts = {};
    try { opts = optionsJson ? JSON.parse(optionsJson) : {}; } catch {}

    const existing = maps.get(mapId);
    if (existing) {
        existing.cid = cid;
        existing.skey = skey;
        existing.sessionToken = `ravia-map-${mapId}-${cid}-${skey}`;
        resolveContainer(existing, 0);
        return;
    }

    const entry = {
        mapId,
        cid,
        skey,
        sessionToken: `ravia-map-${mapId}-${cid}-${skey}`,
        opts,
        container: null,
        map: null,
        resizeObserver: null,
        disposed: false,
        styleLoaded: false,
        projectionKind: opts.projection || 0,
        pendingStyleUrl: opts.styleUrl || null,
        pendingStyleJson: opts.styleJson || null,
        pendingBoundsJson: null,
        camera: [opts.lat || 0, opts.lon || 0, opts.zoom || 2, opts.pitch || 0, opts.bearing || 0, opts.projection || 0, 0, 0, 0, 0],
        pointer: [0, 0, 0, 0, 0, 0],
        viewport: [0, 0, 1],
        interaction: null,
        headerRules: [],
        queryRules: [],
        dynamicTransform: null,
        overlays: createOverlayManager(),
    };
    maps.set(mapId, entry);
    resolveContainer(entry, 0);
}

export function destroyMap(mapId) {
    const entry = maps.get(mapId);
    if (!entry) return;
    entry.disposed = true;
    maps.delete(mapId);
    if (entry.resizeObserver) {
        try { entry.resizeObserver.disconnect(); } catch {}
        entry.resizeObserver = null;
    }
    if (entry.map) {
        try { entry.map.remove(); } catch {}
        entry.map = null;
    }
    if (entry.container && entry.container._raviaBoundSession === entry.sessionToken) {
        delete entry.container._raviaBoundSession;
    }
    entry.container = null;
    entry.overlays.clear();
    entry.dynamicTransform = null;
}

export function readCameraSnapshot(mapId, destView) {
    const entry = maps.get(mapId);
    if (!entry || !destView) return false;
    cameraScratch.set(entry.camera);
    if (typeof destView.set === 'function') destView.set(cameraScratch, 0);
    else if (typeof destView.copyFrom === 'function') destView.copyFrom(cameraScratch);
    return true;
}

export function readPointerSnapshot(mapId, destView) {
    const entry = maps.get(mapId);
    if (!entry || !destView) return false;
    pointerScratch.set(entry.pointer);
    if (typeof destView.set === 'function') destView.set(pointerScratch, 0);
    else if (typeof destView.copyFrom === 'function') destView.copyFrom(pointerScratch);
    return true;
}

export function readViewportMetrics(mapId, destView) {
    const entry = maps.get(mapId);
    if (!entry || !destView) return false;
    viewportScratch.set(entry.viewport);
    if (typeof destView.set === 'function') destView.set(viewportScratch, 0);
    else if (typeof destView.copyFrom === 'function') destView.copyFrom(viewportScratch);
    return true;
}

export function setInteractionFlags(mapId, flagsBits) {
    const entry = maps.get(mapId);
    if (!entry) return;
    entry.interaction = {
        interactive: (flagsBits & 1) !== 0,
        dragPan: (flagsBits & 2) !== 0,
        scrollZoom: (flagsBits & 4) !== 0,
        dragRotate: (flagsBits & 8) !== 0,
        doubleClickZoom: (flagsBits & 16) !== 0,
        touchZoomRotate: (flagsBits & 32) !== 0,
        keyboard: (flagsBits & 64) !== 0,
    };
    applyInteractionFlags(entry);
}

export function setStyleUrl(mapId, styleUrl) {
    const entry = maps.get(mapId);
    if (!entry) return;
    entry.pendingStyleUrl = styleUrl;
    entry.pendingStyleJson = null;
    entry.styleLoaded = false;
    if (entry.map) entry.map.setStyle(styleUrl);
}

export function setStyleJson(mapId, styleJson) {
    const entry = maps.get(mapId);
    if (!entry) return;
    entry.pendingStyleJson = styleJson;
    entry.pendingStyleUrl = null;
    entry.styleLoaded = false;
    if (entry.map) entry.map.setStyle(JSON.parse(styleJson));
}

export function setProjection(mapId, projKind) {
    const entry = maps.get(mapId);
    if (!entry) return;
    entry.projectionKind = projKind;
    entry.camera[5] = projKind;
    if (entry.map && typeof entry.map.setProjection === 'function') {
        try { entry.map.setProjection({ type: projKind === 1 ? 'globe' : 'mercator' }); } catch {}
    }
}

export function moveCamera(mapId, mode, lat, lon, zoom, pitch, bearing, durationMs, hasPad, top, right, bottom, left) {
    const entry = maps.get(mapId);
    if (!entry) return;
    entry.camera[0] = lat;
    entry.camera[1] = lon;
    entry.camera[2] = zoom;
    entry.camera[3] = pitch;
    entry.camera[4] = bearing;
    if (hasPad) {
        entry.camera[6] = top;
        entry.camera[7] = right;
        entry.camera[8] = bottom;
        entry.camera[9] = left;
    }
    const m = entry.map;
    if (!m) return;
    const opts = { center: [lon, lat], zoom, pitch, bearing };
    if (hasPad) opts.padding = { top, right, bottom, left };
    if (mode === 0) m.jumpTo(opts);
    else if (mode === 1) m.easeTo({ ...opts, duration: durationMs });
    else m.flyTo({ ...opts, duration: durationMs });
}

export function setPadding(mapId, top, right, bottom, left, durationMs) {
    const entry = maps.get(mapId);
    if (!entry) return;
    entry.camera[6] = top;
    entry.camera[7] = right;
    entry.camera[8] = bottom;
    entry.camera[9] = left;
    if (entry.map) entry.map.easeTo({ padding: { top, right, bottom, left }, duration: durationMs });
}

export function fitBounds(mapId, south, west, north, east, top, right, bottom, left, maxZoom, bearing, pitch, durationMs) {
    const entry = maps.get(mapId);
    if (!entry || !entry.map) return;
    const opts = { padding: { top, right, bottom, left }, bearing, pitch, duration: durationMs };
    if (Number.isFinite(maxZoom) && maxZoom >= 0) opts.maxZoom = maxZoom;
    entry.map.fitBounds([[west, south], [east, north]], opts);
}

export function cancelAnimations(mapId) {
    const entry = maps.get(mapId);
    if (entry?.map && typeof entry.map.stop === 'function') entry.map.stop();
}

function applyBounds(m, boundsJson) {
    const b = JSON.parse(boundsJson);
    if (b.clearMaxBounds) m.setMaxBounds(null);
    else if (b.maxBounds) m.setMaxBounds([[b.maxBounds[1], b.maxBounds[0]], [b.maxBounds[3], b.maxBounds[2]]]);
    if (b.minZoom !== undefined) m.setMinZoom(b.minZoom);
    if (b.maxZoom !== undefined) m.setMaxZoom(b.maxZoom);
    if (b.minPitch !== undefined) m.setMinPitch(b.minPitch);
    if (b.maxPitch !== undefined) m.setMaxPitch(b.maxPitch);
}

export function setBounds(mapId, boundsJson) {
    const entry = maps.get(mapId);
    if (!entry || !boundsJson) return;
    if (!entry.map) {
        entry.pendingBoundsJson = boundsJson;
        return;
    }
    applyBounds(entry.map, boundsJson);
}

export function getBoundsJson(mapId) {
    const entry = maps.get(mapId);
    if (!entry?.map) return '';
    const b = entry.map.getBounds();
    return JSON.stringify([b.getSouth(), b.getWest(), b.getNorth(), b.getEast()]);
}

export function cameraForBoundsJson(mapId, south, west, north, east, top, right, bottom, left, maxZoom, bearing, pitch) {
    const entry = maps.get(mapId);
    if (!entry?.map || typeof entry.map.cameraForBounds !== 'function') return '';
    const opts = { padding: { top, right, bottom, left }, bearing, pitch };
    if (Number.isFinite(maxZoom) && maxZoom >= 0) opts.maxZoom = maxZoom;
    const res = entry.map.cameraForBounds([[west, south], [east, north]], opts);
    if (!res) return '';
    const c = res.center;
    const lat = Array.isArray(c) ? c[1] : c.lat;
    const lon = Array.isArray(c) ? c[0] : c.lng;
    return JSON.stringify([lat, lon, res.zoom ?? entry.camera[2], res.pitch ?? pitch, res.bearing ?? bearing]);
}

export function invokeStyleCommand(mapId, cmdName, payloadJson) {
    const entry = maps.get(mapId);
    const m = entry?.map;
    if (!m) return '';
    const p = payloadJson ? JSON.parse(payloadJson) : {};
    switch (cmdName) {
        case 'setGeoJson': {
            const existing = m.getSource(p.id);
            const data = p.url ? p.url : (p.geoJson ? JSON.parse(p.geoJson) : { type: 'FeatureCollection', features: [] });
            if (existing && typeof existing.setData === 'function') {
                existing.setData(data);
            } else {
                const srcDef = Object.assign({ type: 'geojson', data }, p.options || {});
                m.addSource(p.id, srcDef);
            }
            return 'ok';
        }
        case 'addVectorSource':
            m.addSource(p.id, JSON.parse(p.specJson));
            return 'ok';
        case 'addRasterDemSource':
            m.addSource(p.id, p.spec);
            return 'ok';
        case 'addLayer':
            m.addLayer(JSON.parse(p.layerJson), p.beforeLayerId || undefined);
            return 'ok';
        case 'removeLayer':
            if (m.getLayer(p.id)) m.removeLayer(p.id);
            return 'ok';
        case 'removeSource':
            if (m.getSource(p.id)) m.removeSource(p.id);
            return 'ok';
        case 'setLayerProperty': {
            const val = p.valueJson === null || p.valueJson === undefined ? undefined : JSON.parse(p.valueJson);
            if (p.prop === 'filter') m.setFilter(p.id, val ?? null);
            else if (p.prop === 'visibility' || p.prop.startsWith('text-') || p.prop.startsWith('icon-') || p.prop.startsWith('symbol-') || p.prop.startsWith('line-cap') || p.prop.startsWith('line-join')) {
                m.setLayoutProperty(p.id, p.prop, val);
            } else {
                m.setPaintProperty(p.id, p.prop, val);
            }
            return 'ok';
        }
        case 'getLayerProperty': {
            if (p.prop === 'filter') {
                const f = m.getFilter(p.id);
                return f === undefined ? '' : JSON.stringify(f);
            }
            let v = m.getPaintProperty(p.id, p.prop);
            if (v === undefined) v = m.getLayoutProperty(p.id, p.prop);
            return v === undefined ? '' : JSON.stringify(v);
        }
        case 'moveLayer':
            m.moveLayer(p.id, p.beforeLayerId || undefined);
            return 'ok';
        case 'listLayers': {
            const style = m.getStyle();
            const list = (style?.layers || []).map((l) => ({
                id: l.id,
                type: l.type || '',
                sourceId: l.source || '',
                sourceLayer: l['source-layer'] || '',
                minZoom: l.minzoom ?? 0,
                maxZoom: l.maxzoom ?? 24,
                visible: l.layout?.visibility !== 'none',
            }));
            return JSON.stringify(list);
        }
        case 'listSources': {
            const style = m.getStyle();
            const out = [];
            for (const [id, s] of Object.entries(style?.sources || {})) {
                out.push({ id, type: s.type || '', attribution: s.attribution || '', url: s.url || '' });
            }
            return JSON.stringify(out);
        }
        case 'setFeatureState':
            m.setFeatureState(p.target, JSON.parse(p.stateJson));
            return 'ok';
        case 'getFeatureState':
            return JSON.stringify(m.getFeatureState(p.target) || {});
        case 'removeFeatureState':
            m.removeFeatureState(p.target, p.stateKey || undefined);
            return 'ok';
        case 'queryRendered': {
            const geom = p.isBox ? [[p.minX, p.minY], [p.maxX, p.maxY]] : [p.x, p.y];
            const opts = {};
            if (p.layers) opts.layers = p.layers;
            if (p.filterJson) opts.filter = JSON.parse(p.filterJson);
            const feats = m.queryRenderedFeatures(geom, opts) || [];
            return JSON.stringify(feats.map((f) => ({
                layerId: f.layer?.id || '',
                sourceId: f.source || '',
                sourceLayer: f.sourceLayer || null,
                featureGeoJson: JSON.stringify({ type: 'Feature', id: f.id, geometry: f.geometry, properties: f.properties || {} }),
                propertiesJson: JSON.stringify(f.properties || {}),
            })));
        }
        case 'querySource': {
            const opts = {};
            if (p.sourceLayer) opts.sourceLayer = p.sourceLayer;
            if (p.filterJson) opts.filter = JSON.parse(p.filterJson);
            const feats = m.querySourceFeatures(p.sourceId, opts) || [];
            return JSON.stringify(feats.map((f) => ({
                sourceId: p.sourceId,
                sourceLayer: f.sourceLayer || null,
                featureGeoJson: JSON.stringify({ type: 'Feature', id: f.id, geometry: f.geometry, properties: f.properties || {} }),
                propertiesJson: JSON.stringify(f.properties || {}),
            })));
        }
        case 'removeImage':
            if (m.hasImage(p.id)) m.removeImage(p.id);
            return 'ok';
        case 'hasImage':
            return m.hasImage(p.id) ? '1' : '0';
        case 'addImageSourceUrl':
            m.addSource(p.id, { type: 'image', url: p.url, coordinates: p.coordinates });
            return 'ok';
        case 'setImageSourceUrl': {
            const src = m.getSource(p.id);
            if (src && typeof src.updateImage === 'function') src.updateImage({ url: p.url });
            return 'ok';
        }
        case 'setImageSourceCoords': {
            const src = m.getSource(p.id);
            if (src && typeof src.setCoordinates === 'function') src.setCoordinates(p.coordinates);
            return 'ok';
        }
        case 'setTerrain':
            m.setTerrain(p.terrain || null);
            return 'ok';
        case 'getTerrain': {
            const t = typeof m.getTerrain === 'function' ? m.getTerrain() : null;
            return t ? JSON.stringify(t) : '';
        }
        case 'setSky':
            if (typeof m.setSky === 'function') m.setSky(p.sky || undefined);
            return 'ok';
        case 'getSky': {
            const s = typeof m.getSky === 'function' ? m.getSky() : null;
            return s ? JSON.stringify(s) : '';
        }
        case 'setLight':
            if (typeof m.setLight === 'function') m.setLight(p.light || {});
            return 'ok';
        case 'getLight': {
            const l = typeof m.getLight === 'function' ? m.getLight() : null;
            return l ? JSON.stringify(l) : '';
        }
        default:
            return '';
    }
}

export async function queryClusterAsync(mapId, opKind, sourceId, clusterId, limit, offset) {
    const entry = maps.get(mapId);
    const src = entry?.map?.getSource(sourceId);
    if (!src) return '';
    if (opKind === 0 && typeof src.getClusterChildren === 'function') {
        const res = await src.getClusterChildren(clusterId);
        return JSON.stringify((res || []).map((f) => ({
            sourceId,
            sourceLayer: null,
            featureGeoJson: JSON.stringify(f),
            propertiesJson: JSON.stringify(f.properties || {}),
        })));
    }
    if (opKind === 1 && typeof src.getClusterLeaves === 'function') {
        const res = await src.getClusterLeaves(clusterId, limit, offset);
        return JSON.stringify((res || []).map((f) => ({
            sourceId,
            sourceLayer: null,
            featureGeoJson: JSON.stringify(f),
            propertiesJson: JSON.stringify(f.properties || {}),
        })));
    }
    if (opKind === 2 && typeof src.getClusterExpansionZoom === 'function') {
        const z = await src.getClusterExpansionZoom(clusterId);
        return String(Math.max(0, Math.round(z || 0)));
    }
    return '';
}

export function addSpriteImage(mapId, imageId, width, height, rgbaView, pixelRatio, sdf) {
    const entry = maps.get(mapId);
    if (!entry?.map || !rgbaView) return;
    const copy = new Uint8Array(width * height * 4);
    if (typeof rgbaView.copyTo === 'function') rgbaView.copyTo(copy);
    else copy.set(rgbaView);
    entry.map.addImage(imageId, { width, height, data: copy }, { pixelRatio: pixelRatio || 1, sdf: !!sdf });
}

export function setTransformRules(mapId, headerRulesJson, queryRulesJson) {
    const entry = maps.get(mapId);
    if (!entry) return;
    entry.headerRules = headerRulesJson ? JSON.parse(headerRulesJson) : [];
    entry.queryRules = queryRulesJson ? JSON.parse(queryRulesJson) : [];
}

export function setDynamicTransformCallback(mapId, cb) {
    const entry = maps.get(mapId);
    if (!entry) return;
    entry.dynamicTransform = cb || null;
}

export function syncOverlayAnchors(mapId, packedView, anchorCount) {
    const entry = maps.get(mapId);
    if (!entry || !packedView) return;
    const needed = Math.max(0, anchorCount * 7);
    const buf = new Float64Array(needed);
    if (needed > 0) {
        if (typeof packedView.copyTo === 'function') packedView.copyTo(buf);
        else buf.set(packedView.subarray(0, needed));
    }
    entry.overlays.updateAnchors(buf, anchorCount);
    entry.overlays.projectAll(entry.map, entry.container);
}
