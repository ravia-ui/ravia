// Ravia.MapLibre.Web — 120 Hz JS-side DOM overlay projection for <MapMarker> and <MapPopup>.
// Projects geographic anchors directly on maplibre-gl `move` events without waking C# per pan pixel.

const ANCHOR_STRIDE = 7; // [compId, stableKey, lng, lat, anchorX, anchorY, flags]
const FLAG_POPUP = 1;
const FLAG_OPEN = 2;

export function createOverlayManager() {
    return {
        anchors: [],
        elementCache: new Map(),

        updateAnchors(packedView, anchorCount) {
            const count = Math.max(0, anchorCount | 0);
            this.anchors.length = count;
            for (let i = 0; i < count; i++) {
                const base = i * ANCHOR_STRIDE;
                const cid = (packedView[base] | 0) >>> 0;
                const skey = (packedView[base + 1] | 0) >>> 0;
                const lng = packedView[base + 2];
                const lat = packedView[base + 3];
                const ax = packedView[base + 4];
                const ay = packedView[base + 5];
                const flags = packedView[base + 6] | 0;
                this.anchors[i] = { cid, skey, lng, lat, ax, ay, flags };
            }
        },

        projectAll(mapInstance, containerEl) {
            if (!containerEl || this.anchors.length === 0) return;
            const hostWrapper = containerEl.parentElement || containerEl;
            const rect = containerEl.getBoundingClientRect ? containerEl.getBoundingClientRect() : null;
            const w = rect && rect.width > 0 ? rect.width : (containerEl.clientWidth || 0);
            const h = rect && rect.height > 0 ? rect.height : (containerEl.clientHeight || 0);

            for (let i = 0; i < this.anchors.length; i++) {
                const a = this.anchors[i];
                const cacheKey = `${a.cid}:${a.skey}`;
                let el = this.elementCache.get(cacheKey);
                if (!el || !el.isConnected) {
                    el = hostWrapper.querySelector(`[data-ravia-comp="${a.cid}"][data-ravia-key="${a.skey}"]`);
                    if (el) {
                        this.elementCache.set(cacheKey, el);
                    }
                }
                if (!el) continue;

                const isPopup = (a.flags & FLAG_POPUP) !== 0;
                const isOpen = (a.flags & FLAG_OPEN) !== 0;
                if (isPopup && !isOpen) {
                    el.style.visibility = 'hidden';
                    continue;
                }

                let px = 0;
                let py = 0;
                if (mapInstance && typeof mapInstance.project === 'function') {
                    try {
                        const pt = mapInstance.project([a.lng, a.lat]);
                        px = pt.x;
                        py = pt.y;
                    } catch {
                        continue;
                    }
                } else {
                    px = w * 0.5;
                    py = h * 0.5;
                }

                const cull = 160;
                if (w > 0 && h > 0 && (px < -cull || px > w + cull || py < -cull || py > h + cull)) {
                    el.style.visibility = 'hidden';
                    continue;
                }

                const ew = el.offsetWidth || 0;
                const eh = el.offsetHeight || 0;
                const tx = px - (ew * a.ax);
                const ty = py - (eh * a.ay);
                el.style.visibility = 'visible';
                el.style.transform = `translate3d(${tx.toFixed(1)}px, ${ty.toFixed(1)}px, 0)`;
            }
        },

        clear() {
            this.anchors.length = 0;
            this.elementCache.clear();
        },
    };
}
