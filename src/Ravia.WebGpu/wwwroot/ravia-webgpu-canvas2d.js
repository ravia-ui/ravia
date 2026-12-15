// Ravia UI WebGPU 2D <Canvas> OffscreenCanvas Rasterizer & SVG Helpers — Lane A5b (M12a.2)
// Decodes compact v1 little-endian binary CanvasCommand streams with a single DataView,
// rasterizes all 14 CanvasOps (including Bezier paths, shape/path-bbox linear & elliptical
// radial gradients, dashed strokes, polylines, transforms, clips, blend modes, and DrawText),
// and uploads straight-alpha (premultipliedAlpha: false) standalone GPUTextures.

const textDecoder = new TextDecoder('utf-8');
const canvasSurfaceTextures = new Map();
let drawCanvas = null;
let drawCtx = null;
let svgCanvas = null;
let svgCtx = null;

const BLEND_OPS = ['source-over', 'multiply', 'screen', 'lighter'];
const LINE_CAPS = ['butt', 'round', 'square'];
const LINE_JOINS = ['miter', 'round', 'bevel'];

export function getCanvasSurfaceEntry(surfaceTextureId) {
    return canvasSurfaceTextures.get(surfaceTextureId >>> 0) || null;
}

export function rasterizeCanvas2D(
    gpuDevice,
    group1Layout,
    fontFamilies,
    surfaceTextureId,
    physWidth,
    physHeight,
    dpiScale,
    cmdBytes,
    currentFrame,
) {
    if (!gpuDevice || !group1Layout || !cmdBytes || cmdBytes.byteLength < 12) return null;
    const w = Math.max(1, Math.min(4096, physWidth | 0));
    const h = Math.max(1, Math.min(4096, physHeight | 0));
    const scale = dpiScale > 0 && Number.isFinite(dpiScale) ? dpiScale : 1;

    const ctx = ensureDrawCanvas(w, h);
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.globalCompositeOperation = 'source-over';
    ctx.globalAlpha = 1;
    ctx.clearRect(0, 0, w, h);

    const dv = new DataView(cmdBytes.buffer, cmdBytes.byteOffset, cmdBytes.byteLength);
    const version = dv.getUint8(0);
    if (version !== 1) return null;

    const headerFlags = dv.getUint8(1);
    const seededBg = dv.getUint32(4, true);
    const cmdCount = dv.getUint32(8, true);

    if ((headerFlags & 1) !== 0 && (seededBg & 0xFF) > 0) {
        ctx.fillStyle = rgbaCss(seededBg);
        ctx.fillRect(0, 0, w, h);
    }

    ctx.save();
    ctx.scale(scale, scale);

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
                if ((flags & 8) !== 0) {
                    fillPathOrGradient(ctx, p2d, 'nonzero', fillRgba, grad, x, y, rw, rh);
                }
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
                if ((flags & 8) !== 0) {
                    fillPathOrGradient(ctx, p2d, 'nonzero', fillRgba, grad, x, y, ow, oh);
                }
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
                if ((flags & 8) !== 0) {
                    fillPathOrGradient(ctx, p2d, fillRule, fillRgba, fillGrad, bx, by, bw, bh);
                }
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

                const famId = aux & 0xFF;
                const weight = (((aux >>> 8) & 0xF) + 1) * 100;
                const italic = ((aux >>> 12) & 1) !== 0;
                const alignBits = (aux >>> 13) & 3;
                const rtl = ((aux >>> 15) & 1) !== 0;
                const blend = BLEND_OPS[(flags >>> 1) & 3] || 'source-over';
                drawCanvasText(ctx, fontFamilies, text, tx, ty, maxW, fontSize, lineHMult, letterSpacing, opacity, col, famId, weight, italic, alignBits, rtl, blend);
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

    const id = surfaceTextureId >>> 0;
    const prev = canvasSurfaceTextures.get(id);
    let tex = prev && prev.w === w && prev.h === h ? prev.tex : null;
    let bindGroup = tex ? prev.bindGroup : null;
    if (!tex) {
        if (prev?.tex) prev.tex.destroy();
        tex = gpuDevice.createTexture({
            size: { width: w, height: h, depthOrArrayLayers: 1 },
            format: 'rgba8unorm',
            usage: GPUTextureUsage.TEXTURE_BINDING | GPUTextureUsage.COPY_DST | GPUTextureUsage.RENDER_ATTACHMENT,
        });
        bindGroup = gpuDevice.createBindGroup({
            layout: group1Layout,
            entries: [{ binding: 0, resource: tex.createView() }],
        });
    }

    gpuDevice.queue.copyExternalImageToTexture(
        { source: drawCanvas },
        { texture: tex, premultipliedAlpha: false },
        { width: w, height: h },
    );

    canvasSurfaceTextures.set(id, { tex, bindGroup, w, h, bytes: w * h * 4, lastFrame: currentFrame >>> 0 });
    const packedDim = ((w & 0xFFFF) | ((h & 0xFFFF) << 16)) >>> 0;
    return { tier: 2, x: 0, y: 0, w, h, u0: 0, v0: 0, u1: 1, v1: 1, atlasDim: packedDim };
}

