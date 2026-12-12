// Ravia UI Browser Bridges ES Module (zero IJSRuntime; invoked via .NET [JSImport]).
// Supports bfcache-safe dirty-only beforeunload, history.replaceState/popstate,
// BroadcastChannel, PushManager VAPID, Blob download, window.print, clipboard,
// localStorage, navigator.onLine, navigator.share, and WebAuthn.

const channels = new Map();
let beforeUnloadAttached = false;
let lastClipboardText = '';
let onPopStateCb = null;
let onBroadcastCb = null;
let onOnlineCb = null;
let windowListenersAttached = false;

function handlePopState(e) {
    if (!onPopStateCb) return;
    const url = historyGetCurrentUrl();
    const idx = e && e.state && typeof e.state.raviaIdx === 'number' ? e.state.raviaIdx : 0;
    onPopStateCb(url, idx);
}

function handleOnlineChange() {
    if (onOnlineCb) onOnlineCb(navigator.onLine !== false);
}

export function setBridgeCallbacks(onPopState, onBroadcast, onOnline) {
    onPopStateCb = onPopState;
    onBroadcastCb = onBroadcast;
    onOnlineCb = onOnline;
    if (!windowListenersAttached && typeof window !== 'undefined') {
        windowListenersAttached = true;
        window.addEventListener('popstate', handlePopState);
        window.addEventListener('online', handleOnlineChange);
        window.addEventListener('offline', handleOnlineChange);
    }
}

export function broadcastListen(channelName) {
    if (typeof BroadcastChannel === 'undefined' || !channelName) return;
    let ch = channels.get(channelName);
    if (!ch) {
        ch = new BroadcastChannel(channelName);
        ch.onmessage = (ev) => {
            if (onBroadcastCb) {
                onBroadcastCb(channelName, typeof ev.data === 'string' ? ev.data : String(ev.data ?? ''));
            }
        };
        channels.set(channelName, ch);
    }
}

function onBeforeUnload(e) {
    e.preventDefault();
    e.returnValue = '';
    return '';
}

export function setBeforeUnloadAttached(attached) {
    const want = Boolean(attached);
    if (want === beforeUnloadAttached) return;
    beforeUnloadAttached = want;
    if (want) {
        window.addEventListener('beforeunload', onBeforeUnload);
    } else {
        window.removeEventListener('beforeunload', onBeforeUnload);
    }
}

export function printDocument(jobName, textContent, landscape) {
    const prevTitle = document.title;
    if (jobName) document.title = jobName;
    try {
        window.print();
        return true;
    } catch {
        return false;
    } finally {
        document.title = prevTitle;
    }
}

export function clipboardWrite(text) {
    lastClipboardText = text || '';
    if (navigator.clipboard && navigator.clipboard.writeText) {
        navigator.clipboard.writeText(lastClipboardText).catch(() => {});
    }
}

export function clipboardRead() {
    return lastClipboardText;
}

export function storageGet(key) {
    try {
        return window.localStorage.getItem(key);
    } catch {
        return null;
    }
}

export function storageSet(key, value) {
    try {
        window.localStorage.setItem(key, value);
    } catch {}
}

export function storageRemove(key) {
    try {
        window.localStorage.removeItem(key);
    } catch {}
}

export function storageClearPrefix(prefix) {
    try {
        const toDelete = [];
        for (let i = 0; i < window.localStorage.length; i++) {
            const k = window.localStorage.key(i);
            if (k && k.startsWith(prefix)) toDelete.push(k);
        }
        for (const k of toDelete) window.localStorage.removeItem(k);
    } catch {}
}

export function isOnline() {
    return navigator.onLine !== false;
}

export function openUrl(url) {
    try {
        window.open(url, '_blank', 'noopener,noreferrer');
        return true;
    } catch {
        return false;
    }
}

export async function shareAsync(text, url) {
    if (!navigator.share) return 'unavailable';
    try {
        const data = {};
        if (text) data.text = text;
        if (url) data.url = url;
        await navigator.share(data);
        return 'presented';
    } catch (err) {
        return err && err.name === 'AbortError' ? 'cancelled' : 'error';
    }
}

