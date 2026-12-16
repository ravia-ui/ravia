// Ravia.Audio.Web — Web Audio AudioContext SFX pool, HTMLAudioElement streamer,
// navigator.mediaSession Now Playing (shared ownership token), and CSP-safe AudioWorklet mic PCM.

const PLAYER_EV_STATE = 1;
const PLAYER_EV_POSITION = 2;
const PLAYER_EV_ERROR = 3;

const REMOTE_PLAY = 1;
const REMOTE_PAUSE = 2;
const REMOTE_TOGGLE = 4;
const REMOTE_STOP = 8;
const REMOTE_NEXT = 16;
const REMOTE_PREV = 32;
const REMOTE_SKIP_FWD = 64;
const REMOTE_SKIP_BWD = 128;
const REMOTE_SEEK = 256;

let audioCtx = null;
const decodedClips = new Map();
const activeVoices = new Map();
const players = new Map();
const playerMetricsScratch = new Float64Array(2);

let onSfxEnded = null;
let onPlayerEvent = null;
let onRemoteCommand = null;
let onVisibilityOrRoute = null;
let onMicPcmReady = null;

let micCtx = null;
let micStream = null;
let micSource = null;
let micWorklet = null;
let micRecorder = null;
let latestMicBytes = null;
let latestMicByteLength = 0;
let micSampleRate = 48000;
let micChannels = 1;
let visibilityWired = false;
let pageHideWired = false;
let sfxIdleTimer = null;

function ensurePageHideCleanup() {
    if (pageHideWired || typeof window === 'undefined') return;
    pageHideWired = true;
    window.addEventListener('pagehide', () => {
        stopMicCapture();
        stopAllClips();
        for (const id of Array.from(players.keys())) {
            disposePlayer(id);
        }
        clearNowPlaying();
        suspendAudioContext();
    });
}

function clearSfxIdleTimer() {
    if (sfxIdleTimer !== null) {
        clearTimeout(sfxIdleTimer);
        sfxIdleTimer = null;
    }
}

export function isSupported() {
    return typeof window !== 'undefined' &&
        (typeof window.AudioContext === 'function' || typeof window.webkitAudioContext === 'function' || typeof Audio === 'function');
}

export function isMediaSessionSupported() {
    return typeof navigator !== 'undefined' && !!navigator.mediaSession;
}

export function registerCallbacks(sfxEndedCb, playerEventCb, remoteCmdCb) {
    onSfxEnded = sfxEndedCb || null;
    onPlayerEvent = playerEventCb || null;
    onRemoteCommand = remoteCmdCb || null;
}

export function registerSecondaryCallbacks(visibilityCb, micPcmCb) {
    onVisibilityOrRoute = visibilityCb || null;
    onMicPcmReady = micPcmCb || null;
    if (!visibilityWired && typeof document !== 'undefined') {
        visibilityWired = true;
        document.addEventListener('visibilitychange', () => {
            if (onVisibilityOrRoute) {
                onVisibilityOrRoute(document.hidden ? 1 : 0, 0);
            }
        });
    }
}

function getOrCreateAudioContext() {
    if (audioCtx) return audioCtx;
    const Ctor = typeof window !== 'undefined' && (window.AudioContext || window.webkitAudioContext);
    if (!Ctor) return null;
    audioCtx = new Ctor();
    return audioCtx;
}

export async function loadClipAsync(clipId, url, maxDecodedBytes) {
    try {
        const ctx = getOrCreateAudioContext();
        if (!ctx) return '5|0'; // Unsupported
        const resp = await fetch(url);
        if (!resp.ok) return '1|0'; // NotFound
        const arr = await resp.arrayBuffer();
        const audioBuffer = await ctx.decodeAudioData(arr);
        const estBytes = audioBuffer.length * audioBuffer.numberOfChannels * 2;
        if (maxDecodedBytes > 0 && estBytes > maxDecodedBytes) {
            return '3|0'; // TooLarge
        }
        decodedClips.set(clipId, audioBuffer);
        const durMs = Math.max(1, Math.round(audioBuffer.duration * 1000));
        return `0|${durMs}`; // Loaded
    } catch (err) {
        const name = err?.name || '';
        if (name === 'EncodingError' || name === 'DataCloneError') return '2|0'; // UnsupportedFormat
        return '4|0'; // Failed
    }
}