export function releaseCanvasSurface(surfaceTextureId) {
    const id = surfaceTextureId >>> 0;
    const entry = canvasSurfaceTextures.get(id);
    if (!entry) return;
    canvasSurfaceTextures.delete(id);
    if (entry.tex) entry.tex.destroy();
}

export function purgeCanvasSurfaces() {
    for (const entry of canvasSurfaceTextures.values()) {
        if (entry.tex) entry.tex.destroy();
    }
    canvasSurfaceTextures.clear();
    if (drawCanvas) {
        drawCanvas.width = 64;
        drawCanvas.height = 64;
    }
    if (svgCanvas) {
        svgCanvas.width = 64;
        svgCanvas.height = 64;
    }
}

// --- Extracted SVG raster helpers (shared with ravia-webgpu.js) ---

export function decodeSvgBlobAsync(bytes, targetW, targetH) {
    return new Promise((resolve) => {
        const url = URL.createObjectURL(new Blob([bytes], { type: 'image/svg+xml;charset=utf-8' }));
        const img = new Image();
        img.onload = () => {
            URL.revokeObjectURL(url);
            const w = Math.max(1, targetW || img.naturalWidth || 128);
            const h = Math.max(1, targetH || img.naturalHeight || 128);
            const ctx = ensureSvgCanvas(w, h);
            ctx.clearRect(0, 0, w, h);
            ctx.drawImage(img, 0, 0, w, h);
            resolve({ source: svgCanvas, width: w, height: h, close: null });
        };
        img.onerror = () => { URL.revokeObjectURL(url); resolve(null); };
        img.src = url;
    });
}

