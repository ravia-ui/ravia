// Ravia UI Browser Bridges ES Module (zero IJSRuntime; invoked via .NET [JSImport]).
// Thin DOM/WebAPI layer: OAuth URL scrubbing, CSRF parsing, UA classification, accept filter
// formatting, and Euler->quaternion math live in C#.

const channels = new Map(), pendingOps = new Map(), fileHandles = new Map(), geoFixes = new Map();
const sensorSamples = new Map(), activeNotifs = new Map(), sensorActive = new Set();
const s = {
    beforeUnload: false, clip: '', popCb: null, bcCb: null, onlCb: null, connCb: null, saveCb: null, geoCb: null,
    sensCb: null, dlCb: null, dlCh: null, popL: false, onlL: false, connL: false, saveL: false, dlL: false,
    wl: null, wlWant: false, wlCb: null, wlVis: false, wlGen: 0, wlPending: false,
    fileInput: null, hId: 0, wId: 0, memKey: null, motL: false, oriL: false, lsOk: null, ssOk: null,
};
let secDbPromise = null, sessionKeyPromise = null;
const SEC_DB = 'ravia-secure-db', SEC_TAB = 'tabKeys', SEC_MASTER = 'keys', SEC_DATA = 'secrets';
const SEC_TAB_KEY = 'ravia.sec.__tab', SEC_PREFIX = 'ravia.sec.', MAX_TAB_RING = 8;
const VIBRATE = [10, 15, 25, 40, [15, 40, 20], [25, 35, 25], [40, 30, 40, 30, 40]];

// --- Cancellation Registry ---
export function cancelPendingOp(opId) {
    const fn = pendingOps.get(opId);
    if (fn) { pendingOps.delete(opId); try { fn(); } catch {} }
}

// --- Per-Capability Callbacks, History, Broadcast, bfcache BeforeUnload ---
const onPop = (e) => s.popCb && s.popCb(historyGetCurrentUrl(), typeof e?.state?.raviaIdx === 'number' ? e.state.raviaIdx : 0);
const onOnl = () => s.onlCb && s.onlCb(navigator.onLine !== false);
const onBeforeUnload = (e) => { e.preventDefault(); e.returnValue = ''; return ''; };

export function setPopStateCallback(cb) {
    s.popCb = cb;
    if (!s.popL && typeof window !== 'undefined') { s.popL = true; window.addEventListener('popstate', onPop); }
}
export function clearPopStateCallback() {
    s.popCb = null;
    if (s.popL && typeof window !== 'undefined') { s.popL = false; window.removeEventListener('popstate', onPop); }
}
export function setBroadcastCallback(cb) { s.bcCb = cb; }
export function clearBroadcastCallback() { s.bcCb = null; }
export function setOnlineCallback(cb) {
    s.onlCb = cb;
    if (!s.onlL && typeof window !== 'undefined') {
        s.onlL = true;
        window.addEventListener('online', onOnl);
        window.addEventListener('offline', onOnl);
    }
}
export function setBridgeCallbacks(onPopState, onBroadcast, onOnline) {
    if (onPopState) setPopStateCallback(onPopState);
    if (onBroadcast) setBroadcastCallback(onBroadcast);
    if (onOnline) setOnlineCallback(onOnline);
}

export function setBeforeUnloadAttached(attached) {
    const want = Boolean(attached);
    if (want === s.beforeUnload) return;
    s.beforeUnload = want;
    window[want ? 'addEventListener' : 'removeEventListener']('beforeunload', onBeforeUnload);
}

export function historyPushState(url, title, index) { window.history.pushState({ raviaIdx: index }, title || '', url); }
export function historyReplaceState(url, title, index) { window.history.replaceState({ raviaIdx: index }, title || '', url); }
export function historyGo(delta) { window.history.go(delta); }
export function historyGetCurrentUrl() { return window?.location ? window.location.pathname + window.location.search + window.location.hash : '/'; }
export function getFullLocationHref() { return window?.location ? window.location.href : 'https://localhost/'; }
export function navigateSameTab(url) { if (window?.location) window.location.assign(url); }

function getBc(name) {
    if (typeof BroadcastChannel === 'undefined' || !name) return null;
    let ch = channels.get(name);
    if (!ch) {
        ch = new BroadcastChannel(name);
        ch.onmessage = (ev) => s.bcCb && s.bcCb(name, typeof ev.data === 'string' ? ev.data : String(ev.data ?? ''));
        channels.set(name, ch);
    }
    return ch;
}
export function broadcastListen(name) { getBc(name); }
export function broadcastPost(name, msg) { getBc(name)?.postMessage(msg); }
export function broadcastClose(name) { const ch = channels.get(name); if (ch) { ch.close(); channels.delete(name); } }

// --- Deep Links ---
const onDlNav = () => s.dlCb && s.dlCb(getFullLocationHref(), '');
export function setDeepLinkCallback(channelName, cb) {
    s.dlCb = cb;
    if (!s.dlL && typeof window !== 'undefined') {
        s.dlL = true;
        window.addEventListener('popstate', onDlNav);
        window.addEventListener('hashchange', onDlNav);
    }
    if (channelName && typeof BroadcastChannel !== 'undefined' && !s.dlCh) {
        s.dlCh = new BroadcastChannel(channelName);
        s.dlCh.onmessage = (ev) => { if (s.dlCb && typeof ev.data === 'string' && ev.data) s.dlCb(ev.data, channelName); };
    }
}
export function clearDeepLinkCallback() {
    s.dlCb = null;
    if (s.dlL && typeof window !== 'undefined') {
        s.dlL = false;
        window.removeEventListener('popstate', onDlNav);
        window.removeEventListener('hashchange', onDlNav);
    }
    if (s.dlCh) { s.dlCh.close(); s.dlCh = null; }
}

