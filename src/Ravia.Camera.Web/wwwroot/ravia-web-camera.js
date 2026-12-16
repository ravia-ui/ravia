// Ravia.Camera.Web — navigator.mediaDevices.getUserMedia preview, MediaRecorder video,
// canvas JPEG still capture, BarcodeDetector (graceful fallback), and bounded Blob URL store.

const sessions = new Map();
const blobUrls = new Map(); // blobId -> { url, blob, mimeType }

let onSessionEvent = null;       // (sessionId, eventKind, detailCode)
let onBarcodeDetected = null;    // (sessionId, formatMask, rawValue)
let onRecordingStopped = null;   // (sessionId, stopReasonCode, payloadJson)
let pageHideWired = false;
let nextSessionInstance = 1;

function ensurePageHideCleanup() {
    if (pageHideWired || typeof window === 'undefined') return;
    pageHideWired = true;
    window.addEventListener('pagehide', () => disposeAll());
}

const EV_STATE = 1;
const EV_TRACK_MUTED = 2;
const EV_TRACK_UNMUTED = 3;
const EV_TRACK_ENDED = 4;

const FORMAT_MAP = [
    [1 << 0, 'qr_code'],
    [1 << 1, 'ean_13'],
    [1 << 2, 'ean_8'],
    [1 << 3, 'code_128'],
    [1 << 4, 'code_39'],
    [1 << 5, 'pdf417'],
    [1 << 6, 'data_matrix'],
    [1 << 7, 'aztec'],
    [1 << 8, 'upc_a'],
    [1 << 9, 'upc_e'],
];

const BARCODE_NAME_TO_MASK = Object.fromEntries(FORMAT_MAP.map(([mask, name]) => [name, mask]));

export function isSupported() {
    return typeof navigator !== 'undefined' &&
        !!navigator.mediaDevices &&
        typeof navigator.mediaDevices.getUserMedia === 'function';
}

export function isBarcodeDetectorSupported() {
    return typeof globalThis.BarcodeDetector === 'function';
}

export function registerCallbacks(sessionEventCb, barcodeCb, recordingStoppedCb) {
    onSessionEvent = sessionEventCb || null;
    onBarcodeDetected = barcodeCb || null;
    onRecordingStopped = recordingStoppedCb || null;
}

function classifyFacingFromLabel(label) {
    const low = (label || '').toLowerCase();
    if (low.includes('front') || low.includes('user') || low.includes('facetime') || low.includes('selfie')) {
        return 1; // Front
    }
    if (low.includes('usb') || low.includes('external') || low.includes('continuity') || low.includes('webcam')) {
        return 2; // External
    }
    return 0; // Back
}

export async function enumerateDevicesAsync() {
    if (typeof navigator === 'undefined' || !navigator.mediaDevices || typeof navigator.mediaDevices.enumerateDevices !== 'function') {
        return '';
    }
    try {
        const list = await navigator.mediaDevices.enumerateDevices();
        const rows = [];
        let idx = 0;
        for (const d of list) {
            if (d.kind !== 'videoinput') continue;
            const id = (d.deviceId || `cam-${idx}`).replace(/[\t\r\n]/g, ' ');
            const name = (d.label || `Camera ${idx + 1}`).replace(/[\t\r\n]/g, ' ');
            const facing = classifyFacingFromLabel(name);
            const lens = facing === 2 ? 5 : 1; // External or Wide
            const focal = facing === 2 ? 0 : 26;
            rows.push(`${id}\t${name}\t${facing}\t${lens}\t${focal}\t0\t0`);
            idx++;
        }
        return rows.join('\n');
    } catch {
        return '';
    }
}

function findVideoElement(compId, surfaceKey, sessionToken) {
    if (typeof document === 'undefined') return null;
    const cid = compId >>> 0;
    const skey = surfaceKey >>> 0;
    const list = document.querySelectorAll(`video[data-ravia-comp="${cid}"][data-ravia-key="${skey}"]`);
    for (let i = 0; i < list.length; i++) {
        const el = list[i];
        if (!el._raviaBoundSession || el._raviaBoundSession === sessionToken) {
            return el;
        }
    }
    return null;
}

