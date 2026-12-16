// Ravia.Video.Web — Lazy ESM HTML5 <video>, native Safari HLS + optional hls.js,
// Picture-in-Picture, MediaSession (shared ownership token), and 0-GC MemoryView telemetry.

const DEFAULT_HLS_CDN_URL = 'https://cdn.jsdelivr.net/npm/hls.js@1.5.17/dist/hls.mjs';

const STATE_IDLE = 0;
const STATE_LOADING = 1;
const STATE_READY = 2;
const STATE_PLAYING = 3;
const STATE_PAUSED = 4;
const STATE_ENDED = 5;
const STATE_ERROR = 6;

const EV_STATE = 1;
const EV_ENDED = 2;
const EV_ERROR = 3;
const EV_MEDIA_PLAY = 4;
const EV_MEDIA_PAUSE = 5;
const EV_MEDIA_SEEK_DELTA = 6;
const EV_MEDIA_SEEK_TO = 7;
const EV_PIP_CHANGED = 8;

const players = new Map();
const telemetryBuf = new Float64Array(6);

let onStateOrError = null;
let onTelemetryUpdated = null;
let hlsCtorPromise = null;
let pageHideAttached = false;
let nextSessionInstance = 1;

export function isNativeHlsSupported() {
    if (typeof document === 'undefined') return false;
    try {
        const probe = document.createElement('video');
        return !!(probe && typeof probe.canPlayType === 'function' &&
            probe.canPlayType('application/vnd.apple.mpegurl') !== '');
    } catch {
        return false;
    }
}

export function isPictureInPictureSupported() {
    return typeof document !== 'undefined' &&
        'pictureInPictureEnabled' in document &&
        !!document.pictureInPictureEnabled;
}

export function registerCallbacks(stateOrErrorCb, telemetryCb) {
    onStateOrError = stateOrErrorCb || null;
    onTelemetryUpdated = telemetryCb || null;
}

export function readTelemetry(compId, destView) {
    const cid = compId >>> 0;
    const entry = players.get(cid);
    if (!entry || !destView) return false;
    const v = entry.el;
    telemetryBuf[0] = entry.state;
    telemetryBuf[1] = v && Number.isFinite(v.currentTime) ? Math.max(0, v.currentTime) : entry.lastSeekTarget;
    telemetryBuf[2] = v && Number.isFinite(v.duration) && v.duration > 0 ? v.duration : 0;
    telemetryBuf[3] = v && v.videoWidth > 0 ? v.videoWidth : 0;
    telemetryBuf[4] = v && v.videoHeight > 0 ? v.videoHeight : 0;
    telemetryBuf[5] = entry.isPip ? 1 : 0;
    if (typeof destView.set === 'function') {
        destView.set(telemetryBuf, 0);
    } else if (typeof destView.copyFrom === 'function') {
        destView.copyFrom(telemetryBuf);
    }
    return true;
}

function findVideoElement(cid, skey, sessionToken) {
    if (typeof document === 'undefined') return null;
    const selector = `video[data-ravia-comp="${cid}"][data-ravia-key="${skey}"]`;
    const list = document.querySelectorAll(selector);
    for (let i = 0; i < list.length; i++) {
        const el = list[i];
        if (!el._raviaBoundSession || el._raviaBoundSession === sessionToken) {
            return el;
        }
    }
    return null;
}

function ensurePageHideCleanup() {
    if (pageHideAttached || typeof window === 'undefined') return;
    pageHideAttached = true;
    window.addEventListener('pagehide', () => {
        for (const cid of Array.from(players.keys())) {
            detachPlayer(cid);
        }
    });
}

async function resolveHlsCtor(hlsModuleUrl, allowCdnFallback) {
    if (typeof globalThis.Hls === 'function') {
        return globalThis.Hls;
    }
    const url = (hlsModuleUrl && hlsModuleUrl.length > 0)
        ? hlsModuleUrl
        : (allowCdnFallback ? DEFAULT_HLS_CDN_URL : null);
    if (!url) {
        return null;
    }
    if (!hlsCtorPromise) {
        hlsCtorPromise = import(url)
            .then((mod) => mod?.default || mod?.Hls || globalThis.Hls || null)
            .catch(() => {
                hlsCtorPromise = null;
                return null;
            });
    }
    return hlsCtorPromise;
}

function destroyHls(entry) {
    if (entry.hls) {
        try { entry.hls.destroy(); } catch {}
        entry.hls = null;
    }
}

