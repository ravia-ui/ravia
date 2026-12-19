import assert from 'node:assert/strict';
import test from 'node:test';
import { WebSocketServer } from 'ws';
import { DiagnosticsClient } from '../src/inspector/diagnosticsClient';
import {
  buildVramBucketRows,
  classifyHttpStatus,
  computeFramePhaseBreakdown,
  formatBytes,
  formatFrameFxSummary,
  truncateUrl,
} from '../src/inspector/profilerHelpers';
import {
  DiagnosticsFrameTimingRecord,
  DiagnosticsMemoMissSnapshot,
  DiagnosticsNetworkSnapshot,
  DiagnosticsProfilerFramesSnapshot,
  DiagnosticsVramBreakdown,
} from '../src/inspector/protocol';

test('computeFramePhaseBreakdown classifies 120 Hz / 60 Hz / over-budget frames and percentages', () => {
  const fastFrame: DiagnosticsFrameTimingRecord = {
    sequence: 1,
    frameNumber: 1,
    buildMs: 1.0,
    layoutMs: 1.0,
    gpuMs: 2.0,
    totalMs: 4.0,
    layoutIncludedInGpu: false,
    allocBytes: 0,
    drawCalls: 2,
    instanceCount: 24,
    glyphCount: 18,
    nodeCount: 12,
    memoHits: 1,
    memoMisses: 0,
    stepKind: 'FullRender',
    timestampUtcMs: 1700000000000,
  };
  const bdFast = computeFramePhaseBreakdown(fastFrame);
  assert.equal(bdFast.budgetClass, 'budget-120');
  assert.equal(bdFast.buildPct, 25);
  assert.equal(bdFast.layoutPct, 25);
  assert.equal(bdFast.gpuPct, 50);

  const midFrame = { ...fastFrame, totalMs: 12.5 };
  assert.equal(computeFramePhaseBreakdown(midFrame).budgetClass, 'budget-60');

  const slowFrame = { ...fastFrame, totalMs: 22.0 };
  assert.equal(computeFramePhaseBreakdown(slowFrame).budgetClass, 'budget-over');
});

test('formatBytes and buildVramBucketRows format VRAM utilization accurately', () => {
  assert.equal(formatBytes(0), '0 B');
  assert.equal(formatBytes(512), '512 B');
  assert.equal(formatBytes(4096), '4.0 KiB');
  assert.equal(formatBytes(2 * 1024 * 1024), '2.00 MiB');

  const vram: DiagnosticsVramBreakdown = {
    glyphAtlasUsedBytes: 65536,
    imageCacheResidentBytes: 4 * 1024 * 1024,
    imageCacheBudgetBytes: 16 * 1024 * 1024,
    imageAtlasCount: 4,
    imageStandaloneCount: 1,
    imageAtlasAllocated: true,
    viewportResidentBytes: 2 * 1024 * 1024,
    viewportBudgetBytes: 8 * 1024 * 1024,
    activeViewportCount: 1,
    videoResidentBytes: 0,
    videoBudgetBytes: 32 * 1024 * 1024,
    activeVideoCount: 0,
    canvasCommandCount: 10,
    canvasPointCount: 40,
    canvasStagingBytes: 960,
    swapchainEstimatedBytes: 4 * 1024 * 1024,
    totalGpuEstimatedBytes: 10 * 1024 * 1024 + 65536 + 960,
    processFootprintBytes: 38 * 1024 * 1024,
  };
  const rows = buildVramBucketRows(vram);
  assert.equal(rows.length, 6);
  const imgRow = rows.find((r) => r.id === 'images');
  assert.ok(imgRow);
  assert.equal(imgRow.utilizationPct, 25);

  // FX / lighting / compute telemetry adds the Visual FX & Lighting row and WGSL compute badge.
  const fxVram: DiagnosticsVramBreakdown = {
    ...vram,
    backdropBlurPassCount: 2,
    liquidGlassPassCount: 1,
    fxDescriptorCount: 3,
    fxCorePassCount: 1,
    fxProceduralPassCount: 1,
    innerShadowCount: 2,
    lightSceneCount: 1,
    lightSourceCount: 2,
    lightOccluderCount: 4,
    fxStagingBytes: 5472,
    viewportPipelineCount: 2,
    viewportBufferCount: 5,
    computeShadersSupported: true,
    computeDispatchCount: 1,
  };
  const fxRows = buildVramBucketRows(fxVram);
  assert.equal(fxRows.length, 7);
  const fxRow = fxRows.find((r) => r.id === 'fx');
  assert.ok(fxRow);
  assert.equal(fxRow.usedBytes, 5472);
  assert.ok(fxRow.detail.includes('3 fx'));
  assert.ok(fxRow.detail.includes('2 blur'));
  assert.ok(fxRow.detail.includes('1 light'));
  assert.ok(fxRow.detail.includes('1 compute'));
  const vpRow = fxRows.find((r) => r.id === 'viewports');
  assert.ok(vpRow);
  assert.ok(vpRow.detail.includes('WGSL compute'));
  assert.ok(vpRow.detail.includes('2 pipelines'));
});