export function openFilePickerAsync(allowMultiple, accept) {
    return new Promise((resolve) => {
        const input = document.createElement('input');
        input.type = 'file';
        input.multiple = Boolean(allowMultiple);
        if (accept) input.accept = accept;
        input.onchange = () => {
            const names = Array.from(input.files || []).map((f) => f.name);
            resolve(names.join('\n'));
        };
        input.oncancel = () => resolve('');
        input.click();
    });
}

export function downloadBlob(fileName, memoryView, mimeType) {
    try {
        const bytes = memoryView.slice ? memoryView.slice() : new Uint8Array(memoryView.buffer, memoryView.byteOffset, memoryView.byteLength);
        const blob = new Blob([bytes], { type: mimeType || 'application/octet-stream' });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = fileName;
        document.body.appendChild(a);
        a.click();
        a.remove();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
        return true;
    } catch {
        return false;
    }
}

export async function isWebAuthnAvailableAsync() {
    if (!globalThis.PublicKeyCredential || !PublicKeyCredential.isUserVerifyingPlatformAuthenticatorAvailable) {
        return false;
    }
    try {
        return await PublicKeyCredential.isUserVerifyingPlatformAuthenticatorAvailable();
    } catch {
        return false;
    }
}

export async function authenticateWebAuthnAsync(reason) {
    if (!globalThis.PublicKeyCredential || !navigator.credentials) return 'unavailable';
    try {
        const challenge = new Uint8Array(32);
        crypto.getRandomValues(challenge);
        await navigator.credentials.get({
            publicKey: {
                challenge,
                userVerification: 'required',
                timeout: 60000,
            },
        });
        return 'succeeded';
    } catch (err) {
        return err && err.name === 'NotAllowedError' ? 'cancelled' : 'failed';
    }
}

export async function pushSubscribeAsync(vapidPublicKey) {
    if (!('serviceWorker' in navigator) || !('PushManager' in window)) return '';
    try {
        const reg = await navigator.serviceWorker.ready;
        const sub = await reg.pushManager.subscribe({
            userVisibleOnly: true,
            applicationServerKey: urlBase64ToUint8Array(vapidPublicKey),
        });
        const json = sub.toJSON();
        const p256dh = json.keys && json.keys.p256dh ? json.keys.p256dh : '';
        const auth = json.keys && json.keys.auth ? json.keys.auth : '';
        return `${sub.endpoint}|${p256dh}|${auth}`;
    } catch {
        return '';
    }
}

export async function pushUnsubscribeAsync() {
    if (!('serviceWorker' in navigator)) return false;
    try {
        const reg = await navigator.serviceWorker.ready;
        const sub = await reg.pushManager.getSubscription();
        return sub ? await sub.unsubscribe() : false;
    } catch {
        return false;
    }
}

export function historyPushState(url, title, index) {
    window.history.pushState({ raviaIdx: index }, title || '', url);
}

export function historyReplaceState(url, title, index) {
    window.history.replaceState({ raviaIdx: index }, title || '', url);
}

export function historyGo(delta) {
    window.history.go(delta);
}

export function historyGetCurrentUrl() {
    return window.location ? window.location.pathname + window.location.search + window.location.hash : '/';
}

export function broadcastPost(channelName, message) {
    if (typeof BroadcastChannel === 'undefined') return;
    let ch = channels.get(channelName);
    if (!ch) {
        ch = new BroadcastChannel(channelName);
        ch.onmessage = (ev) => {
            if (onBroadcastCb) {
                onBroadcastCb(channelName, typeof ev.data === 'string' ? ev.data : String(ev.data ?? ''));
            }
        };
        channels.set(channelName, ch);
    }
    ch.postMessage(message);
}

export function broadcastClose(channelName) {
    const ch = channels.get(channelName);
    if (ch) {
        ch.close();
        channels.delete(channelName);
    }
}

function urlBase64ToUint8Array(base64String) {
    const padding = '='.repeat((4 - (base64String.length % 4)) % 4);
    const base64 = (base64String + padding).replace(/-/g, '+').replace(/_/g, '/');
    const raw = atob(base64);
    const out = new Uint8Array(raw.length);
    for (let i = 0; i < raw.length; i++) out[i] = raw.charCodeAt(i);
    return out;
}