// --- Core: Print, Clipboard, Launcher, Share, Blob Download, Haptics ---
export function printDocument(jobName) {
    const prev = document.title;
    if (jobName) document.title = jobName;
    try { window.print(); return true; } catch { return false; } finally { document.title = prev; }
}
export function clipboardWrite(text) { s.clip = text || ''; navigator.clipboard?.writeText?.(s.clip).catch(() => {}); }
export function clipboardRead() { return s.clip; }

export function openUrl(url) {
    try {
        if (/^(mailto|tel):/i.test(url)) {
            const a = document.createElement('a');
            a.href = url; a.style.display = 'none';
            document.body.appendChild(a); a.click(); a.remove();
            return true;
        }
        window.open(url, '_blank', 'noopener,noreferrer');
        return true;
    } catch { return false; }
}

export async function shareAsync(text, url) {
    if (!navigator.share) return 'unavailable';
    try {
        const data = {};
        if (text) data.text = text;
        if (url) data.url = url;
        await navigator.share(data);
        return 'presented';
    } catch (err) { return err?.name === 'AbortError' ? 'cancelled' : 'error'; }
}

function triggerDownload(name, bytes, mime) {
    try {
        const url = URL.createObjectURL(new Blob([bytes], { type: mime || 'application/octet-stream' }));
        const a = document.createElement('a');
        a.href = url; a.download = name || 'download.bin';
        document.body.appendChild(a); a.click(); a.remove();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
        return true;
    } catch { return false; }
}
export function downloadBlob(fileName, mv, mimeType) {
    try { return triggerDownload(fileName, mv.slice ? mv.slice() : new Uint8Array(mv.buffer, mv.byteOffset, mv.byteLength), mimeType); }
    catch { return false; }
}
export function isVibrationSupported() { return typeof navigator !== 'undefined' && typeof navigator.vibrate === 'function'; }
export function vibrate(kind) { if (!isVibrationSupported()) return false; try { return Boolean(navigator.vibrate(VIBRATE[kind] ?? 15)); } catch { return false; } }

// --- Storage (cached quota-safe probe), Page Lifecycle Save (bfcache-safe), OPFS ---
function probeSt(prop, cacheField) {
    if (s[cacheField] === true) return true;
    let st;
    try {
        st = window[prop];
        if (!st) return false;
        if (st.length > 0) { s[cacheField] = true; return true; }
        const k = '__ravia_p__';
        st.setItem(k, '1'); st.removeItem(k);
        s[cacheField] = true;
        return true;
    } catch (err) {
        const isQuota = err && (err.name === 'QuotaExceededError' || err.code === 22 || err.code === 1014);
        if (isQuota && st) { try { if (st.length > 0) { s[cacheField] = true; return true; } } catch {} }
        return false;
    }
}
export function isLocalStorageAvailable() { return typeof window !== 'undefined' && probeSt('localStorage', 'lsOk'); }
export function storageGet(k) { try { return window.localStorage.getItem(k); } catch { return null; } }
export function storageSet(k, v) { try { window.localStorage.setItem(k, v); return true; } catch { return false; } }
export function storageRemove(k) { try { window.localStorage.removeItem(k); } catch {} }
export function storageClearPrefix(prefix) {
    try {
        const del = [];
        for (let i = 0; i < window.localStorage.length; i++) { const k = window.localStorage.key(i); if (k?.startsWith(prefix)) del.push(k); }
        for (const k of del) window.localStorage.removeItem(k);
    } catch {}
}
export function isSessionStorageAvailable() { return typeof window !== 'undefined' && probeSt('sessionStorage', 'ssOk'); }
export function sessionStorageGet(k) { try { return window.sessionStorage.getItem(k); } catch { return null; } }
export function sessionStorageSet(k, v) { try { window.sessionStorage.setItem(k, v); return true; } catch { return false; } }
export function sessionStorageRemove(k) { try { window.sessionStorage.removeItem(k); } catch {} }
export function isOpfsAvailable() { return Boolean(navigator.storage?.getDirectory); }

const onPageHide = () => s.saveCb && s.saveCb();
const onVisHide = () => document.visibilityState === 'hidden' && s.saveCb && s.saveCb();
export function setPageLifecycleSaveCallback(cb) {
    s.saveCb = cb;
    if (!s.saveL && typeof window !== 'undefined') {
        s.saveL = true;
        window.addEventListener('pagehide', onPageHide);
        document.addEventListener('visibilitychange', onVisHide);
    }
}
export function clearPageLifecycleSaveCallback() {
    s.saveCb = null;
    if (s.saveL && typeof window !== 'undefined') {
        s.saveL = false;
        window.removeEventListener('pagehide', onPageHide);
        document.removeEventListener('visibilitychange', onVisHide);
    }
}

// --- WebCrypto AES-256-GCM Secure Store (Single-Flight IDB, Sync-Chained Tx, ':' Separator) ---
export function isSecureCryptoAvailable() { return Boolean(globalThis.crypto?.subtle && globalThis.isSecureContext !== false); }
const genAesKey = () => crypto.subtle.generateKey({ name: 'AES-GCM', length: 256 }, false, ['encrypt', 'decrypt']);
const makeAad = (svc, acc) => new TextEncoder().encode(`ravia-secure-v1:${svc}\0${acc}`);
const secKey = (svc, acc) => `${SEC_PREFIX}${encodeURIComponent(svc)}:${encodeURIComponent(acc)}`;

