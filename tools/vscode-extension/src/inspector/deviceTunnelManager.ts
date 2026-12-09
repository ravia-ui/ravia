import { ChildProcess, execFile, spawn } from 'node:child_process';
import * as net from 'node:net';
import { DiagnosticsClient } from './diagnosticsClient';
import { DiagnosticsServerInfo, InspectorTarget } from './protocol';

export interface CommandResult {
  exitCode: number;
  stdout: string;
  stderr: string;
}

export interface ActiveTunnel {
  endpoint: string;
  description: string;
  dispose: () => Promise<void>;
}

export type ExecCommandFn = (file: string, args: string[], timeoutMs: number) => Promise<CommandResult | null>;
export type ServerProbeFn = (endpoint: string, authToken?: string) => Promise<DiagnosticsServerInfo | null>;

const DEFAULT_PORT = 5921;
const PROBE_TIMEOUT_MS = 3500;
const MAX_ID_LENGTH = 256;
const SAFE_ID_RE = /^[A-Za-z0-9_.-]+$/;
const SAFE_ID_COLON_RE = /^[A-Za-z0-9_.:-]+$/;

export function validateSafeIdentifier(value: string, name: string, allowColon = false): void {
  if (!value || !value.trim()) {
    throw new Error(`${name} cannot be empty.`);
  }
  if (value.length > MAX_ID_LENGTH) {
    throw new Error(`${name} exceeds ${MAX_ID_LENGTH} characters.`);
  }
  if (value.startsWith('-')) {
    throw new Error(`${name} must not start with '-' (CLI option injection guard).`);
  }
  const re = allowColon ? SAFE_ID_COLON_RE : SAFE_ID_RE;
  if (!re.test(value)) {
    throw new Error(`${name} '${value}' contains disallowed characters.`);
  }
}

export function buildAdbForwardArgs(serial: string, devicePort = DEFAULT_PORT): string[] {
  validateSafeIdentifier(serial, 'Android serial', true);
  if (!Number.isInteger(devicePort) || devicePort < 1 || devicePort > 65535) {
    throw new Error(`Invalid port: ${devicePort}`);
  }
  return ['-s', serial, 'forward', 'tcp:0', `tcp:${devicePort}`];
}

export function buildAdbRemoveForwardArgs(serial: string, localPort: number): string[] {
  validateSafeIdentifier(serial, 'Android serial', true);
  if (!Number.isInteger(localPort) || localPort < 1 || localPort > 65535) {
    throw new Error(`Invalid port: ${localPort}`);
  }
  return ['-s', serial, 'forward', '--remove', `tcp:${localPort}`];
}

export function buildIproxyArgs(localPort: number, devicePort: number, udid?: string): string[] {
  if (
    !Number.isInteger(localPort) ||
    localPort < 1 ||
    localPort > 65535 ||
    !Number.isInteger(devicePort) ||
    devicePort < 1 ||
    devicePort > 65535
  ) {
    throw new Error('Invalid port range.');
  }
  if (udid && udid.trim().length > 0) {
    validateSafeIdentifier(udid, 'iOS UDID', false);
    return [`${localPort}:${devicePort}`, '-u', udid];
  }
  return [`${localPort}:${devicePort}`];
}

export function parseAdbDevices(stdout: string): InspectorTarget[] {
  const out: InspectorTarget[] = [];
  for (const raw of stdout.split(/\r?\n/)) {
    const line = raw.trim();
    if (!line || line.toLowerCase().startsWith('list of devices') || line.startsWith('*')) continue;
    const tokens = line.split(/\s+/);
    if (tokens.length < 2 || tokens[1] !== 'device') continue;
    const serial = tokens[0];
    const model = tokens.slice(2).find((t) => t.startsWith('model:'))?.slice('model:'.length);
    out.push({
      id: `android:${serial}`,
      kind: 'android',
      label: model ? `Android — ${model} (${serial}) [adb forward]` : `Android — ${serial} [adb forward]`,
      deviceId: serial,
      detail: model,
    });
  }
  return out;
}

export function parseSimctlBootedDevices(json: string): InspectorTarget[] {
  try {
    const parsed = JSON.parse(json) as { devices?: Record<string, Array<Record<string, unknown>>> };
    if (!parsed.devices) return [];
    const out: InspectorTarget[] = [];
    for (const [runtimeKey, list] of Object.entries(parsed.devices)) {
      if (!Array.isArray(list)) continue;
      const runtime = runtimeKey.replace(/^com\.apple\.CoreSimulator\.SimRuntime\./, '');
      for (const dev of list) {
        if (String(dev.state ?? '').toLowerCase() !== 'booted') continue;
        const udid = typeof dev.udid === 'string' ? dev.udid : '';
        const name = typeof dev.name === 'string' ? dev.name : 'iOS Simulator';
        if (!udid) continue;
        out.push({
          id: `sim:${udid}`,
          kind: 'ios-simulator',
          label: `iOS Simulator — ${name} (${runtime})`,
          deviceId: udid,
          detail: runtime,
        });
      }
    }
    return out;
  } catch {
    return [];
  }
}