test('formatFrameFxSummary handles legacy frames and active FX/blur/light/compute telemetry', () => {
  const legacyFrame: DiagnosticsFrameTimingRecord = {
    sequence: 1,
    frameNumber: 1,
    buildMs: 0.5,
    layoutMs: 0.4,
    gpuMs: 1.0,
    totalMs: 1.9,
    layoutIncludedInGpu: false,
    allocBytes: 0,
    drawCalls: 2,
    instanceCount: 10,
    glyphCount: 5,
    nodeCount: 8,
    memoHits: 0,
    memoMisses: 0,
    stepKind: 'FullRender',
    timestampUtcMs: 1700000000000,
  };
  assert.equal(formatFrameFxSummary(legacyFrame), '—');
  assert.equal(
    formatFrameFxSummary({
      ...legacyFrame,
      fxPassCount: 3,
      backdropBlurCount: 1,
      lightSceneCount: 1,
      computeDispatchCount: 2,
    }),
    'fx:3 blr:1 lgt:1 cmp:2',
  );
});

test('classifyHttpStatus and truncateUrl handle success, errors, and long URLs', () => {
  assert.equal(classifyHttpStatus(200), 'status-ok');
  assert.equal(classifyHttpStatus(304), 'status-warn');
  assert.equal(classifyHttpStatus(500), 'status-err');
  assert.equal(classifyHttpStatus(0, 'Network failed'), 'status-err');
  assert.equal(truncateUrl('https://api.example.com/v1', 64), 'https://api.example.com/v1');
  assert.ok(truncateUrl('https://api.example.com/' + 'a'.repeat(100), 32).endsWith('…'));
});

test('DiagnosticsClient round-trips all 6 profiler, VRAM, and network JSON-RPC methods over loopback WebSocket', async () => {
  const sampleVram: DiagnosticsVramBreakdown = {
    glyphAtlasUsedBytes: 98304,
    imageCacheResidentBytes: 1048576,
    imageCacheBudgetBytes: 16777216,
    imageAtlasCount: 2,
    imageStandaloneCount: 0,
    imageAtlasAllocated: true,
    viewportResidentBytes: 0,
    viewportBudgetBytes: 0,
    activeViewportCount: 0,
    videoResidentBytes: 0,
    videoBudgetBytes: 0,
    activeVideoCount: 0,
    canvasCommandCount: 2,
    canvasPointCount: 8,
    canvasStagingBytes: 192,
    swapchainEstimatedBytes: 2097152,
    totalGpuEstimatedBytes: 3244224,
    processFootprintBytes: 40000000,
  };
  const framesResponse: DiagnosticsProfilerFramesSnapshot = {
    latestSequence: 4,
    currentFps: 120,
    frames: [
      {
        sequence: 4,
        frameNumber: 4,
        buildMs: 0.4,
        layoutMs: 0.3,
        gpuMs: 1.1,
        totalMs: 1.8,
        layoutIncludedInGpu: false,
        allocBytes: 0,
        drawCalls: 2,
        instanceCount: 30,
        glyphCount: 20,
        nodeCount: 15,
        memoHits: 1,
        memoMisses: 1,
        stepKind: 'FullRender',
        timestampUtcMs: 1700000000100,
      },
    ],
    vram: sampleVram,
  };
  const memoResponse: DiagnosticsMemoMissSnapshot = {
    latestSequence: 2,
    totalMemoMissCount: 2,
    totalMemoHitCount: 5,
    misses: [
      {
        sequence: 2,
        frameNumber: 4,
        componentId: 2,
        parentComponentId: 1,
        componentTypeName: 'ProfilerMemoChild',
        reason: 'PropsChanged',
        nodeCount: 5,
      },
    ],
  };
  const netResponse: DiagnosticsNetworkSnapshot = {
    latestSequence: 1,
    totalCapturedCount: 1,
    requests: [
      {
        sequence: 1,
        method: 'GET',
        url: 'https://api.example.com/v1/items?access_token=[REDACTED]',
        displayPath: '/v1/items?access_token=[REDACTED]',
        statusCode: 200,
        isSuccess: true,
        durationMs: 14.5,
        requestBytes: 0,
        responseBytes: 128,
        requestHeaders: [{ name: 'Authorization', value: '[REDACTED]' }],
        responseHeaders: [{ name: 'Content-Type', value: 'application/json' }],
        requestBodyPreview: null,
        responseBodyPreview: '{"ok":true}',
        bodyTruncated: false,
        error: null,
        startedAtUtc: '2026-01-01T00:00:00Z',
      },
    ],
  };

  let resetCalls = 0;
  let clearNetCalls = 0;

  const wss = new WebSocketServer({ host: '127.0.0.1', port: 0 });
  await new Promise<void>((resolve) => wss.once('listening', () => resolve()));
  const addr = wss.address();
  assert.ok(addr && typeof addr === 'object');

  wss.on('connection', (socket) => {
    socket.on('message', (raw) => {
      const req = JSON.parse(raw.toString('utf8')) as { id: number; method: string };
      let result: unknown = { ok: true };
      switch (req.method) {
        case 'profiler.getFrames':
          result = framesResponse;
          break;
        case 'profiler.getMemoMisses':
          result = memoResponse;
          break;
        case 'profiler.getVram':
          result = sampleVram;
          break;
        case 'profiler.reset':
          resetCalls++;
          result = { ok: true };
          break;
        case 'network.getRequests':
          result = netResponse;
          break;
        case 'network.clear':
          clearNetCalls++;
          result = { ok: true };
          break;
      }
      socket.send(JSON.stringify({ jsonrpc: '2.0', id: req.id, result }));
    });
  });

  const client = await DiagnosticsClient.connect(`ws://127.0.0.1:${addr.port}/`);
  try {
    const frames = await client.getProfilerFrames(60, 0);
    assert.equal(frames.frames.length, 1);
    assert.equal(frames.frames[0].allocBytes, 0);

    const misses = await client.getMemoMisses(50, 0);
    assert.equal(misses.misses[0].reason, 'PropsChanged');

    const vram = await client.getVramBreakdown();
    assert.equal(vram.glyphAtlasUsedBytes, 98304);

    await client.resetProfiler();
    assert.equal(resetCalls, 1);

    const net = await client.getNetworkRequests(50, 0);
    assert.equal(net.requests[0].requestHeaders[0].value, '[REDACTED]');

    await client.clearNetworkRequests();
    assert.equal(clearNetCalls, 1);
  } finally {
    client.dispose();
    await new Promise<void>((resolve) => wss.close(() => resolve()));
  }
});

