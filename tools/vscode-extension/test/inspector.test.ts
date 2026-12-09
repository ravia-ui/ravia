import assert from 'node:assert/strict';
import test from 'node:test';
import { WebSocketServer } from 'ws';
import {
  buildAdbForwardArgs,
  buildIproxyArgs,
  DeviceTunnelManager,
  parseAdbDevices,
  parseDevicectlJson,
  parseIdeviceIdOutput,
  parseSimctlBootedDevices,
  validateSafeIdentifier,
} from '../src/inspector/deviceTunnelManager';
import { DiagnosticsClient } from '../src/inspector/diagnosticsClient';
import {
  filterVisualTree,
  findNodeByIdentity,
  formatPatchAsTailwind,
  nodeIdentityOf,
  toZeroBasedPosition,
  withBoxEdge,
} from '../src/inspector/treeHelpers';
import { UiTreeNode } from '../src/inspector/protocol';

test('DiagnosticsClient connects without Origin header, sends Bearer token, correlates RPCs, and receives push notifications', async () => {
  let observedOrigin: string | undefined = 'unset';
  let observedAuth: string | undefined;

  const wss = new WebSocketServer({ host: '127.0.0.1', port: 0 });
  await new Promise<void>((resolve) => wss.once('listening', resolve));
  const address = wss.address();
  assert.ok(address && typeof address !== 'string');
  const url = `ws://127.0.0.1:${address.port}/`;

  wss.on('connection', (ws, req) => {
    observedOrigin = req.headers.origin;
    observedAuth = req.headers.authorization;
    ws.on('message', (raw) => {
      const msg = JSON.parse(raw.toString('utf8')) as { id?: number; method?: string };
      if (msg.method === 'diagnostics.getServerInfo') {
        ws.send(
          JSON.stringify({
            jsonrpc: '2.0',
            id: msg.id,
            result: {
              serverVersion: '0.4.1',
              applicationTitle: 'VsCodeLoopbackApp',
              boundEndpoint: url,
              activeClientCount: 1,
              isLiveClockHost: true,
              canResizeWindow: true,
              logicalWidth: 800,
              logicalHeight: 600,
              dpiScale: 2,
              activeOverrideCount: 0,
            },
          }),
        );
      } else if (msg.method === 'diagnostics.subscribe') {
        ws.send(
          JSON.stringify({
            jsonrpc: '2.0',
            id: msg.id,
            result: {
              subscribedEvents: ['frameUpdated', 'nodePicked', 'styleOverrideChanged'],
              frameThrottleMs: 100,
              includeHoverPick: false,
            },
          }),
        );
        ws.send(
          JSON.stringify({
            jsonrpc: '2.0',
            method: 'diagnostics.frameUpdated',
            params: {
              frameSequence: 7,
              totalPresentedFrames: 21,
              fullRenderCount: 5,
              cachedRedrawCount: 16,
              nodeCount: 44,
              drawCalls: 2,
              instanceCount: 50,
              lastFrameCpuMs: 1.9,
              lastFrameAllocatedBytes: 0,
              isDirty: false,
              hasActiveAnimations: false,
              treeVersion: 3,
            },
          }),
        );
        ws.send(
          JSON.stringify({
            jsonrpc: '2.0',
            method: 'diagnostics.nodePicked',
            params: {
              nodeIndex: 11,
              componentId: 2,
              stableKey: 77,
              locked: true,
              x: 40,
              y: 50,
              source: { filePath: '/repo/Page.ravia', line: 18, column: 3, tagName: 'Button' },
            },
          }),
        );
        ws.send(
          JSON.stringify({
            jsonrpc: '2.0',
            method: 'diagnostics.styleOverrideChanged',
            params: {
              componentId: 2,
              stableKey: 77,
              clearedAll: false,
              hasOverride: true,
              patch: { paddingLeft: 20 },
            },
          }),
        );
      }
    });
  });

  const client = await DiagnosticsClient.connect(url, 'secret-token-123');
  try {
    assert.equal(observedOrigin, undefined);
    assert.equal(observedAuth, 'Bearer secret-token-123');

    const info = await client.getServerInfo();
    assert.equal(info.applicationTitle, 'VsCodeLoopbackApp');

    const framePromise = new Promise<number>((res) => client.onFrameUpdated((e) => res(e.treeVersion)));
    const pickPromise = new Promise<boolean>((res) => client.onNodePicked((e) => res(e.locked)));
    const stylePromise = new Promise<number | null | undefined>((res) =>
      client.onStyleOverrideChanged((e) => res(e.patch?.paddingLeft)),
    );

    const sub = await client.subscribe();
    assert.equal(sub.subscribedEvents.length, 3);
    assert.equal(await framePromise, 3);
    assert.equal(await pickPromise, true);
    assert.equal(await stylePromise, 20);
  } finally {
    client.dispose();
    await new Promise<void>((resolve) => wss.close(() => resolve()));
  }
});

