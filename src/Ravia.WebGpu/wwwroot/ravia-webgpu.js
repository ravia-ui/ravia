// Ravia UI Phase-2 WebGPU Canvas Renderer (navigator.gpu) — Lane A5a + A5b (M12a.1–M12a.2)
// Exact 10-binding WGSL ABI (9 @group(0) + 1 @group(1) @binding(0)), real OS-shaped
// R8Unorm glyph/icon shelf atlas, premultiplied RGBA8 color-emoji shelf atlas,
// bounded RGBA8 image shelf + standalone LRU textures, 2D <Canvas> surface cache,
// full DOM pointer/wheel/touch/pinch/key/IME/clipboard bridge, and device.lost + visibility lifecycle.

import {
    getCanvasSurfaceEntry,
    rasterizeCanvas2D as rasterizeCanvas2DCore,
    releaseCanvasSurface as releaseCanvasSurfaceCore,
    purgeCanvasSurfaces as purgeCanvasSurfacesCore,
    decodeSvgBlobAsync,
    tryRenderSimpleSvgToCanvas,
} from './ravia-webgpu-canvas2d.js';
import {
    attachCanvasInput,
    detachCanvasInput,
    setCanvasCursor,
    scheduleGestureTimer as scheduleGestureTimerCore,
    cancelGestureTimer,
} from './ravia-webgpu-input.js';
import {
    attachImeProxy,
    detachImeProxy,
    isImeProxyActive,
    ensureImeProxyFocused,
    readPendingInputUtf8 as readPendingInputUtf8Core,
    writeClipboardOutputUtf8 as writeClipboardOutputUtf8Core,
    pullClipboardTextFromHost,
    syncImeOverlay as syncImeOverlayCore,
    discardImeComposition as discardImeCompositionCore,
} from './ravia-webgpu-ime.js';
import {
    attachLifecycle,
    attachDeviceLostHandler,
    disposeLifecycle,
} from './ravia-webgpu-lifecycle.js';

const CANVAS_SURFACE_MASK = 0x80000000;
const textDecoder = new TextDecoder('utf-8');
const ATLAS_USAGE =
    GPUTextureUsage.TEXTURE_BINDING |
    GPUTextureUsage.COPY_DST |
    GPUTextureUsage.COPY_SRC |
    GPUTextureUsage.RENDER_ATTACHMENT;

let gpuDevice = null, gpuContext = null, gpuPipeline = null;
let group0Layout = null, group1Layout = null, linearSampler = null;
let bindGroup0 = null, fallbackStandaloneBindGroup = null;
let viewportBuffer = null, themeBuffer = null, extrasBuffer = null, clipsBuffer = null;
let instanceBuffer = null, instanceCapacityBytes = 0;
let lastInstanceCount = 0, lastBatches = [], activeFrame = 1;
let canvasEl = null, resizeObserver = null, resizeCallback = null, frameCallback = null;
let imageAsyncCallback = null, rafScheduled = false, rafHandle = 0;
let lastCanvasElementId = '', lastLogicalW = 960, lastLogicalH = 640, lastDpiScale = 1;

const interactiveCallbacks = {
    onPointer: null,
    onWheel: null,
    onTouchOrPinch: null,
    onKeyOrTimer: null,
    onIme: null,
    onClipboard: null,
    onLifecycle: null,
};
const pendingEventScratch = new Uint8Array(48);
const pendingEventView = new DataView(pendingEventScratch.buffer);

const cfg = {
    initialGlyphDim: 1024, maxGlyphDim: 2048,
    initialEmojiDim: 512, maxEmojiDim: 1024,
    imageShelfDim: 2048, standaloneThresholdPx: 512,
    maxStandaloneVramBytes: 48 * 1024 * 1024, maxStandaloneCount: 64,
};

let glyphAtlas = null, emojiAtlas = null, imageShelf = null, fallbackStandaloneTex = null;
const imageShelfEntries = new Map();
const standaloneTextures = new Map();
const imageGenerations = new Map();
let standaloneVramBytes = 0;
const evictedImageIds = [];
const stagedBitmaps = new Map();
let nextStagingBitmapId = 1;
const fontFamilies = new Map();

// Reusable module-scoped scratch buffers (zero per-glyph / per-frame JS allocations).
const canvases = { raster: null, rasterCtx: null };
let alphaScratch = new Uint8Array(64 * 64);
let rgbaScratch = new Uint8Array(64 * 64 * 4);
let uniformScratch = new Uint8Array(16320);
const metricsScratch = new Uint8Array(48);
const metricsView = new DataView(metricsScratch.buffer);
const imageResultScratch = new Uint8Array(32);
const imageResultView = new DataView(imageResultScratch.buffer);
const lastAsyncResultScratch = new Uint8Array(32);
let hasLastAsyncResult = false;
const evictOutScratch = new Uint8Array(64 * 4);
const evictOutView = new DataView(evictOutScratch.buffer);

export function setCallbacks(onResize, onFrame) {
    resizeCallback = onResize;
    frameCallback = onFrame;
}

export function setImageAsyncCallback(onImageCompleted) {
    imageAsyncCallback = onImageCompleted;
}

export function setInteractiveCallbacks(onPointer, onWheel, onTouchOrPinch, onKeyOrTimer, onIme, onClipboard, onLifecycle) {
    Object.assign(interactiveCallbacks, { onPointer, onWheel, onTouchOrPinch, onKeyOrTimer, onIme, onClipboard, onLifecycle });
    if (canvasEl) {
        attachCanvasInput(canvasEl, interactiveCallbacks, pendingEventScratch, pendingEventView, isImeProxyActive, ensureImeProxyFocused, pullClipboardTextFromHost);
        attachImeProxy(canvasEl, interactiveCallbacks, pendingEventView);
    }
}

