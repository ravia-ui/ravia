// Ravia UI Semantic HTML 2D <Canvas> Draw-List Renderer
// Decodes compact v1 little-endian binary CanvasCommand streams (matching WebCanvas2DEncoder)
// onto native HTML <canvas> elements at HiDPI devicePixelRatio with ResizeObserver repainting.

const textDecoder = new TextDecoder('utf-8');
const canvasState = new Map();
let resizeObserver = null;

const BLEND_OPS = ['source-over', 'multiply', 'screen', 'lighter'];
const LINE_CAPS = ['butt', 'round', 'square'];
const LINE_JOINS = ['miter', 'round', 'bevel'];

function ensureResizeObserver() {
    if (!resizeObserver && typeof ResizeObserver !== 'undefined') {
        resizeObserver = new ResizeObserver((entries) => {
            for (const entry of entries) {
                const state = canvasState.get(entry.target);
                if (state && state.bytes) {
                    paintHtmlCanvas(entry.target, state.bytes);
                }
            }
        });
    }
    return resizeObserver;
}

export function syncHtmlCanvas2D(el, cmdBytes) {
    if (!el || el.tagName !== 'CANVAS') return;
    if (!cmdBytes || cmdBytes.byteLength < 12) {
        const ctx = el.getContext('2d');
        if (ctx) ctx.clearRect(0, 0, el.width, el.height);
        const existing = canvasState.get(el);
        if (existing) existing.bytes = null;
        return;
    }

    const copy = new Uint8Array(cmdBytes.byteLength);
    copy.set(cmdBytes);

    let state = canvasState.get(el);
    if (!state) {
        state = { bytes: copy };
        canvasState.set(el, state);
        const ro = ensureResizeObserver();
        if (ro) ro.observe(el);
    } else {
        state.bytes = copy;
    }

    paintHtmlCanvas(el, copy);
}

export function cleanupHtmlCanvas2D(el) {
    if (!el) return;
    if (canvasState.has(el)) {
        if (resizeObserver) resizeObserver.unobserve(el);
        canvasState.delete(el);
    }
    if (canvasState.size > 0 && typeof el.querySelectorAll === 'function') {
        const descendants = el.querySelectorAll('canvas');
        for (let i = 0; i < descendants.length; i++) {
            const c = descendants[i];
            if (canvasState.has(c)) {
                if (resizeObserver) resizeObserver.unobserve(c);
                canvasState.delete(c);
            }
        }
    }
}

export function disposeAllHtmlCanvases() {
    if (resizeObserver) {
        resizeObserver.disconnect();
        resizeObserver = null;
    }
    canvasState.clear();
}

