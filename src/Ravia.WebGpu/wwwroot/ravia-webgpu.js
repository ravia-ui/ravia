// Ravia UI Phase-2 WebGPU Canvas Renderer (navigator.gpu)
// Locks exact 10-binding WGSL layout (9 @group(0) + 1 @group(1) @binding(0) with 1x1 fallback textures),
// non-srgb preferred canvas format, straight-alpha blending, HiDPI ResizeObserver, and demand-driven rAF.

let gpuDevice = null;
let gpuContext = null;
let gpuPipeline = null;
let bindGroup0 = null;
let bindGroup1 = null;
let viewportBuffer = null;
let themeBuffer = null;
let extrasBuffer = null;
let clipsBuffer = null;
let instanceBuffer = null;
let instanceCapacityBytes = 0;
let lastInstanceCount = 0;
let canvasEl = null;
let resizeObserver = null;
let resizeCallback = null;
let rafScheduled = false;
let frameCallback = null;

export function setCallbacks(onResize, onFrame) {
    resizeCallback = onResize;
    frameCallback = onFrame;
}

export function requestDemandFrame() {
    if (rafScheduled || !frameCallback) return;
    rafScheduled = true;
    requestAnimationFrame(() => {
        rafScheduled = false;
        if (frameCallback) frameCallback();
    });
}