export function parseDevicectlJson(json: string): InspectorTarget[] {
  try {
    const parsed = JSON.parse(json) as { result?: { devices?: Array<Record<string, unknown>> } };
    const devices = parsed.result?.devices;
    if (!Array.isArray(devices)) return [];
    const out: InspectorTarget[] = [];
    for (const dev of devices) {
      const props = (dev.properties ?? undefined) as Record<string, unknown> | undefined;
      const hw = (dev.hardwareProperties ?? undefined) as Record<string, unknown> | undefined;
      const dp = (dev.deviceProperties ?? undefined) as Record<string, unknown> | undefined;
      const platform = str(props?.platform) ?? str(hw?.platform);
      if (platform && !platform.toLowerCase().includes('ios')) continue;
      const udid = str(props?.udid) ?? str(props?.identifier) ?? str(hw?.udid) ?? str(dev.identifier);
      if (!udid) continue;
      const name = str(props?.name) ?? str(dp?.name) ?? udid;
      const model = str(props?.marketingName) ?? str(hw?.marketingName);
      out.push({
        id: `ios:${udid}`,
        kind: 'ios-physical',
        label: model ? `iOS USB — ${name} (${model}) [iproxy]` : `iOS USB — ${name} [iproxy]`,
        deviceId: udid,
        detail: model,
      });
    }
    return out;
  } catch {
    return [];
  }
}

export function parseIdeviceIdOutput(stdout: string): InspectorTarget[] {
  return stdout
    .split(/\r?\n/)
    .map((l) => l.trim())
    .filter((l) => l.length > 0)
    .map((udid) => ({
      id: `ios:${udid}`,
      kind: 'ios-physical' as const,
      label: `iOS USB — ${udid} [iproxy]`,
      deviceId: udid,
    }));
}

function str(v: unknown): string | undefined {
  return typeof v === 'string' && v.trim().length > 0 ? v : undefined;
}

function defaultExecCommand(file: string, args: string[], timeoutMs: number): Promise<CommandResult | null> {
  return new Promise((resolve) => {
    execFile(file, args, { timeout: timeoutMs, maxBuffer: 4 * 1024 * 1024 }, (err, stdout, stderr) => {
      if (err) {
        const code = (err as NodeJS.ErrnoException).code;
        if (code === 'ENOENT' || (err as { killed?: boolean }).killed) {
          resolve(null);
          return;
        }
        const exitCode = typeof code === 'number' ? code : 1;
        resolve({ exitCode, stdout: stdout ?? '', stderr: stderr ?? err.message });
        return;
      }
      resolve({ exitCode: 0, stdout: stdout ?? '', stderr: stderr ?? '' });
    });
  });
}

function allocateFreePort(): Promise<number> {
  return new Promise((resolve, reject) => {
    const srv = net.createServer();
    srv.unref();
    srv.on('error', reject);
    srv.listen(0, '127.0.0.1', () => {
      const addr = srv.address();
      if (!addr || typeof addr === 'string') {
        srv.close();
        reject(new Error('Could not allocate free loopback port.'));
        return;
      }
      const port = addr.port;
      srv.close(() => resolve(port));
    });
  });
}

export class DeviceTunnelManager {
  constructor(
    private readonly execCmd: ExecCommandFn = defaultExecCommand,
    private readonly probeServer: ServerProbeFn = (ep, tok) => DiagnosticsClient.probeServerInfo(ep, tok, 650),
    private readonly isMacOs: boolean = process.platform === 'darwin',
  ) {}

  async discoverTargets(defaultPort = DEFAULT_PORT, authToken?: string): Promise<InspectorTarget[]> {
    const [locals, sims, androids, physicalIos] = await Promise.all([
      this.probeLocalEndpoints(defaultPort, authToken),
      this.isMacOs ? this.discoverIosSimulators() : Promise.resolve([]),
      this.discoverAndroidDevices(),
      this.discoverPhysicalIosDevices(),
    ]);

    const targets: InspectorTarget[] = [];
    if (locals.length === 0) {
      targets.push({
        id: `local:${defaultPort}`,
        kind: 'local',
        label: `Local Desktop / Simulator (127.0.0.1:${defaultPort})`,
        endpointUri: `ws://127.0.0.1:${defaultPort}/`,
      });
    } else {
      targets.push(...locals);
    }

    const simDefaultUri = locals[0]?.endpointUri ?? `ws://127.0.0.1:${defaultPort}/`;
    for (const sim of sims) {
      targets.push({ ...sim, endpointUri: simDefaultUri });
    }
    targets.push(...androids);
    targets.push(...physicalIos);
    return targets;
  }

  async prepareTunnel(target: InspectorTarget, devicePort = DEFAULT_PORT): Promise<ActiveTunnel> {
    if (target.kind === 'local' || target.kind === 'ios-simulator') {
      const endpoint = target.endpointUri ?? `ws://127.0.0.1:${devicePort}/`;
      return {
        endpoint,
        description: target.label,
        dispose: async () => undefined,
      };
    }

    if (target.kind === 'android') {
      return this.startAndroidForward(target.deviceId ?? '', devicePort);
    }

    return this.startIosUsbProxy(target.deviceId ?? '', devicePort);
  }