function paintHtmlCanvas(el, cmdBytes) {
    const ctx = el.getContext('2d');
    if (!ctx) return;

    const rect = el.getBoundingClientRect ? el.getBoundingClientRect() : null;
    const cssW = Math.max(1, (rect && rect.width > 0 ? rect.width : el.clientWidth) || 300);
    const cssH = Math.max(1, (rect && rect.height > 0 ? rect.height : el.clientHeight) || 150);
    const dpr = Math.max(1, Math.min(4, (typeof window !== 'undefined' && window.devicePixelRatio) || 1));
    const physW = Math.max(1, Math.min(4096, Math.round(cssW * dpr)));
    const physH = Math.max(1, Math.min(4096, Math.round(cssH * dpr)));

    if (el.width !== physW) el.width = physW;
    if (el.height !== physH) el.height = physH;

    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.globalCompositeOperation = 'source-over';
    ctx.globalAlpha = 1;
    ctx.clearRect(0, 0, physW, physH);

    const dv = new DataView(cmdBytes.buffer, cmdBytes.byteOffset, cmdBytes.byteLength);
    if (dv.getUint8(0) !== 1) return;

    const headerFlags = dv.getUint8(1);
    const seededBg = dv.getUint32(4, true);
    const cmdCount = dv.getUint32(8, true);

    if ((headerFlags & 1) !== 0 && (seededBg & 0xFF) > 0) {
        ctx.fillStyle = rgbaCss(seededBg);
        ctx.fillRect(0, 0, physW, physH);
    }

    ctx.save();
    ctx.scale(physW / cssW, physH / cssH);

    let off = 12;
    const len = cmdBytes.byteLength;
    let saveDepth = 0;

    for (let idx = 0; idx < cmdCount && off + 4 <= len; idx++) {
        const op = dv.getUint8(off);
        const flags = dv.getUint8(off + 1);
        const aux = dv.getUint16(off + 2, true);
        off += 4;

        switch (op) {
            case 1: { // Rect
                if (off + 45 > len) { off = len; break; }
                const fillRgba = dv.getUint32(off, true); off += 4;
                const strokeRgba = dv.getUint32(off, true); off += 4;
                const x = dv.getFloat32(off, true); off += 4;
                const y = dv.getFloat32(off, true); off += 4;
                const rw = dv.getFloat32(off, true); off += 4;
                const rh = dv.getFloat32(off, true); off += 4;
                const rTL = dv.getFloat32(off, true); off += 4;
                const rTR = dv.getFloat32(off, true); off += 4;
                const rBR = dv.getFloat32(off, true); off += 4;
                const rBL = dv.getFloat32(off, true); off += 4;
                const strokeW = dv.getFloat32(off, true); off += 4;
                const hasGrad = dv.getUint8(off++) !== 0;
                let grad = null;
                if (hasGrad && off + 44 <= len) { grad = readGradient(dv, off); off += 44; }

                ctx.save();
                ctx.globalCompositeOperation = BLEND_OPS[(aux >>> 10) & 3] || 'source-over';
                const p2d = buildRoundedRectPath(x, y, rw, rh, rTL, rTR, rBR, rBL);
                if ((flags & 8) !== 0) fillPathOrGradient(ctx, p2d, 'nonzero', fillRgba, grad, x, y, rw, rh);
                if ((flags & 16) !== 0 && strokeW > 0) {
                    ctx.strokeStyle = rgbaCss(strokeRgba);
                    ctx.lineWidth = strokeW;
                    ctx.stroke(p2d);
                }
                ctx.restore();
                break;
            }

            case 2: { // Oval
                if (off + 29 > len) { off = len; break; }
                const fillRgba = dv.getUint32(off, true); off += 4;
                const strokeRgba = dv.getUint32(off, true); off += 4;
                const x = dv.getFloat32(off, true); off += 4;
                const y = dv.getFloat32(off, true); off += 4;
                const ow = dv.getFloat32(off, true); off += 4;
                const oh = dv.getFloat32(off, true); off += 4;
                const strokeW = dv.getFloat32(off, true); off += 4;
                const hasGrad = dv.getUint8(off++) !== 0;
                let grad = null;
                if (hasGrad && off + 44 <= len) { grad = readGradient(dv, off); off += 44; }

                ctx.save();
                ctx.globalCompositeOperation = BLEND_OPS[(aux >>> 10) & 3] || 'source-over';
                const p2d = new Path2D();
                p2d.ellipse(x + ow * 0.5, y + oh * 0.5, Math.max(0.01, ow * 0.5), Math.max(0.01, oh * 0.5), 0, 0, Math.PI * 2);
                if ((flags & 8) !== 0) fillPathOrGradient(ctx, p2d, 'nonzero', fillRgba, grad, x, y, ow, oh);
                if ((flags & 16) !== 0 && strokeW > 0) {
                    ctx.strokeStyle = rgbaCss(strokeRgba);
                    ctx.lineWidth = strokeW;
                    ctx.stroke(p2d);
                }
                ctx.restore();
                break;
            }

            case 3: { // Line
                if (off + 24 > len) { off = len; break; }
                const col = dv.getUint32(off, true); off += 4;
                const x0 = dv.getFloat32(off, true); off += 4;
                const y0 = dv.getFloat32(off, true); off += 4;
                const x1 = dv.getFloat32(off, true); off += 4;
                const y1 = dv.getFloat32(off, true); off += 4;
                const sw = dv.getFloat32(off, true); off += 4;

                ctx.save();
                ctx.strokeStyle = rgbaCss(col);
                ctx.lineWidth = Math.max(0.5, sw);
                ctx.lineCap = (flags & 1) !== 0 ? 'round' : 'butt';
                ctx.beginPath();
                ctx.moveTo(x0, y0);
                ctx.lineTo(x1, y1);
                ctx.stroke();
                ctx.restore();
                break;
            }

            case 4: { // DashedLine
                if (off + 44 > len) { off = len; break; }
                const col = dv.getUint32(off, true); off += 4;
                const halo = dv.getUint32(off, true); off += 4;
                const x0 = dv.getFloat32(off, true); off += 4;
                const y0 = dv.getFloat32(off, true); off += 4;
                const x1 = dv.getFloat32(off, true); off += 4;
                const y1 = dv.getFloat32(off, true); off += 4;
                const sw = dv.getFloat32(off, true); off += 4;
                const dash = dv.getFloat32(off, true); off += 4;
                const gap = dv.getFloat32(off, true); off += 4;
                const phase = dv.getFloat32(off, true); off += 4;
                const haloW = dv.getFloat32(off, true); off += 4;

                ctx.save();
                ctx.lineCap = (flags & 1) !== 0 ? 'round' : 'butt';
                if (dash > 0) { ctx.setLineDash([dash, Math.max(0, gap)]); ctx.lineDashOffset = -phase; }
                if ((flags & 4) !== 0 && haloW > 0) {
                    ctx.strokeStyle = rgbaCss(halo);
                    ctx.lineWidth = sw + haloW * 2;
                    ctx.beginPath(); ctx.moveTo(x0, y0); ctx.lineTo(x1, y1); ctx.stroke();
                }
                ctx.strokeStyle = rgbaCss(col);
                ctx.lineWidth = Math.max(0.5, sw);
                ctx.beginPath(); ctx.moveTo(x0, y0); ctx.lineTo(x1, y1); ctx.stroke();
                ctx.restore();
                break;
            }

            case 5: { // DashedRect
                if (off + 44 > len) { off = len; break; }
                const col = dv.getUint32(off, true); off += 4;
                const halo = dv.getUint32(off, true); off += 4;
                const x = dv.getFloat32(off, true); off += 4;
                const y = dv.getFloat32(off, true); off += 4;
                const rw = dv.getFloat32(off, true); off += 4;
                const rh = dv.getFloat32(off, true); off += 4;
                const rad = dv.getFloat32(off, true); off += 4;
                const sw = dv.getFloat32(off, true); off += 4;
                const dash = dv.getFloat32(off, true); off += 4;
                const gap = dv.getFloat32(off, true); off += 4;
                const phase = dv.getFloat32(off, true); off += 4;

                ctx.save();
                const p2d = buildRoundedRectPath(x, y, rw, rh, rad, rad, rad, rad);
                if (dash > 0) { ctx.setLineDash([dash, Math.max(0, gap)]); ctx.lineDashOffset = -phase; }
                if ((flags & 4) !== 0) {
                    ctx.strokeStyle = rgbaCss(halo);
                    ctx.lineWidth = sw + 2;
                    ctx.stroke(p2d);
                }
                ctx.strokeStyle = rgbaCss(col);
                ctx.lineWidth = Math.max(0.5, sw);
                ctx.stroke(p2d);
                ctx.restore();
                break;
            }

            case 6: { // Polyline
                if (off + 24 > len) { off = len; break; }
                const col = dv.getUint32(off, true); off += 4;
                const sw = dv.getFloat32(off, true); off += 4;
                const dash = dv.getFloat32(off, true); off += 4;
                const gap = dv.getFloat32(off, true); off += 4;
                const phase = dv.getFloat32(off, true); off += 4;
                const ptCount = dv.getUint32(off, true); off += 4;
                if (ptCount < 2 || off + ptCount * 8 > len) { off = len; break; }

                ctx.save();
                ctx.strokeStyle = rgbaCss(col);
                ctx.lineWidth = Math.max(0.5, sw);
                ctx.lineCap = (flags & 1) !== 0 ? 'round' : 'butt';
                ctx.lineJoin = (flags & 1) !== 0 ? 'round' : 'miter';
                if (dash > 0 && gap > 0) { ctx.setLineDash([dash, gap]); ctx.lineDashOffset = -phase; }
                ctx.beginPath();
                ctx.moveTo(dv.getFloat32(off, true), dv.getFloat32(off + 4, true));
                off += 8;
                for (let p = 1; p < ptCount; p++) {
                    ctx.lineTo(dv.getFloat32(off, true), dv.getFloat32(off + 4, true));
                    off += 8;
                }
                if ((flags & 2) !== 0) ctx.closePath();
                ctx.stroke();
                ctx.restore();
                break;
            }

            case 8: { // PushClipRect
                if (off + 16 > len) { off = len; break; }
                const cx = dv.getFloat32(off, true); off += 4;
                const cy = dv.getFloat32(off, true); off += 4;
                const cw = dv.getFloat32(off, true); off += 4;
                const ch = dv.getFloat32(off, true); off += 4;
                ctx.save();
                saveDepth++;
                ctx.beginPath();
                ctx.rect(cx, cy, Math.max(0, cw), Math.max(0, ch));
                ctx.clip();
                break;
            }

            case 9: { // PushClipRoundedRect
                if (off + 32 > len) { off = len; break; }
                const cx = dv.getFloat32(off, true); off += 4;
                const cy = dv.getFloat32(off, true); off += 4;
                const cw = dv.getFloat32(off, true); off += 4;
                const ch = dv.getFloat32(off, true); off += 4;
                const rTL = dv.getFloat32(off, true); off += 4;
                const rTR = dv.getFloat32(off, true); off += 4;
                const rBR = dv.getFloat32(off, true); off += 4;
                const rBL = dv.getFloat32(off, true); off += 4;
                ctx.save();
                saveDepth++;
                ctx.clip(buildRoundedRectPath(cx, cy, Math.max(0, cw), Math.max(0, ch), rTL, rTR, rBR, rBL));
                break;
            }

            case 10: // PopClip
            case 14: { // PopTransform
                if (saveDepth > 0) { ctx.restore(); saveDepth--; }
                break;
            }

            case 11: { // Path
                if (off + 41 > len) { off = len; break; }
                const fillRgba = dv.getUint32(off, true); off += 4;
                const strokeRgba = dv.getUint32(off, true); off += 4;
                const sw = dv.getFloat32(off, true); off += 4;
                const miter = dv.getFloat32(off, true); off += 4;
                const dash = dv.getFloat32(off, true); off += 4;
                const gap = dv.getFloat32(off, true); off += 4;
                const phase = dv.getFloat32(off, true); off += 4;
                const opacity = dv.getFloat32(off, true); off += 4;
                const capJoin = dv.getFloat32(off, true) | 0; off += 4;
                const gradMask = dv.getUint8(off++);
                let fillGrad = null;
                let strokeGrad = null;
                if ((gradMask & 1) !== 0 && off + 44 <= len) { fillGrad = readGradient(dv, off); off += 44; }
                if ((gradMask & 2) !== 0 && off + 44 <= len) { strokeGrad = readGradient(dv, off); off += 44; }
                if (off + 4 > len) { off = len; break; }
                const pktCount = dv.getUint32(off, true); off += 4;
                if (off + pktCount * 8 > len) { off = len; break; }

                const { p2d, bx, by, bw, bh } = decodePathPackets(dv, off, pktCount);
                off += pktCount * 8;

                ctx.save();
                ctx.globalCompositeOperation = BLEND_OPS[(aux >>> 10) & 3] || 'source-over';
                ctx.globalAlpha = Math.max(0, Math.min(1, opacity));
                const fillRule = ((aux >>> 12) & 1) !== 0 ? 'evenodd' : 'nonzero';
                if ((flags & 8) !== 0) fillPathOrGradient(ctx, p2d, fillRule, fillRgba, fillGrad, bx, by, bw, bh);
                if ((flags & 16) !== 0 && sw > 0) {
                    ctx.lineWidth = sw;
                    ctx.miterLimit = miter > 0 ? miter : 4;
                    ctx.lineCap = LINE_CAPS[capJoin & 0xFF] || 'butt';
                    ctx.lineJoin = LINE_JOINS[(capJoin >>> 8) & 0xFF] || 'miter';
                    if ((flags & 32) !== 0 && dash > 0 && gap > 0) {
                        ctx.setLineDash([dash, gap]);
                        ctx.lineDashOffset = -phase;
                    }
                    strokePathOrGradient(ctx, p2d, strokeRgba, strokeGrad, bx, by, bw, bh);
                }
                ctx.restore();
                break;
            }

            case 12: { // Text
                if (off + 36 > len) { off = len; break; }
                const col = dv.getUint32(off, true); off += 4;
                const tx = dv.getFloat32(off, true); off += 4;
                const ty = dv.getFloat32(off, true); off += 4;
                const maxW = dv.getFloat32(off, true); off += 4;
                const fontSize = dv.getFloat32(off, true); off += 4;
                const lineHMult = dv.getFloat32(off, true); off += 4;
                const letterSpacing = dv.getFloat32(off, true); off += 4;
                const opacity = dv.getFloat32(off, true); off += 4;
                const utf8Len = dv.getUint32(off, true); off += 4;
                if (off + utf8Len > len) { off = len; break; }
                const text = textDecoder.decode(cmdBytes.subarray(off, off + utf8Len));
                off += utf8Len;

                const weight = (((aux >>> 8) & 0xF) + 1) * 100;
                const italic = ((aux >>> 12) & 1) !== 0;
                const alignBits = (aux >>> 13) & 3;
                const rtl = ((aux >>> 15) & 1) !== 0;
                const blend = BLEND_OPS[(flags >>> 1) & 3] || 'source-over';
                drawCanvasText(ctx, text, tx, ty, maxW, fontSize, lineHMult, letterSpacing, opacity, col, weight, italic, alignBits, rtl, blend);
                break;
            }

            case 13: { // PushTransform
                if (off + 24 > len) { off = len; break; }
                const m00 = dv.getFloat32(off, true); off += 4;
                const m01 = dv.getFloat32(off, true); off += 4;
                const m10 = dv.getFloat32(off, true); off += 4;
                const m11 = dv.getFloat32(off, true); off += 4;
                const tx = dv.getFloat32(off, true); off += 4;
                const ty = dv.getFloat32(off, true); off += 4;
                ctx.save();
                saveDepth++;
                ctx.transform(m00, m10, m01, m11, tx, ty);
                break;
            }

            default:
                off = len;
                break;
        }
    }

    while (saveDepth > 0) { ctx.restore(); saveDepth--; }
    ctx.restore();
}