export function readPendingEventData(outView, byteLen) {
    const n = Math.min(pendingEventScratch.length, byteLen | 0);
    if (n <= 0) return 0;
    writeToMemoryView(outView, pendingEventScratch.subarray(0, n));
    return n;
}

export const readPendingInputUtf8 = readPendingInputUtf8Core;
export const writeClipboardOutputUtf8 = writeClipboardOutputUtf8Core;
export const releaseCanvasSurface = (surfaceTextureId) => releaseCanvasSurfaceCore(surfaceTextureId >>> 0);
export const purgeCanvasSurfaces = purgeCanvasSurfacesCore;
export const setCursor = (cursorStyle) => setCanvasCursor(cursorStyle | 0);
export const syncImeOverlay = syncImeOverlayCore;
export const discardImeComposition = discardImeCompositionCore;
export const scheduleGestureTimer = scheduleGestureTimerCore;

export function rasterizeCanvas2D(surfaceTextureId, physWidth, physHeight, dpiScale, encodedView, byteLen, currentFrame, outResultView) {
    if (!gpuDevice || !group1Layout || byteLen <= 0) return false;
    activeFrame = Math.max(activeFrame, (currentFrame >>> 0) || 1);
    const res = rasterizeCanvas2DCore(gpuDevice, group1Layout, fontFamilies, surfaceTextureId >>> 0, physWidth | 0, physHeight | 0, dpiScale, copyFromMemoryView(encodedView, byteLen), activeFrame);
    if (!res) return false;
    writeImageUploadResult(outResultView, res);
    return true;
}

export function purgeEvictableImages(aggressive) {
    if (aggressive) {
        for (const st of standaloneTextures.values()) st.tex.destroy();
        standaloneTextures.clear();
        standaloneVramBytes = 0;
        imageShelfEntries.clear();
        for (const s of stagedBitmaps.values()) { if (s.bitmap?.close) s.bitmap.close(); }
        stagedBitmaps.clear();
        imageGenerations.clear();
        evictedImageIds.length = 0;
        if (gpuDevice && imageShelf) resetShelfAtlas(imageShelf);
        return;
    }

    for (const [id, entry] of standaloneTextures.entries()) {
        if (entry.lastFrame !== activeFrame) {
            standaloneTextures.delete(id);
            standaloneVramBytes = Math.max(0, standaloneVramBytes - entry.bytes);
            entry.tex.destroy();
            evictedImageIds.push(id);
        }
    }
}

export function readLastAsyncImageResult(resultView) {
    if (!hasLastAsyncResult) return false;
    writeToMemoryView(resultView, lastAsyncResultScratch);
    return true;
}

export function configureAtlasOptions(
    initialGlyphDim, maxGlyphDim, initialEmojiDim, maxEmojiDim,
    imageShelfDim, standaloneThresholdPx, maxStandaloneVramBytes, maxStandaloneCount,
) {
    cfg.maxGlyphDim = clampPow2(maxGlyphDim, 128, 4096);
    cfg.initialGlyphDim = Math.min(clampPow2(initialGlyphDim, 128, 4096), cfg.maxGlyphDim);
    cfg.maxEmojiDim = clampPow2(maxEmojiDim, 128, 2048);
    cfg.initialEmojiDim = Math.min(clampPow2(initialEmojiDim, 128, 2048), cfg.maxEmojiDim);
    cfg.imageShelfDim = clampPow2(imageShelfDim, 256, 4096);
    cfg.standaloneThresholdPx = Math.max(64, Math.min(2048, standaloneThresholdPx | 0));
    cfg.maxStandaloneVramBytes = Math.max(64 * 1024, Math.min(256 * 1024 * 1024, Math.floor(maxStandaloneVramBytes)));
    cfg.maxStandaloneCount = Math.max(1, Math.min(256, maxStandaloneCount | 0));
}

export function requestDemandFrame() {
    if (rafScheduled || !frameCallback) return;
    rafScheduled = true;
    rafHandle = requestAnimationFrame(() => {
        rafScheduled = false;
        rafHandle = 0;
        if (frameCallback) frameCallback();
    });
}

function cancelPendingRaf() {
    if (rafScheduled && rafHandle) {
        cancelAnimationFrame(rafHandle);
    }
    rafScheduled = false;
    rafHandle = 0;
}

export async function initWebGpu(canvasElementId, logicalWidth, logicalHeight, dpiScale) {
    lastCanvasElementId = canvasElementId;
    lastLogicalW = logicalWidth;
    lastLogicalH = logicalHeight;
    lastDpiScale = dpiScale;
    const ok = await initWebGpuDevice(canvasElementId, logicalWidth, logicalHeight, dpiScale);
    if (!ok) return false;

    attachCanvasInput(canvasEl, interactiveCallbacks, pendingEventScratch, pendingEventView, isImeProxyActive, ensureImeProxyFocused, pullClipboardTextFromHost);
    attachImeProxy(canvasEl, interactiveCallbacks, pendingEventView);
    attachLifecycle({
        cancelRaf: cancelPendingRaf,
        cancelGestureTimer,
        teardownDeviceResources,
        reinitializeDevice: () => initWebGpuDevice(lastCanvasElementId, lastLogicalW, lastLogicalH, lastDpiScale),
        notifyLifecycle: (kind, reason) => { if (interactiveCallbacks.onLifecycle) interactiveCallbacks.onLifecycle(kind, reason); },
    });
    return true;
}

