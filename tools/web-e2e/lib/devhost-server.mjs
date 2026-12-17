import { spawn } from 'node:child_process';
import readline from 'node:readline';

const LISTENING_REGEX = /Now listening on:\s*(https?:\/\/[^\s]+)/i;
const APP_URL_REGEX = /App url:\s*(https?:\/\/[^\s]+)/i;

/**
 * Boots a Ravia browser-wasm project through pure-.NET Ravia.Web.DevHost (WasmAppHost.dll)
 * on an ephemeral loopback port (`ASPNETCORE_URLS=http://127.0.0.1:0`, `--no-launch-profile`,
 * `RAVIA_NO_BROWSER=1`) and guarantees process-group teardown on exit.
 */
export async function startDevHostServer({ repoRoot, projectRelPath, configuration = 'Debug', timeoutMs = 45000 }) {
    const child = spawn(
        'dotnet',
        [
            'run',
            '--no-build',
            '--no-launch-profile',
            '-c',
            configuration,
            '--project',
            projectRelPath,
        ],
        {
            cwd: repoRoot,
            detached: true,
            stdio: ['ignore', 'pipe', 'pipe'],
            env: {
                ...process.env,
                ASPNETCORE_URLS: 'http://127.0.0.1:0',
                RAVIA_NO_BROWSER: '1',
                DOTNET_CLI_TELEMETRY_OPTOUT: '1',
            },
        },
    );

    const logs = [];
    let stopped = false;

    const stop = async () => {
        if (stopped) return;
        stopped = true;
        if (child.exitCode !== null || child.killed) return;
        try {
            process.kill(-child.pid, 'SIGTERM');
        } catch {
            try {
                child.kill('SIGTERM');
            } catch {
                // ignore
            }
        }

        await new Promise((resolve) => {
            const timer = setTimeout(() => {
                try {
                    process.kill(-child.pid, 'SIGKILL');
                } catch {
                    // ignore
                }
                resolve();
            }, 3000);
            child.once('exit', () => {
                clearTimeout(timer);
                resolve();
            });
        });
    };

    const onSignal = () => {
        void stop();
    };
    process.once('SIGINT', onSignal);
    process.once('SIGTERM', onSignal);

    const url = await new Promise((resolve, reject) => {
        const timer = setTimeout(() => {
            void stop().finally(() => {
                reject(
                    new Error(
                        `Timed out waiting for Ravia.Web.DevHost (${projectRelPath}) after ${timeoutMs}ms.\nLogs:\n${logs.join('\n')}`,
                    ),
                );
            });
        }, timeoutMs);

        const handleLine = (line) => {
            logs.push(line);
            const match = LISTENING_REGEX.exec(line) || APP_URL_REGEX.exec(line);
            if (match && match[1]) {
                clearTimeout(timer);
                resolve(match[1].replace(/\/$/, ''));
            }
        };

        readline.createInterface({ input: child.stdout }).on('line', handleLine);
        readline.createInterface({ input: child.stderr }).on('line', (line) => logs.push(`[stderr] ${line}`));

        child.once('exit', (code, signal) => {
            clearTimeout(timer);
            reject(
                new Error(
                    `Ravia.Web.DevHost exited prematurely (code=${code}, signal=${signal}).\nLogs:\n${logs.join('\n')}`,
                ),
            );
        });
    });

    return {
        url,
        stop: async () => {
            process.removeListener('SIGINT', onSignal);
            process.removeListener('SIGTERM', onSignal);
            await stop();
        },
    };
}