test('treeHelpers filters visual tree, reconciles identities, and formats per-edge patches', () => {
  const mkNode = (overrides: Partial<UiTreeNode>): UiTreeNode => ({
    nodeIndex: 0,
    kind: 'Container',
    componentId: 1,
    stableKey: 1,
    bounds: { x: 0, y: 0, width: 100, height: 40 },
    transformedBounds: { x: 0, y: 0, width: 100, height: 40 },
    clippedBounds: { x: 0, y: 0, width: 100, height: 40 },
    contentWidth: 100,
    contentHeight: 40,
    isVisible: true,
    isOccludedByModal: false,
    isInteractive: false,
    isFocused: false,
    isHovered: false,
    isPressed: false,
    isOverlay: false,
    overlayLayer: 0,
    effectiveOpacity: 1,
    fontSize: 14,
    fontWeight: 400,
    scrollOffsetX: 0,
    scrollOffsetY: 0,
    children: [],
    ...overrides,
  });

  const btn = mkNode({ nodeIndex: 4, componentId: 2, stableKey: 99, testId: 'submit-btn', text: 'Submit' });
  const root = mkNode({ nodeIndex: 0, children: [btn, mkNode({ nodeIndex: 5, kind: 'Text', text: 'Other' })] });

  const filtered = filterVisualTree([root], 'submit');
  assert.equal(filtered.length, 1);
  assert.equal(filtered[0].children.length, 1);
  assert.equal(filtered[0].children[0].node.testId, 'submit-btn');

  const shifted = mkNode({ nodeIndex: 0, children: [mkNode({ nodeIndex: 8, componentId: 2, stableKey: 99, testId: 'submit-btn' })] });
  const found = findNodeByIdentity([shifted], nodeIdentityOf(btn));
  assert.equal(found?.nodeIndex, 8);

  let patch = withBoxEdge(null, 'paddingLeft', 24);
  patch = withBoxEdge(patch, 'marginTop', 10);
  patch.tailwindClasses = 'rounded-xl';
  patch.displayNone = true;
  const tw = formatPatchAsTailwind(patch);
  assert.ok(tw.includes('rounded-xl'));
  assert.ok(tw.includes('pl-[24px]'));
  assert.ok(tw.includes('mt-[10px]'));
  assert.ok(tw.includes('hidden'));
  assert.deepEqual(toZeroBasedPosition(24, 5), { line: 23, character: 4 });
  assert.deepEqual(toZeroBasedPosition(0, 0), { line: 0, character: 0 });
});

test('DeviceTunnelManager parses adb/simctl/devicectl outputs, allocates atomic adb forward, and rejects injection', async () => {
  const androids = parseAdbDevices('List of devices attached\nemulator-5554 device model:Pixel_8\nbad offline\n');
  assert.equal(androids.length, 1);
  assert.equal(androids[0].deviceId, 'emulator-5554');
  assert.deepEqual(buildAdbForwardArgs('emulator-5554', 5921), ['-s', 'emulator-5554', 'forward', 'tcp:0', 'tcp:5921']);

  const sims = parseSimctlBootedDevices(
    JSON.stringify({
      devices: {
        'com.apple.CoreSimulator.SimRuntime.iOS-18-2': [
          { udid: 'SIM-BOOTED', name: 'iPhone 16', state: 'Booted' },
          { udid: 'SIM-OFF', name: 'iPhone SE', state: 'Shutdown' },
        ],
      },
    }),
  );
  assert.equal(sims.length, 1);
  assert.equal(sims[0].deviceId, 'SIM-BOOTED');

  const physicals = parseDevicectlJson(
    JSON.stringify({
      result: {
        devices: [
          { properties: { udid: 'IOS-16', name: 'Studio iPhone', marketingName: 'iPhone 16 Pro', platform: 'iOS' } },
          { hardwareProperties: { udid: 'IOS-15', platform: 'iOS' }, deviceProperties: { name: 'Legacy iPad' } },
          { properties: { udid: 'WATCH', name: 'Watch', platform: 'watchOS' } },
        ],
      },
    }),
  );
  assert.equal(physicals.length, 2);
  assert.deepEqual(buildIproxyArgs(5940, 5921, 'IOS-16'), ['5940:5921', '-u', 'IOS-16']);
  assert.equal(parseIdeviceIdOutput('UDID-A\nUDID-B\n').length, 2);

  for (const bad of ['--help', '-s', 'foo;bar', 'with space', '']) {
    assert.throws(() => validateSafeIdentifier(bad, 'serial'));
  }

  const calls: string[][] = [];
  const mgr = new DeviceTunnelManager(
    async (file, args) => {
      calls.push([file, ...args]);
      if (file === 'adb' && args.includes('tcp:0')) {
        return { exitCode: 0, stdout: '59432\n', stderr: '' };
      }
      return { exitCode: 0, stdout: '', stderr: '' };
    },
    async () => null,
    false,
  );
  const tunnel = await mgr.prepareTunnel(androids[0], 5921);
  assert.equal(tunnel.endpoint, 'ws://127.0.0.1:59432/');
  await tunnel.dispose();
  assert.deepEqual(calls[1], ['adb', '-s', 'emulator-5554', 'forward', '--remove', 'tcp:59432']);
});