async function initWebGpuDevice(canvasElementId, logicalWidth, logicalHeight, dpiScale) {
    if (!navigator.gpu) { console.warn('[Ravia WebGPU] navigator.gpu unavailable.'); return false; }
    canvasEl = document.getElementById(canvasElementId);
    if (!canvasEl) { console.warn('[Ravia WebGPU] Canvas not found:', canvasElementId); return false; }

    const adapter = await navigator.gpu.requestAdapter();
    if (!adapter) { console.warn('[Ravia WebGPU] requestAdapter() returned null.'); return false; }
    gpuDevice = await adapter.requestDevice();
    gpuDevice.addEventListener('uncapturederror', (e) => console.error('[Ravia WebGPU]', e.error?.message || e.error));
    attachDeviceLostHandler(gpuDevice);

    gpuContext = canvasEl.getContext('webgpu');
    if (!gpuContext) { console.warn('[Ravia WebGPU] webgpu context unavailable.'); return false; }

    const rawFormat = navigator.gpu.getPreferredCanvasFormat();
    const canvasFormat = rawFormat.endsWith('-srgb') ? rawFormat.slice(0, -5) : rawFormat;
    resizeWebGpu(logicalWidth, logicalHeight, dpiScale);
    gpuContext.configure({ device: gpuDevice, format: canvasFormat, alphaMode: 'opaque' });

    const wgslUrl = new URL('./ravia-primitives.wgsl', import.meta.url);
    const shaderResp = await fetch(wgslUrl);
    if (!shaderResp.ok) { console.error(`[Ravia WebGPU] WGSL fetch ${shaderResp.status}: ${wgslUrl.href}`); return false; }
    const shaderModule = gpuDevice.createShaderModule({ code: await shaderResp.text() });
    if (shaderModule.getCompilationInfo) {
        for (const m of (await shaderModule.getCompilationInfo()).messages) {
            if (m.type === 'error') console.error(`[Ravia WGSL ${m.lineNum}:${m.linePos}]`, m.message);
        }
    }

    const uboUsage = GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST;
    viewportBuffer = gpuDevice.createBuffer({ size: 16, usage: uboUsage });
    themeBuffer = gpuDevice.createBuffer({ size: 1024, usage: uboUsage });
    extrasBuffer = gpuDevice.createBuffer({ size: 16320, usage: uboUsage });
    clipsBuffer = gpuDevice.createBuffer({ size: 4032, usage: uboUsage });

    linearSampler = gpuDevice.createSampler({ magFilter: 'linear', minFilter: 'linear' });
    glyphAtlas = createShelfAtlas('r8unorm', cfg.initialGlyphDim, cfg.maxGlyphDim, 1);
    emojiAtlas = createShelfAtlas('rgba8unorm', cfg.initialEmojiDim, cfg.maxEmojiDim, 1);
    imageShelf = createShelfAtlas('rgba8unorm', cfg.imageShelfDim, cfg.imageShelfDim, 1);
    fallbackStandaloneTex = createFallbackRgbaTexture(gpuDevice);

    const VF = GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT;
    const F = GPUShaderStage.FRAGMENT;
    group0Layout = gpuDevice.createBindGroupLayout({
        entries: [
            { binding: 0, visibility: VF, buffer: { type: 'uniform' } },
            { binding: 1, visibility: F, buffer: { type: 'uniform' } },
            { binding: 2, visibility: F, texture: { sampleType: 'float' } },
            { binding: 3, visibility: F, sampler: { type: 'filtering' } },
            { binding: 4, visibility: F, texture: { sampleType: 'float' } },
            { binding: 5, visibility: F, sampler: { type: 'filtering' } },
            { binding: 6, visibility: F, texture: { sampleType: 'float' } },
            { binding: 7, visibility: VF, buffer: { type: 'uniform' } },
            { binding: 8, visibility: F, buffer: { type: 'uniform' } },
        ],
    });
    group1Layout = gpuDevice.createBindGroupLayout({
        entries: [{ binding: 0, visibility: F, texture: { sampleType: 'float' } }],
    });

    gpuPipeline = gpuDevice.createRenderPipeline({
        layout: gpuDevice.createPipelineLayout({ bindGroupLayouts: [group0Layout, group1Layout] }),
        vertex: {
            module: shaderModule,
            entryPoint: 'vs_main',
            buffers: [{
                arrayStride: 80,
                stepMode: 'instance',
                attributes: [
                    { shaderLocation: 0, offset: 0, format: 'float32x4' },
                    { shaderLocation: 1, offset: 16, format: 'float32x4' },
                    { shaderLocation: 2, offset: 32, format: 'float32x4' },
                    { shaderLocation: 3, offset: 48, format: 'float32x4' },
                    { shaderLocation: 4, offset: 64, format: 'uint32x4' },
                ],
            }],
        },
        fragment: {
            module: shaderModule,
            entryPoint: 'fs_main',
            targets: [{
                format: canvasFormat,
                blend: {
                    color: { srcFactor: 'src-alpha', dstFactor: 'one-minus-src-alpha', operation: 'add' },
                    alpha: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' },
                },
            }],
        },
        primitive: { topology: 'triangle-list' },
    });

    rebuildBindGroup0();
    fallbackStandaloneBindGroup = gpuDevice.createBindGroup({
        layout: group1Layout,
        entries: [{ binding: 0, resource: fallbackStandaloneTex.createView() }],
    });

    if (typeof ResizeObserver !== 'undefined' && !resizeObserver) {
        resizeObserver = new ResizeObserver((entries) => {
            for (const entry of entries) {
                const dpr = window.devicePixelRatio || 1;
                const cssW = Math.max(1, entry.contentRect.width);
                const cssH = Math.max(1, entry.contentRect.height);
                lastLogicalW = cssW;
                lastLogicalH = cssH;
                lastDpiScale = dpr;
                resizeWebGpu(cssW, cssH, dpr);
                if (resizeCallback) resizeCallback(cssW, cssH, dpr);
            }
        });
        resizeObserver.observe(canvasEl);
    }
    return true;
}