export async function initWebGpu(canvasElementId, logicalWidth, logicalHeight, dpiScale) {
    if (!navigator.gpu) {
        console.warn('[Ravia WebGPU] navigator.gpu is unavailable in this browser.');
        return false;
    }
    canvasEl = document.getElementById(canvasElementId);
    if (!canvasEl) {
        console.warn('[Ravia WebGPU] Canvas element not found:', canvasElementId);
        return false;
    }

    const adapter = await navigator.gpu.requestAdapter();
    if (!adapter) {
        console.warn('[Ravia WebGPU] navigator.gpu.requestAdapter() returned null (no GPU adapter available).');
        return false;
    }
    gpuDevice = await adapter.requestDevice();
    gpuDevice.addEventListener('uncapturederror', (event) => {
        console.error('[Ravia WebGPU uncapturederror]', event.error?.message || event.error);
    });
    gpuContext = canvasEl.getContext('webgpu');
    if (!gpuContext) {
        console.warn('[Ravia WebGPU] canvas.getContext("webgpu") returned null.');
        return false;
    }

    // Non-srgb preferred canvas format (matching Ravia's perceptual sRGB Unorm pipeline).
    const rawFormat = navigator.gpu.getPreferredCanvasFormat();
    const canvasFormat = rawFormat.endsWith('-srgb') ? rawFormat.slice(0, -5) : rawFormat;

    resizeWebGpu(logicalWidth, logicalHeight, dpiScale);
    gpuContext.configure({
        device: gpuDevice,
        format: canvasFormat,
        alphaMode: 'opaque',
    });

    const wgslUrl = new URL('./ravia-primitives.wgsl', import.meta.url);
    const shaderResponse = await fetch(wgslUrl);
    if (!shaderResponse.ok) {
        console.error(`[Ravia WebGPU] Failed to load WGSL shader (${shaderResponse.status} ${shaderResponse.statusText}) from ${wgslUrl.href}`);
        return false;
    }
    const shaderSource = await shaderResponse.text();
    const shaderModule = gpuDevice.createShaderModule({ code: shaderSource });
    if (shaderModule.getCompilationInfo) {
        const info = await shaderModule.getCompilationInfo();
        for (const msg of info.messages) {
            if (msg.type === 'error') {
                console.error(`[Ravia WGSL error ${msg.lineNum}:${msg.linePos}]`, msg.message);
            }
        }
    }

    viewportBuffer = gpuDevice.createBuffer({ size: 16, usage: GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST });
    themeBuffer = gpuDevice.createBuffer({ size: 1024, usage: GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST });
    extrasBuffer = gpuDevice.createBuffer({ size: 16320, usage: GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST });
    clipsBuffer = gpuDevice.createBuffer({ size: 4032, usage: GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST });

    const fallbackTex = createFallbackTexture(gpuDevice);
    const linearSampler = gpuDevice.createSampler({ magFilter: 'linear', minFilter: 'linear' });

    const group0Layout = gpuDevice.createBindGroupLayout({
        entries: [
            { binding: 0, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: 'uniform' } },
            { binding: 1, visibility: GPUShaderStage.FRAGMENT, buffer: { type: 'uniform' } },
            { binding: 2, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
            { binding: 3, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'filtering' } },
            { binding: 4, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
            { binding: 5, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'filtering' } },
            { binding: 6, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
            { binding: 7, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: 'uniform' } },
            { binding: 8, visibility: GPUShaderStage.FRAGMENT, buffer: { type: 'uniform' } },
        ],
    });

    const group1Layout = gpuDevice.createBindGroupLayout({
        entries: [
            { binding: 0, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float' } },
        ],
    });

    const pipelineLayout = gpuDevice.createPipelineLayout({
        bindGroupLayouts: [group0Layout, group1Layout],
    });

    gpuPipeline = gpuDevice.createRenderPipeline({
        layout: pipelineLayout,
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

    bindGroup0 = gpuDevice.createBindGroup({
        layout: group0Layout,
        entries: [
            { binding: 0, resource: { buffer: viewportBuffer } },
            { binding: 1, resource: { buffer: themeBuffer } },
            { binding: 2, resource: fallbackTex.createView() },
            { binding: 3, resource: linearSampler },
            { binding: 4, resource: fallbackTex.createView() },
            { binding: 5, resource: linearSampler },
            { binding: 6, resource: fallbackTex.createView() },
            { binding: 7, resource: { buffer: extrasBuffer } },
            { binding: 8, resource: { buffer: clipsBuffer } },
        ],
    });

    bindGroup1 = gpuDevice.createBindGroup({
        layout: group1Layout,
        entries: [
            { binding: 0, resource: fallbackTex.createView() },
        ],
    });

    if (typeof ResizeObserver !== 'undefined') {
        resizeObserver = new ResizeObserver((entries) => {
            for (const entry of entries) {
                const dpr = window.devicePixelRatio || 1;
                const cssW = Math.max(1, entry.contentRect.width);
                const cssH = Math.max(1, entry.contentRect.height);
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

export function uploadThemePalette(themeView) {
    if (!gpuDevice || !themeBuffer) return;
    const bytes = toUint8Array(themeView);
    gpuDevice.queue.writeBuffer(themeBuffer, 0, bytes);
    if (lastInstanceCount > 0 && instanceBuffer) {
        encodeAndSubmitPass(lastInstanceCount);
    }
}

export function submitFrame(viewportView, themeView, extrasView, clipsView, instancesView, instanceCount) {
    if (!gpuDevice || !gpuContext || !gpuPipeline) return;

    gpuDevice.queue.writeBuffer(viewportBuffer, 0, toUint8Array(viewportView));
    gpuDevice.queue.writeBuffer(themeBuffer, 0, toUint8Array(themeView));
    gpuDevice.queue.writeBuffer(extrasBuffer, 0, toUint8Array(extrasView));
    gpuDevice.queue.writeBuffer(clipsBuffer, 0, toUint8Array(clipsView));

    const instBytes = toUint8Array(instancesView);
    const needed = Math.max(80, instBytes.byteLength);
    if (!instanceBuffer || needed > instanceCapacityBytes) {
        if (instanceBuffer) instanceBuffer.destroy();
        instanceCapacityBytes = Math.max(needed, instanceCapacityBytes * 2 || 65536);
        instanceBuffer = gpuDevice.createBuffer({
            size: instanceCapacityBytes,
            usage: GPUBufferUsage.VERTEX | GPUBufferUsage.COPY_DST,
        });
    }
    if (instBytes.byteLength > 0) {
        gpuDevice.queue.writeBuffer(instanceBuffer, 0, instBytes);
    }

    lastInstanceCount = instanceCount;
    encodeAndSubmitPass(instanceCount);
}

function encodeAndSubmitPass(instanceCount) {
    if (!gpuDevice || !gpuContext || !gpuPipeline || !instanceBuffer) return;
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
    pass.setBindGroup(1, bindGroup1);
    pass.setVertexBuffer(0, instanceBuffer);
    if (instanceCount > 0) {
        pass.draw(6, instanceCount, 0, 0);
    }
    pass.end();
    gpuDevice.queue.submit([encoder.finish()]);
}

export function disposeWebGpu() {
    if (resizeObserver) {
        resizeObserver.disconnect();
        resizeObserver = null;
    }
    if (instanceBuffer) {
        instanceBuffer.destroy();
        instanceBuffer = null;
    }
    lastInstanceCount = 0;
    resizeCallback = null;
    frameCallback = null;
    rafScheduled = false;
    gpuDevice = null;
    gpuContext = null;
    gpuPipeline = null;
}

function toUint8Array(memoryView) {
    return memoryView.slice ? memoryView.slice() : new Uint8Array(memoryView.buffer, memoryView.byteOffset, memoryView.byteLength);
}

function createFallbackTexture(device) {
    const tex = device.createTexture({
        size: { width: 1, height: 1, depthOrArrayLayers: 1 },
        format: 'rgba8unorm',
        usage: GPUTextureUsage.TEXTURE_BINDING | GPUTextureUsage.COPY_DST,
    });
    device.queue.writeTexture(
        { texture: tex },
        new Uint8Array([255, 255, 255, 255]),
        { bytesPerRow: 4 },
        { width: 1, height: 1, depthOrArrayLayers: 1 },
    );
    return tex;
}
