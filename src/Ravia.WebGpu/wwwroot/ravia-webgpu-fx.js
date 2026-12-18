// Ravia UI M13a.2 WebGPU Visual FX, Dual-Kawase + Liquid/Fluted Glass & 2.5D SDF <LightScene> Driver
// Lazy single-flight WGSL fetch/compile guarded by deviceEpoch with direct microtask replay,
// canvasFormat-matched BlurPool (scene_tex COPY_SRC + lazy scene_copy + 4-level Kawase pyramid,
// 60-frame idle auto-purge), and zero uniformScratch aliasing.

const BLUR_POOL_IDLE_RELEASE_FRAMES = 60;
const MAX_BLUR_UNIFORM_SLOTS = 256;
const MAX_LIGHT_SCENES = 16;
const BLUR_PARAMS_BYTES = 176;
const BLUR_UPLOAD_STRIDE = 192;
const FX_INSTANCE_BYTES = 112;
const LIGHT_SCENE_BYTES = 4736;
const CMD_BYTES = 16;

const CLEAR_COLOR = { r: 0.059, g: 0.067, b: 0.090, a: 1.0 };

const CMD_PRIMARY = 0;
const CMD_STANDALONE = 1;
const CMD_VIEWPORT = 2;
const CMD_FX_CORE = 3;
const CMD_FX_PROCEDURAL = 4;
const CMD_LIGHT_FLOOR = 5;
const CMD_LIGHT_SPECULAR = 6;
const CMD_BACKDROP_BLUR = 7;

const VBUF_NONE = 0;
const VBUF_PRIMITIVE = 1;
const VBUF_FX = 2;

const PIPE_PRIMARY = 0;
const PIPE_FX_CORE = 1;
const PIPE_FX_PROCEDURAL = 2;
const PIPE_LIGHT_FLOOR = 3;
const PIPE_LIGHT_SPECULAR = 4;

// Lazy GPU resources (0 B VRAM until first use).
let fxPipelineLayout = null;
let fxCorePipeline = null;
let fxProceduralPipeline = null;
let fxCorePromise = null;
let fxProceduralPromise = null;
let fxInstanceBuffer = null;
let fxInstanceCapacityBytes = 0;

let lightSceneBgl = null;
let lightUniformBuffer = null;
let lightUniformBindGroup = null;
let lightUniformStride = 4864;
let lightFloorPipeline = null;
let lightSpecularPipeline = null;
let lightPromise = null;
let lightUploadScratch = null;

let blurBgl = null;
let blurClipsBgl = null;
let blurClipsBindGroup = null;
let blurSampler = null;
let blurUniformBuffer = null;
let blurUniformStride = 256;
let blurDownPipeline = null;
let blurUpPipeline = null;
let blurCompositePipeline = null;
let blurBlitPipeline = null;
let blurPromise = null;
let blurUniformScratch = null;
let blurUniformCount = 0;

let blurPool = null;
let blurFreeFrames = 0;
let fxEpoch = 0;

// Dedicated reusable cached extended-frame buffers (zero uniformScratch aliasing).
let hasCachedExtended = false;
let cachedCommandCount = 0;
let cachedCommands = new Uint8Array(64 * CMD_BYTES);
let cachedBlurCount = 0;
let cachedBlurs = new Uint8Array(16 * BLUR_UPLOAD_STRIDE);

function alignUp(v, align) {
    return Math.ceil(v / align) * align;
}

function ensureUint8Capacity(buf, needed) {
    if (buf && buf.length >= needed) return buf;
    return new Uint8Array(Math.max(needed, (buf ? buf.length : 256) * 2));
}

function ensureFxInstanceBuffer(device, byteLen) {
    const needed = Math.max(FX_INSTANCE_BYTES * 64, byteLen);
    if (!fxInstanceBuffer || needed > fxInstanceCapacityBytes) {
        if (fxInstanceBuffer) fxInstanceBuffer.destroy();
        fxInstanceCapacityBytes = Math.max(needed, fxInstanceCapacityBytes * 2 || (FX_INSTANCE_BYTES * 64));
        fxInstanceBuffer = device.createBuffer({
            size: fxInstanceCapacityBytes,
            usage: GPUBufferUsage.VERTEX | GPUBufferUsage.COPY_DST,
        });
    }
}