function rgbaCss(packed) {
    const r = (packed >>> 24) & 0xFF;
    const g = (packed >>> 16) & 0xFF;
    const b = (packed >>> 8) & 0xFF;
    const a = (packed & 0xFF) / 255;
    return `rgba(${r},${g},${b},${a.toFixed(4)})`;
}

function readGradient(dv, off) {
    return {
        kind: dv.getUint8(off),
        stopCount: dv.getUint8(off + 1),
        c0: dv.getUint32(off + 4, true),
        c1: dv.getUint32(off + 8, true),
        c2: dv.getUint32(off + 12, true),
        p0: dv.getFloat32(off + 16, true),
        p1: dv.getFloat32(off + 20, true),
        p2: dv.getFloat32(off + 24, true),
        p3: dv.getFloat32(off + 28, true),
        pos0: dv.getFloat32(off + 32, true),
        pos1: dv.getFloat32(off + 36, true),
        pos2: dv.getFloat32(off + 40, true),
    };
}

function addGradientStops(g, spec) {
    g.addColorStop(Math.max(0, Math.min(1, spec.pos0)), rgbaCss(spec.c0));
    g.addColorStop(Math.max(0, Math.min(1, spec.pos1)), rgbaCss(spec.c1));
    if (spec.stopCount >= 3) g.addColorStop(Math.max(0, Math.min(1, spec.pos2)), rgbaCss(spec.c2));
}