function openSecDb() {
    if (secDbPromise) return secDbPromise;
    secDbPromise = new Promise((res, rej) => {
        if (typeof indexedDB === 'undefined') { secDbPromise = null; rej(new Error('no_idb')); return; }
        const req = indexedDB.open(SEC_DB, 1);
        req.onupgradeneeded = () => {
            const db = req.result;
            if (!db.objectStoreNames.contains(SEC_TAB)) db.createObjectStore(SEC_TAB, { keyPath: 'id' });
            if (!db.objectStoreNames.contains(SEC_MASTER)) db.createObjectStore(SEC_MASTER);
            if (!db.objectStoreNames.contains(SEC_DATA)) db.createObjectStore(SEC_DATA);
        };
        req.onblocked = () => { secDbPromise = null; rej(new Error('idb_blocked')); };
        req.onerror = () => { secDbPromise = null; rej(req.error || new Error('idb_open_failed')); };
        req.onsuccess = () => {
            const db = req.result;
            db.onversionchange = () => { db.close(); secDbPromise = null; sessionKeyPromise = null; };
            db.onclose = () => { secDbPromise = null; sessionKeyPromise = null; };
            res(db);
        };
    }).catch((err) => { secDbPromise = null; throw err; });
    return secDbPromise;
}

function idbRead(db, storeName, key) {
    return new Promise((res, rej) => {
        const tx = db.transaction(storeName, 'readonly');
        const req = tx.objectStore(storeName).get(key);
        req.onsuccess = () => res(req.result);
        req.onerror = () => rej(req.error);
        tx.onabort = () => rej(tx.error || new Error('tx_abort'));
    });
}

function idbWriteTx(db, storeName, fn) {
    return new Promise((res, rej) => {
        const tx = db.transaction(storeName, 'readwrite');
        let result;
        tx.oncomplete = () => res(result);
        tx.onabort = () => rej(tx.error || new Error('tx_abort'));
        tx.onerror = () => rej(tx.error || new Error('tx_error'));
        try { fn(tx.objectStore(storeName), (v) => { result = v; }); } catch (e) { try { tx.abort(); } catch {} rej(e); }
    });
}

function wipeOrphanedSec() {
    try {
        const del = [];
        for (let i = 0; i < window.sessionStorage.length; i++) { const k = window.sessionStorage.key(i); if (k?.startsWith(SEC_PREFIX)) del.push(k); }
        for (const k of del) window.sessionStorage.removeItem(k);
    } catch {}
}

function getSessionKey() {
    if (sessionKeyPromise) return sessionKeyPromise;
    sessionKeyPromise = (async () => {
        try {
            const db = await openSecDb();
            const existingTabId = sessionStorageGet(SEC_TAB_KEY);
            if (existingTabId) {
                const hit = await idbWriteTx(db, SEC_TAB, (store, setRes) => {
                    const g = store.get(existingTabId);
                    g.onsuccess = () => {
                        const rec = g.result;
                        if (rec?.key) { rec.lastUsed = Date.now(); store.put(rec); setRes(rec.key); }
                    };
                });
                if (hit) return hit;
            }
            const newKey = await genAesKey();
            const tabId = Array.from(crypto.getRandomValues(new Uint8Array(16)), (b) => b.toString(16).padStart(2, '0')).join('');
            wipeOrphanedSec();
            await idbWriteTx(db, SEC_TAB, (store) => {
                store.put({ id: tabId, key: newKey, lastUsed: Date.now() });
                const allReq = store.getAll();
                allReq.onsuccess = () => {
                    const all = allReq.result || [];
                    if (all.length > MAX_TAB_RING) {
                        all.sort((a, b) => (a.lastUsed || 0) - (b.lastUsed || 0));
                        for (let i = 0; i < all.length - MAX_TAB_RING; i++) store.delete(all[i].id);
                    }
                };
            });
            sessionStorageSet(SEC_TAB_KEY, tabId);
            return newKey;
        } catch {
            if (!s.memKey) { wipeOrphanedSec(); s.memKey = await genAesKey(); }
            return s.memKey;
        }
    })().catch((err) => { sessionKeyPromise = null; throw err; });
    return sessionKeyPromise;
}

async function getMasterKey(db) {
    const existing = await idbRead(db, SEC_MASTER, 'master');
    if (existing) return existing;
    const candidate = await genAesKey();
    try {
        return await idbWriteTx(db, SEC_MASTER, (store, setRes) => {
            const g = store.get('master');
            g.onsuccess = () => {
                if (g.result) { setRes(g.result); return; }
                store.add(candidate, 'master');
                setRes(candidate);
            };
        });
    } catch (err) {
        if (err?.name === 'ConstraintError') return await idbRead(db, SEC_MASTER, 'master');
        throw err;
    }
}

async function encryptSec(key, svc, acc, secret) {
    const iv = crypto.getRandomValues(new Uint8Array(12));
    const ct = new Uint8Array(await crypto.subtle.encrypt({ name: 'AES-GCM', iv, additionalData: makeAad(svc, acc) }, key, new TextEncoder().encode(secret)));
    const out = new Uint8Array(12 + ct.length);
    out.set(iv, 0); out.set(ct, 12);
    return uint8ToB64(out);
}
async function decryptSec(key, svc, acc, b64) {
    const raw = b64ToUint8(b64);
    if (raw.length < 13) throw new Error('corrupt');
    const pt = await crypto.subtle.decrypt({ name: 'AES-GCM', iv: raw.subarray(0, 12), additionalData: makeAad(svc, acc) }, key, raw.subarray(12));
    return new TextDecoder().decode(pt);
}