function attachPreviewElement(entry) {
    if (!entry || !entry.stream || entry.compId === null) return;
    const tryAttach = () => {
        if (!entry.active || !entry.stream) return;
        const el = findVideoElement(entry.compId, entry.surfaceKey, entry.sessionToken);
        if (!el) return false;
        el._raviaBoundSession = entry.sessionToken;
        if (el.srcObject !== entry.stream) {
            el.removeAttribute('src');
            el.muted = true;
            el.playsInline = true;
            el.autoplay = true;
            el.srcObject = entry.stream;
            const p = el.play();
            if (p && typeof p.catch === 'function') p.catch(() => {});
        }
        entry.videoEl = el;
        return true;
    };
    if (!tryAttach()) {
        queueMicrotask(() => {
            if (!tryAttach() && typeof requestAnimationFrame === 'function') {
                requestAnimationFrame(() => tryAttach());
            }
        });
    }
}

function stopBarcodeLoop(entry) {
    if (entry && entry.barcodeTimer !== null) {
        clearInterval(entry.barcodeTimer);
        entry.barcodeTimer = null;
    }
}

function startBarcodeLoop(entry) {
    stopBarcodeLoop(entry);
    if (!entry || !entry.active || !entry.barcodeMask || !isBarcodeDetectorSupported()) return;
    const formats = [];
    for (const [mask, name] of FORMAT_MAP) {
        if ((entry.barcodeMask & mask) !== 0) formats.push(name);
    }
    if (formats.length === 0) return;

    let detector = null;
    try {
        detector = new globalThis.BarcodeDetector({ formats });
    } catch {
        return;
    }

    const intervalMs = Math.max(50, entry.barcodeIntervalMs || 200);
    entry.barcodeTimer = setInterval(async () => {
        if (!entry.active || entry.barcodeBusy || !entry.videoEl || entry.videoEl.readyState < 2) return;
        entry.barcodeBusy = true;
        try {
            const found = await detector.detect(entry.videoEl);
            if (Array.isArray(found) && found.length > 0 && onBarcodeDetected) {
                for (const item of found) {
                    const mask = BARCODE_NAME_TO_MASK[item.format] || 1;
                    const value = typeof item.rawValue === 'string' ? item.rawValue : '';
                    if (value.length > 0) {
                        onBarcodeDetected(entry.id | 0, mask | 0, value);
                    }
                }
            }
        } catch {
            // Transient detection errors are ignored; loop continues safely.
        } finally {
            entry.barcodeBusy = false;
        }
    }, intervalMs);
}

function wireTrackEvents(entry, stream) {
    const videoTrack = stream.getVideoTracks()[0];
    if (!videoTrack) return;
    videoTrack.onmute = () => {
        if (!entry.active) return;
        stopBarcodeLoop(entry);
        if (entry.recording) {
            stopRecordingInternal(entry, 4); // Interrupted
        }
        if (onSessionEvent) onSessionEvent(entry.id | 0, EV_TRACK_MUTED, 3); // Paused
    };
    videoTrack.onunmute = () => {
        if (!entry.active) return;
        startBarcodeLoop(entry);
        if (onSessionEvent) onSessionEvent(entry.id | 0, EV_TRACK_UNMUTED, 2); // Running
    };
    videoTrack.onended = () => {
        if (!entry.active) return;
        if (entry.recording) {
            stopRecordingInternal(entry, 4); // Interrupted
        }
        stopBarcodeLoop(entry);
        if (onSessionEvent) onSessionEvent(entry.id | 0, EV_TRACK_ENDED, 6); // Faulted
    };
}