function triggerMicrotaskReplay(ctx, expectedEpoch) {
    if (expectedEpoch !== ctx.getDeviceEpoch() || ctx.isPageHidden() || !hasCachedExtended) return;
    encodeCachedExtendedFrame(ctx, false);
}

function fetchWgsl(relPath) {
    const url = new URL(relPath, import.meta.url);
    return fetch(url).then((resp) => {
        if (!resp.ok) throw new Error(`[Ravia WebGPU FX] WGSL fetch ${resp.status}: ${url.href}`);
        return resp.text();
    });
}

function createFxRenderPipeline(device, layout, format, wgslCode) {
    const mod = device.createShaderModule({ code: wgslCode });
    return device.createRenderPipeline({
        layout,
        vertex: {
            module: mod,
            entryPoint: 'vs_main',
            buffers: [{
                arrayStride: FX_INSTANCE_BYTES,
                stepMode: 'instance',
                attributes: [
                    { shaderLocation: 0, offset: 0, format: 'float32x4' },
                    { shaderLocation: 1, offset: 16, format: 'float32x4' },
                    { shaderLocation: 2, offset: 32, format: 'float32x4' },
                    { shaderLocation: 3, offset: 48, format: 'float32x4' },
                    { shaderLocation: 4, offset: 64, format: 'float32x4' },
                    { shaderLocation: 5, offset: 80, format: 'uint32x4' },
                    { shaderLocation: 6, offset: 96, format: 'uint32x4' },
                ],
            }],
        },
        fragment: {
            module: mod,
            entryPoint: 'fs_main',
            targets: [{
                format,
                blend: {
                    color: { srcFactor: 'src-alpha', dstFactor: 'one-minus-src-alpha', operation: 'add' },
                    alpha: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' },
                },
            }],
        },
        primitive: { topology: 'triangle-list' },
    });
}

function ensureFxCorePipeline(ctx) {
    if (fxCorePipeline) return true;
    if (fxCorePromise) return false;
    const epoch = ctx.getDeviceEpoch();
    const localFxEpoch = fxEpoch;
    fxCorePromise = fetchWgsl('./ravia-fx-core.wgsl').then((code) => {
        if (epoch !== ctx.getDeviceEpoch() || localFxEpoch !== fxEpoch) return;
        const device = ctx.getDevice();
        const group0Layout = ctx.getGroup0Layout();
        if (!device || !group0Layout) return;
        fxPipelineLayout ??= device.createPipelineLayout({ bindGroupLayouts: [group0Layout] });
        fxCorePipeline = createFxRenderPipeline(device, fxPipelineLayout, ctx.getCanvasFormat(), code);
        triggerMicrotaskReplay(ctx, epoch);
    }).catch((err) => {
        console.error(err);
    }).finally(() => {
        if (epoch === ctx.getDeviceEpoch() && localFxEpoch === fxEpoch) fxCorePromise = null;
    });
    return false;
}

function ensureFxProceduralPipeline(ctx) {
    if (fxProceduralPipeline) return true;
    if (fxProceduralPromise) return false;
    const epoch = ctx.getDeviceEpoch();
    const localFxEpoch = fxEpoch;
    fxProceduralPromise = fetchWgsl('./ravia-fx-procedural.wgsl').then((code) => {
        if (epoch !== ctx.getDeviceEpoch() || localFxEpoch !== fxEpoch) return;
        const device = ctx.getDevice();
        const group0Layout = ctx.getGroup0Layout();
        if (!device || !group0Layout) return;
        fxPipelineLayout ??= device.createPipelineLayout({ bindGroupLayouts: [group0Layout] });
        fxProceduralPipeline = createFxRenderPipeline(device, fxPipelineLayout, ctx.getCanvasFormat(), code);
        triggerMicrotaskReplay(ctx, epoch);
    }).catch((err) => {
        console.error(err);
    }).finally(() => {
        if (epoch === ctx.getDeviceEpoch() && localFxEpoch === fxEpoch) fxProceduralPromise = null;
    });
    return false;
}