export async function secureStoreGetAsync(mode, svc, acc) {
    if (!isSecureCryptoAvailable()) return 'unavailable';
    const k = secKey(svc, acc);
    if (mode === 'persistent') {
        let db;
        try { db = await openSecDb(); } catch { return 'unavailable'; }
        try {
            const key = await getMasterKey(db);
            const val = await idbRead(db, SEC_DATA, k);
            return val ? 'ok:' + await decryptSec(key, svc, acc, val) : 'not_found';
        } catch (err) { return 'error:' + (err?.message || 'decrypt_failed'); }
    }
    if (!isSessionStorageAvailable()) return 'unavailable';
    const val = sessionStorageGet(k);
    if (val === null) return 'not_found';
    try {
        const key = await getSessionKey();
        const cur = sessionStorageGet(k);
        if (cur === null) return 'not_found';
        return 'ok:' + await decryptSec(key, svc, acc, cur);
    } catch (err) { return 'error:' + (err?.message || 'decrypt_failed'); }
}

export async function secureStoreSetAsync(mode, svc, acc, secret) {
    if (!isSecureCryptoAvailable()) return 'unavailable';
    const k = secKey(svc, acc);
    if (mode === 'persistent') {
        let db;
        try { db = await openSecDb(); } catch { return 'unavailable'; }
        try {
            const key = await getMasterKey(db);
            const enc = await encryptSec(key, svc, acc, secret);
            await idbWriteTx(db, SEC_DATA, (store) => store.put(enc, k));
            return 'ok';
        } catch (err) { return 'error:' + (err?.message || 'encrypt_failed'); }
    }
    if (!isSessionStorageAvailable()) return 'unavailable';
    try {
        const key = await getSessionKey();
        const enc = await encryptSec(key, svc, acc, secret);
        return sessionStorageSet(k, enc) ? 'ok' : 'error:QuotaExceededError';
    } catch (err) { return 'error:' + (err?.message || 'encrypt_failed'); }
}

export async function secureStoreRemoveAsync(mode, svc, acc) {
    if (!isSecureCryptoAvailable()) return 'unavailable';
    const k = secKey(svc, acc);
    if (mode === 'persistent') {
        let db;
        try { db = await openSecDb(); } catch { return 'unavailable'; }
        try {
            const removed = await idbWriteTx(db, SEC_DATA, (store, setRes) => {
                const g = store.get(k);
                g.onsuccess = () => {
                    if (!g.result) { setRes(false); return; }
                    store.delete(k);
                    setRes(true);
                };
            });
            return removed ? 'ok' : 'not_found';
        } catch (err) { return 'error:' + (err?.message || 'remove_failed'); }
    }
    if (!isSessionStorageAvailable()) return 'unavailable';
    if (sessionStorageGet(k) === null) return 'not_found';
    sessionStorageRemove(k);
    return 'ok';
}

// --- OIDC PKCE Popup (strict origin + segment boundary + COOP BroadcastChannel) & WebAuthn ---
export function completeAuthCallback() {
    if (!window?.location) return;
    const payload = { type: 'ravia-auth-callback', url: window.location.href };
    try { if (window.opener && !window.opener.closed) window.opener.postMessage(payload, window.location.origin); } catch {}
    try { if (typeof BroadcastChannel !== 'undefined') { const bc = new BroadcastChannel('ravia-auth-callback'); bc.postMessage(payload); bc.close(); } } catch {}
    try { window.close(); } catch {}
}

function matchesCallbackPath(candPath, expPath) {
    if (!expPath || candPath === expPath) return true;
    return expPath.endsWith('/') ? candPath.startsWith(expPath) : (candPath.startsWith(expPath) && candPath[expPath.length] === '/');
}

export function startOAuthPopupAsync(opId, authorizeUrl, expectedOrigin, callbackPathPrefix, timeoutMs) {
    return new Promise((resolve) => {
        const w = 520, h = 680;
        const left = Math.max(0, Math.round((window.screenX || 0) + ((window.outerWidth || 1024) - w) / 2));
        const top = Math.max(0, Math.round((window.screenY || 0) + ((window.outerHeight || 768) - h) / 2));
        const popup = window.open(authorizeUrl, 'ravia_auth', `popup,width=${w},height=${h},left=${left},top=${top}`);
        if (!popup) { resolve('popup_blocked'); return; }

        let settled = false, pollId = null, timerId = null, bc = null, sawRealPage = false;
        const expOrg = expectedOrigin.toLowerCase();
        const done = (res) => {
            if (settled) return;
            settled = true;
            pendingOps.delete(opId);
            window.removeEventListener('message', onMsg);
            if (bc) { bc.close(); bc = null; }
            if (pollId !== null) clearInterval(pollId);
            if (timerId !== null) clearTimeout(timerId);
            resolve(res);
        };
        const accept = (url) => {
            try {
                const u = new URL(url);
                if (u.origin.toLowerCase() !== expOrg || !matchesCallbackPath(u.pathname, callbackPathPrefix)) return;
                try { popup.close(); } catch {}
                done('ok:' + u.href);
            } catch {}
        };
        const onMsg = (ev) => { if (ev?.origin?.toLowerCase() === expOrg && ev.data?.type === 'ravia-auth-callback' && typeof ev.data.url === 'string') accept(ev.data.url); };
        window.addEventListener('message', onMsg);
        if (typeof BroadcastChannel !== 'undefined') {
            bc = new BroadcastChannel('ravia-auth-callback');
            bc.onmessage = (ev) => { if (ev.data?.type === 'ravia-auth-callback' && typeof ev.data.url === 'string') accept(ev.data.url); };
        }
        if (!globalThis.crossOriginIsolated) {
            pollId = setInterval(() => {
                if (!popup.closed) {
                    try { if (popup.location.href === 'about:blank') return; } catch {}
                    sawRealPage = true;
                    return;
                }
                if (!sawRealPage) { clearInterval(pollId); pollId = null; return; }
                done('cancelled');
            }, 300);
        }
        timerId = setTimeout(() => { try { popup.close(); } catch {} done('timeout'); }, Math.max(5000, timeoutMs || 300000));
        pendingOps.set(opId, () => { try { popup.close(); } catch {} done('cancelled'); });
    });
}

