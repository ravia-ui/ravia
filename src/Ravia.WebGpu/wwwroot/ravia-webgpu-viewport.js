// Ravia UI M13a.2 WebGPU <GpuViewport> Offscreen Render Target (1x & 4x MSAA),
// Persistent Storage/Vertex/Index Buffers, Custom WGSL Render Pipelines (dynamic-offset UBO slab),
// and Custom WGSL Compute Pipelines (static uniform + @binding(1..=4) storage buffers).

const VERTEX_FORMATS = ['float32', 'float32x2', 'float32x3', 'float32x4', 'uint32', 'uint32x2', 'uint32x4', 'unorm8x4'];
const TOPOLOGIES = ['triangle-list', 'triangle-strip', 'line-list', 'line-strip', 'point-list'];
const CULL_MODES = ['none', 'front', 'back'];
const DEPTH_MODES = [null, { compare: 'less', write: true }, { compare: 'less-equal', write: true }, { compare: 'less', write: false }, { compare: 'always', write: false }];
const DRAW_CMD_BYTES = 72;
const VERTEX_ATTR_BYTES = 16;

const viewports = new Map();
const renderPipelines = new Map();
const buffers = new Map();
const computePipelines = new Map();

let renderUniformBuffer = null;
let renderUniformCap = 0;
let renderUniformAlign = 256;
let renderUniformScratch = null;

let computeUniformBuffer = null;
let computeUniformCap = 0;
let computeUniformGen = 1;
let computeUniformScratch = new Uint8Array(256);
let vpCmdScratch = new Uint8Array(32 * DRAW_CMD_BYTES);
let vpUniformScratch = new Uint8Array(4096);

function alignUp(v, align) {
    return Math.ceil(v / align) * align;
}

function ensureUint8Capacity(buf, needed) {
    if (buf && buf.length >= needed) return buf;
    return new Uint8Array(Math.max(needed, (buf ? buf.length : 256) * 2));
}