function ensureLightUniformResources(device) {
    if (lightUniformBuffer) return;
    const minAlign = Math.max(256, device.limits?.minUniformBufferOffsetAlignment || 256);
    lightUniformStride = alignUp(LIGHT_SCENE_BYTES, minAlign);
    lightUniformBuffer = device.createBuffer({
        size: lightUniformStride * MAX_LIGHT_SCENES,
        usage: GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST,
    });
    lightSceneBgl = device.createBindGroupLayout({
        entries: [{
            binding: 0,
            visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT,
            buffer: { type: 'uniform', hasDynamicOffset: true, minBindingSize: LIGHT_SCENE_BYTES },
        }],
    });
    lightUniformBindGroup = device.createBindGroup({
        layout: lightSceneBgl,
        entries: [{ binding: 0, resource: { buffer: lightUniformBuffer, offset: 0, size: LIGHT_SCENE_BYTES } }],
    });
    lightUploadScratch = new Uint8Array(lightUniformStride * MAX_LIGHT_SCENES);
}

function ensureLightPipelines(ctx) {
    if (lightFloorPipeline && lightSpecularPipeline) return true;
    if (lightPromise) return false;
    const epoch = ctx.getDeviceEpoch();
    const localFxEpoch = fxEpoch;
    lightPromise = fetchWgsl('./ravia-light-sdf.wgsl').then((code) => {
        if (epoch !== ctx.getDeviceEpoch() || localFxEpoch !== fxEpoch) return;
        const device = ctx.getDevice();
        const group0Layout = ctx.getGroup0Layout();
        if (!device || !group0Layout) return;
        ensureLightUniformResources(device);
        const mod = device.createShaderModule({ code });
        const layout = device.createPipelineLayout({ bindGroupLayouts: [group0Layout, lightSceneBgl] });
        const format = ctx.getCanvasFormat();
        const make = (entryPoint, colorBlend) => device.createRenderPipeline({
            layout,
            vertex: { module: mod, entryPoint: 'vs_main', buffers: [] },
            fragment: {
                module: mod,
                entryPoint,
                targets: [{
                    format,
                    blend: {
                        color: colorBlend,
                        alpha: { srcFactor: 'zero', dstFactor: 'one', operation: 'add' },
                    },
                }],
            },
            primitive: { topology: 'triangle-list' },
        });
        lightFloorPipeline = make('fs_light_floor', { srcFactor: 'dst-alpha', dstFactor: 'one-minus-src-alpha', operation: 'add' });
        lightSpecularPipeline = make('fs_light_specular', { srcFactor: 'dst-alpha', dstFactor: 'one', operation: 'add' });
        triggerMicrotaskReplay(ctx, epoch);
    }).catch((err) => {
        console.error(err);
    }).finally(() => {
        if (epoch === ctx.getDeviceEpoch() && localFxEpoch === fxEpoch) lightPromise = null;
    });
    return false;
}