export async function isWebAuthnAvailableAsync() {
    if (!globalThis.PublicKeyCredential?.isUserVerifyingPlatformAuthenticatorAvailable) return false;
    try { return await PublicKeyCredential.isUserVerifyingPlatformAuthenticatorAvailable(); } catch { return false; }
}
export function authenticateWebAuthnAsync(reason) { return authenticateWebAuthnExAsync(0, reason, '', '', '', '', true, false); }

export async function authenticateWebAuthnExAsync(opId, reason, rpId, rpName, challengeB64, allowCsv, allowFallback, allowEnroll) {
    if (!globalThis.PublicKeyCredential || !navigator.credentials) return 'unavailable';
    const ac = new AbortController();
    if (opId) pendingOps.set(opId, () => ac.abort());
    try {
        const challenge = challengeB64 ? urlBase64ToUint8Array(challengeB64) : crypto.getRandomValues(new Uint8Array(32));
        let credIds = allowCsv ? allowCsv.split(',').filter(Boolean) : [];
        const localKey = 'ravia.webauthn.credId', uv = allowFallback ? 'preferred' : 'required';
        if (credIds.length === 0 && allowEnroll) {
            const cached = storageGet(localKey);
            if (cached) credIds = [cached];
            else {
                const created = await navigator.credentials.create({
                    signal: ac.signal,
                    publicKey: {
                        challenge, rp: { id: rpId || window.location.hostname, name: rpName || document.title || 'Ravia App' },
                        user: { id: crypto.getRandomValues(new Uint8Array(16)), name: 'local', displayName: reason || 'User' },
                        pubKeyCredParams: [{ type: 'public-key', alg: -7 }, { type: 'public-key', alg: -257 }],
                        authenticatorSelection: { authenticatorAttachment: 'platform', userVerification: uv }, timeout: 60000,
                    },
                });
                if (created?.rawId) { storageSet(localKey, uint8ToB64Url(new Uint8Array(created.rawId))); return 'succeeded'; }
            }
        }
        const opts = { challenge, userVerification: uv, timeout: 60000 };
        if (rpId) opts.rpId = rpId;
        if (credIds.length > 0) opts.allowCredentials = credIds.map((id) => ({ type: 'public-key', id: urlBase64ToUint8Array(id) }));
        await navigator.credentials.get({ signal: ac.signal, publicKey: opts });
        return 'succeeded';
    } catch (err) {
        if (ac.signal.aborted || err?.name === 'NotAllowedError' || err?.name === 'AbortError') return 'cancelled';
        return (err?.name === 'SecurityError' || err?.name === 'NotSupportedError') ? 'unavailable' : 'failed';
    } finally { if (opId) pendingOps.delete(opId); }
}

// --- File System Access API (valid MIME + fallback + opId) + Attached <input type="file"> ---
export function canSaveFile() { return typeof window !== 'undefined' && (typeof window.showSaveFilePicker === 'function' || typeof Blob !== 'undefined'); }
export function supportsDirectoryPicker() { return typeof window !== 'undefined' && typeof window.showDirectoryPicker === 'function'; }
function regHandle(kind, name, entry) {
    const path = `ravia-file://${kind}/${++s.hId}/${(name || 'file').replace(/[^A-Za-z0-9._-]/g, '_')}`;
    fileHandles.set(path, entry);
    return path;
}
function buildFsaTypes(accept) {
    if (!accept) return undefined;
    const exts = accept.split(',').map((x) => x.trim()).filter((x) => /^\.[A-Za-z0-9+.-]{1,16}$/.test(x) && x !== '.*');
    return exts.length > 0 ? [{ description: 'Files', accept: { 'application/octet-stream': exts } }] : undefined;
}
export function openFilePickerAsync(allowMultiple, accept) { return openFilePickerExAsync(0, allowMultiple, false, true, accept); }