export async function startSessionAsync(sessionId, facing, deviceId, width, height, barcodeMask, barcodeIntervalMs) {
    ensurePageHideCleanup();
    if (!isSupported()) {
        return JSON.stringify({ status: 5 }); // Unavailable
    }

    stopSession(sessionId);

    const videoConstraints = {
        width: width > 0 ? { ideal: width } : undefined,
        height: height > 0 ? { ideal: height } : undefined,
    };
    if (deviceId && deviceId.length > 0) {
        videoConstraints.deviceId = { exact: deviceId };
    } else if (facing === 1) {
        videoConstraints.facingMode = { ideal: 'user' };
    } else if (facing === 0) {
        videoConstraints.facingMode = { ideal: 'environment' };
    }

    try {
        const stream = await navigator.mediaDevices.getUserMedia({ video: videoConstraints, audio: false });
        const track = stream.getVideoTracks()[0];
        const settings = track && typeof track.getSettings === 'function' ? track.getSettings() : {};
        const caps = track && typeof track.getCapabilities === 'function' ? track.getCapabilities() : {};
        const entry = {
            id: sessionId,
            sessionToken: `ravia-cam-${nextSessionInstance++}-${sessionId}`,
            active: true,
            stream,
            videoEl: null,
            compId: null,
            surfaceKey: null,
            barcodeMask: barcodeMask >>> 0,
            barcodeIntervalMs: barcodeIntervalMs || 200,
            barcodeTimer: null,
            barcodeBusy: false,
            recording: null,
        };
        sessions.set(sessionId, entry);
        wireTrackEvents(entry, stream);
        startBarcodeLoop(entry);
        return JSON.stringify({
            status: 2, // Running
            deviceId: settings.deviceId || deviceId || '',
            hasTorch: !!caps.torch,
            width: settings.width || width || 1280,
            height: settings.height || height || 720,
        });
    } catch (err) {
        const name = err?.name || '';
        if (name === 'NotAllowedError' || name === 'SecurityError') {
            return JSON.stringify({ status: 4 }); // PermissionDenied
        }
        if (name === 'NotFoundError' || name === 'OverconstrainedError') {
            return JSON.stringify({ status: 5 }); // Unavailable
        }
        return JSON.stringify({ status: 6, error: String(err?.message || name || 'camera error') }); // Faulted
    }
}

export function attachPreview(sessionId, compId, surfaceKey) {
    const entry = sessions.get(sessionId);
    if (!entry) return;
    entry.compId = compId >>> 0;
    entry.surfaceKey = surfaceKey >>> 0;
    attachPreviewElement(entry);
}

export function detachPreview(sessionId) {
    const entry = sessions.get(sessionId);
    if (!entry) return;
    if (entry.videoEl) {
        if (entry.videoEl._raviaBoundSession === entry.sessionToken) {
            delete entry.videoEl._raviaBoundSession;
        }
        if (entry.videoEl.srcObject === entry.stream) {
            try {
                entry.videoEl.pause();
                entry.videoEl.srcObject = null;
            } catch {}
        }
    }
    entry.videoEl = null;
    entry.compId = null;
    entry.surfaceKey = null;
}

export function setTorch(sessionId, enabled) {
    const entry = sessions.get(sessionId);
    if (!entry || !entry.stream) return false;
    const track = entry.stream.getVideoTracks()[0];
    if (!track || typeof track.applyConstraints !== 'function') return false;
    try {
        const caps = typeof track.getCapabilities === 'function' ? track.getCapabilities() : {};
        if (!caps.torch) return false;
        const p = track.applyConstraints({ advanced: [{ torch: !!enabled }] });
        if (p && typeof p.catch === 'function') p.catch(() => {});
        return true;
    } catch {
        return false;
    }
}

export async function switchDeviceAsync(sessionId, deviceId, width, height) {
    const entry = sessions.get(sessionId);
    if (!entry || !entry.active || !deviceId || entry.recording) return false;
    try {
        const newStream = await navigator.mediaDevices.getUserMedia({
            video: {
                deviceId: { exact: deviceId },
                width: width > 0 ? { ideal: width } : undefined,
                height: height > 0 ? { ideal: height } : undefined,
            },
            audio: false,
        });
        if (!entry.active || sessions.get(sessionId) !== entry) {
            for (const t of newStream.getTracks()) {
                try { t.stop(); } catch {}
            }
            return false;
        }
        const oldStream = entry.stream;
        entry.stream = newStream;
        if (oldStream) {
            for (const t of oldStream.getTracks()) {
                try { t.stop(); } catch {}
            }
        }
        wireTrackEvents(entry, newStream);
        attachPreviewElement(entry);
        return true;
    } catch {
        return false;
    }
}