function ensureBlurResources(ctx) {
    const device = ctx.getDevice();
    if (!device) return false;
    if (!blurUniformBuffer) {
        const minAlign = Math.max(256, device.limits?.minUniformBufferOffsetAlignment || 256);
        blurUniformStride = alignUp(BLUR_PARAMS_BYTES, minAlign);
        blurUniformBuffer = device.createBuffer({
            size: blurUniformStride * MAX_BLUR_UNIFORM_SLOTS,
            usage: GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST,
        });
        blurUniformScratch = new Uint8Array(blurUniformStride * MAX_BLUR_UNIFORM_SLOTS);
        blurSampler = device.createSampler({
            addressModeU: 'clamp-to-edge',
            addressModeV: 'clamp-to-edge',
            magFilter: 'linear',
            minFilter: 'linear',
        });
        blurBgl = device.createBindGroupLayout({
            entries: [
                { binding: 0, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
                { binding: 1, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'filtering' } },
                { binding: 2, visibility: GPUShaderStage.FRAGMENT, buffer: { type: 'uniform', hasDynamicOffset: true, minBindingSize: BLUR_PARAMS_BYTES } },
            ],
        });
        blurClipsBgl = device.createBindGroupLayout({
            entries: [{ binding: 0, visibility: GPUShaderStage.FRAGMENT, buffer: { type: 'uniform' } }],
        });
        blurClipsBindGroup = device.createBindGroup({
            layout: blurClipsBgl,
            entries: [{ binding: 0, resource: { buffer: ctx.getClipsBuffer() } }],
        });
    }

    if (blurDownPipeline && blurUpPipeline && blurCompositePipeline && blurBlitPipeline) return true;
    if (blurPromise) return false;
    const epoch = ctx.getDeviceEpoch();
    const localFxEpoch = fxEpoch;
    blurPromise = fetchWgsl('./ravia-blur-kawase.wgsl').then((code) => {
        if (epoch !== ctx.getDeviceEpoch() || localFxEpoch !== fxEpoch) return;
        const dev = ctx.getDevice();
        if (!dev || !blurBgl || !blurClipsBgl) return;
        const mod = dev.createShaderModule({ code });
        const layout = dev.createPipelineLayout({ bindGroupLayouts: [blurBgl, blurClipsBgl] });
        const format = ctx.getCanvasFormat();
        const make = (entryPoint, blend) => dev.createRenderPipeline({
            layout,
            vertex: { module: mod, entryPoint: 'vs_fullscreen', buffers: [] },
            fragment: { module: mod, entryPoint, targets: [blend ? { format, blend } : { format }] },
            primitive: { topology: 'triangle-list' },
        });
        const premul = {
            color: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' },
            alpha: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' },
        };
        const replace = {
            color: { srcFactor: 'one', dstFactor: 'zero', operation: 'add' },
            alpha: { srcFactor: 'one', dstFactor: 'zero', operation: 'add' },
        };
        blurDownPipeline = make('fs_kawase_downsample', null);
        blurUpPipeline = make('fs_kawase_upsample', null);
        blurCompositePipeline = make('fs_backdrop_composite', premul);
        blurBlitPipeline = make('fs_scene_blit', replace);
        triggerMicrotaskReplay(ctx, epoch);
    }).catch((err) => {
        console.error(err);
    }).finally(() => {
        if (epoch === ctx.getDeviceEpoch() && localFxEpoch === fxEpoch) blurPromise = null;
    });
    return false;
}

function destroyBlurPool() {
    if (!blurPool) return;
    blurPool.sceneTex.destroy();
    if (blurPool.sceneCopyTex) blurPool.sceneCopyTex.destroy();
    for (const lvl of blurPool.levels) lvl.tex.destroy();
    blurPool = null;
}

function makeBlurBindGroup(device, view) {
    return device.createBindGroup({
        layout: blurBgl,
        entries: [
            { binding: 0, resource: view },
            { binding: 1, resource: blurSampler },
            { binding: 2, resource: { buffer: blurUniformBuffer, offset: 0, size: BLUR_PARAMS_BYTES } },
        ],
    });
}

function ensureBlurPool(device, width, height, format) {
    const w = Math.max(1, width | 0);
    const h = Math.max(1, height | 0);
    if (blurPool && blurPool.w === w && blurPool.h === h && blurPool.format === format) return blurPool;
    destroyBlurPool();

    const sceneTex = device.createTexture({
        size: { width: w, height: h, depthOrArrayLayers: 1 },
        format,
        usage: GPUTextureUsage.RENDER_ATTACHMENT | GPUTextureUsage.TEXTURE_BINDING | GPUTextureUsage.COPY_SRC,
    });
    const sceneView = sceneTex.createView();
    const sceneBg = makeBlurBindGroup(device, sceneView);

    const levels = [];
    let lw = w, lh = h;
    for (let i = 0; i < 4; i++) {
        lw = Math.max(1, lw >> 1);
        lh = Math.max(1, lh >> 1);
        const tex = device.createTexture({
            size: { width: lw, height: lh, depthOrArrayLayers: 1 },
            format,
            usage: GPUTextureUsage.RENDER_ATTACHMENT | GPUTextureUsage.TEXTURE_BINDING,
        });
        const view = tex.createView();
        levels.push({ tex, view, bg: makeBlurBindGroup(device, view), w: lw, h: lh });
    }

    blurPool = { w, h, format, sceneTex, sceneView, sceneBg, sceneCopyTex: null, sceneCopyBg: null, levels };
    return blurPool;
}