export async function openFilePickerExAsync(opId, allowMultiple, chooseDirs, chooseFiles, accept) {
    let aborted = false;
    if (opId) pendingOps.set(opId, () => { aborted = true; });
    try {
        if (chooseDirs && !chooseFiles && typeof window.showDirectoryPicker === 'function') {
            try {
                const d = await window.showDirectoryPicker();
                return aborted ? '' : regHandle('dir', d.name, { kind: 'dir', handle: d });
            } catch (err) { if (aborted || err?.name === 'AbortError') return ''; }
        }
        if (typeof window.showOpenFilePicker === 'function' && !chooseDirs) {
            try {
                const opts = { multiple: Boolean(allowMultiple) };
                const types = buildFsaTypes(accept);
                if (types) opts.types = types;
                const handles = await window.showOpenFilePicker(opts);
                return aborted ? '' : handles.map((h) => regHandle('open', h.name, { kind: 'fsa', handle: h })).join('\n');
            } catch (err) { if (aborted || err?.name === 'AbortError') return ''; }
        }
    } finally { if (opId) pendingOps.delete(opId); }
    if (aborted) return '';

    return new Promise((resolve) => {
        const input = document.createElement('input');
        input.type = 'file'; input.multiple = Boolean(allowMultiple);
        input.style.cssText = 'position:fixed;left:-9999px;top:-9999px;opacity:0;pointer-events:none';
        if (chooseDirs && !chooseFiles) input.webkitdirectory = true;
        if (accept) input.accept = accept;
        document.body.appendChild(input);
        s.fileInput = input;
        let done = false, ft = null;
        const hasNativeCancel = 'oncancel' in input;
        const finish = (val) => {
            if (done) return; done = true;
            if (opId) pendingOps.delete(opId);
            if (ft !== null) clearTimeout(ft);
            if (!hasNativeCancel) window.removeEventListener('focus', onFocus);
            input.remove();
            if (s.fileInput === input) s.fileInput = null;
            resolve(val);
        };
        const onFocus = () => { ft = setTimeout(() => { if (!input.files?.length) finish(''); }, 1000); };
        input.onchange = () => finish(Array.from(input.files || []).map((f) => regHandle('open', f.name, { kind: 'file', file: f })).join('\n'));
        if (hasNativeCancel) input.oncancel = () => finish('');
        else window.addEventListener('focus', onFocus, { once: true });
        if (opId) pendingOps.set(opId, () => finish(''));
        input.click();
    });
}

export async function saveFilePickerAsync(opId, defaultName, accept, allowBlobFallback) {
    let aborted = false;
    if (opId) pendingOps.set(opId, () => { aborted = true; });
    try {
        if (typeof window.showSaveFilePicker === 'function') {
            try {
                const opts = {};
                if (defaultName) opts.suggestedName = defaultName;
                const types = buildFsaTypes(accept);
                if (types) opts.types = types;
                const h = await window.showSaveFilePicker(opts);
                return aborted ? '' : regHandle('save', h.name || defaultName || 'file', { kind: 'fsa-save', handle: h });
            } catch (err) { if (aborted || err?.name === 'AbortError') return ''; }
        }
    } finally { if (opId) pendingOps.delete(opId); }
    if (aborted) return '';
    return allowBlobFallback ? regHandle('blob-save', defaultName || 'download.bin', { kind: 'blob-save', name: defaultName || 'download.bin' }) : '';
}

export async function readVirtualFileAsync(path) {
    const e = fileHandles.get(path);
    if (!e) return null;
    try { const f = e.kind === 'fsa' ? await e.handle.getFile() : e.file; return f ? uint8ToB64(new Uint8Array(await f.arrayBuffer())) : null; } catch { return null; }
}
export async function writeVirtualFileAsync(path, bytes, mime) {
    const e = fileHandles.get(path);
    if (!e) return false;
    try {
        if (e.kind === 'fsa-save') { const w = await e.handle.createWritable(); await w.write(bytes); await w.close(); return true; }
        return e.kind === 'blob-save' ? triggerDownload(e.name, bytes, mime) : false;
    } catch { return false; }
}
export function releaseVirtualFile(path) { fileHandles.delete(path); }

// --- Connectivity, Geolocation (monotonic watchId >= 1), WakeLock (gen-guarded), Notifications, Permissions, App/Device, Sensors ---
export function isOnline() { return navigator.onLine !== false; }
const getConn = () => navigator.connection || navigator.mozConnection || navigator.webkitConnection;

export function getConnectivityBits() {
    if (!isOnline()) return 0;
    const c = getConn();
    const map = { wifi: 2, cellular: 4, ethernet: 8, bluetooth: 16 };
    const mask = (c && map[c.type]) || 1;
    const constrained = Boolean(c && (c.saveData || c.effectiveType === 'slow-2g' || c.effectiveType === '2g'));
    return mask | (constrained ? (1 << 16) : 0);
}
const emitConn = () => { if (!s.connCb) return; const b = getConnectivityBits(); s.connCb(isOnline(), b & 0xFFFF, (b & (1 << 16)) !== 0); };

export function setConnectivityCallback(cb) {
    s.connCb = cb;
    if (!s.connL && typeof window !== 'undefined') {
        s.connL = true;
        window.addEventListener('online', emitConn);
        window.addEventListener('offline', emitConn);
        getConn()?.addEventListener?.('change', emitConn);
    }
}
export function clearConnectivityCallback() {
    s.connCb = null;
    if (s.connL && typeof window !== 'undefined') {
        s.connL = false;
        window.removeEventListener('online', emitConn);
        window.removeEventListener('offline', emitConn);
        getConn()?.removeEventListener?.('change', emitConn);
    }
}

