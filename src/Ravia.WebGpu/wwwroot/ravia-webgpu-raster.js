// Ravia UI Phase-2 WebGPU OffscreenCanvas / Canvas2D Glyph, Emoji & Icon Rasterizer
// Extracted from ravia-webgpu.js so every non-test module stays cohesive and well below 1,000 LOC.

const canvases = { raster: null, rasterCtx: null };
let alphaScratch = new Uint8Array(64 * 64);
let rgbaScratch = new Uint8Array(64 * 64 * 4);
const metricsScratch = new Uint8Array(48);
const metricsView = new DataView(metricsScratch.buffer);

export function rasterizeGlyphCore(
    gpuDevice,
    glyphAtlas,
    emojiAtlas,
    fontFamilies,
    text,
    fontFamilyId,
    fontSizePx,
    fontWeight,
    flags,
    dpiScale,
    allocateShelfRect,
    writeToMemoryView,
    outMetricsView,
) {
    // Bitmask must match C# WebGpuGlyphFlags: Italic=1, ColorEmoji=2, Icon=4, TabularNums=8, Rtl=16.
    const isItalic = (flags & 1) !== 0;
    const isColorEmoji = (flags & 2) !== 0;
    const isTabularNums = (flags & 8) !== 0;
    const isRtl = (flags & 16) !== 0;
    const scale = dpiScale > 0 ? dpiScale : 1;
    const invScale = 1 / scale;
    const physFontPx = Math.max(4, fontSizePx * scale);
    const fontCss = buildCssFont(fontFamilies, fontFamilyId, physFontPx, fontWeight > 0 ? fontWeight : 400, isItalic, isColorEmoji);

    const ctx = ensureCanvas2d('raster', 64, 64, false);
    applyTextCanvasSettings(ctx, fontCss, isRtl, isTabularNums);

    const m = ctx.measureText(text);
    const ascent = Math.max(physFontPx * 0.8, m.fontBoundingBoxAscent || m.actualBoundingBoxAscent || physFontPx * 0.82);
    const descent = Math.max(physFontPx * 0.2, m.fontBoundingBoxDescent || m.actualBoundingBoxDescent || physFontPx * 0.22);
    const advancePx = Math.max(0, m.width || physFontPx * 0.5);
    const atlas = isColorEmoji ? emojiAtlas : glyphAtlas;

    if (text.trim().length === 0) {
        writeGlyphMetrics(writeToMemoryView, outMetricsView, 0, 0, 0, 0, 0, 0, advancePx * invScale, ascent * invScale, descent * invScale, atlas.width, atlas.height, atlas.generation, isColorEmoji ? 1 : 0);
        return true;
    }

    const leftExt = Math.ceil(Math.max(0, m.actualBoundingBoxLeft || 0)) + 2;
    const rightExt = Math.ceil(Math.max(advancePx, m.actualBoundingBoxRight || advancePx)) + 2;
    const topExt = Math.ceil(Math.max(ascent, m.actualBoundingBoxAscent || ascent)) + 2;
    const bottomExt = Math.ceil(Math.max(descent, m.actualBoundingBoxDescent || descent)) + 2;
    const rawW = Math.max(1, leftExt + rightExt);
    const rawH = Math.max(1, topExt + bottomExt);

    const rCtx = ensureCanvas2d('raster', rawW, rawH, false);
    rCtx.clearRect(0, 0, rawW, rawH);
    applyTextCanvasSettings(rCtx, fontCss, isRtl, isTabularNums);
    rCtx.fillStyle = '#ffffff';
    rCtx.fillText(text, leftExt, topExt);

    const data = rCtx.getImageData(0, 0, rawW, rawH).data;
    let minX = rawW, minY = rawH, maxX = -1, maxY = -1;
    for (let y = 0; y < rawH; y++) {
        for (let x = 0, off = y * rawW * 4 + 3; x < rawW; x++, off += 4) {
            if (data[off] > 0) {
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
        }
    }

    if (maxX < minX || maxY < minY) {
        writeGlyphMetrics(writeToMemoryView, outMetricsView, 0, 0, 0, 0, 0, 0, advancePx * invScale, ascent * invScale, descent * invScale, atlas.width, atlas.height, atlas.generation, isColorEmoji ? 1 : 0);
        return true;
    }

    const tightW = maxX - minX + 1;
    const tightH = maxY - minY + 1;
    const alloc = allocateShelfRect(atlas, tightW, tightH, true);
    if (!alloc) return false;

    if (isColorEmoji) {
        const needed = tightW * tightH * 4;
        if (rgbaScratch.length < needed) rgbaScratch = new Uint8Array(Math.max(needed, rgbaScratch.length * 2));
        for (let y = minY, dst = 0; y <= maxY; y++) {
            for (let x = 0, src = (y * rawW + minX) * 4; x < tightW; x++, src += 4, dst += 4) {
                const a = data[src + 3];
                rgbaScratch[dst] = (data[src] * a + 127) / 255;
                rgbaScratch[dst + 1] = (data[src + 1] * a + 127) / 255;
                rgbaScratch[dst + 2] = (data[src + 2] * a + 127) / 255;
                rgbaScratch[dst + 3] = a;
            }
        }
        gpuDevice.queue.writeTexture(
            { texture: atlas.tex, origin: { x: alloc.x, y: alloc.y, z: 0 } },
            rgbaScratch.subarray(0, needed),
            { bytesPerRow: tightW * 4, rowsPerImage: tightH },
            { width: tightW, height: tightH, depthOrArrayLayers: 1 },
        );
    } else {
        const needed = tightW * tightH;
        if (alphaScratch.length < needed) alphaScratch = new Uint8Array(Math.max(needed, alphaScratch.length * 2));
        for (let y = minY, dst = 0; y <= maxY; y++) {
            for (let x = 0, src = (y * rawW + minX) * 4 + 3; x < tightW; x++, src += 4, dst++) {
                alphaScratch[dst] = data[src];
            }
        }
        gpuDevice.queue.writeTexture(
            { texture: atlas.tex, origin: { x: alloc.x, y: alloc.y, z: 0 } },
            alphaScratch.subarray(0, needed),
            { bytesPerRow: tightW, rowsPerImage: tightH },
            { width: tightW, height: tightH, depthOrArrayLayers: 1 },
        );
    }

    const metricFlags = (isColorEmoji ? 1 : 0) | (alloc.grew ? 2 : 0) | (alloc.overflowed ? 4 : 0);
    writeGlyphMetrics(
        writeToMemoryView,
        outMetricsView,
        alloc.x, alloc.y, tightW, tightH,
        minX - leftExt, topExt - minY,
        advancePx * invScale, ascent * invScale, descent * invScale,
        atlas.width, atlas.height, atlas.generation, metricFlags,
    );
    return true;
}

export function rasterizeIconCore(
    gpuDevice,
    glyphAtlas,
    pathText,
    viewBox,
    strokeWidth,
    physWidth,
    physHeight,
    allocateShelfRect,
    writeToMemoryView,
    outMetricsView,
) {
    const w = Math.max(1, Math.min(256, Math.round(physWidth)));
    const h = Math.max(1, Math.min(256, Math.round(physHeight)));
    const vb = viewBox > 0 ? viewBox : 24;
    const p2d = new Path2D(pathText);

    const ctx = ensureCanvas2d('raster', w, h, false);
    ctx.save();
    ctx.clearRect(0, 0, w, h);
    ctx.scale(w / vb, h / vb);
    if (strokeWidth <= 0) {
        ctx.fillStyle = '#ffffff';
        ctx.fill(p2d);
    } else {
        ctx.strokeStyle = '#ffffff';
        ctx.lineWidth = strokeWidth;
        ctx.lineCap = 'round';
        ctx.lineJoin = 'round';
        ctx.stroke(p2d);
    }
    ctx.restore();

    const data = ctx.getImageData(0, 0, w, h).data;
    const needed = w * h;
    if (alphaScratch.length < needed) alphaScratch = new Uint8Array(Math.max(needed, alphaScratch.length * 2));
    for (let i = 0, src = 3; i < needed; i++, src += 4) alphaScratch[i] = data[src];

    const alloc = allocateShelfRect(glyphAtlas, w, h, true);
    if (!alloc) return false;
    gpuDevice.queue.writeTexture(
        { texture: glyphAtlas.tex, origin: { x: alloc.x, y: alloc.y, z: 0 } },
        alphaScratch.subarray(0, needed),
        { bytesPerRow: w, rowsPerImage: h },
        { width: w, height: h, depthOrArrayLayers: 1 },
    );

    const iconFlags = (alloc.grew ? 2 : 0) | (alloc.overflowed ? 4 : 0);
    writeGlyphMetrics(writeToMemoryView, outMetricsView, alloc.x, alloc.y, w, h, 0, h, w, h, 0, glyphAtlas.width, glyphAtlas.height, glyphAtlas.generation, iconFlags);
    return true;
}

function applyTextCanvasSettings(ctx, fontCss, isRtl, isTabularNums) {
    ctx.font = fontCss;
    ctx.textBaseline = 'alphabetic';
    ctx.textAlign = 'left';
    ctx.direction = isRtl ? 'rtl' : 'ltr';
    if ('fontVariantNumeric' in ctx) ctx.fontVariantNumeric = isTabularNums ? 'tabular-nums' : 'normal';
}

function buildCssFont(fontFamilies, familyId, physFontPx, weight, isItalic, isColorEmoji) {
    const style = isItalic ? 'italic ' : '';
    if (isColorEmoji) return `${style}${weight} ${physFontPx}px "Apple Color Emoji", "Segoe UI Emoji", "Noto Color Emoji", sans-serif`;
    const custom = fontFamilies.get(familyId | 0);
    if (custom) return `${style}${weight} ${physFontPx}px ${custom}`;
    return `${style}${weight} ${physFontPx}px system-ui, -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif`;
}

function ensureCanvas2d(slot, w, h, exact) {
    const ctxKey = `${slot}Ctx`;
    if (!canvases[slot]) {
        const initW = exact ? w : Math.max(64, w), initH = exact ? h : Math.max(64, h);
        canvases[slot] = typeof OffscreenCanvas !== 'undefined' ? new OffscreenCanvas(initW, initH) : document.createElement('canvas');
        canvases[ctxKey] = canvases[slot].getContext('2d', slot === 'raster' ? { willReadFrequently: true } : undefined);
    }
    if (exact) {
        if (canvases[slot].width !== w) canvases[slot].width = w;
        if (canvases[slot].height !== h) canvases[slot].height = h;
    } else {
        if (canvases[slot].width < w) canvases[slot].width = Math.max(w, canvases[slot].width * 2);
        if (canvases[slot].height < h) canvases[slot].height = Math.max(h, canvases[slot].height * 2);
    }
    return canvases[ctxKey];
}

function writeGlyphMetrics(writeToMemoryView, outView, tx, ty, w, h, bx, by, adv, asc, desc, aw, ah, gen, flags) {
    metricsView.setUint16(0, tx, true); metricsView.setUint16(2, ty, true);
    metricsView.setUint16(4, w, true); metricsView.setUint16(6, h, true);
    metricsView.setFloat32(8, bx, true); metricsView.setFloat32(12, by, true);
    metricsView.setFloat32(16, adv, true); metricsView.setFloat32(20, asc, true);
    metricsView.setFloat32(24, desc, true); metricsView.setFloat32(28, aw, true);
    metricsView.setFloat32(32, ah, true); metricsView.setUint32(36, gen >>> 0, true);
    metricsView.setUint32(40, flags >>> 0, true); metricsView.setUint32(44, 0, true);
    writeToMemoryView(outView, metricsScratch);
}