test('buildVramBucketRows renders CPU Pixel Buffers & CPU Image Cache in BuiltInCpu mode', () => {
  const cpuVram: DiagnosticsVramBreakdown = {
    glyphAtlasUsedBytes: 65536,
    imageCacheResidentBytes: 4 * 1024 * 1024,
    imageCacheBudgetBytes: 48 * 1024 * 1024,
    imageAtlasCount: 0,
    imageStandaloneCount: 3,
    imageAtlasAllocated: false,
    viewportResidentBytes: 0,
    viewportBudgetBytes: 0,
    activeViewportCount: 0,
    videoResidentBytes: 0,
    videoBudgetBytes: 0,
    activeVideoCount: 0,
    canvasCommandCount: 2,
    canvasPointCount: 8,
    canvasStagingBytes: 192,
    swapchainEstimatedBytes: 0,
    totalGpuEstimatedBytes: 0,
    processFootprintBytes: 44 * 1024 * 1024,
    activeBackend: 'BuiltInCpu',
    requestedMode: 'SoftwareOnly',
    wgpuInitialized: false,
    cpuPixelBufferCount: 2,
    cpuPixelBufferBytes: 960 * 620 * 4 * 2,
  };

  const rows = buildVramBucketRows(cpuVram);
  assert.equal(rows.length, 4);
  assert.equal(rows[0].id, 'cpu-pixels');
  assert.equal(rows[0].label, 'CPU Pixel Buffers');
  assert.equal(rows[0].usedBytes, 960 * 620 * 4 * 2);
  assert.match(rows[0].detail, /2 active/);
  assert.equal(rows[1].label, 'CPU Image Cache');
  assert.equal(rows[1].budgetBytes, 48 * 1024 * 1024);
  assert.equal(rows.some((r) => r.id === 'swapchain'), false);
});

test('formatRendererBackendBadge formats known backends with GPU fallback for legacy payloads', async () => {
  const { formatRendererBackendBadge } = await import('../src/inspector/profilerHelpers');
  assert.equal(formatRendererBackendBadge('BuiltInCpu'), 'Built-In CPU (tiny-skia)');
  assert.equal(formatRendererBackendBadge('SystemSoftwareGpu'), 'System Software GPU');
  assert.equal(formatRendererBackendBadge('HardwareGpu'), 'Hardware GPU');
  assert.equal(formatRendererBackendBadge(undefined), 'GPU');
});