  private async probeLocalEndpoints(basePort: number, authToken?: string): Promise<InspectorTarget[]> {
    const ports = [basePort, basePort + 1, basePort + 2, basePort + 3, basePort + 4];
    const results = await Promise.all(
      ports.map(async (port): Promise<InspectorTarget | null> => {
        const endpointUri = `ws://127.0.0.1:${port}/`;
        const info = await this.probeServer(endpointUri, authToken);
        if (!info) return null;
        return {
          id: `local:${port}`,
          kind: 'local',
          label: `${info.applicationTitle} (127.0.0.1:${port})`,
          endpointUri,
          detail: `v${info.serverVersion}`,
        };
      }),
    );
    return results.filter((t): t is InspectorTarget => t !== null);
  }

  private async discoverAndroidDevices(): Promise<InspectorTarget[]> {
    const res = await this.execCmd('adb', ['devices', '-l'], PROBE_TIMEOUT_MS);
    if (!res || res.exitCode !== 0) return [];
    return parseAdbDevices(res.stdout);
  }

  private async discoverIosSimulators(): Promise<InspectorTarget[]> {
    const res = await this.execCmd('xcrun', ['simctl', 'list', 'devices', '--json'], PROBE_TIMEOUT_MS);
    if (!res || res.exitCode !== 0) return [];
    return parseSimctlBootedDevices(res.stdout);
  }

  private async discoverPhysicalIosDevices(): Promise<InspectorTarget[]> {
    if (this.isMacOs) {
      const res = await this.execCmd(
        'xcrun',
        ['devicectl', 'list', 'devices', '--quiet', '--json-output', '-'],
        PROBE_TIMEOUT_MS,
      );
      if (res && res.exitCode === 0) {
        return parseDevicectlJson(res.stdout);
      }
    }
    const fallback = await this.execCmd('idevice_id', ['-l'], PROBE_TIMEOUT_MS);
    if (!fallback || fallback.exitCode !== 0) return [];
    return parseIdeviceIdOutput(fallback.stdout);
  }

  private async startAndroidForward(serial: string, devicePort: number): Promise<ActiveTunnel> {
    const args = buildAdbForwardArgs(serial, devicePort);
    const res = await this.execCmd('adb', args, PROBE_TIMEOUT_MS);
    if (!res) {
      throw new Error("Could not run 'adb'. Ensure Android Platform Tools are on PATH.");
    }
    if (res.exitCode !== 0) {
      throw new Error(`adb forward failed (exit ${res.exitCode}): ${(res.stderr || res.stdout).trim()}`);
    }
    const portLine = res.stdout
      .split(/\r?\n/)
      .map((l) => l.trim())
      .find((l) => /^\d+$/.test(l));
    const localPort = portLine ? Number.parseInt(portLine, 10) : Number.NaN;
    if (!Number.isInteger(localPort) || localPort < 1 || localPort > 65535) {
      throw new Error(`adb forward returned unexpected port output: '${res.stdout.trim()}'`);
    }
    return {
      endpoint: `ws://127.0.0.1:${localPort}/`,
      description: `Android ${serial} (127.0.0.1:${localPort} -> ${devicePort})`,
      dispose: async () => {
        await this.execCmd('adb', buildAdbRemoveForwardArgs(serial, localPort), PROBE_TIMEOUT_MS);
      },
    };
  }

  private async startIosUsbProxy(udid: string, devicePort: number): Promise<ActiveTunnel> {
    validateSafeIdentifier(udid, 'iOS UDID', false);
    const localPort = await allocateFreePort();
    const args = buildIproxyArgs(localPort, devicePort, udid);

    const child: ChildProcess = spawn('iproxy', args, { stdio: ['ignore', 'pipe', 'pipe'] });
    // Continuously drain stdout/stderr into a capped startup buffer so OS pipe buffers never block active tunnels.
    child.stdout?.resume();
    let stderr = '';
    child.stderr?.on('data', (chunk) => {
      if (stderr.length < 4096) {
        stderr += String(chunk).slice(0, 4096 - stderr.length);
      }
    });

    await new Promise<void>((resolve, reject) => {
      let settled = false;
      child.once('error', (err) => {
        if (settled) return;
        settled = true;
        reject(
          new Error(
            `Could not launch 'iproxy' (${err.message}). Install libimobiledevice (e.g., 'brew install libimobiledevice').`,
          ),
        );
      });
      child.once('exit', (code) => {
        if (settled) return;
        settled = true;
        reject(new Error(`iproxy exited immediately (code ${code}): ${stderr.trim()}`));
      });
      setTimeout(() => {
        if (!settled) {
          settled = true;
          resolve();
        }
      }, 150);
    });

    return {
      endpoint: `ws://127.0.0.1:${localPort}/`,
      description: `iOS USB ${udid} (127.0.0.1:${localPort} -> ${devicePort})`,
      dispose: async () => {
        if (!child.killed && child.exitCode === null) {
          child.kill('SIGTERM');
        }
      },
    };
  }
}