function updateMediaSession(entry) {
    if (!entry.enableMediaSession || typeof navigator === 'undefined' || !navigator.mediaSession) {
        return;
    }
    const ownerToken = `video:${entry.cid}`;
    globalThis.__raviaMediaSessionOwner = ownerToken;
    try {
        if (typeof globalThis.MediaMetadata === 'function') {
            navigator.mediaSession.metadata = new globalThis.MediaMetadata({
                title: entry.title || 'Ravia Video',
                artist: entry.artist || '',
            });
        }
        navigator.mediaSession.playbackState = entry.state === STATE_PLAYING
            ? 'playing'
            : (entry.state === STATE_PAUSED ? 'paused' : 'none');

        const v = entry.el;
        if (v && typeof navigator.mediaSession.setPositionState === 'function' &&
            Number.isFinite(v.duration) && v.duration > 0) {
            const pos = Number.isFinite(v.currentTime) ? Math.min(Math.max(0, v.currentTime), v.duration) : 0;
            navigator.mediaSession.setPositionState({
                duration: v.duration,
                playbackRate: Number.isFinite(v.playbackRate) && v.playbackRate > 0 ? v.playbackRate : 1,
                position: pos,
            });
        }

        const setAction = (name, fn) => {
            try { navigator.mediaSession.setActionHandler(name, fn); } catch {}
        };
        setAction('play', () => {
            if (onStateOrError) onStateOrError(entry.cid | 0, EV_MEDIA_PLAY, 0);
        });
        setAction('pause', () => {
            if (onStateOrError) onStateOrError(entry.cid | 0, EV_MEDIA_PAUSE, 0);
        });
        setAction('seekbackward', (details) => {
            const offset = Math.round((details?.seekOffset || 10) * -1000);
            if (onStateOrError) onStateOrError(entry.cid | 0, EV_MEDIA_SEEK_DELTA, offset);
        });
        setAction('seekforward', (details) => {
            const offset = Math.round((details?.seekOffset || 10) * 1000);
            if (onStateOrError) onStateOrError(entry.cid | 0, EV_MEDIA_SEEK_DELTA, offset);
        });
        setAction('seekto', (details) => {
            if (details && Number.isFinite(details.seekTime)) {
                const ms = Math.max(0, Math.round(details.seekTime * 1000));
                if (onStateOrError) onStateOrError(entry.cid | 0, EV_MEDIA_SEEK_TO, ms);
            }
        });
    } catch {}
}

function clearMediaSessionIfOwned(cid) {
    const ownerToken = `video:${cid}`;
    if (globalThis.__raviaMediaSessionOwner !== ownerToken) {
        return;
    }
    globalThis.__raviaMediaSessionOwner = null;
    if (typeof navigator === 'undefined' || !navigator.mediaSession) return;
    try {
        navigator.mediaSession.metadata = null;
        navigator.mediaSession.playbackState = 'none';
        const actions = ['play', 'pause', 'seekbackward', 'seekforward', 'seekto'];
        for (const a of actions) {
            try { navigator.mediaSession.setActionHandler(a, null); } catch {}
        }
    } catch {}
}

function detachDomListeners(entry) {
    if (!entry.el || !entry.listeners) return;
    const el = entry.el;
    for (const [evName, fn] of entry.listeners) {
        try { el.removeEventListener(evName, fn); } catch {}
    }
    if (el._raviaBoundSession === entry.sessionToken) {
        delete el._raviaBoundSession;
    }
    entry.listeners = null;
    entry.el = null;
}