function buildLinearGradient(ctx, spec, bx, by, bw, bh) {
    const w = Math.max(1e-3, bw), h = Math.max(1e-3, bh);
    const cx = bx + w * 0.5, cy = by + h * 0.5;
    const dx = Math.sin(spec.p0), dy = -Math.cos(spec.p0);
    const halfExt = (Math.abs(dx) * w + Math.abs(dy) * h) * 0.5;
    const g = ctx.createLinearGradient(cx - dx * halfExt, cy - dy * halfExt, cx + dx * halfExt, cy + dy * halfExt);
    addGradientStops(g, spec);
    return g;
}

function computeRadialGeometry(spec, bx, by, bw, bh) {
    const w = Math.max(1e-3, bw), h = Math.max(1e-3, bh);
    const rcx = bx + spec.p0 * w;
    const rcy = by + spec.p1 * h;
    let rx = spec.p2 > 0 ? spec.p2 * w : Math.hypot(Math.max(rcx - bx, bx + w - rcx), Math.max(rcy - by, by + h - rcy));
    let ry = spec.p3 > 0 ? spec.p3 * h : rx;
    return { rcx, rcy, rx: Math.max(1e-3, rx), ry: Math.max(1e-3, ry) };
}

function fillPathOrGradient(ctx, p2d, fillRule, fillRgba, grad, bx, by, bw, bh) {
    if (!grad) {
        ctx.fillStyle = rgbaCss(fillRgba);
        ctx.fill(p2d, fillRule);
        return;
    }
    if (grad.kind === 1) {
        ctx.fillStyle = buildLinearGradient(ctx, grad, bx, by, bw, bh);
        ctx.fill(p2d, fillRule);
        return;
    }
    const { rcx, rcy, rx, ry } = computeRadialGeometry(grad, bx, by, bw, bh);
    if (Math.abs(rx - ry) <= 0.01 || typeof DOMMatrix === 'undefined') {
        const rg = ctx.createRadialGradient(rcx, rcy, 0, rcx, rcy, rx);
        addGradientStops(rg, grad);
        ctx.fillStyle = rg;
        ctx.fill(p2d, fillRule);
        return;
    }
    ctx.save();
    ctx.translate(rcx, rcy);
    ctx.scale(rx, ry);
    const unitGrad = ctx.createRadialGradient(0, 0, 0, 0, 0, 1);
    addGradientStops(unitGrad, grad);
    ctx.fillStyle = unitGrad;
    const invPath = new Path2D();
    invPath.addPath(p2d, new DOMMatrix().scale(1 / rx, 1 / ry).translate(-rcx, -rcy));
    ctx.fill(invPath, fillRule);
    ctx.restore();
}