function ensureSceneCopy(device, pool) {
    if (pool.sceneCopyTex) return pool.sceneCopyBg;
    pool.sceneCopyTex = device.createTexture({
        size: { width: pool.w, height: pool.h, depthOrArrayLayers: 1 },
        format: pool.format,
        usage: GPUTextureUsage.COPY_DST | GPUTextureUsage.TEXTURE_BINDING,
    });
    pool.sceneCopyBg = makeBlurBindGroup(device, pool.sceneCopyTex.createView());
    return pool.sceneCopyBg;
}

function pushBlurUniformBytes(srcBytes) {
    const slot = Math.min(blurUniformCount, MAX_BLUR_UNIFORM_SLOTS - 1);
    const off = slot * blurUniformStride;
    blurUniformScratch.fill(0, off, off + blurUniformStride);
    blurUniformScratch.set(srcBytes.subarray(0, BLUR_PARAMS_BYTES), off);
    if (blurUniformCount < MAX_BLUR_UNIFORM_SLOTS) blurUniformCount++;
    return off;
}

function pushKawaseSubpassUniform(srcW, srcH, offset) {
    const slot = Math.min(blurUniformCount, MAX_BLUR_UNIFORM_SLOTS - 1);
    const off = slot * blurUniformStride;
    blurUniformScratch.fill(0, off, off + blurUniformStride);
    const dv = new DataView(blurUniformScratch.buffer, blurUniformScratch.byteOffset + off, BLUR_PARAMS_BYTES);
    dv.setFloat32(0, 1.0 / Math.max(1, srcW), true);
    dv.setFloat32(4, 1.0 / Math.max(1, srcH), true);
    dv.setFloat32(8, offset, true);
    dv.setFloat32(12, 0.0, true);
    if (blurUniformCount < MAX_BLUR_UNIFORM_SLOTS) blurUniformCount++;
    return off;
}

function encodeCommandRange(ctx, pass, cmdView, startCmd, endCmd, stampFrame) {
    const gpuPipeline = ctx.getPrimaryPipeline();
    const bindGroup0 = ctx.getBindGroup0();
    const instanceBuffer = ctx.getInstanceBuffer();
    if (!gpuPipeline || !bindGroup0) return;

    let activePipe = -1;
    let activeVbuf = VBUF_NONE;
    let activeGroup1Id = -2;
    pass.setBindGroup(0, bindGroup0);

    for (let i = startCmd; i < endCmd; i++) {
        const off = i * CMD_BYTES;
        const kind = cmdView.getUint32(off, true);
        const first = cmdView.getUint32(off + 4, true);
        const count = cmdView.getUint32(off + 8, true);
        const resId = cmdView.getUint32(off + 12, true);
        if (count === 0) continue;

        if (kind === CMD_PRIMARY || kind === CMD_STANDALONE || kind === CMD_VIEWPORT) {
            if (!instanceBuffer) continue;
            if (activePipe !== PIPE_PRIMARY) { pass.setPipeline(gpuPipeline); activePipe = PIPE_PRIMARY; }
            if (activeVbuf !== VBUF_PRIMITIVE) { pass.setVertexBuffer(0, instanceBuffer); activeVbuf = VBUF_PRIMITIVE; }
            const key = (kind === CMD_VIEWPORT) ? (-100000 - resId) : (kind === CMD_STANDALONE ? resId : 0);
            if (key !== activeGroup1Id) {
                activeGroup1Id = key;
                pass.setBindGroup(1, ctx.resolveGroup1BindGroup(kind, resId, stampFrame));
            }
            pass.draw(6, count, 0, first);
        } else if (kind === CMD_FX_CORE) {
            if (ensureFxCorePipeline(ctx) && fxCorePipeline && fxInstanceBuffer) {
                if (activePipe !== PIPE_FX_CORE) { pass.setPipeline(fxCorePipeline); activePipe = PIPE_FX_CORE; }
                if (activeVbuf !== VBUF_FX) { pass.setVertexBuffer(0, fxInstanceBuffer); activeVbuf = VBUF_FX; }
                activeGroup1Id = -2;
                pass.draw(6, count, 0, first);
            }
        } else if (kind === CMD_FX_PROCEDURAL) {
            if (ensureFxProceduralPipeline(ctx) && fxProceduralPipeline && fxInstanceBuffer) {
                if (activePipe !== PIPE_FX_PROCEDURAL) { pass.setPipeline(fxProceduralPipeline); activePipe = PIPE_FX_PROCEDURAL; }
                if (activeVbuf !== VBUF_FX) { pass.setVertexBuffer(0, fxInstanceBuffer); activeVbuf = VBUF_FX; }
                activeGroup1Id = -2;
                pass.draw(6, count, 0, first);
            }
        } else if (kind === CMD_LIGHT_FLOOR || kind === CMD_LIGHT_SPECULAR) {
            if (ensureLightPipelines(ctx) && lightUniformBindGroup) {
                const pipe = kind === CMD_LIGHT_FLOOR ? lightFloorPipeline : lightSpecularPipeline;
                const pipeId = kind === CMD_LIGHT_FLOOR ? PIPE_LIGHT_FLOOR : PIPE_LIGHT_SPECULAR;
                if (pipe) {
                    if (activePipe !== pipeId) { pass.setPipeline(pipe); activePipe = pipeId; }
                    activeGroup1Id = -2;
                    const dynOff = Math.min(first, MAX_LIGHT_SCENES - 1) * lightUniformStride;
                    pass.setBindGroup(1, lightUniformBindGroup, [dynOff]);
                    pass.draw(6, 1, 0, 0);
                }
            }
        }
    }
}