export function tryRenderSimpleSvgToCanvas(svgText, targetW, targetH) {
    if (typeof Path2D === 'undefined') return null;
    if (/<(defs|linearGradient|radialGradient|filter|mask|clipPath|text|image|use|style|g)\b/i.test(svgText)) return null;
    if (/(?:^|[\s"'])(?:transform|fill-rule)\s*=/i.test(svgText)) return null;
    let vbX = 0, vbY = 0, vbW = targetW, vbH = targetH;
    const vbMatch = /viewBox\s*=\s*["']\s*([-\d.]+)[,\s]+([-\d.]+)[,\s]+([-\d.]+)[,\s]+([-\d.]+)\s*["']/i.exec(svgText);
    if (vbMatch) { vbX = +vbMatch[1] || 0; vbY = +vbMatch[2] || 0; vbW = +vbMatch[3] || targetW; vbH = +vbMatch[4] || targetH; }
    if (!(vbW > 0 && vbH > 0)) return null;

    const rootMatch = /<svg\b([^>]*)>/i.exec(svgText);
    const rootAttrs = rootMatch ? rootMatch[1] : '';
    const defaultFill = svgAttr(rootAttrs, 'fill') || '#000000';
    const defaultStroke = svgAttr(rootAttrs, 'stroke') || 'none';
    const defaultSw = parseFloat(svgAttr(rootAttrs, 'stroke-width') || '1') || 1;

    const ctx = ensureSvgCanvas(targetW, targetH);
    ctx.save();
    ctx.clearRect(0, 0, targetW, targetH);
    ctx.scale(targetW / vbW, targetH / vbH);
    ctx.translate(-vbX, -vbY);

    let drewAny = false;
    const tagRe = /<(path|rect|circle|ellipse|line|polygon|polyline)\b([^>]*?)\/?>/gi;
    let match;
    while ((match = tagRe.exec(svgText)) !== null) {
        const tag = match[1].toLowerCase(), a = match[2];
        const fill = svgAttr(a, 'fill') || defaultFill, stroke = svgAttr(a, 'stroke') || defaultStroke;
        const sw = parseFloat(svgAttr(a, 'stroke-width') || String(defaultSw)) || defaultSw;
        const op = parseFloat(svgAttr(a, 'opacity') || '1');
        ctx.globalAlpha = Number.isFinite(op) ? Math.max(0, Math.min(1, op)) : 1;
        ctx.lineCap = svgAttr(a, 'stroke-linecap') || 'butt';
        ctx.lineJoin = svgAttr(a, 'stroke-linejoin') || 'miter';

        if (tag === 'path') {
            const d = svgAttr(a, 'd');
            if (d) { paintSvgShape(ctx, fill, stroke, sw, new Path2D(d)); drewAny = true; }
        } else if (tag === 'rect') {
            const x = svgNum(a, 'x'), y = svgNum(a, 'y'), w = svgNum(a, 'width'), h = svgNum(a, 'height'), rx = svgNum(a, 'rx');
            ctx.beginPath();
            if (rx > 0 && typeof ctx.roundRect === 'function') ctx.roundRect(x, y, w, h, rx); else ctx.rect(x, y, w, h);
            paintSvgShape(ctx, fill, stroke, sw, null); drewAny = true;
        } else if (tag === 'circle') {
            ctx.beginPath(); ctx.arc(svgNum(a, 'cx'), svgNum(a, 'cy'), svgNum(a, 'r'), 0, Math.PI * 2);
            paintSvgShape(ctx, fill, stroke, sw, null); drewAny = true;
        } else if (tag === 'ellipse') {
            ctx.beginPath(); ctx.ellipse(svgNum(a, 'cx'), svgNum(a, 'cy'), svgNum(a, 'rx'), svgNum(a, 'ry'), 0, 0, Math.PI * 2);
            paintSvgShape(ctx, fill, stroke, sw, null); drewAny = true;
        } else if (tag === 'line') {
            ctx.beginPath(); ctx.moveTo(svgNum(a, 'x1'), svgNum(a, 'y1')); ctx.lineTo(svgNum(a, 'x2'), svgNum(a, 'y2'));
            paintSvgShape(ctx, 'none', stroke, sw, null); drewAny = true;
        } else if (tag === 'polygon' || tag === 'polyline') {
            const pts = (svgAttr(a, 'points') || '').trim().split(/[\s,]+/).map(Number);
            if (pts.length >= 4) {
                ctx.beginPath(); ctx.moveTo(pts[0], pts[1]);
                for (let i = 2; i + 1 < pts.length; i += 2) ctx.lineTo(pts[i], pts[i + 1]);
                if (tag === 'polygon') ctx.closePath();
                paintSvgShape(ctx, fill, stroke, sw, null); drewAny = true;
            }
        }
    }
    ctx.restore();
    return drewAny ? svgCanvas : null;
}

// --- Internal 2D helpers ---

function ensureDrawCanvas(w, h) {
    if (!drawCanvas) {
        drawCanvas = typeof OffscreenCanvas !== 'undefined' ? new OffscreenCanvas(w, h) : document.createElement('canvas');
        drawCtx = drawCanvas.getContext('2d');
    }
    if (drawCanvas.width !== w) drawCanvas.width = w;
    if (drawCanvas.height !== h) drawCanvas.height = h;
    return drawCtx;
}

function ensureSvgCanvas(w, h) {
    if (!svgCanvas) {
        svgCanvas = typeof OffscreenCanvas !== 'undefined' ? new OffscreenCanvas(w, h) : document.createElement('canvas');
        svgCtx = svgCanvas.getContext('2d');
    }
    if (svgCanvas.width !== w) svgCanvas.width = w;
    if (svgCanvas.height !== h) svgCanvas.height = h;
    return svgCtx;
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
    rx = Math.max(1e-3, rx);
    ry = Math.max(1e-3, ry);
    return { rcx, rcy, rx, ry };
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
    if (rTL > 0 || rTR > 0 || rBR > 0 || rBL > 0) {
        if (typeof p2d.roundRect === 'function') {
            p2d.roundRect(x, y, w, h, [rTL, rTR, rBR, rBL]);
            return p2d;
        }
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
        if (verb === 1 && i < pktCount) { // MoveTo
            const x = dv.getFloat32(startOff + i * 8, true), y = dv.getFloat32(startOff + i * 8 + 4, true); i++;
            p2d.moveTo(x, y); track(x, y);
        } else if (verb === 2 && i < pktCount) { // LineTo
            const x = dv.getFloat32(startOff + i * 8, true), y = dv.getFloat32(startOff + i * 8 + 4, true); i++;
            p2d.lineTo(x, y); track(x, y);
        } else if (verb === 3 && i + 1 < pktCount) { // QuadTo
            const cx = dv.getFloat32(startOff + i * 8, true), cy = dv.getFloat32(startOff + i * 8 + 4, true); i++;
            const x = dv.getFloat32(startOff + i * 8, true), y = dv.getFloat32(startOff + i * 8 + 4, true); i++;
            p2d.quadraticCurveTo(cx, cy, x, y); track(cx, cy); track(x, y);
        } else if (verb === 4 && i + 2 < pktCount) { // CubicTo
            const c1x = dv.getFloat32(startOff + i * 8, true), c1y = dv.getFloat32(startOff + i * 8 + 4, true); i++;
            const c2x = dv.getFloat32(startOff + i * 8, true), c2y = dv.getFloat32(startOff + i * 8 + 4, true); i++;
            const x = dv.getFloat32(startOff + i * 8, true), y = dv.getFloat32(startOff + i * 8 + 4, true); i++;
            p2d.bezierCurveTo(c1x, c1y, c2x, c2y, x, y); track(c1x, c1y); track(c2x, c2y); track(x, y);
        } else if (verb === 5) { // Close
            p2d.closePath();
        }
    }
    const bx = Number.isFinite(minX) ? minX : 0;
    const by = Number.isFinite(minY) ? minY : 0;
    const bw = Number.isFinite(maxX) ? Math.max(1e-3, maxX - bx) : 1;
    const bh = Number.isFinite(maxY) ? Math.max(1e-3, maxY - by) : 1;
    return { p2d, bx, by, bw, bh };
}

function drawCanvasText(ctx, fontFamilies, text, tx, ty, maxW, fontSize, lineHMult, letterSpacing, opacity, col, famId, weight, italic, alignBits, rtl, blend) {
    ctx.save();
    ctx.globalCompositeOperation = blend;
    ctx.globalAlpha = Math.max(0, Math.min(1, opacity));
    ctx.fillStyle = rgbaCss(col);
    const family = fontFamilies?.get(famId) || 'system-ui, -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif';
    ctx.font = `${italic ? 'italic ' : ''}${weight} ${fontSize}px ${family}`;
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

function paintSvgShape(ctx, fill, stroke, sw, p2d) {
    if (fill !== 'none') { ctx.fillStyle = fill; if (p2d) ctx.fill(p2d); else ctx.fill(); }
    if (stroke !== 'none') { ctx.strokeStyle = stroke; ctx.lineWidth = sw; if (p2d) ctx.stroke(p2d); else ctx.stroke(); }
}

function svgAttr(attrs, name) {
    const m = new RegExp(`(?:^|[\\s"'])${name}\\s*=\\s*["']([^"']*)["']`, 'i').exec(attrs);
    return m ? m[1] : null;
}

function svgNum(attrs, name) { return parseFloat(svgAttr(attrs, name) || '0') || 0; }