export function isGeolocationSupported() { return Boolean(navigator.geolocation); }
export function setGeolocationCallback(cb) { s.geoCb = cb; }
export function clearGeolocationCallback() { s.geoCb = null; }
export function getCurrentPositionAsync(opId, highAcc, timeoutMs, maxAgeMs) {
    if (!navigator.geolocation) return Promise.resolve('unavailable');
    return new Promise((resolve) => {
        let settled = false;
        const done = (v) => { if (settled) return; settled = true; pendingOps.delete(opId); resolve(v); };
        const n = (v) => (typeof v === 'number' && !Number.isNaN(v) ? String(v) : '');
        pendingOps.set(opId, () => done('cancelled'));
        navigator.geolocation.getCurrentPosition(
            (p) => { const c = p.coords; done(`ok:${c.latitude}|${c.longitude}|${n(c.altitude)}|${n(c.accuracy)}|${n(c.heading)}|${n(c.speed)}|${p.timestamp || 0}|0`); },
            (e) => done(e.code === 1 ? 'denied' : e.code === 2 ? 'disabled' : e.code === 3 ? 'timeout' : 'error:' + e.message),
            { enableHighAccuracy: Boolean(highAcc), timeout: timeoutMs || 15000, maximumAge: maxAgeMs || 0 });
    });
}
export function startGeolocationWatch(highAcc, timeoutMs) {
    if (!navigator.geolocation) return 0;
    const watchId = ++s.wId;
    const buf = new Float64Array(8);
    const rawId = navigator.geolocation.watchPosition(
        (p) => {
            const c = p.coords;
            buf[0] = c.latitude; buf[1] = c.longitude;
            buf[2] = typeof c.altitude === 'number' ? c.altitude : Number.NaN;
            buf[3] = typeof c.accuracy === 'number' ? c.accuracy : Number.NaN;
            buf[4] = typeof c.heading === 'number' ? c.heading : Number.NaN;
            buf[5] = typeof c.speed === 'number' ? c.speed : Number.NaN;
            buf[6] = p.timestamp || 0; buf[7] = 0;
            if (geoFixes.has(watchId) && s.geoCb) s.geoCb(watchId, 0);
        },
        (e) => { if (geoFixes.has(watchId) && s.geoCb) s.geoCb(watchId, e?.code || 2); },
        { enableHighAccuracy: Boolean(highAcc), timeout: timeoutMs || 30000, maximumAge: 0 });
    geoFixes.set(watchId, { rawId, buf });
    return watchId;
}
export function readGeolocationFix(watchId, mv) { const e = geoFixes.get(watchId); if (!e) return false; mv.set(e.buf); return true; }
export function stopGeolocationWatch(watchId) {
    const e = geoFixes.get(watchId);
    if (e) { geoFixes.delete(watchId); navigator.geolocation?.clearWatch(e.rawId); }
    if (geoFixes.size === 0) s.geoCb = null;
}

export function isWakelockSupported() { return Boolean(navigator.wakeLock?.request); }
async function acquireWl(gen) {
    if (!s.wlWant || s.wlPending || s.wl || !isWakelockSupported() || document.visibilityState === 'hidden') return;
    s.wlPending = true;
    try {
        const wl = await navigator.wakeLock.request('screen');
        if (!s.wlWant || gen !== s.wlGen) { wl.release().catch(() => {}); return; }
        s.wl = wl;
        wl.onrelease = () => { if (s.wl === wl) { s.wl = null; s.wlCb?.(false); } };
        s.wlCb?.(true);
    } catch { if (gen === s.wlGen) s.wlCb?.(false); } finally {
        s.wlPending = false;
        if (s.wlWant && !s.wl && gen !== s.wlGen) acquireWl(s.wlGen);
    }
}
const onWlVis = () => { if (document.visibilityState === 'visible' && s.wlWant && !s.wl) acquireWl(s.wlGen); };
export function requestWakelock(cb) {
    const gen = ++s.wlGen;
    s.wlWant = true; s.wlCb = cb;
    if (!s.wlVis && typeof document !== 'undefined') { s.wlVis = true; document.addEventListener('visibilitychange', onWlVis); }
    acquireWl(gen);
}
export function releaseWakelock() {
    ++s.wlGen; s.wlWant = false; s.wlCb = null;
    if (s.wlVis && typeof document !== 'undefined') { s.wlVis = false; document.removeEventListener('visibilitychange', onWlVis); }
    const wl = s.wl; s.wl = null; wl?.release().catch(() => {});
}

export function isNotificationsSupported() { return typeof Notification !== 'undefined'; }
export function getNotificationPermission() { return isNotificationsSupported() ? Notification.permission : 'unavailable'; }
export async function requestNotificationPermissionAsync() {
    if (!isNotificationsSupported()) return 'unavailable';
    try { return await Notification.requestPermission(); } catch { return 'denied'; }
}
export function showNotification(id, title, body, silent) {
    if (!isNotificationsSupported()) return 'unavailable';
    if (Notification.permission !== 'granted') return 'denied';
    try {
        activeNotifs.get(id)?.close();
        const n = new Notification(title, { body: body || '', tag: id, silent: Boolean(silent) });
        n.onclose = () => { if (activeNotifs.get(id) === n) activeNotifs.delete(id); };
        activeNotifs.set(id, n);
        return 'delivered';
    } catch (err) { return err?.message || 'error'; }
}
export function cancelNotification(id) {
    const n = activeNotifs.get(id); if (!n) return false;
    activeNotifs.delete(id); try { n.close(); } catch {} return true;
}

export function getAppInfoRaw() {
    const dark = window.matchMedia?.('(prefers-color-scheme: dark)').matches ? '1' : '0';
    const rtl = typeof document !== 'undefined' && (document.documentElement.dir === 'rtl' || getComputedStyle(document.documentElement).direction === 'rtl') ? '1' : '0';
    return `${window.location?.hostname || ''}\x1f${typeof document !== 'undefined' ? document.title || '' : ''}\x1f${dark}\x1f${rtl}`;
}
export function getDeviceInfoRaw() {
    const uad = navigator.userAgentData;
    return `${uad?.platform || navigator.platform || ''}\x1f${uad?.mobile ? '1' : '0'}\x1f${navigator.userAgent || ''}\x1f${navigator.vendor || ''}\x1f${navigator.maxTouchPoints || 0}\x1f${window.screen?.width || 0}\x1f${navigator.webdriver ? '1' : '0'}`;
}