export function submitExtendedFrameCore(
    ctx,
    fxView, fxCount,
    lightView, lightCount,
    blurView, blurCount,
    cmdView, cmdCount,
) {
    const device = ctx.getDevice();
    if (!device) return;

    const fxLen = Math.max(0, (fxCount | 0) * FX_INSTANCE_BYTES);
    if (fxLen > 0) {
        ensureFxInstanceBuffer(device, fxLen);
        const fxBytes = ctx.copyFromMemoryView(fxView, fxLen);
        device.queue.writeBuffer(fxInstanceBuffer, 0, fxBytes, 0, fxLen);
    }

    const lCount = Math.min(Math.max(0, lightCount | 0), MAX_LIGHT_SCENES);
    if (lCount > 0) {
        ensureLightUniformResources(device);
        const rawLights = ctx.copyFromMemoryView(lightView, lCount * LIGHT_SCENE_BYTES);
        for (let i = 0; i < lCount; i++) {
            const srcOff = i * LIGHT_SCENE_BYTES;
            const dstOff = i * lightUniformStride;
            lightUploadScratch.set(rawLights.subarray(srcOff, srcOff + LIGHT_SCENE_BYTES), dstOff);
        }
        device.queue.writeBuffer(lightUniformBuffer, 0, lightUploadScratch, 0, lCount * lightUniformStride);
    }

    const bCount = Math.min(Math.max(0, blurCount | 0), 16);
    cachedBlurCount = bCount;
    if (bCount > 0) {
        const bLen = bCount * BLUR_UPLOAD_STRIDE;
        cachedBlurs = ensureUint8Capacity(cachedBlurs, bLen);
        cachedBlurs.set(ctx.copyFromMemoryView(blurView, bLen), 0);
    }

    const cCount = Math.max(0, cmdCount | 0);
    cachedCommandCount = cCount;
    if (cCount > 0) {
        const cLen = cCount * CMD_BYTES;
        cachedCommands = ensureUint8Capacity(cachedCommands, cLen);
        cachedCommands.set(ctx.copyFromMemoryView(cmdView, cLen), 0);
    }

    hasCachedExtended = true;
    encodeCachedExtendedFrame(ctx, true);
}

export function updateCachedBlursAndReplay(ctx, blurView, blurCount) {
    const bCount = Math.min(Math.max(0, blurCount | 0), 16);
    cachedBlurCount = bCount;
    if (bCount > 0) {
        const bLen = bCount * BLUR_UPLOAD_STRIDE;
        cachedBlurs = ensureUint8Capacity(cachedBlurs, bLen);
        cachedBlurs.set(ctx.copyFromMemoryView(blurView, bLen), 0);
    }
    if (hasCachedExtended) encodeCachedExtendedFrame(ctx, false);
}