function mapBlendMode(mode) {
    switch (mode | 0) {
        case 1: return { color: { srcFactor: 'src-alpha', dstFactor: 'one-minus-src-alpha', operation: 'add' }, alpha: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' } };
        case 2: return { color: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' }, alpha: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' } };
        case 3: return { color: { srcFactor: 'src-alpha', dstFactor: 'one', operation: 'add' }, alpha: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' } };
        default: return undefined;
    }
}

function translateBufferUsage(mask) {
    let usage = GPUBufferUsage.COPY_DST;
    if ((mask & 1) !== 0) usage |= GPUBufferUsage.VERTEX;
    if ((mask & 2) !== 0) usage |= GPUBufferUsage.INDEX;
    if ((mask & 4) !== 0) usage |= GPUBufferUsage.STORAGE;
    if ((mask & 8) !== 0) usage |= GPUBufferUsage.UNIFORM;
    if ((mask & 16) !== 0) usage |= GPUBufferUsage.COPY_SRC;
    return usage;
}

function ensureRenderUniformSlab(device, neededBytes) {
    renderUniformAlign = Math.max(256, device.limits?.minUniformBufferOffsetAlignment || 256);
    const minNeeded = Math.max(renderUniformAlign * 4, neededBytes);
    if (!renderUniformBuffer || minNeeded > renderUniformCap) {
        if (renderUniformBuffer) renderUniformBuffer.destroy();
        renderUniformCap = Math.max(minNeeded, renderUniformCap * 2 || (renderUniformAlign * 8));
        renderUniformBuffer = device.createBuffer({
            size: renderUniformCap,
            usage: GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST,
        });
        renderUniformScratch = new Uint8Array(renderUniformCap);
        for (const p of renderPipelines.values()) p.uniformBindGroup = null;
    }
}

function ensureComputeUniformBuffer(device, neededBytes) {
    const minNeeded = Math.max(256, alignUp(neededBytes, 16));
    if (!computeUniformBuffer || minNeeded > computeUniformCap) {
        if (computeUniformBuffer) computeUniformBuffer.destroy();
        computeUniformCap = Math.max(minNeeded, computeUniformCap * 2 || 256);
        computeUniformBuffer = device.createBuffer({
            size: computeUniformCap,
            usage: GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST,
        });
        computeUniformGen++;
        for (const cp of computePipelines.values()) cp.cachedBg = null;
    }
}

function destroyViewportEntry(entry) {
    if (!entry) return;
    if (entry.colorTex) entry.colorTex.destroy();
    if (entry.msaaTex) entry.msaaTex.destroy();
    if (entry.depthTex) entry.depthTex.destroy();
}

export function getViewportBindGroup(viewportId) {
    const entry = viewports.get(viewportId >>> 0);
    return entry ? entry.bindGroup : null;
}

export function resizeViewportTextureCore(ctx, viewportId, widthPx, heightPx, depthFormat, sampleCount) {
    const device = ctx.getDevice();
    const group1Layout = ctx.getGroup1Layout();
    if (!device || !group1Layout) return false;

    const id = viewportId >>> 0;
    const w = Math.max(1, widthPx | 0);
    const h = Math.max(1, heightPx | 0);
    const samples = sampleCount === 4 ? 4 : 1;
    const hasDepth = (depthFormat | 0) === 1;

    destroyViewportEntry(viewports.get(id));

    const colorTex = device.createTexture({
        size: { width: w, height: h, depthOrArrayLayers: 1 },
        format: 'rgba8unorm',
        usage: GPUTextureUsage.RENDER_ATTACHMENT | GPUTextureUsage.TEXTURE_BINDING | GPUTextureUsage.COPY_DST,
    });
    const colorView = colorTex.createView();

    let msaaTex = null, msaaView = null;
    if (samples === 4) {
        msaaTex = device.createTexture({
            size: { width: w, height: h, depthOrArrayLayers: 1 },
            sampleCount: 4,
            format: 'rgba8unorm',
            usage: GPUTextureUsage.RENDER_ATTACHMENT,
        });
        msaaView = msaaTex.createView();
    }

    let depthTex = null, depthView = null;
    if (hasDepth) {
        depthTex = device.createTexture({
            size: { width: w, height: h, depthOrArrayLayers: 1 },
            sampleCount: samples,
            format: 'depth24plus',
            usage: GPUTextureUsage.RENDER_ATTACHMENT,
        });
        depthView = depthTex.createView();
    }

    const bindGroup = device.createBindGroup({
        layout: group1Layout,
        entries: [{ binding: 0, resource: colorView }],
    });

    viewports.set(id, { colorTex, colorView, msaaTex, msaaView, depthTex, depthView, bindGroup, w, h, samples, hasDepth });
    return true;
}

export function destroyViewportTextureCore(viewportId) {
    const id = viewportId >>> 0;
    destroyViewportEntry(viewports.get(id));
    viewports.delete(id);
}

export function purgeViewportTexturesCore(aggressive) {
    if (!aggressive) return;
    for (const entry of viewports.values()) destroyViewportEntry(entry);
    viewports.clear();
}

export function createViewportPipelineCore(
    ctx, pipelineId, wgslCode, vertexEntry, fragmentEntry,
    attrView, attrCount, vertexStride, topology, cullMode, blendMode, depthMode, uniformSize, sampleCount,
) {
    const device = ctx.getDevice();
    if (!device) return false;
    const id = pipelineId >>> 0;
    const epoch = ctx.getDeviceEpoch();
    const uSize = Math.max(0, uniformSize | 0);
    const samples = sampleCount === 4 ? 4 : 1;

    const attributes = [];
    if (attrCount > 0) {
        const bytes = ctx.copyFromMemoryView(attrView, attrCount * VERTEX_ATTR_BYTES);
        const dv = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
        for (let i = 0; i < attrCount; i++) {
            const off = i * VERTEX_ATTR_BYTES;
            attributes.push({
                format: VERTEX_FORMATS[dv.getUint32(off, true)] || 'float32x4',
                offset: dv.getUint32(off + 4, true),
                shaderLocation: dv.getUint32(off + 8, true),
            });
        }
    }

    const alignedUniformSize = uSize > 0 ? alignUp(uSize, 16) : 0;
    let slot = null;
    device.pushErrorScope('validation');
    try {
        let bgl = null;
        if (alignedUniformSize > 0) {
            ensureRenderUniformSlab(device, alignUp(alignedUniformSize, 256));
            bgl = device.createBindGroupLayout({
                entries: [{
                    binding: 0,
                    visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT,
                    buffer: { type: 'uniform', hasDynamicOffset: true, minBindingSize: alignedUniformSize },
                }],
            });
        }

        const mod = device.createShaderModule({ code: wgslCode });
        const layout = device.createPipelineLayout({ bindGroupLayouts: bgl ? [bgl] : [] });
        const blend = mapBlendMode(blendMode);
        const depthCfg = DEPTH_MODES[depthMode | 0] || null;
        const desc = {
            layout,
            vertex: {
                module: mod,
                entryPoint: vertexEntry,
                buffers: attributes.length > 0 ? [{ arrayStride: vertexStride >>> 0, stepMode: 'vertex', attributes }] : [],
            },
            fragment: {
                module: mod,
                entryPoint: fragmentEntry,
                targets: [blend ? { format: 'rgba8unorm', blend } : { format: 'rgba8unorm' }],
            },
            primitive: {
                topology: TOPOLOGIES[topology | 0] || 'triangle-list',
                cullMode: CULL_MODES[cullMode | 0] || 'none',
            },
            multisample: { count: samples },
        };
        if (depthCfg) {
            desc.depthStencil = { format: 'depth24plus', depthWriteEnabled: depthCfg.write, depthCompare: depthCfg.compare };
        }

        const pipeline = device.createRenderPipeline(desc);
        slot = { pipeline, bgl, uniformSize: uSize, alignedUniformSize, uniformBindGroup: null, valid: true };
        renderPipelines.set(id, slot);
    } finally {
        const captured = slot;
        device.popErrorScope().then((err) => {
            if (err && epoch === ctx.getDeviceEpoch()) {
                console.error('[Ravia WebGPU Viewport Pipeline]', err.message);
                if (captured) captured.valid = false;
            }
        });
    }
    return true;
}

export function destroyViewportPipelineCore(pipelineId) {
    renderPipelines.delete(pipelineId >>> 0);
}

export function createGpuBufferCore(ctx, bufferId, usageMask, sizeBytes, initView, initLen) {
    const device = ctx.getDevice();
    if (!device) return false;
    const id = bufferId >>> 0;
    const existing = buffers.get(id);
    if (existing) { existing.buf.destroy(); invalidateBufferInComputeCache(id); }

    const size = Math.max(4, sizeBytes >>> 0);
    const buf = device.createBuffer({ size, usage: translateBufferUsage(usageMask >>> 0) });
    if (initLen > 0) {
        const bytes = ctx.copyFromMemoryView(initView, initLen);
        device.queue.writeBuffer(buf, 0, bytes, 0, initLen);
    }
    buffers.set(id, { buf, size });
    return true;
}

export function updateGpuBufferCore(ctx, bufferId, offsetBytes, dataView, dataLen) {
    const device = ctx.getDevice();
    const entry = buffers.get(bufferId >>> 0);
    if (!device || !entry || dataLen <= 0) return false;
    const bytes = ctx.copyFromMemoryView(dataView, dataLen);
    device.queue.writeBuffer(entry.buf, offsetBytes >>> 0, bytes, 0, dataLen);
    return true;
}

export function destroyGpuBufferCore(bufferId) {
    const id = bufferId >>> 0;
    const entry = buffers.get(id);
    if (entry) {
        entry.buf.destroy();
        buffers.delete(id);
    }
    invalidateBufferInComputeCache(id);
}

function invalidateBufferInComputeCache(bufferId) {
    for (const cp of computePipelines.values()) {
        if (cp.cachedBg && cp.cachedHandles.includes(bufferId)) {
            cp.cachedBg = null;
        }
    }
}

export function executeViewportRenderPassCore(
    ctx, viewportId, cmdView, cmdCount, uniformView, uniformLen,
    clearR, clearG, clearB, clearA, clearDepth, loadOp, depthLoadOp,
) {
    const device = ctx.getDevice();
    const vp = viewports.get(viewportId >>> 0);
    if (!device || !vp) return;

    const cCount = Math.max(0, cmdCount | 0);
    let cmdDv = null;
    if (cCount > 0) {
        const cLen = cCount * DRAW_CMD_BYTES;
        vpCmdScratch = ensureUint8Capacity(vpCmdScratch, cLen);
        vpCmdScratch.set(ctx.copyFromMemoryView(cmdView, cLen), 0);
        cmdDv = new DataView(vpCmdScratch.buffer, vpCmdScratch.byteOffset, cLen);
    }

    let uBytes = null;
    if (uniformLen > 0) {
        vpUniformScratch = ensureUint8Capacity(vpUniformScratch, uniformLen);
        vpUniformScratch.set(ctx.copyFromMemoryView(uniformView, uniformLen), 0);
        uBytes = vpUniformScratch.subarray(0, uniformLen);
    }

    // Pack per-draw dynamic-offset uniform slices into the 256 B-aligned render UBO slab (16 B-aligned window).
    const drawDynOffsets = [];
    let slabCursor = 0;
    if (cCount > 0 && uBytes) {
        const minAlign = Math.max(256, device.limits?.minUniformBufferOffsetAlignment || 256);
        let totalNeeded = 0;
        for (let i = 0; i < cCount; i++) {
            const uLen = cmdDv.getUint32(i * DRAW_CMD_BYTES + 28, true);
            if (uLen > 0) totalNeeded += alignUp(alignUp(uLen, 16), minAlign);
        }
        if (totalNeeded > 0) ensureRenderUniformSlab(device, totalNeeded);
        for (let i = 0; i < cCount; i++) {
            const base = i * DRAW_CMD_BYTES;
            const uOff = cmdDv.getUint32(base + 24, true);
            const uLen = cmdDv.getUint32(base + 28, true);
            if (uLen > 0) {
                const alignedWin = alignUp(uLen, 16);
                const slotOff = slabCursor;
                renderUniformScratch.set(uBytes.subarray(uOff, uOff + uLen), slotOff);
                if (alignedWin > uLen) renderUniformScratch.fill(0, slotOff + uLen, slotOff + alignedWin);
                drawDynOffsets.push(slotOff);
                slabCursor += alignUp(alignedWin, renderUniformAlign);
            } else {
                drawDynOffsets.push(-1);
            }
        }
        if (slabCursor > 0) device.queue.writeBuffer(renderUniformBuffer, 0, renderUniformScratch, 0, slabCursor);
    }

    const colorAttachment = vp.samples === 4
        ? { view: vp.msaaView, resolveTarget: vp.colorView, clearValue: { r: clearR, g: clearG, b: clearB, a: clearA }, loadOp: loadOp === 1 ? 'load' : 'clear', storeOp: 'discard' }
        : { view: vp.colorView, clearValue: { r: clearR, g: clearG, b: clearB, a: clearA }, loadOp: loadOp === 1 ? 'load' : 'clear', storeOp: 'store' };

    const passDesc = { colorAttachments: [colorAttachment] };
    if (vp.hasDepth) {
        passDesc.depthStencilAttachment = {
            view: vp.depthView,
            depthClearValue: clearDepth,
            depthLoadOp: depthLoadOp === 1 ? 'load' : 'clear',
            depthStoreOp: vp.samples === 4 ? 'discard' : 'store',
        };
    }

    const encoder = device.createCommandEncoder();
    const pass = encoder.beginRenderPass(passDesc);
    for (let i = 0; i < cCount; i++) {
        const base = i * DRAW_CMD_BYTES;
        const pipeId = cmdDv.getUint32(base, true);
        const vbId = cmdDv.getUint32(base + 8, true);
        const ibId = cmdDv.getUint32(base + 16, true);
        const vertOrIdxCount = cmdDv.getUint32(base + 32, true);
        const instCount = cmdDv.getUint32(base + 36, true);
        const firstVertOrIdx = cmdDv.getUint32(base + 40, true);
        const firstInst = cmdDv.getUint32(base + 44, true);
        const baseVertex = cmdDv.getInt32(base + 48, true);
        const idxFmt = cmdDv.getUint32(base + 52, true);
        const scX = cmdDv.getUint32(base + 56, true);
        const scY = cmdDv.getUint32(base + 60, true);
        const scW = cmdDv.getUint32(base + 64, true);
        const scH = cmdDv.getUint32(base + 68, true);

        const p = renderPipelines.get(pipeId);
        if (!p || !p.valid) continue;
        pass.setPipeline(p.pipeline);

        if (p.alignedUniformSize > 0 && p.bgl) {
            if (!p.uniformBindGroup) {
                p.uniformBindGroup = device.createBindGroup({
                    layout: p.bgl,
                    entries: [{ binding: 0, resource: { buffer: renderUniformBuffer, offset: 0, size: p.alignedUniformSize } }],
                });
            }
            const dynOff = drawDynOffsets[i] >= 0 ? drawDynOffsets[i] : 0;
            pass.setBindGroup(0, p.uniformBindGroup, [dynOff]);
        }

        if (scW > 0 && scH > 0) {
            const x = Math.min(scX, vp.w);
            const y = Math.min(scY, vp.h);
            pass.setScissorRect(x, y, Math.min(scW, vp.w - x), Math.min(scH, vp.h - y));
        } else {
            pass.setScissorRect(0, 0, vp.w, vp.h);
        }

        if (vbId > 0) {
            const vb = buffers.get(vbId);
            if (!vb) continue;
            pass.setVertexBuffer(0, vb.buf);
        }
        if (ibId > 0) {
            const ib = buffers.get(ibId);
            if (!ib) continue;
            pass.setIndexBuffer(ib.buf, idxFmt === 1 ? 'uint32' : 'uint16');
            pass.drawIndexed(vertOrIdxCount, instCount, firstVertOrIdx, baseVertex, firstInst);
        } else {
            pass.draw(vertOrIdxCount, instCount, firstVertOrIdx, firstInst);
        }
    }
    pass.end();
    device.queue.submit([encoder.finish()]);
}

export function createComputePipelineCore(ctx, pipelineId, wgslCode, entryPoint, storageCount, readOnlyMask, uniformSize) {
    const device = ctx.getDevice();
    if (!device) return false;
    const id = pipelineId >>> 0;
    const epoch = ctx.getDeviceEpoch();
    const sCount = Math.min(4, Math.max(0, storageCount | 0));
    const uSize = Math.max(0, uniformSize | 0);
    const roMask = readOnlyMask >>> 0;

    if (uSize > 0) ensureComputeUniformBuffer(device, uSize);

    const entries = [];
    if (uSize > 0) {
        entries.push({ binding: 0, visibility: GPUShaderStage.COMPUTE, buffer: { type: 'uniform', hasDynamicOffset: false, minBindingSize: alignUp(uSize, 16) } });
    }
    for (let i = 0; i < sCount; i++) {
        const readOnly = ((roMask >> i) & 1) !== 0;
        entries.push({ binding: i + 1, visibility: GPUShaderStage.COMPUTE, buffer: { type: readOnly ? 'read-only-storage' : 'storage' } });
    }

    let slot = null;
    device.pushErrorScope('validation');
    try {
        const bgl = entries.length > 0 ? device.createBindGroupLayout({ entries }) : null;
        const layout = device.createPipelineLayout({ bindGroupLayouts: bgl ? [bgl] : [] });
        const mod = device.createShaderModule({ code: wgslCode });
        const pipeline = device.createComputePipeline({ layout, compute: { module: mod, entryPoint } });
        slot = { pipeline, bgl, storageCount: sCount, uniformSize: uSize, cachedBg: null, cachedHandles: [], cachedUniformGen: 0, valid: true };
        computePipelines.set(id, slot);
    } finally {
        const captured = slot;
        device.popErrorScope().then((err) => {
            if (err && epoch === ctx.getDeviceEpoch()) {
                console.error('[Ravia WebGPU Compute Pipeline]', err.message);
                if (captured) captured.valid = false;
            }
        });
    }
    return true;
}

export function destroyComputePipelineCore(pipelineId) {
    computePipelines.delete(pipelineId >>> 0);
}

export function dispatchComputePassCore(ctx, pipelineId, b0, b1, b2, b3, storageCount, uniformView, uniformLen, wgX, wgY, wgZ) {
    const device = ctx.getDevice();
    const cp = computePipelines.get(pipelineId >>> 0);
    if (!device || !cp || !cp.valid || wgX <= 0 || wgY <= 0 || wgZ <= 0) return;

    if (cp.uniformSize > 0 && uniformLen > 0) {
        const paddedLen = alignUp(Math.max(cp.uniformSize, uniformLen), 16);
        ensureComputeUniformBuffer(device, paddedLen);
        computeUniformScratch = ensureUint8Capacity(computeUniformScratch, paddedLen);
        const uBytes = ctx.copyFromMemoryView(uniformView, uniformLen);
        computeUniformScratch.set(uBytes.subarray(0, uniformLen), 0);
        if (paddedLen > uniformLen) computeUniformScratch.fill(0, uniformLen, paddedLen);
        device.queue.writeBuffer(computeUniformBuffer, 0, computeUniformScratch, 0, paddedLen);
    }

    const sCount = Math.min(cp.storageCount, storageCount | 0);
    const ids = [b0 >>> 0, b1 >>> 0, b2 >>> 0, b3 >>> 0];
    let bg = null;
    if (cp.bgl) {
        const cacheHit = cp.cachedBg &&
            cp.cachedUniformGen === computeUniformGen &&
            cp.cachedHandles.length === sCount &&
            ids.slice(0, sCount).every((v, idx) => cp.cachedHandles[idx] === v);
        if (cacheHit) {
            bg = cp.cachedBg;
        } else {
            const entries = [];
            if (cp.uniformSize > 0) {
                entries.push({ binding: 0, resource: { buffer: computeUniformBuffer, offset: 0, size: alignUp(cp.uniformSize, 16) } });
            }
            for (let i = 0; i < sCount; i++) {
                const entry = buffers.get(ids[i]);
                if (!entry) return;
                entries.push({ binding: i + 1, resource: { buffer: entry.buf } });
            }
            bg = device.createBindGroup({ layout: cp.bgl, entries });
            cp.cachedBg = bg;
            cp.cachedHandles = ids.slice(0, sCount);
            cp.cachedUniformGen = computeUniformGen;
        }
    }

    const encoder = device.createCommandEncoder();
    const pass = encoder.beginComputePass();
    pass.setPipeline(cp.pipeline);
    if (bg) pass.setBindGroup(0, bg);
    pass.dispatchWorkgroups(wgX >>> 0, wgY >>> 0, wgZ >>> 0);
    pass.end();
    device.queue.submit([encoder.finish()]);
}

export function disposeViewportResourcesCore() {
    for (const entry of viewports.values()) destroyViewportEntry(entry);
    viewports.clear();
    for (const b of buffers.values()) b.buf.destroy();
    buffers.clear();
    renderPipelines.clear();
    computePipelines.clear();
    if (renderUniformBuffer) renderUniformBuffer.destroy();
    if (computeUniformBuffer) computeUniformBuffer.destroy();
    renderUniformBuffer = computeUniformBuffer = renderUniformScratch = null;
    renderUniformCap = computeUniformCap = 0;
    computeUniformGen++;
}