export function resizeWebGpu(logicalWidth, logicalHeight, dpiScale) {
    if (!canvasEl) return;
    const dpr = dpiScale > 0 ? dpiScale : (window.devicePixelRatio || 1);
    canvasEl.width = Math.max(1, Math.round(logicalWidth * dpr));
    canvasEl.height = Math.max(1, Math.round(logicalHeight * dpr));
}

export function registerFontFamily(familyId, cssFontStack, fontBytesView, fontByteLen) {
    if (!cssFontStack) return;
    fontFamilies.set(familyId | 0, cssFontStack);
    if (fontByteLen > 0 && typeof FontFace !== 'undefined' && typeof document !== 'undefined' && document.fonts) {
        try {
            const primaryName = cssFontStack.split(',')[0].trim().replace(/^["']|["']$/g, '');
            if (!primaryName) return;
            const bytes = copyFromMemoryView(fontBytesView, fontByteLen).slice();
            new FontFace(primaryName, bytes.buffer).load().then((loaded) => {
                document.fonts.add(loaded);
                if (frameCallback) requestDemandFrame();
            }).catch(() => {});
        } catch { /* CSS fallback stack remains active */ }
    }
}

export function rasterizeGlyph(utf8View, utf8Len, fontFamilyId, fontSizePx, fontWeight, flags, dpiScale, outMetricsView) {
    if (!gpuDevice || !glyphAtlas || !emojiAtlas || utf8Len <= 0) return false;
    const text = textDecoder.decode(copyFromMemoryView(utf8View, utf8Len));
    // Bitmask must match C# WebGpuGlyphFlags: Italic=1, ColorEmoji=2, Icon=4, TabularNums=8, Rtl=16.
    const isItalic = (flags & 1) !== 0;
    const isColorEmoji = (flags & 2) !== 0;
    const isTabularNums = (flags & 8) !== 0;
    const isRtl = (flags & 16) !== 0;
    const scale = dpiScale > 0 ? dpiScale : 1;
    const invScale = 1 / scale;
    const physFontPx = Math.max(4, fontSizePx * scale);
    const fontCss = buildCssFont(fontFamilyId, physFontPx, fontWeight > 0 ? fontWeight : 400, isItalic, isColorEmoji);

    const ctx = ensureCanvas2d('raster', 64, 64, false);
    applyTextCanvasSettings(ctx, fontCss, isRtl, isTabularNums);

    const m = ctx.measureText(text);
    const ascent = Math.max(physFontPx * 0.8, m.fontBoundingBoxAscent || m.actualBoundingBoxAscent || physFontPx * 0.82);
    const descent = Math.max(physFontPx * 0.2, m.fontBoundingBoxDescent || m.actualBoundingBoxDescent || physFontPx * 0.22);
    const advancePx = Math.max(0, m.width || physFontPx * 0.5);
    const atlas = isColorEmoji ? emojiAtlas : glyphAtlas;

    if (text.trim().length === 0) {
        writeGlyphMetrics(outMetricsView, 0, 0, 0, 0, 0, 0, advancePx * invScale, ascent * invScale, descent * invScale, atlas.width, atlas.height, atlas.generation, isColorEmoji ? 1 : 0);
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
        writeGlyphMetrics(outMetricsView, 0, 0, 0, 0, 0, 0, advancePx * invScale, ascent * invScale, descent * invScale, atlas.width, atlas.height, atlas.generation, isColorEmoji ? 1 : 0);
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
        outMetricsView,
        alloc.x, alloc.y, tightW, tightH,
        minX - leftExt, topExt - minY,
        advancePx * invScale, ascent * invScale, descent * invScale,
        atlas.width, atlas.height, atlas.generation, metricFlags,
    );
    return true;
}

export function rasterizeIcon(pathUtf8View, pathLen, viewBox, strokeWidth, physWidth, physHeight, outMetricsView) {
    if (!gpuDevice || !glyphAtlas || pathLen <= 0 || typeof Path2D === 'undefined') return false;
    const w = Math.max(1, Math.min(256, Math.round(physWidth)));
    const h = Math.max(1, Math.min(256, Math.round(physHeight)));
    const vb = viewBox > 0 ? viewBox : 24;
    const p2d = new Path2D(textDecoder.decode(copyFromMemoryView(pathUtf8View, pathLen)));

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
    writeGlyphMetrics(outMetricsView, alloc.x, alloc.y, w, h, 0, h, w, h, 0, glyphAtlas.width, glyphAtlas.height, glyphAtlas.generation, iconFlags);
    return true;
}

export async function fetchAndDecodeImage(url, maxBytes) {
    try {
        const resp = await fetch(url);
        if (!resp.ok) return null;
        const cl = resp.headers.get('content-length');
        if (cl && Number(cl) > maxBytes) return null;
        const blob = await resp.blob();
        if (blob.size <= 0 || blob.size > maxBytes) return null;
        const bitmap = await createImageBitmap(blob, { premultiplyAlpha: 'none' }).catch(() => createImageBitmap(blob));
        const stagingId = nextStagingBitmapId++;
        if (nextStagingBitmapId > 0x7FFFFFF0) nextStagingBitmapId = 1;
        stagedBitmaps.set(stagingId, { bitmap, natW: bitmap.width, natH: bitmap.height });
        return `${stagingId}|${bitmap.width}|${bitmap.height}|${bitmap.width}|${bitmap.height}`;
    } catch { return null; }
}

export function releaseStagedBitmap(stagingBitmapId) {
    const id = stagingBitmapId >>> 0;
    const entry = stagedBitmaps.get(id);
    if (!entry) return;
    stagedBitmaps.delete(id);
    if (entry.bitmap && typeof entry.bitmap.close === 'function') entry.bitmap.close();
}

export function uploadImageRgba8(imageId, rgba8View, byteLen, width, height, currentFrame, outResultView) {
    if (!gpuDevice || !imageShelf || width <= 0 || height <= 0 || byteLen < width * height * 4) return false;
    activeFrame = Math.max(activeFrame, (currentFrame >>> 0) || 1);
    const res = uploadImageToTier(imageId >>> 0, copyFromMemoryView(rgba8View, byteLen), width | 0, height | 0, activeFrame, false);
    if (!res) return false;
    writeImageUploadResult(outResultView, res);
    return true;
}

export function stageDecodedBitmap(imageId, stagingBitmapId, width, height, currentFrame, outResultView) {
    const entry = stagedBitmaps.get(stagingBitmapId >>> 0);
    if (!entry) return false;
    stagedBitmaps.delete(stagingBitmapId >>> 0);
    try {
        if (!gpuDevice || !imageShelf) return false;
        activeFrame = Math.max(activeFrame, (currentFrame >>> 0) || 1);
        const res = uploadImageToTier(imageId >>> 0, entry.bitmap, entry.bitmap.width || width, entry.bitmap.height || height, activeFrame, true);
        if (!res) return false;
        writeImageUploadResult(outResultView, res);
        return true;
    } finally {
        if (entry.bitmap && typeof entry.bitmap.close === 'function') entry.bitmap.close();
    }
}

export function rasterizeSvgSync(imageId, svgUtf8View, byteLen, targetWidthPx, targetHeightPx, currentFrame, outResultView) {
    if (!gpuDevice || !imageShelf || byteLen <= 0 || targetWidthPx <= 0 || targetHeightPx <= 0) return false;
    const canvas = tryRenderSimpleSvgToCanvas(textDecoder.decode(copyFromMemoryView(svgUtf8View, byteLen)), targetWidthPx | 0, targetHeightPx | 0);
    if (!canvas) return false;
    activeFrame = Math.max(activeFrame, (currentFrame >>> 0) || 1);
    const res = uploadImageToTier(imageId >>> 0, canvas, targetWidthPx | 0, targetHeightPx | 0, activeFrame, true);
    if (!res) return false;
    writeImageUploadResult(outResultView, res);
    return true;
}

export function beginAsyncDecodeImageBytes(imageId, generation, encodedView, byteLen, isSvg, maxWidthPx, maxHeightPx) {
    if (!gpuDevice || !imageShelf || byteLen <= 0) return false;
    const id = imageId >>> 0, gen = generation >>> 0;
    imageGenerations.set(id, gen);
    const copy = copyFromMemoryView(encodedView, byteLen).slice();
    const p = isSvg ? decodeSvgBlobAsync(copy, maxWidthPx | 0, maxHeightPx | 0) : decodeRasterBlobAsync(copy);
    p.then((decoded) => {
        if (imageGenerations.get(id) !== gen) {
            if (decoded?.close) decoded.close();
            return;
        }
        imageGenerations.delete(id);
        if (!decoded || !gpuDevice || !imageShelf) { notifyAsyncImageDone(id, gen, false, null); return; }
        try {
            const res = uploadImageToTier(id, decoded.source, decoded.width, decoded.height, activeFrame, true);
            notifyAsyncImageDone(id, gen, !!res, res);
        } finally { if (decoded.close) decoded.close(); }
    }).catch(() => {
        if (imageGenerations.get(id) === gen) {
            imageGenerations.delete(id);
            notifyAsyncImageDone(id, gen, false, null);
        }
    });
    return true;
}

export function releaseImageTexture(imageId) {
    const id = imageId >>> 0;
    imageGenerations.delete(id);
    imageShelfEntries.delete(id);
    const st = standaloneTextures.get(id);
    if (st) {
        standaloneTextures.delete(id);
        standaloneVramBytes = Math.max(0, standaloneVramBytes - st.bytes);
        st.tex.destroy();
    }
}

export function drainEvictedImageIds(outIdsView, maxCount) {
    if (evictedImageIds.length === 0 || maxCount <= 0) return 0;
    const count = Math.min(evictedImageIds.length, maxCount | 0, evictOutScratch.length >>> 2);
    for (let i = 0; i < count; i++) evictOutView.setUint32(i * 4, evictedImageIds[i] >>> 0, true);
    evictedImageIds.splice(0, count);
    writeToMemoryView(outIdsView, evictOutScratch.subarray(0, count * 4));
    return count;
}

export function uploadThemePalette(themeView) {
    if (!gpuDevice || !themeBuffer) return;
    const bytes = copyFromMemoryView(themeView, 1024);
    gpuDevice.queue.writeBuffer(themeBuffer, 0, bytes, 0, bytes.byteLength);
    if (lastInstanceCount > 0 && instanceBuffer) encodeAndSubmitBatchedPass(lastBatches, lastInstanceCount, false);
}

export function submitFrame(viewportView, themeView, extrasView, clipsView, instancesView, instanceCount) {
    const batches = instanceCount > 0 ? [{ firstInstance: 0, instanceCount: instanceCount >>> 0, standaloneImageId: 0 }] : [];
    submitFrameCore(viewportView, themeView, extrasView, clipsView, instancesView, instanceCount, batches);
}

export function submitFrameBatched(viewportView, themeView, extrasView, clipsView, instancesView, instanceCount, batchView, batchCount) {
    const batches = [];
    if (batchCount > 0) {
        const bBytes = copyFromMemoryView(batchView, batchCount * 12);
        const dv = new DataView(bBytes.buffer, bBytes.byteOffset, bBytes.byteLength);
        for (let i = 0; i < batchCount; i++) {
            const off = i * 12;
            batches.push({ firstInstance: dv.getUint32(off, true), instanceCount: dv.getUint32(off + 4, true), standaloneImageId: dv.getUint32(off + 8, true) });
        }
    }
    submitFrameCore(viewportView, themeView, extrasView, clipsView, instancesView, instanceCount, batches);
}

export function disposeWebGpu() {
    disposeLifecycle();
    cancelPendingRaf();
    detachCanvasInput();
    detachImeProxy();
    if (resizeObserver) { resizeObserver.disconnect(); resizeObserver = null; }
    teardownDeviceResources();
    resizeCallback = frameCallback = imageAsyncCallback = null;
    interactiveCallbacks.onPointer = interactiveCallbacks.onWheel = interactiveCallbacks.onTouchOrPinch = null;
    interactiveCallbacks.onKeyOrTimer = interactiveCallbacks.onIme = interactiveCallbacks.onClipboard = interactiveCallbacks.onLifecycle = null;
}

function teardownDeviceResources() {
    purgeCanvasSurfacesCore();
    for (const st of standaloneTextures.values()) st.tex.destroy();
    for (const s of stagedBitmaps.values()) { if (s.bitmap?.close) s.bitmap.close(); }
    standaloneTextures.clear(); imageShelfEntries.clear(); stagedBitmaps.clear(); imageGenerations.clear();
    standaloneVramBytes = 0; evictedImageIds.length = 0; hasLastAsyncResult = false; activeFrame = 1;
    for (const r of [glyphAtlas?.tex, emojiAtlas?.tex, imageShelf?.tex, fallbackStandaloneTex, instanceBuffer, viewportBuffer, themeBuffer, extrasBuffer, clipsBuffer]) {
        if (r) r.destroy();
    }
    glyphAtlas = emojiAtlas = imageShelf = fallbackStandaloneTex = null;
    instanceBuffer = viewportBuffer = themeBuffer = extrasBuffer = clipsBuffer = null;
    bindGroup0 = fallbackStandaloneBindGroup = gpuDevice = gpuContext = gpuPipeline = null;
    group0Layout = group1Layout = linearSampler = null;
    lastInstanceCount = 0; lastBatches = [];
}

// --- Internal helpers ---

function submitFrameCore(viewportView, themeView, extrasView, clipsView, instancesView, instanceCount, batches) {
    if (!gpuDevice || !gpuContext || !gpuPipeline) return;
    gpuDevice.queue.writeBuffer(viewportBuffer, 0, copyFromMemoryView(viewportView, 16));
    gpuDevice.queue.writeBuffer(themeBuffer, 0, copyFromMemoryView(themeView, 1024));
    gpuDevice.queue.writeBuffer(extrasBuffer, 0, copyFromMemoryView(extrasView, 16320));
    gpuDevice.queue.writeBuffer(clipsBuffer, 0, copyFromMemoryView(clipsView, 4032));

    const instByteLen = Math.max(0, (instanceCount | 0) * 80);
    const needed = Math.max(80, instByteLen);
    if (!instanceBuffer || needed > instanceCapacityBytes) {
        if (instanceBuffer) instanceBuffer.destroy();
        instanceCapacityBytes = Math.max(needed, instanceCapacityBytes * 2 || 65536);
        instanceBuffer = gpuDevice.createBuffer({ size: instanceCapacityBytes, usage: GPUBufferUsage.VERTEX | GPUBufferUsage.COPY_DST });
    }
    if (instByteLen > 0) gpuDevice.queue.writeBuffer(instanceBuffer, 0, copyFromMemoryView(instancesView, instByteLen), 0, instByteLen);

    lastInstanceCount = instanceCount | 0;
    lastBatches = batches;
    encodeAndSubmitBatchedPass(batches, lastInstanceCount, true);
    activeFrame = ((activeFrame + 1) >>> 0) || 1;
}

function encodeAndSubmitBatchedPass(batches, totalInstances, stampFrame) {
    if (!gpuDevice || !gpuContext || !gpuPipeline || !instanceBuffer || !bindGroup0) return;
    const encoder = gpuDevice.createCommandEncoder();
    const pass = encoder.beginRenderPass({
        colorAttachments: [{
            view: gpuContext.getCurrentTexture().createView(),
            clearValue: { r: 0.059, g: 0.067, b: 0.090, a: 1.0 },
            loadOp: 'clear',
            storeOp: 'store',
        }],
    });
    pass.setPipeline(gpuPipeline);
    pass.setBindGroup(0, bindGroup0);
    pass.setVertexBuffer(0, instanceBuffer);

    if (batches.length > 0) {
        let activeStandalone = -1;
        for (let i = 0; i < batches.length; i++) {
            const b = batches[i];
            if (b.instanceCount === 0) continue;
            if (b.standaloneImageId !== activeStandalone) {
                activeStandalone = b.standaloneImageId;
                const st = activeStandalone > 0
                    ? ((activeStandalone & CANVAS_SURFACE_MASK) !== 0
                        ? getCanvasSurfaceEntry(activeStandalone)
                        : standaloneTextures.get(activeStandalone))
                    : null;
                if (stampFrame && st) st.lastFrame = activeFrame;
                pass.setBindGroup(1, st ? st.bindGroup : fallbackStandaloneBindGroup);
            }
            pass.draw(6, b.instanceCount, 0, b.firstInstance);
        }
    } else if (totalInstances > 0) {
        pass.setBindGroup(1, fallbackStandaloneBindGroup);
        pass.draw(6, totalInstances, 0, 0);
    }

    pass.end();
    gpuDevice.queue.submit([encoder.finish()]);
}

function createShelfAtlas(format, initialDim, maxDim, pad) {
    const tex = gpuDevice.createTexture({ size: { width: initialDim, height: initialDim, depthOrArrayLayers: 1 }, format, usage: ATLAS_USAGE });
    return { tex, format, width: initialDim, height: initialDim, maxDim, curX: pad, curY: pad, rowH: 0, generation: 1, pad };
}

function rebuildBindGroup0() {
    if (!gpuDevice || !group0Layout || !glyphAtlas || !imageShelf || !emojiAtlas) return;
    bindGroup0 = gpuDevice.createBindGroup({
        layout: group0Layout,
        entries: [
            { binding: 0, resource: { buffer: viewportBuffer } },
            { binding: 1, resource: { buffer: themeBuffer } },
            { binding: 2, resource: glyphAtlas.tex.createView() },
            { binding: 3, resource: linearSampler },
            { binding: 4, resource: imageShelf.tex.createView() },
            { binding: 5, resource: linearSampler },
            { binding: 6, resource: emojiAtlas.tex.createView() },
            { binding: 7, resource: { buffer: extrasBuffer } },
            { binding: 8, resource: { buffer: clipsBuffer } },
        ],
    });
}

function allocateShelfRect(atlas, w, h, allowReset) {
    const pad = atlas.pad;
    if (w + pad * 2 > atlas.maxDim || h + pad * 2 > atlas.maxDim) return null;
    if (atlas.curX + w + pad > atlas.width) { atlas.curX = pad; atlas.curY += atlas.rowH + pad; atlas.rowH = 0; }

    let grew = false, overflowed = false;
    while (atlas.curY + h + pad > atlas.height || atlas.curX + w + pad > atlas.width) {
        if (atlas.width < atlas.maxDim) {
            growShelfAtlas(atlas);
            grew = true;
            if (atlas.curX + w + pad > atlas.width) { atlas.curX = pad; atlas.curY += atlas.rowH + pad; atlas.rowH = 0; }
        } else if (allowReset) {
            resetShelfAtlas(atlas);
            overflowed = true;
            break;
        } else {
            return null;
        }
    }

    const x = atlas.curX, y = atlas.curY;
    atlas.curX += w + pad;
    if (h > atlas.rowH) atlas.rowH = h;
    return { x, y, grew, overflowed };
}

function growShelfAtlas(atlas) {
    const nextDim = Math.min(atlas.maxDim, atlas.width * 2);
    const oldTex = atlas.tex;
    const newTex = gpuDevice.createTexture({ size: { width: nextDim, height: nextDim, depthOrArrayLayers: 1 }, format: atlas.format, usage: ATLAS_USAGE });
    const encoder = gpuDevice.createCommandEncoder();
    encoder.copyTextureToTexture({ texture: oldTex }, { texture: newTex }, { width: atlas.width, height: atlas.height, depthOrArrayLayers: 1 });
    gpuDevice.queue.submit([encoder.finish()]);
    oldTex.destroy();
    atlas.tex = newTex; atlas.width = nextDim; atlas.height = nextDim;
    rebuildBindGroup0();
}

function resetShelfAtlas(atlas) {
    const oldTex = atlas.tex;
    atlas.tex = gpuDevice.createTexture({ size: { width: atlas.width, height: atlas.height, depthOrArrayLayers: 1 }, format: atlas.format, usage: ATLAS_USAGE });
    oldTex.destroy();
    atlas.curX = atlas.pad; atlas.curY = atlas.pad; atlas.rowH = 0;
    atlas.generation = ((atlas.generation + 1) >>> 0) || 1;
    rebuildBindGroup0();
}

function uploadImageToTier(imageId, payload, w, h, currentFrame, isExternal) {
    releaseImageTexture(imageId);
    if (w <= cfg.standaloneThresholdPx && h <= cfg.standaloneThresholdPx) {
        let alloc = allocateShelfRect(imageShelf, w, h, false);
        if (!alloc && !hasShelfEntryPinnedOnFrame(currentFrame)) {
            for (const id of imageShelfEntries.keys()) { if (id !== imageId) evictedImageIds.push(id); }
            imageShelfEntries.clear();
            resetShelfAtlas(imageShelf);
            alloc = allocateShelfRect(imageShelf, w, h, true);
        }
        if (alloc) {
            writeTexturePayload(imageShelf.tex, alloc.x, alloc.y, payload, w, h, isExternal);
            const dim = imageShelf.width, inv = 1 / dim;
            const u0 = (alloc.x + 0.5) * inv, v0 = (alloc.y + 0.5) * inv;
            const u1 = (alloc.x + w - 0.5) * inv, v1 = (alloc.y + h - 0.5) * inv;
            imageShelfEntries.set(imageId, { x: alloc.x, y: alloc.y, w, h, lastFrame: currentFrame });
            const packedDim = (dim & 0xFFFF) | ((dim & 0xFFFF) << 16);
            return { tier: 1, x: alloc.x, y: alloc.y, w, h, u0, v0, u1, v1, atlasDim: packedDim >>> 0 };
        }
    }

    const bytes = w * h * 4;
    evictStandaloneUntilFits(bytes, currentFrame, imageId);
    const tex = gpuDevice.createTexture({
        size: { width: w, height: h, depthOrArrayLayers: 1 },
        format: 'rgba8unorm',
        usage: GPUTextureUsage.TEXTURE_BINDING | GPUTextureUsage.COPY_DST | GPUTextureUsage.RENDER_ATTACHMENT,
    });
    writeTexturePayload(tex, 0, 0, payload, w, h, isExternal);
    const bindGroup = gpuDevice.createBindGroup({ layout: group1Layout, entries: [{ binding: 0, resource: tex.createView() }] });
    standaloneTextures.set(imageId, { tex, bindGroup, w, h, bytes, lastFrame: currentFrame });
    standaloneVramBytes += bytes;
    const packedStandaloneDim = (w & 0xFFFF) | ((h & 0xFFFF) << 16);
    return { tier: 2, x: 0, y: 0, w, h, u0: 0, v0: 0, u1: 1, v1: 1, atlasDim: packedStandaloneDim >>> 0 };
}

function hasShelfEntryPinnedOnFrame(frame) {
    for (const entry of imageShelfEntries.values()) {
        if (entry.lastFrame === frame) return true;
    }
    return false;
}

function writeTexturePayload(tex, x, y, payload, w, h, isExternal) {
    if (isExternal) {
        gpuDevice.queue.copyExternalImageToTexture({ source: payload }, { texture: tex, origin: { x, y } }, { width: w, height: h });
    } else {
        gpuDevice.queue.writeTexture({ texture: tex, origin: { x, y, z: 0 } }, payload, { bytesPerRow: w * 4, rowsPerImage: h }, { width: w, height: h, depthOrArrayLayers: 1 });
    }
}

function evictStandaloneUntilFits(incomingBytes, frame, excludeImageId) {
    while (standaloneTextures.size > 0 &&
        (standaloneVramBytes + incomingBytes > cfg.maxStandaloneVramBytes || standaloneTextures.size >= cfg.maxStandaloneCount)) {
        let victimId = 0, oldestFrame = Infinity;
        for (const [id, entry] of standaloneTextures.entries()) {
            if (id !== excludeImageId && entry.lastFrame !== frame && entry.lastFrame < oldestFrame) {
                oldestFrame = entry.lastFrame;
                victimId = id;
            }
        }
        if (victimId === 0) break;
        const victim = standaloneTextures.get(victimId);
        standaloneTextures.delete(victimId);
        standaloneVramBytes = Math.max(0, standaloneVramBytes - victim.bytes);
        victim.tex.destroy();
        evictedImageIds.push(victimId);
    }
}

function notifyAsyncImageDone(imageId, generation, success, res) {
    if (success && res) { writeImageUploadResult(lastAsyncResultScratch, res); hasLastAsyncResult = true; }
    else hasLastAsyncResult = false;
    if (imageAsyncCallback) imageAsyncCallback(imageId | 0, generation | 0, !!success);
}

async function decodeRasterBlobAsync(bytes) {
    const blob = new Blob([bytes]);
    const bitmap = await createImageBitmap(blob, { premultiplyAlpha: 'none' }).catch(() => createImageBitmap(blob));
    return { source: bitmap, width: bitmap.width, height: bitmap.height, close: () => bitmap.close() };
}

function applyTextCanvasSettings(ctx, fontCss, isRtl, isTabularNums) {
    ctx.font = fontCss;
    ctx.textBaseline = 'alphabetic';
    ctx.textAlign = 'left';
    ctx.direction = isRtl ? 'rtl' : 'ltr';
    if ('fontVariantNumeric' in ctx) ctx.fontVariantNumeric = isTabularNums ? 'tabular-nums' : 'normal';
}

function buildCssFont(familyId, physFontPx, weight, isItalic, isColorEmoji) {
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

function writeGlyphMetrics(outView, tx, ty, w, h, bx, by, adv, asc, desc, aw, ah, gen, flags) {
    metricsView.setUint16(0, tx, true); metricsView.setUint16(2, ty, true);
    metricsView.setUint16(4, w, true); metricsView.setUint16(6, h, true);
    metricsView.setFloat32(8, bx, true); metricsView.setFloat32(12, by, true);
    metricsView.setFloat32(16, adv, true); metricsView.setFloat32(20, asc, true);
    metricsView.setFloat32(24, desc, true); metricsView.setFloat32(28, aw, true);
    metricsView.setFloat32(32, ah, true); metricsView.setUint32(36, gen >>> 0, true);
    metricsView.setUint32(40, flags >>> 0, true); metricsView.setUint32(44, 0, true);
    writeToMemoryView(outView, metricsScratch);
}

function writeImageUploadResult(outView, r) {
    imageResultView.setUint32(0, r.tier >>> 0, true);
    imageResultView.setUint16(4, r.x, true); imageResultView.setUint16(6, r.y, true);
    imageResultView.setUint16(8, r.w, true); imageResultView.setUint16(10, r.h, true);
    imageResultView.setFloat32(12, r.u0, true); imageResultView.setFloat32(16, r.v0, true);
    imageResultView.setFloat32(20, r.u1, true); imageResultView.setFloat32(24, r.v1, true);
    imageResultView.setUint32(28, r.atlasDim >>> 0, true);
    writeToMemoryView(outView, imageResultScratch);
}

function copyFromMemoryView(memoryView, expectedLen) {
    if (!memoryView) return new Uint8Array(0);
    const viewLen = memoryView.byteLength | 0;
    const len = expectedLen != null ? Math.min(expectedLen, viewLen) : viewLen;
    if (len <= 0) return new Uint8Array(0);
    if (typeof memoryView.copyTo === 'function') {
        if (uniformScratch.length < viewLen) uniformScratch = new Uint8Array(Math.max(viewLen, uniformScratch.length * 2));
        memoryView.copyTo(uniformScratch.subarray(0, viewLen));
        return uniformScratch.subarray(0, len);
    }
    if (memoryView.buffer) return new Uint8Array(memoryView.buffer, memoryView.byteOffset || 0, len);
    return memoryView.slice ? memoryView.slice(0, len) : new Uint8Array(0);
}

function writeToMemoryView(memoryView, srcBytes) {
    if (memoryView && srcBytes && typeof memoryView.set === 'function') memoryView.set(srcBytes, 0);
}

function clampPow2(v, minV, maxV) {
    const n = Math.max(minV, Math.min(maxV, v | 0));
    let p = minV;
    while (p < n && p < maxV) p <<= 1;
    return p;
}

function createFallbackRgbaTexture(device) {
    const tex = device.createTexture({
        size: { width: 1, height: 1, depthOrArrayLayers: 1 },
        format: 'rgba8unorm',
        usage: GPUTextureUsage.TEXTURE_BINDING | GPUTextureUsage.COPY_DST,
    });
    device.queue.writeTexture({ texture: tex }, new Uint8Array([255, 255, 255, 255]), { bytesPerRow: 4 }, { width: 1, height: 1, depthOrArrayLayers: 1 });
    return tex;
}