function attachDomElement(entry, el) {
    if (entry.el === el) return;
    detachDomListeners(entry);
    entry.el = el;
    el._raviaBoundSession = entry.sessionToken;

    const emitState = (nextState, errCode = 0) => {
        entry.state = nextState;
        if (nextState === STATE_PLAYING || nextState === STATE_PAUSED || nextState === STATE_READY) {
            updateMediaSession(entry);
        }
        if (onStateOrError) onStateOrError(entry.cid | 0, EV_STATE, (nextState & 0xFF) | ((errCode & 0xFFFF) << 8));
        if (onTelemetryUpdated) onTelemetryUpdated(entry.cid | 0);
    };

    const listeners = [
        ['loadstart', () => emitState(STATE_LOADING)],
        ['loadedmetadata', () => emitState(el.paused ? STATE_READY : STATE_PLAYING)],
        ['canplay', () => {
            if (entry.state === STATE_LOADING || entry.state === STATE_IDLE) {
                emitState(el.paused ? STATE_READY : STATE_PLAYING);
            }
        }],
        ['playing', () => emitState(STATE_PLAYING)],
        ['waiting', () => emitState(STATE_LOADING)],
        ['pause', () => {
            if (!el.ended) emitState(STATE_PAUSED);
        }],
        ['timeupdate', () => {
            if (onTelemetryUpdated) onTelemetryUpdated(entry.cid | 0);
        }],
        ['ended', () => {
            entry.state = STATE_ENDED;
            updateMediaSession(entry);
            if (onStateOrError) onStateOrError(entry.cid | 0, EV_ENDED, 0);
            if (onTelemetryUpdated) onTelemetryUpdated(entry.cid | 0);
        }],
        ['error', () => {
            const code = el.error ? (el.error.code || 1) : 1;
            entry.state = STATE_ERROR;
            if (onStateOrError) onStateOrError(entry.cid | 0, EV_ERROR, code);
        }],
        ['enterpictureinpicture', () => {
            entry.isPip = true;
            if (onStateOrError) onStateOrError(entry.cid | 0, EV_PIP_CHANGED, 1);
            if (onTelemetryUpdated) onTelemetryUpdated(entry.cid | 0);
        }],
        ['leavepictureinpicture', () => {
            entry.isPip = false;
            if (onStateOrError) onStateOrError(entry.cid | 0, EV_PIP_CHANGED, 0);
            if (onTelemetryUpdated) onTelemetryUpdated(entry.cid | 0);
        }],
    ];

    for (const [evName, fn] of listeners) {
        el.addEventListener(evName, fn);
    }
    entry.listeners = listeners;
}

function applyEntryToElement(entry) {
    const el = entry.el;
    if (!el || !el.isConnected) return;

    el.controls = !!entry.showControls;
    el.muted = !!entry.muted;
    el.loop = !!entry.loop;
    el.volume = Number.isFinite(entry.volume) ? Math.min(1, Math.max(0, entry.volume)) : 1;
    el.playbackRate = Number.isFinite(entry.playbackRate) && entry.playbackRate > 0 ? entry.playbackRate : 1;

    const nextSrc = entry.sourceUrl || '';
    if (entry.appliedSource !== nextSrc || entry.appliedUseHlsJs !== entry.useHlsJs) {
        entry.appliedSource = nextSrc;
        entry.appliedUseHlsJs = entry.useHlsJs;
        destroyHls(entry);

        if (!nextSrc) {
            el.pause();
            el.removeAttribute('src');
            try { el.load(); } catch {}
            entry.state = STATE_IDLE;
            if (onStateOrError) onStateOrError(entry.cid | 0, EV_STATE, STATE_IDLE);
            return;
        }

        if (entry.useHlsJs) {
            const gen = ++entry.loadGen;
            entry.state = STATE_LOADING;
            resolveHlsCtor(entry.hlsModuleUrl, entry.allowCdnFallback).then((HlsCtor) => {
                if (entry.disposed || entry.loadGen !== gen || !entry.el || !entry.el.isConnected) return;
                if (HlsCtor && typeof HlsCtor.isSupported === 'function' && HlsCtor.isSupported()) {
                    const hls = new HlsCtor();
                    entry.hls = hls;
                    hls.on(HlsCtor.Events?.ERROR || 'hlsError', (_ev, data) => {
                        if (data && data.fatal) {
                            entry.state = STATE_ERROR;
                            if (onStateOrError) onStateOrError(entry.cid | 0, EV_ERROR, 2);
                        }
                    });
                    hls.loadSource(nextSrc);
                    hls.attachMedia(entry.el);
                    applyDesiredPlayback(entry);
                } else {
                    // Fallback to native src attribute if hls.js is unavailable.
                    entry.el.setAttribute('src', nextSrc);
                    try { entry.el.load(); } catch {}
                    applyDesiredPlayback(entry);
                }
            });
            return;
        }

        if (el.getAttribute('src') !== nextSrc) {
            el.setAttribute('src', nextSrc);
        }
    }

    if (entry.pendingSeek !== null) {
        const target = entry.pendingSeek;
        entry.pendingSeek = null;
        try {
            el.currentTime = Math.max(0, target);
            entry.lastSeekTarget = target;
            updateMediaSession(entry);
            if (onTelemetryUpdated) onTelemetryUpdated(entry.cid | 0);
        } catch {}
    }

    applyDesiredPlayback(entry);
    updateMediaSession(entry);
}