export function playClip(clipId, streamId, volume, rate, autoResume) {
    ensurePageHideCleanup();
    clearSfxIdleTimer();
    const buffer = decodedClips.get(clipId);
    const ctx = getOrCreateAudioContext();
    if (!buffer || !ctx) return false;
    if (autoResume && ctx.state === 'suspended') {
        try { ctx.resume(); } catch {}
    }
    const src = ctx.createBufferSource();
    src.buffer = buffer;
    src.playbackRate.value = Math.min(2, Math.max(0.5, rate || 1));
    const gain = ctx.createGain();
    gain.gain.value = Math.min(1, Math.max(0, volume ?? 1));
    src.connect(gain);
    gain.connect(ctx.destination);
    activeVoices.set(streamId, src);
    src.onended = () => {
        activeVoices.delete(streamId);
        try { src.disconnect(); gain.disconnect(); } catch {}
        if (onSfxEnded) onSfxEnded(streamId | 0);
    };
    src.start(0);
    return true;
}

export function stopStream(streamId) {
    const src = activeVoices.get(streamId);
    if (!src) return;
    activeVoices.delete(streamId);
    try { src.stop(); src.disconnect(); } catch {}
}

export function stopAllClips() {
    for (const src of activeVoices.values()) {
        try { src.stop(); src.disconnect(); } catch {}
    }
    activeVoices.clear();
}

export function unloadClip(clipId) {
    decodedClips.delete(clipId);
}

export function suspendAudioContext() {
    clearSfxIdleTimer();
    if (audioCtx && audioCtx.state === 'running') {
        try { audioCtx.suspend(); } catch {}
    }
}

export function scheduleAudioContextIdleSuspend(delayMs) {
    clearSfxIdleTimer();
    if (!audioCtx || audioCtx.state !== 'running' || activeVoices.size > 0) return;
    const ms = Math.max(1, delayMs | 0);
    sfxIdleTimer = setTimeout(() => {
        sfxIdleTimer = null;
        if (activeVoices.size === 0) {
            suspendAudioContext();
        }
    }, ms);
}

export function resumeAudioContext() {
    if (audioCtx && audioCtx.state === 'suspended') {
        try { audioCtx.resume(); } catch {}
    }
}

export function createPlayer(playerId) {
    if (typeof Audio !== 'function') return false;
    const el = new Audio();
    el.preload = 'metadata';
    const entry = {
        id: playerId,
        el,
        openResolve: null,
        lastPosEmitMs: 0,
        minPosIntervalMs: 250,
    };

    const emitState = (stateCode) => {
        if (onPlayerEvent) onPlayerEvent(playerId | 0, PLAYER_EV_STATE, stateCode);
    };

    el.addEventListener('canplay', () => {
        if (entry.openResolve) {
            const res = entry.openResolve;
            entry.openResolve = null;
            res(true);
        }
        if (el.paused && !el.ended) emitState(2); // Ready
    });
    el.addEventListener('playing', () => emitState(3)); // Playing
    el.addEventListener('waiting', () => emitState(4)); // Buffering
    el.addEventListener('pause', () => {
        if (!el.ended) emitState(5); // Paused
    });
    el.addEventListener('ended', () => {
        if (!el.loop) emitState(6); // Ended
    });
    el.addEventListener('timeupdate', () => {
        if (el.paused || el.ended) return;
        const now = performance.now();
        if (now - entry.lastPosEmitMs >= entry.minPosIntervalMs) {
            entry.lastPosEmitMs = now;
            if (onPlayerEvent) onPlayerEvent(playerId | 0, PLAYER_EV_POSITION, 0);
        }
    });
    el.addEventListener('error', () => {
        const code = el.error ? (el.error.code || 1) : 1;
        if (entry.openResolve) {
            const res = entry.openResolve;
            entry.openResolve = null;
            res(false);
        }
        if (onPlayerEvent) onPlayerEvent(playerId | 0, PLAYER_EV_ERROR, code);
    });

    players.set(playerId, entry);
    return true;
}

export function openPlayerAsync(playerId, url, intervalMs) {
    ensurePageHideCleanup();
    const entry = players.get(playerId);
    if (!entry) return Promise.resolve(false);
    if (entry.openResolve) {
        const prev = entry.openResolve;
        entry.openResolve = null;
        prev(false);
    }
    entry.minPosIntervalMs = Math.max(50, intervalMs || 250);
    return new Promise((resolve) => {
        entry.openResolve = resolve;
        entry.el.src = url;
        try { entry.el.load(); } catch {
            entry.openResolve = null;
            resolve(false);
        }
    });
}