function strokePathOrGradient(ctx, p2d, strokeRgba, grad, bx, by, bw, bh) {
    if (!grad) {
        ctx.strokeStyle = rgbaCss(strokeRgba);
        ctx.stroke(p2d);
        return;
    }
    if (grad.kind === 1) {
        ctx.strokeStyle = buildLinearGradient(ctx, grad, bx, by, bw, bh);
        ctx.stroke(p2d);
        return;
    }
    const { rcx, rcy, rx, ry } = computeRadialGeometry(grad, bx, by, bw, bh);
    const rg = ctx.createRadialGradient(rcx, rcy, 0, rcx, rcy, Math.max(rx, ry));
    addGradientStops(rg, grad);
    ctx.strokeStyle = rg;
    ctx.stroke(p2d);
}

function buildRoundedRectPath(x, y, w, h, rTL, rTR, rBR, rBL) {
    const p2d = new Path2D();
    if ((rTL > 0 || rTR > 0 || rBR > 0 || rBL > 0) && typeof p2d.roundRect === 'function') {
        p2d.roundRect(x, y, w, h, [rTL, rTR, rBR, rBL]);
        return p2d;
    }
    p2d.rect(x, y, w, h);
    return p2d;
}

function decodePathPackets(dv, startOff, pktCount) {
    const p2d = new Path2D();
    let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
    const track = (px, py) => {
        if (px < minX) minX = px;
        if (px > maxX) maxX = px;
        if (py < minY) minY = py;
        if (py > maxY) maxY = py;
    };
    let i = 0;
    while (i < pktCount) {
        const verb = dv.getFloat32(startOff + i * 8, true) | 0;
        i++;
        if (verb === 1 && i < pktCount) {
            const x = dv.getFloat32(startOff + i * 8, true), y = dv.getFloat32(startOff + i * 8 + 4, true); i++;
            p2d.moveTo(x, y); track(x, y);
        } else if (verb === 2 && i < pktCount) {
            const x = dv.getFloat32(startOff + i * 8, true), y = dv.getFloat32(startOff + i * 8 + 4, true); i++;
            p2d.lineTo(x, y); track(x, y);
        } else if (verb === 3 && i + 1 < pktCount) {
            const cx = dv.getFloat32(startOff + i * 8, true), cy = dv.getFloat32(startOff + i * 8 + 4, true); i++;
            const x = dv.getFloat32(startOff + i * 8, true), y = dv.getFloat32(startOff + i * 8 + 4, true); i++;
            p2d.quadraticCurveTo(cx, cy, x, y); track(cx, cy); track(x, y);
        } else if (verb === 4 && i + 2 < pktCount) {
            const c1x = dv.getFloat32(startOff + i * 8, true), c1y = dv.getFloat32(startOff + i * 8 + 4, true); i++;
            const c2x = dv.getFloat32(startOff + i * 8, true), c2y = dv.getFloat32(startOff + i * 8 + 4, true); i++;
            const x = dv.getFloat32(startOff + i * 8, true), y = dv.getFloat32(startOff + i * 8 + 4, true); i++;
            p2d.bezierCurveTo(c1x, c1y, c2x, c2y, x, y); track(c1x, c1y); track(c2x, c2y); track(x, y);
        } else if (verb === 5) {
            p2d.closePath();
        }
    }
    const bx = Number.isFinite(minX) ? minX : 0;
    const by = Number.isFinite(minY) ? minY : 0;
    const bw = Number.isFinite(maxX) ? Math.max(1e-3, maxX - bx) : 1;
    const bh = Number.isFinite(maxY) ? Math.max(1e-3, maxY - by) : 1;
    return { p2d, bx, by, bw, bh };
}