function applyDesiredPlayback(entry) {
    const el = entry.el;
    if (!el || !entry.appliedSource) return;
    if (entry.playing) {
        if (el.paused) {
            const promise = el.play();
            if (promise && typeof promise.catch === 'function') {
                promise.catch(() => {
                    entry.state = STATE_PAUSED;
                    if (onStateOrError) onStateOrError(entry.cid | 0, EV_STATE, STATE_PAUSED);
                });
            }
        }
    } else if (!el.paused) {
        el.pause();
    }
}

function resolveAndApply(entry, attempt = 0) {
    if (entry.disposed) return;
    if (entry.el && entry.el.isConnected) {
        applyEntryToElement(entry);
        return;
    }
    const el = findVideoElement(entry.cid, entry.skey, entry.sessionToken);
    if (el) {
        attachDomElement(entry, el);
        applyEntryToElement(entry);
        return;
    }
    if (attempt === 0) {
        queueMicrotask(() => resolveAndApply(entry, 1));
    } else if (attempt === 1 && typeof requestAnimationFrame === 'function') {
        requestAnimationFrame(() => resolveAndApply(entry, 2));
    }
}

export function syncPlayer(
    compId,
    surfaceKey,
    sourceUrl,
    useHlsJs,
    hlsModuleUrl,
    allowCdnFallback,
    playing,
    muted,
    loop,
    volume,
    playbackRate,
    showControls,
    enableMediaSession,
    title,
    artist
) {
    ensurePageHideCleanup();
    const cid = compId >>> 0;
    const skey = surfaceKey >>> 0;
    let entry = players.get(cid);
    if (!entry) {
        entry = {
            cid,
            skey,
            sessionToken: `ravia-video-${nextSessionInstance++}-${cid}-${skey}`,
            el: null,
            listeners: null,
            hls: null,
            loadGen: 0,
            disposed: false,
            state: STATE_IDLE,
            isPip: false,
            appliedSource: null,
            appliedUseHlsJs: false,
            pendingSeek: null,
            lastSeekTarget: 0,
        };
        players.set(cid, entry);
    }

    entry.skey = skey;
    entry.sourceUrl = sourceUrl || '';
    entry.useHlsJs = !!useHlsJs;
    entry.hlsModuleUrl = hlsModuleUrl || '';
    entry.allowCdnFallback = !!allowCdnFallback;
    entry.playing = !!playing;
    entry.muted = !!muted;
    entry.loop = !!loop;
    entry.volume = volume;
    entry.playbackRate = playbackRate;
    entry.showControls = !!showControls;
    entry.enableMediaSession = !!enableMediaSession;
    entry.title = title || '';
    entry.artist = artist || '';

    resolveAndApply(entry, 0);
}

export function seekPlayer(compId, positionSeconds) {
    const cid = compId >>> 0;
    const entry = players.get(cid);
    if (!entry || !Number.isFinite(positionSeconds)) return;
    const target = Math.max(0, positionSeconds);
    entry.lastSeekTarget = target;
    if (entry.el && entry.el.isConnected) {
        try {
            entry.el.currentTime = target;
            updateMediaSession(entry);
            if (onTelemetryUpdated) onTelemetryUpdated(entry.cid | 0);
        } catch {}
    } else {
        entry.pendingSeek = target;
    }
}

export async function setPictureInPictureAsync(compId, enabled) {
    const cid = compId >>> 0;
    const entry = players.get(cid);
    if (!entry || !entry.el || !isPictureInPictureSupported()) {
        return false;
    }
    try {
        if (enabled) {
            if (document.pictureInPictureElement !== entry.el) {
                await entry.el.requestPictureInPicture();
            }
            entry.isPip = true;
            return true;
        }
        if (document.pictureInPictureElement === entry.el) {
            await document.exitPictureInPicture();
        }
        entry.isPip = false;
        return true;
    } catch {
        return false;
    }
}

export function detachPlayer(compId) {
    const cid = compId >>> 0;
    const entry = players.get(cid);
    if (!entry) return;
    entry.disposed = true;
    players.delete(cid);
    destroyHls(entry);
    if (entry.el) {
        try { entry.el.pause(); } catch {}
        if (typeof document !== 'undefined' && document.pictureInPictureElement === entry.el) {
            try { document.exitPictureInPicture(); } catch {}
        }
    }
    detachDomListeners(entry);
    clearMediaSessionIfOwned(cid);
}