export function controlPlayer(playerId, op, numArg) {
    const entry = players.get(playerId);
    if (!entry) return;
    const el = entry.el;
    switch (op) {
        case 1: // Play
            {
                const p = el.play();
                if (p && typeof p.catch === 'function') {
                    p.catch(() => {
                        if (onPlayerEvent) onPlayerEvent(playerId | 0, PLAYER_EV_STATE, 5);
                    });
                }
                break;
            }
        case 2: // Pause
            el.pause();
            break;
        case 3: // Stop
            el.pause();
            try { el.currentTime = 0; } catch {}
            if (onPlayerEvent) onPlayerEvent(playerId | 0, PLAYER_EV_STATE, 2);
            break;
        case 4: // Seek
            if (Number.isFinite(numArg)) {
                try { el.currentTime = Math.max(0, numArg); } catch {}
            }
            break;
        case 5: // Volume
            el.volume = Math.min(1, Math.max(0, numArg));
            break;
        case 6: // Rate
            el.playbackRate = Math.min(2, Math.max(0.5, numArg));
            break;
        case 7: // Loop
            el.loop = numArg !== 0;
            break;
    }
}

export function readPlayerMetrics(playerId, destView) {
    const entry = players.get(playerId);
    if (!entry || !destView) return false;
    const el = entry.el;
    playerMetricsScratch[0] = Number.isFinite(el.currentTime) ? Math.max(0, el.currentTime) : 0;
    playerMetricsScratch[1] = Number.isFinite(el.duration) && el.duration > 0 ? el.duration : 0;
    if (typeof destView.set === 'function') destView.set(playerMetricsScratch, 0);
    else if (typeof destView.copyFrom === 'function') destView.copyFrom(playerMetricsScratch);
    return true;
}

export function disposePlayer(playerId) {
    const entry = players.get(playerId);
    if (!entry) return;
    players.delete(playerId);
    if (entry.openResolve) {
        entry.openResolve(false);
        entry.openResolve = null;
    }
    try {
        entry.el.pause();
        entry.el.removeAttribute('src');
        entry.el.load();
    } catch {}
}

export function setNowPlayingMetadata(title, artist, album, artworkUrl, duration, elapsed, rate) {
    if (!isMediaSessionSupported()) return;
    globalThis.__raviaMediaSessionOwner = 'audio';
    try {
        if (typeof globalThis.MediaMetadata === 'function') {
            const artwork = artworkUrl ? [{ src: artworkUrl }] : [];
            navigator.mediaSession.metadata = new globalThis.MediaMetadata({
                title: title || '',
                artist: artist || '',
                album: album || '',
                artwork,
            });
        }
        navigator.mediaSession.playbackState = rate > 0 ? 'playing' : 'paused';
        if (typeof navigator.mediaSession.setPositionState === 'function' && Number.isFinite(duration) && duration > 0) {
            navigator.mediaSession.setPositionState({
                duration,
                playbackRate: rate > 0 ? rate : 1,
                position: Math.min(Math.max(0, elapsed || 0), duration),
            });
        }
    } catch {}
}

export function setNowPlayingCommands(commandMask) {
    if (!isMediaSessionSupported()) return;
    globalThis.__raviaMediaSessionOwner = 'audio';
    const bind = (name, bit, fn) => {
        try {
            navigator.mediaSession.setActionHandler(name, (commandMask & bit) !== 0 ? fn : null);
        } catch {}
    };
    bind('play', REMOTE_PLAY | REMOTE_TOGGLE, () => onRemoteCommand && onRemoteCommand(REMOTE_PLAY, 0));
    bind('pause', REMOTE_PAUSE | REMOTE_TOGGLE, () => onRemoteCommand && onRemoteCommand(REMOTE_PAUSE, 0));
    bind('stop', REMOTE_STOP, () => onRemoteCommand && onRemoteCommand(REMOTE_STOP, 0));
    bind('nexttrack', REMOTE_NEXT, () => onRemoteCommand && onRemoteCommand(REMOTE_NEXT, 0));
    bind('previoustrack', REMOTE_PREV, () => onRemoteCommand && onRemoteCommand(REMOTE_PREV, 0));
    bind('seekforward', REMOTE_SKIP_FWD, (d) => onRemoteCommand && onRemoteCommand(REMOTE_SKIP_FWD, d?.seekOffset || 0));
    bind('seekbackward', REMOTE_SKIP_BWD, (d) => onRemoteCommand && onRemoteCommand(REMOTE_SKIP_BWD, d?.seekOffset || 0));
    bind('seekto', REMOTE_SEEK, (d) => onRemoteCommand && onRemoteCommand(REMOTE_SEEK, d?.seekTime || 0));
}