export function encodeCachedExtendedFrame(ctx, stampFrame) {
    const device = ctx.getDevice();
    const gpuContext = ctx.getGpuContext();
    if (!device || !gpuContext || !hasCachedExtended) return;

    const cmdDv = new DataView(cachedCommands.buffer, cachedCommands.byteOffset, cachedCommandCount * CMD_BYTES);
    let hasBlurCmd = false;
    for (let i = 0; i < cachedCommandCount; i++) {
        if (cmdDv.getUint32(i * CMD_BYTES, true) === CMD_BACKDROP_BLUR) { hasBlurCmd = true; break; }
    }

    const swapTex = gpuContext.getCurrentTexture();
    const swapView = swapTex.createView();

    if (!hasBlurCmd || !ensureBlurResources(ctx)) {
        if (!hasBlurCmd) tickBlurPoolIdleCore();
        const encoder = device.createCommandEncoder();
        const pass = encoder.beginRenderPass({
            colorAttachments: [{ view: swapView, clearValue: CLEAR_COLOR, loadOp: 'clear', storeOp: 'store' }],
        });
        encodeCommandRange(ctx, pass, cmdDv, 0, cachedCommandCount, stampFrame);
        pass.end();
        device.queue.submit([encoder.finish()]);
        return;
    }

    blurFreeFrames = 0;
    const pool = ensureBlurPool(device, swapTex.width, swapTex.height, ctx.getCanvasFormat());
    const blurDv = new DataView(cachedBlurs.buffer, cachedBlurs.byteOffset, cachedBlurCount * BLUR_UPLOAD_STRIDE);

    // Pre-build all dynamic blur uniform offsets before encoding passes.
    blurUniformCount = 0;
    const blurPlans = [];
    for (let i = 0; i < cachedCommandCount; i++) {
        if (cmdDv.getUint32(i * CMD_BYTES, true) !== CMD_BACKDROP_BLUR) continue;
        const slot = cmdDv.getUint32(i * CMD_BYTES + 4, true);
        if (slot >= cachedBlurCount) { blurPlans.push(null); continue; }
        const bOff = slot * BLUR_UPLOAD_STRIDE;
        const levels = Math.min(4, blurDv.getUint32(bOff + 180, true));
        const offset = blurDv.getFloat32(bOff + 184, true);
        const downOffsets = [];
        const upOffsets = [];
        let sw = pool.w, sh = pool.h;
        for (let l = 0; l < levels; l++) {
            downOffsets.push(pushKawaseSubpassUniform(sw, sh, offset));
            sw = pool.levels[l].w; sh = pool.levels[l].h;
        }
        for (let l = levels - 1; l >= 1; l--) {
            upOffsets.push(pushKawaseSubpassUniform(pool.levels[l].w, pool.levels[l].h, offset));
        }
        const compOffset = pushBlurUniformBytes(cachedBlurs.subarray(bOff, bOff + BLUR_PARAMS_BYTES));
        blurPlans.push({ cmdIdx: i, levels, downOffsets, upOffsets, compOffset });
    }
    if (blurUniformCount > 0) {
        device.queue.writeBuffer(blurUniformBuffer, 0, blurUniformScratch, 0, blurUniformCount * blurUniformStride);
    }

    const encoder = device.createCommandEncoder();
    let clearedScene = false;
    let cursor = 0;

    for (const plan of blurPlans) {
        if (!plan) continue;
        if (plan.cmdIdx > cursor || !clearedScene) {
            const p = encoder.beginRenderPass({
                colorAttachments: [{
                    view: pool.sceneView,
                    clearValue: CLEAR_COLOR,
                    loadOp: clearedScene ? 'load' : 'clear',
                    storeOp: 'store',
                }],
            });
            clearedScene = true;
            if (plan.cmdIdx > cursor) encodeCommandRange(ctx, p, cmdDv, cursor, plan.cmdIdx, stampFrame);
            p.end();
        }

        let compSrcBg;
        if (plan.levels === 0) {
            compSrcBg = ensureSceneCopy(device, pool);
            encoder.copyTextureToTexture(
                { texture: pool.sceneTex },
                { texture: pool.sceneCopyTex },
                { width: pool.w, height: pool.h, depthOrArrayLayers: 1 },
            );
        } else {
            let srcBg = pool.sceneBg;
            for (let l = 0; l < plan.levels; l++) {
                const dp = encoder.beginRenderPass({
                    colorAttachments: [{ view: pool.levels[l].view, loadOp: 'clear', clearValue: { r: 0, g: 0, b: 0, a: 0 }, storeOp: 'store' }],
                });
                dp.setPipeline(blurDownPipeline);
                dp.setBindGroup(0, srcBg, [plan.downOffsets[l]]);
                dp.setBindGroup(1, blurClipsBindGroup);
                dp.draw(3, 1, 0, 0);
                dp.end();
                srcBg = pool.levels[l].bg;
            }
            for (let l = plan.levels - 1; l >= 1; l--) {
                const upIdx = (plan.levels - 1) - l;
                const up = encoder.beginRenderPass({
                    colorAttachments: [{ view: pool.levels[l - 1].view, loadOp: 'clear', clearValue: { r: 0, g: 0, b: 0, a: 0 }, storeOp: 'store' }],
                });
                up.setPipeline(blurUpPipeline);
                up.setBindGroup(0, pool.levels[l].bg, [plan.upOffsets[upIdx]]);
                up.setBindGroup(1, blurClipsBindGroup);
                up.draw(3, 1, 0, 0);
                up.end();
            }
            compSrcBg = pool.levels[0].bg;
        }

        const cp = encoder.beginRenderPass({
            colorAttachments: [{ view: pool.sceneView, loadOp: 'load', storeOp: 'store' }],
        });
        cp.setPipeline(blurCompositePipeline);
        cp.setBindGroup(0, compSrcBg, [plan.compOffset]);
        cp.setBindGroup(1, blurClipsBindGroup);
        cp.draw(3, 1, 0, 0);
        cp.end();

        cursor = plan.cmdIdx + 1;
    }

    if (cursor < cachedCommandCount || !clearedScene) {
        const tail = encoder.beginRenderPass({
            colorAttachments: [{
                view: pool.sceneView,
                clearValue: CLEAR_COLOR,
                loadOp: clearedScene ? 'load' : 'clear',
                storeOp: 'store',
            }],
        });
        if (cursor < cachedCommandCount) encodeCommandRange(ctx, tail, cmdDv, cursor, cachedCommandCount, stampFrame);
        tail.end();
    }

    const blit = encoder.beginRenderPass({
        colorAttachments: [{ view: swapView, loadOp: 'clear', clearValue: CLEAR_COLOR, storeOp: 'store' }],
    });
    blit.setPipeline(blurBlitPipeline);
    blit.setBindGroup(0, pool.sceneBg, [0]);
    blit.setBindGroup(1, blurClipsBindGroup);
    blit.draw(3, 1, 0, 0);
    blit.end();

    device.queue.submit([encoder.finish()]);
}