function drawCanvasText(ctx, text, tx, ty, maxW, fontSize, lineHMult, letterSpacing, opacity, col, weight, italic, alignBits, rtl, blend) {
    ctx.save();
    ctx.globalCompositeOperation = blend;
    ctx.globalAlpha = Math.max(0, Math.min(1, opacity));
    ctx.fillStyle = rgbaCss(col);
    ctx.font = `${italic ? 'italic ' : ''}${weight} ${fontSize}px system-ui, -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif`;
    ctx.textBaseline = 'top';
    ctx.direction = rtl ? 'rtl' : 'ltr';
    if ('letterSpacing' in ctx) ctx.letterSpacing = letterSpacing !== 0 ? `${letterSpacing}px` : '0px';

    const align = alignBits === 1 ? 'center' : (alignBits === 2 ? 'end' : 'start');
    ctx.textAlign = align;
    const isRightEdge = maxW > 0 && (rtl ? align === 'start' : align === 'end');
    const anchorX = maxW > 0 && align === 'center' ? tx + maxW * 0.5 : (isRightEdge ? tx + maxW : tx);
    const lineH = Math.max(fontSize, fontSize * (lineHMult > 0 ? lineHMult : 1.25));

    const paragraphs = text.split('\n');
    let cy = ty;
    for (let p = 0; p < paragraphs.length; p++) {
        const para = paragraphs[p];
        if (maxW <= 0 || ctx.measureText(para).width <= maxW) {
            ctx.fillText(para, anchorX, cy);
            cy += lineH;
            continue;
        }
        const words = para.split(' ');
        let line = '';
        for (let w = 0; w < words.length; w++) {
            const next = line ? `${line} ${words[w]}` : words[w];
            if (line && ctx.measureText(next).width > maxW) {
                ctx.fillText(line, anchorX, cy);
                cy += lineH;
                line = words[w];
            } else {
                line = next;
            }
        }
        if (line) { ctx.fillText(line, anchorX, cy); cy += lineH; }
    }
    ctx.restore();
}
