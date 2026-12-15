// Ravia UI WebGPU Device-Lost Recovery & Page Visibility Lifecycle — Lane A5b (M12a.2)
// Guards GPUDevice.lost recovery with re-entrancy protection, bounded exponential backoff
// (100 -> 250 -> 500 -> 1000ms, max 5 retries), timer cancellation on disposeWebGpu(),
// and document.visibilitychange rAF pause + VRAM purge hooks (0.0% idle CPU).

const BACKOFF_MS = [100, 250, 500, 1000, 1000];
const MAX_RETRIES = 5;

let isDisposed = false;
let isRecoveringDevice = false;
let retryTimerId = null;
let visibilityBound = false;
let hooks = null;

export function attachLifecycle(lifecycleHooks) {
    isDisposed = false;
    hooks = lifecycleHooks;
    if (!visibilityBound && typeof document !== 'undefined') {
        document.addEventListener('visibilitychange', onVisibilityChange);
        visibilityBound = true;
    }
}

export function attachDeviceLostHandler(device) {
    if (!device || !device.lost || typeof device.lost.then !== 'function') return;
    device.lost.then((info) => {
        if (isDisposed || info?.reason === 'destroyed') return;
        if (isRecoveringDevice) return;
        isRecoveringDevice = true;

        if (hooks?.cancelRaf) hooks.cancelRaf();
        if (hooks?.cancelGestureTimer) hooks.cancelGestureTimer();
        if (hooks?.teardownDeviceResources) hooks.teardownDeviceResources();
        if (hooks?.notifyLifecycle) hooks.notifyLifecycle(0, info?.reason === 'destroyed' ? 1 : 0);

        scheduleRecoveryAttempt(0);
    });
}

export function disposeLifecycle() {
    isDisposed = true;
    isRecoveringDevice = false;
    if (retryTimerId !== null) {
        clearTimeout(retryTimerId);
        retryTimerId = null;
    }
    if (visibilityBound && typeof document !== 'undefined') {
        document.removeEventListener('visibilitychange', onVisibilityChange);
        visibilityBound = false;
    }
    hooks = null;
}

function scheduleRecoveryAttempt(attempt) {
    if (isDisposed || !hooks) {
        isRecoveringDevice = false;
        return;
    }
    if (attempt >= MAX_RETRIES) {
        // Permanent failure: stop cleanly with zero further wakeups.
        isRecoveringDevice = false;
        console.warn('[Ravia WebGPU] GPUDevice recovery exhausted after 5 attempts.');
        return;
    }

    const delayMs = BACKOFF_MS[Math.min(attempt, BACKOFF_MS.length - 1)];
    retryTimerId = setTimeout(async () => {
        retryTimerId = null;
        if (isDisposed || !hooks) {
            isRecoveringDevice = false;
            return;
        }
        try {
            const ok = await hooks.reinitializeDevice();
            if (isDisposed) {
                isRecoveringDevice = false;
                return;
            }
            if (ok) {
                isRecoveringDevice = false;
                if (hooks.notifyLifecycle) hooks.notifyLifecycle(1, 0);
                return;
            }
        } catch {
            // Retry on transient adapter/device failure.
        }
        scheduleRecoveryAttempt(attempt + 1);
    }, delayMs);
}

function onVisibilityChange() {
    if (isDisposed || !hooks) return;
    const visible = document.visibilityState !== 'hidden';
    if (!visible) {
        if (hooks.cancelRaf) hooks.cancelRaf();
        if (hooks.cancelGestureTimer) hooks.cancelGestureTimer();
        if (hooks.notifyLifecycle) hooks.notifyLifecycle(2, 0);
    } else {
        if (hooks.notifyLifecycle) hooks.notifyLifecycle(3, 0);
    }
}
