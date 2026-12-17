import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { chromium } from 'playwright-core';

/**
 * Resolves a local full Chromium binary capable of WebGPU (prefers cached Playwright Chromium,
 * then system Chrome/Chromium, or explicit RAVIA_CHROMIUM_PATH override).
 */
export function resolveChromiumExecutablePath() {
    const envPath = process.env.RAVIA_CHROMIUM_PATH?.trim();
    if (envPath) {
        if (!fs.existsSync(envPath)) {
            throw new Error(`RAVIA_CHROMIUM_PATH does not exist: ${envPath}`);
        }
        return envPath;
    }

    const home = os.homedir();
    const cacheDirs = [
        path.join(home, 'Library', 'Caches', 'ms-playwright'),
        path.join(home, '.cache', 'ms-playwright'),
    ];

    for (const cacheDir of cacheDirs) {
        if (!fs.existsSync(cacheDir)) continue;
        const entries = fs
            .readdirSync(cacheDir)
            .filter((name) => /^chromium-\d+$/.test(name))
            .sort((a, b) => Number(b.split('-')[1]) - Number(a.split('-')[1]));

        for (const entry of entries) {
            const base = path.join(cacheDir, entry);
            const candidates = [
                path.join(base, 'chrome-mac-arm64', 'Google Chrome for Testing.app', 'Contents', 'MacOS', 'Google Chrome for Testing'),
                path.join(base, 'chrome-mac', 'Google Chrome for Testing.app', 'Contents', 'MacOS', 'Google Chrome for Testing'),
                path.join(base, 'chrome-mac-arm64', 'Chromium.app', 'Contents', 'MacOS', 'Chromium'),
                path.join(base, 'chrome-mac', 'Chromium.app', 'Contents', 'MacOS', 'Chromium'),
                path.join(base, 'chrome-linux', 'chrome'),
                path.join(base, 'chrome-linux64', 'chrome'),
            ];
            for (const candidate of candidates) {
                if (fs.existsSync(candidate)) {
                    return candidate;
                }
            }
        }
    }

    const systemCandidates = [
        '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
        '/usr/bin/chromium',
        '/usr/bin/chromium-browser',
        '/usr/bin/google-chrome',
    ];
    for (const candidate of systemCandidates) {
        if (fs.existsSync(candidate)) {
            return candidate;
        }
    }

    throw new Error(
        'No Chromium/Chrome executable found. Install Playwright Chromium (`npx playwright install chromium`) or set RAVIA_CHROMIUM_PATH.',
    );
}

/**
 * Launches Chromium configured with WebGPU enabled (Metal on macOS, Vulkan/SwiftShader fallback on Linux).
 */
export async function launchWebGpuBrowser() {
    const executablePath = resolveChromiumExecutablePath();
    const headed = process.env.RAVIA_WEB_PARITY_HEADED === '1';
    const isMac = process.platform === 'darwin';

    const args = [
        '--enable-unsafe-webgpu',
        '--disable-gpu-sandbox',
        '--no-first-run',
        '--no-default-browser-check',
    ];
    if (isMac) {
        args.push('--use-angle=metal');
    } else {
        args.push('--use-gl=angle', '--use-angle=swiftshader', '--enable-features=Vulkan');
    }

    const browser = await chromium.launch({
        executablePath,
        headless: !headed,
        args,
    });

    return { browser, executablePath };
}

/**
 * Creates an isolated browser context & page with RAF counting instrumentation injected before load.
 */
export async function createParityPage(browser, viewportWidth, viewportHeight) {
    const context = await browser.newContext({
        viewport: { width: viewportWidth, height: viewportHeight },
        deviceScaleFactor: 2,
    });

    await context.addInitScript(() => {
        window.__raviaRafCount = 0;
        const origRaf = window.requestAnimationFrame.bind(window);
        window.requestAnimationFrame = (cb) => {
            window.__raviaRafCount++;
            return origRaf(cb);
        };
    });

    const page = await context.newPage();
    // Standalone Debug WasmAppHost (outside `dotnet watch`) does not expose the hot-reload settings probe;
    // return an empty JSON object for that SDK probe only so genuine app 404s remain strict failures.
    await page.route('**/_framework/dotnet-browser-tools/hot-reload-settings.json', (route) =>
        route.fulfill({ status: 200, contentType: 'application/json', body: '{}' }),
    );
    const consoleErrors = [];
    page.on('console', (msg) => {
        if (msg.type() === 'error') {
            consoleErrors.push(`console.error: ${msg.text()}`);
        }
    });
    page.on('pageerror', (err) => {
        consoleErrors.push(`pageerror: ${err?.message || String(err)}`);
    });

    return { context, page, consoleErrors };
}