export async function capturePhotoAsync(sessionId, blobId, quality) {
    const entry = sessions.get(sessionId);
    if (!entry || !entry.active || !entry.stream) {
        return JSON.stringify({ status: 2 }); // NotRunning
    }
    const videoEl = entry.videoEl;
    if (!videoEl || videoEl.videoWidth <= 0 || videoEl.videoHeight <= 0) {
        return JSON.stringify({ status: 6, error: 'Preview video element is not ready.' });
    }
    try {
        const w = videoEl.videoWidth;
        const h = videoEl.videoHeight;
        const q = quality > 0 && quality <= 1 ? quality : 0.9;
        let blob = null;
        if (typeof globalThis.OffscreenCanvas === 'function') {
            const canvas = new globalThis.OffscreenCanvas(w, h);
            const ctx = canvas.getContext('2d');
            ctx.drawImage(videoEl, 0, 0, w, h);
            blob = await canvas.convertToBlob({ type: 'image/jpeg', quality: q });
        } else {
            const canvas = document.createElement('canvas');
            canvas.width = w;
            canvas.height = h;
            const ctx = canvas.getContext('2d');
            ctx.drawImage(videoEl, 0, 0, w, h);
            blob = await new Promise((res) => canvas.toBlob(res, 'image/jpeg', q));
        }
        if (!blob) return JSON.stringify({ status: 6, error: 'Failed to encode JPEG.' });
        const url = URL.createObjectURL(blob);
        blobUrls.set(blobId, { url, blob, mimeType: 'image/jpeg' });
        return JSON.stringify({ status: 0, blobId, url, width: w, height: h, bytes: blob.size });
    } catch (err) {
        return JSON.stringify({ status: 6, error: String(err?.message || err) });
    }
}

function stopRecordingInternal(entry, reasonCode) {
    const rec = entry?.recording;
    if (!rec) return;
    rec.stopReason = reasonCode;
    if (rec.maxDurTimer !== null) {
        clearTimeout(rec.maxDurTimer);
        rec.maxDurTimer = null;
    }
    try {
        if (rec.recorder && rec.recorder.state !== 'inactive') {
            rec.recorder.stop();
        }
    } catch {}
}