export async function queryPermissionAsync(name) {
    if (!navigator.permissions?.query) return 'unavailable';
    try { return (await navigator.permissions.query({ name })).state || 'prompt'; } catch { return 'unavailable'; }
}
export async function requestMediaPermissionAsync(audio, video) {
    if (!navigator.mediaDevices?.getUserMedia) return 'unavailable';
    try {
        const stream = await navigator.mediaDevices.getUserMedia({ audio: Boolean(audio), video: Boolean(video) });
        for (const t of stream.getTracks()) t.stop();
        return 'granted';
    } catch (err) { return err?.name === 'NotAllowedError' ? 'denied' : 'unavailable'; }
}
export async function requestMotionSensorPermissionAsync() {
    try {
        const reqs = [];
        if (typeof globalThis.DeviceMotionEvent?.requestPermission === 'function') reqs.push(globalThis.DeviceMotionEvent.requestPermission());
        if (typeof globalThis.DeviceOrientationEvent?.requestPermission === 'function') reqs.push(globalThis.DeviceOrientationEvent.requestPermission());
        if (reqs.length === 0) return 'granted';
        const results = await Promise.all(reqs);
        return results.every((r) => r === 'granted') ? 'granted' : 'denied';
    } catch { return 'denied'; }
}

export function isSensorApiSupported(k) { return (k === 0 || k === 1) ? typeof DeviceMotionEvent !== 'undefined' : (k === 4 || k === 5) ? typeof DeviceOrientationEvent !== 'undefined' : false; }
export function setSensorCallback(cb) { s.sensCb = cb; }
export function clearSensorCallback() { s.sensCb = null; }
function emitSens(k, a, b, c) {
    let buf = sensorSamples.get(k);
    if (!buf) { buf = new Float64Array(3); sensorSamples.set(k, buf); }
    buf[0] = a; buf[1] = b; buf[2] = c;
    if (s.sensCb) s.sensCb(k);
}
export function readSensorSample(k, mv) { const buf = sensorSamples.get(k); if (!buf) return false; mv.set(buf); return true; }
function onMot(e) {
    if (!s.sensCb) return;
    if (sensorActive.has(0) && e.accelerationIncludingGravity) { const a = e.accelerationIncludingGravity; emitSens(0, (a.x || 0) / 9.80665, (a.y || 0) / 9.80665, (a.z || 0) / 9.80665); }
    if (sensorActive.has(1) && e.rotationRate) { const r = e.rotationRate, f = Math.PI / 180; emitSens(1, (r.beta || 0) * f, (r.gamma || 0) * f, (r.alpha || 0) * f); }
}
function onOri(e) {
    if (!s.sensCb) return;
    if (sensorActive.has(4)) emitSens(4, typeof e.webkitCompassHeading === 'number' ? e.webkitCompassHeading : (360 - (e.alpha || 0)) % 360, 0, 0);
    if (sensorActive.has(5)) emitSens(5, e.alpha || 0, e.beta || 0, e.gamma || 0);
}
export function startSensorStream(k) {
    if (!isSensorApiSupported(k)) return false;
    sensorActive.add(k);
    if ((k === 0 || k === 1) && !s.motL) { s.motL = true; window.addEventListener('devicemotion', onMot); }
    if ((k === 4 || k === 5) && !s.oriL) { s.oriL = true; window.addEventListener('deviceorientation', onOri); }
    return true;
}
export function stopSensorStream(k) {
    sensorActive.delete(k);
    sensorSamples.delete(k);
    if (s.motL && !sensorActive.has(0) && !sensorActive.has(1)) { s.motL = false; window.removeEventListener('devicemotion', onMot); }
    if (s.oriL && !sensorActive.has(4) && !sensorActive.has(5)) { s.oriL = false; window.removeEventListener('deviceorientation', onOri); }
    if (sensorActive.size === 0) s.sensCb = null;
}

// --- Web Push (VAPID) & Base64 Helpers ---
export async function pushSubscribeAsync(vapidKey) {
    if (!('serviceWorker' in navigator) || !('PushManager' in window)) return '';
    try {
        const reg = await navigator.serviceWorker.ready;
        const sub = await reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: urlBase64ToUint8Array(vapidKey) });
        const j = sub.toJSON();
        return `${sub.endpoint}|${j.keys?.p256dh || ''}|${j.keys?.auth || ''}`;
    } catch { return ''; }
}
export async function pushUnsubscribeAsync() {
    if (!('serviceWorker' in navigator)) return false;
    try { const sub = await (await navigator.serviceWorker.ready).pushManager.getSubscription(); return sub ? await sub.unsubscribe() : false; } catch { return false; }
}
const urlBase64ToUint8Array = (str) => b64ToUint8((str + '='.repeat((4 - (str.length % 4)) % 4)).replace(/-/g, '+').replace(/_/g, '/'));
const b64ToUint8 = (b64) => { const raw = atob(b64), out = new Uint8Array(raw.length); for (let i = 0; i < raw.length; i++) out[i] = raw.charCodeAt(i); return out; };
const uint8ToB64 = (bytes) => { let out = ''; for (let i = 0; i < bytes.length; i++) out += String.fromCharCode(bytes[i]); return btoa(out); };
const uint8ToB64Url = (bytes) => uint8ToB64(bytes).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/g, '');