export function clearNowPlaying() {
    if (globalThis.__raviaMediaSessionOwner !== 'audio') return;
    globalThis.__raviaMediaSessionOwner = null;
    if (!isMediaSessionSupported()) return;
    try {
        navigator.mediaSession.metadata = null;
        navigator.mediaSession.playbackState = 'none';
        const actions = ['play', 'pause', 'stop', 'nexttrack', 'previoustrack', 'seekforward', 'seekbackward', 'seekto'];
        for (const a of actions) {
            try { navigator.mediaSession.setActionHandler(a, null); } catch {}
        }
    } catch {}
}

export async function startMicCaptureAsync(sampleRate, channels, formatCode, bufferFrames) {
    ensurePageHideCleanup();
    if (typeof navigator === 'undefined' || !navigator.mediaDevices || typeof navigator.mediaDevices.getUserMedia !== 'function') {
        return '2|0|0'; // Unavailable
    }
    try {
        const stream = await navigator.mediaDevices.getUserMedia({
            audio: {
                sampleRate: sampleRate > 0 ? sampleRate : undefined,
                channelCount: channels === 2 ? 2 : 1,
                echoCancellation: false,
                noiseSuppression: false,
                autoGainControl: false,
            },
            video: false,
        });
        micStream = stream;
        const Ctor = window.AudioContext || window.webkitAudioContext;
        if (!Ctor) {
            stopMicCapture();
            return '2|0|0';
        }
        micCtx = new Ctor({ sampleRate: sampleRate > 0 ? sampleRate : undefined });
        if (micCtx.state === 'suspended') {
            await micCtx.resume();
        }
        micSampleRate = Math.round(micCtx.sampleRate || sampleRate || 48000);
        micChannels = channels === 2 ? 2 : 1;

        if (micCtx.audioWorklet && typeof micCtx.audioWorklet.addModule === 'function') {
            const workletUrl = new URL('./ravia-web-audio-worklet.js', import.meta.url).href;
            await micCtx.audioWorklet.addModule(workletUrl);
            micSource = micCtx.createMediaStreamSource(stream);
            micWorklet = new AudioWorkletNode(micCtx, 'ravia-mic-pcm', {
                numberOfInputs: 1,
                numberOfOutputs: 0,
                channelCount: micChannels,
                processorOptions: { channels: micChannels, formatCode, bufferFrames },
            });
            micWorklet.port.onmessage = (ev) => {
                const msg = ev.data;
                if (!msg || !msg.bytes) return;
                latestMicBytes = msg.bytes;
                latestMicByteLength = msg.bytes.byteLength;
                if (onMicPcmReady) {
                    onMicPcmReady(msg.frames | 0, micSampleRate | 0, micChannels | 0);
                }
            };
            micSource.connect(micWorklet);
            return `0|${micSampleRate}|${micChannels}`; // Started
        }

        // Fallback when AudioWorklet is unavailable (e.g. non-secure context): MediaRecorder chunk probe.
        if (typeof globalThis.MediaRecorder === 'function') {
            micRecorder = new globalThis.MediaRecorder(stream);
            micRecorder.start(250);
            return `0|${micSampleRate}|${micChannels}`;
        }

        stopMicCapture();
        return '2|0|0';
    } catch (err) {
        stopMicCapture();
        const name = err?.name || '';
        if (name === 'NotAllowedError' || name === 'SecurityError') return '1|0|0'; // PermissionDenied
        if (name === 'NotFoundError' || name === 'OverconstrainedError') return '2|0|0'; // Unavailable
        return '4|0|0'; // Failed
    }
}

export function readMicPcm(destView) {
    if (!latestMicBytes || latestMicByteLength <= 0 || !destView) return 0;
    const count = Math.min(latestMicByteLength, destView.byteLength);
    const slice = latestMicBytes.subarray(0, count);
    if (typeof destView.set === 'function') destView.set(slice, 0);
    else if (typeof destView.copyFrom === 'function') destView.copyFrom(slice);
    return count;
}

export function stopMicCapture() {
    if (micWorklet) {
        try { micWorklet.port.onmessage = null; micWorklet.disconnect(); } catch {}
        micWorklet = null;
    }
    if (micSource) {
        try { micSource.disconnect(); } catch {}
        micSource = null;
    }
    if (micRecorder) {
        try { if (micRecorder.state !== 'inactive') micRecorder.stop(); } catch {}
        micRecorder = null;
    }
    if (micStream) {
        for (const t of micStream.getTracks()) {
            try { t.stop(); } catch {}
        }
        micStream = null;
    }
    if (micCtx) {
        try { micCtx.close(); } catch {}
        micCtx = null;
    }
    latestMicBytes = null;
    latestMicByteLength = 0;
}