export async function startRecordingAsync(sessionId, blobId, includeAudio, maxDurationMs, maxBytes, bitrate, preferredMimeType) {
    const entry = sessions.get(sessionId);
    if (!entry || !entry.active || !entry.stream) return 2; // NotRunning
    if (entry.recording) return 3; // Busy
    if (typeof globalThis.MediaRecorder !== 'function') return 1; // Unsupported

    let audioStream = null;
    try {
        const tracks = [...entry.stream.getVideoTracks()];
        if (includeAudio) {
            audioStream = await navigator.mediaDevices.getUserMedia({ audio: true, video: false });
            if (!entry.active || sessions.get(sessionId) !== entry) {
                for (const t of audioStream.getTracks()) {
                    try { t.stop(); } catch {}
                }
                audioStream = null;
                return 7; // Cancelled
            }
            for (const t of audioStream.getAudioTracks()) tracks.push(t);
        }
        const combined = new MediaStream(tracks);
        let mimeType = '';
        if (preferredMimeType && globalThis.MediaRecorder.isTypeSupported(preferredMimeType)) {
            mimeType = preferredMimeType;
        } else if (globalThis.MediaRecorder.isTypeSupported('video/webm;codecs=vp8,opus')) {
            mimeType = 'video/webm;codecs=vp8,opus';
        } else if (globalThis.MediaRecorder.isTypeSupported('video/webm')) {
            mimeType = 'video/webm';
        }

        const opts = {};
        if (mimeType) opts.mimeType = mimeType;
        if (bitrate > 0) opts.videoBitsPerSecond = bitrate;

        const recorder = new globalThis.MediaRecorder(combined, opts);
        const rec = {
            blobId,
            recorder,
            audioStream,
            chunks: [],
            totalBytes: 0,
            startMs: performance.now(),
            stopReason: 1, // Requested
            maxDurTimer: null,
            mimeType: mimeType || 'video/webm',
        };
        entry.recording = rec;

        recorder.ondataavailable = (ev) => {
            if (!ev.data || ev.data.size === 0) return;
            rec.chunks.push(ev.data);
            rec.totalBytes += ev.data.size;
            if (maxBytes > 0 && rec.totalBytes >= maxBytes && recorder.state === 'recording') {
                stopRecordingInternal(entry, 3); // MaxFileSizeReached
            }
        };

        recorder.onerror = () => {
            stopRecordingInternal(entry, 5); // Error
        };

        recorder.onstop = () => {
            if (rec.maxDurTimer !== null) {
                clearTimeout(rec.maxDurTimer);
                rec.maxDurTimer = null;
            }
            if (rec.audioStream) {
                for (const t of rec.audioStream.getTracks()) {
                    try { t.stop(); } catch {}
                }
                rec.audioStream = null;
            }
            if (entry.recording === rec) {
                entry.recording = null;
            }
            const durationMs = Math.max(0, Math.round(performance.now() - rec.startMs));
            const blob = new Blob(rec.chunks, { type: rec.mimeType });
            const url = URL.createObjectURL(blob);
            blobUrls.set(blobId, { url, blob, mimeType: rec.mimeType });
            const payload = JSON.stringify({
                status: rec.stopReason === 5 ? 6 : 0,
                blobId,
                url,
                durationMs,
                stopReason: rec.stopReason,
                bytes: blob.size,
            });
            if (onRecordingStopped) {
                onRecordingStopped(sessionId | 0, rec.stopReason | 0, payload);
            }
        };

        recorder.start(250);
        if (maxDurationMs > 0) {
            rec.maxDurTimer = setTimeout(() => {
                if (entry.recording === rec && recorder.state === 'recording') {
                    stopRecordingInternal(entry, 2); // MaxDurationReached
                }
            }, maxDurationMs);
        }
        return 0; // Succeeded
    } catch (err) {
        if (audioStream) {
            for (const t of audioStream.getTracks()) {
                try { t.stop(); } catch {}
            }
        }
        entry.recording = null;
        const name = err?.name || '';
        if (name === 'NotAllowedError' || name === 'SecurityError') return 4; // PermissionDenied
        return 6; // Failed
    }
}

export function stopRecording(sessionId) {
    const entry = sessions.get(sessionId);
    if (!entry || !entry.recording) return false;
    stopRecordingInternal(entry, 1); // Requested
    return true;
}

export function stopSession(sessionId) {
    const entry = sessions.get(sessionId);
    if (!entry) return;
    entry.active = false;
    stopBarcodeLoop(entry);
    if (entry.recording) {
        stopRecordingInternal(entry, 4); // Interrupted
    }
    detachPreview(sessionId);
    if (entry.stream) {
        for (const t of entry.stream.getTracks()) {
            try { t.stop(); } catch {}
        }
        entry.stream = null;
    }
    sessions.delete(sessionId);
    if (onSessionEvent) onSessionEvent(sessionId | 0, EV_STATE, 0); // Idle
}

export async function readBlobBase64Async(blobId) {
    const rec = blobUrls.get(blobId);
    if (!rec || !rec.blob) return '';
    const buf = await rec.blob.arrayBuffer();
    const bytes = new Uint8Array(buf);
    let binary = '';
    const chunk = 0x8000;
    for (let i = 0; i < bytes.length; i += chunk) {
        binary += String.fromCharCode.apply(null, bytes.subarray(i, i + chunk));
    }
    return btoa(binary);
}

export function downloadBlob(blobId, fileName) {
    const rec = blobUrls.get(blobId);
    if (!rec || typeof document === 'undefined') return false;
    try {
        const a = document.createElement('a');
        a.href = rec.url;
        a.download = fileName || `${blobId}`;
        a.style.display = 'none';
        document.body.appendChild(a);
        a.click();
        a.remove();
        return true;
    } catch {
        return false;
    }
}

export function revokeBlob(blobId) {
    const rec = blobUrls.get(blobId);
    if (!rec) return;
    blobUrls.delete(blobId);
    try { URL.revokeObjectURL(rec.url); } catch {}
}

export function disposeAll() {
    for (const id of [...sessions.keys()]) {
        stopSession(id);
    }
    for (const id of [...blobUrls.keys()]) {
        revokeBlob(id);
    }
}