export function tickBlurPoolIdleCore() {
    if (!blurPool) return;
    blurFreeFrames++;
    if (blurFreeFrames >= BLUR_POOL_IDLE_RELEASE_FRAMES) { destroyBlurPool(); blurFreeFrames = 0; }
}

export function purgeFxResourcesCore(_aggressive) {
    // Release BlurPool VRAM immediately on hide/trim while preserving compiled pipelines and cached
    // extended-frame state (matching native blur_pool.release(); full teardown runs on device loss/dispose).
    destroyBlurPool();
    blurFreeFrames = 0;
}

export function disposeFxResourcesCore() {
    fxEpoch++;
    destroyBlurPool();
    for (const b of [fxInstanceBuffer, lightUniformBuffer, blurUniformBuffer]) {
        if (b) b.destroy();
    }
    fxPipelineLayout = fxCorePipeline = fxProceduralPipeline = null;
    fxCorePromise = fxProceduralPromise = null;
    fxInstanceBuffer = null; fxInstanceCapacityBytes = 0;
    lightSceneBgl = lightUniformBuffer = lightUniformBindGroup = null;
    lightFloorPipeline = lightSpecularPipeline = lightPromise = null;
    lightUploadScratch = null;
    blurBgl = blurClipsBgl = blurClipsBindGroup = blurSampler = blurUniformBuffer = null;
    blurDownPipeline = blurUpPipeline = blurCompositePipeline = blurBlitPipeline = blurPromise = null;
    blurUniformScratch = null; blurUniformCount = 0; blurFreeFrames = 0;
    hasCachedExtended = false; cachedCommandCount = 0; cachedBlurCount = 0;
}
