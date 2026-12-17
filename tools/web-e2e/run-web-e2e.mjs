import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createE2ePage, launchWebGpuBrowser } from './lib/browser-launcher.mjs';
import { startDevHostServer } from './lib/devhost-server.mjs';
import {
    assertZeroIdleRafWindow,
    assertZeroSteadyStateGc,
    drainAndAssertIdleRaf,
    inspectPngBuffer,
    waitForParityBoot,
} from './lib/parity-assertions.mjs';
import { startStaticDistServer } from './lib/static-dist-server.mjs';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const repoRoot = path.resolve(__dirname, '../..');

const SHOWCASE_TABS = [
    'Overview',
    'WebGPU Atlas (A5a)',
    'CSS & SPA Links (B6a)',
    'Browser Bridges (D5a)',
    'WebGPU Interactive (A5b)',
    'DOM Parity (B6b)',
    'Controls & Nav (C5a)',
    'RichText & A2UI (C5b)',
    'Media & Maps (D5b)',
];

function parseArgs(argv) {
    let suite = 'all';
    let outDir = path.join(repoRoot, 'artifacts', 'web-e2e');
    let configuration = 'Debug';
    let allowHtmlOnly = false;

    for (let i = 0; i < argv.length; i++) {
        const arg = argv[i];
        if (arg === '--suite' && i + 1 < argv.length) {
            suite = argv[++i].trim().toLowerCase();
        } else if (arg === '--out' && i + 1 < argv.length) {
            outDir = path.resolve(argv[++i]);
        } else if (arg === '--configuration' && i + 1 < argv.length) {
            configuration = argv[++i].trim();
        } else if (arg === '--allow-html-only') {
            allowHtmlOnly = true;
        } else {
            throw new Error(
                `Unknown argument '${arg}'. Usage: run-web-e2e.mjs [--suite all|showcase|packaged] [--out <dir>] [--configuration Debug|Release] [--allow-html-only]`,
            );
        }
    }

    if (!['all', 'showcase', 'packaged'].includes(suite)) {
        throw new Error(`Invalid --suite '${suite}'. Expected all, showcase, or packaged.`);
    }

    return { suite, outDir, configuration, allowHtmlOnly };
}

async function settleFrames(page, delayMs = 80) {
    await page.evaluate(
        () =>
            new Promise((resolve) => {
                requestAnimationFrame(() => requestAnimationFrame(() => resolve()));
            }),
    );
    if (delayMs > 0) {
        await page.waitForTimeout(delayMs);
    }
}

function assertNoPageErrors(label, consoleErrors, failedRequests) {
    if (consoleErrors.length > 0 || failedRequests.length > 0) {
        const parts = [];
        if (consoleErrors.length > 0) {
            parts.push(`Console/page errors in ${label}:\n  ${consoleErrors.join('\n  ')}`);
        }
        if (failedRequests.length > 0) {
            parts.push(`Failed loopback network requests in ${label}:\n  ${failedRequests.join('\n  ')}`);
        }
        throw new Error(parts.join('\n'));
    }
}

function runCommandChecked(cmd, args, cwd, label) {
    const res = spawnSync(cmd, args, {
        cwd,
        encoding: 'utf8',
        env: {
            ...process.env,
            MSBUILDDISABLENODEREUSE: '1',
            DOTNET_CLI_TELEMETRY_OPTOUT: '1',
        },
    });
    if (res.status !== 0) {
        throw new Error(
            `${label} failed (exit ${res.status}):\nSTDOUT:\n${res.stdout || ''}\nSTDERR:\n${res.stderr || ''}`,
        );
    }
    return res.stdout || '';
}

function findRaviaCliDll() {
    const candidates = [
        path.join(repoRoot, 'src', 'Ravia.Cli', 'bin', 'Release', 'net11.0', 'Ravia.Cli.dll'),
        path.join(repoRoot, 'src', 'Ravia.Cli', 'bin', 'Debug', 'net11.0', 'Ravia.Cli.dll'),
    ];
    for (const candidate of candidates) {
        if (fs.existsSync(candidate)) {
            return candidate;
        }
    }
    throw new Error('Could not locate built Ravia.Cli.dll under src/Ravia.Cli/bin/{Release,Debug}/net11.0/.');
}

async function waitForShowcaseBoot(page, allowHtmlOnly) {
    if (!allowHtmlOnly) {
        await waitForParityBoot(page, 35000);
        return true;
    }

    await page.waitForFunction(
        () => Boolean(window.__raviaParity && (window.__raviaParity.ready || window.__raviaParity.error)),
        undefined,
        { timeout: 35000 },
    );
    const info = await page.evaluate(() => ({
        ready: Boolean(window.__raviaParity?.ready),
        error: window.__raviaParity?.error || null,
        gpuReady: Boolean(window.__raviaParity?.isWebGpuReady?.()),
    }));
    if (!info.ready) {
        throw new Error(`Ravia showcase boot failed: ${info.error || 'unknown error'}`);
    }
    return info.gpuReady;
}

async function runShowcaseSuite(browser, outDir, configuration, allowHtmlOnly) {
    console.log(`[web-e2e] [Suite A] Starting Ravia.Web.DevHost (${configuration})...`);
    const server = await startDevHostServer({
        repoRoot,
        projectRelPath: 'samples/Ravia.Samples.M7d.Web.Browser/Ravia.Samples.M7d.Web.Browser.csproj',
        configuration,
    });
    console.log(`[web-e2e] [Suite A] DevHost listening at ${server.url}`);

    let context = null;
    try {
        const e2e = await createE2ePage(browser, 1440, 960);
        context = e2e.context;
        const { page, consoleErrors, failedRequests } = e2e;
        await page.goto(`${server.url}/`, { waitUntil: 'domcontentloaded', timeout: 35000 });
        const gpuReady = await waitForShowcaseBoot(page, allowHtmlOnly);
        await drainAndAssertIdleRaf(page, 350);

        // 1. Verify compile-time tree-shaken CSS injection & initial semantic HTML DOM.
        const cssLength = await page.evaluate(() => {
            const styleEl = document.getElementById('ravia-generated-css');
            return styleEl ? styleEl.textContent.trim().length : 0;
        });
        if (cssLength < 100) {
            throw new Error(`Expected non-empty <style id="ravia-generated-css">, got ${cssLength} chars.`);
        }

        // Capture baseline screenshots + verify WebGPU canvas pixels (non-blank).
        await page.locator('#ravia-html-root').screenshot({ path: path.join(outDir, 'showcase-html.png') });
        let canvasStats = null;
        if (gpuReady) {
            const gpuPng = await page.locator('#ravia-webgpu-canvas').screenshot({
                path: path.join(outDir, 'showcase-webgpu.png'),
            });
            canvasStats = inspectPngBuffer(gpuPng);
            if (canvasStats.uniqueColorBuckets < 3) {
                throw new Error(
                    `WebGPU canvas appears blank (${canvasStats.uniqueColorBuckets} unique color buckets, avgLum=${canvasStats.avgLuminance}).`,
                );
            }
        }

        // 2. Overview interactions: click counter, popover toggle, TextInput ICanDeactivate dirty -> clear.
        const htmlRoot = page.locator('#ravia-html-root');
        const clickBtn = htmlRoot.getByRole('button', { name: /Clicks:\s*0/ });
        await clickBtn.click();
        await settleFrames(page);
        await htmlRoot.getByRole('button', { name: /Clicks:\s*1/ }).waitFor({ timeout: 3000 });

        await htmlRoot.getByRole('button', { name: 'Toggle Popover' }).click();
        await settleFrames(page);
        await htmlRoot.getByText('Anchored popover').waitFor({ timeout: 3000 });
        await htmlRoot.getByRole('button', { name: 'Toggle Popover' }).click();
        await settleFrames(page);

        const overviewInput = htmlRoot.locator('input').first();
        await overviewInput.click();
        await overviewInput.fill('dirty-guard-test');
        await settleFrames(page);
        const dirtyPrevented = await page.evaluate(() => {
            const ev = new Event('beforeunload', { cancelable: true });
            window.dispatchEvent(ev);
            return ev.defaultPrevented;
        });
        if (!dirtyPrevented) {
            throw new Error('Expected ICanDeactivate beforeunload listener to cancel unload while Overview input is dirty.');
        }
        // Clear Overview input so ICanDeactivate detaches before SPA <NavLink> routing test.
        await overviewInput.fill('');
        await settleFrames(page);
        const cleanPrevented = await page.evaluate(() => {
            const ev = new Event('beforeunload', { cancelable: true });
            window.dispatchEvent(ev);
            return ev.defaultPrevented;
        });
        if (cleanPrevented) {
            throw new Error('Expected ICanDeactivate beforeunload listener to detach once Overview input is cleared.');
        }

        // 3. Verify live WebGPU canvas click interaction directly on #ravia-webgpu-canvas.
        let webGpuCanvasClickVerified = false;
        if (gpuReady) {
            const clickTarget = await page.evaluate(() => {
                const htmlBtn = Array.from(document.querySelectorAll('#ravia-html-root button')).find((b) =>
                    /Clicks:\s*\d+/.test(b.textContent || ''),
                );
                if (!htmlBtn) return null;
                const rootRect = document.getElementById('ravia-html-root').getBoundingClientRect();
                const btnRect = htmlBtn.getBoundingClientRect();
                const canvasRect = document.getElementById('ravia-webgpu-canvas').getBoundingClientRect();
                return {
                    x: canvasRect.left + (btnRect.left - rootRect.left) + btnRect.width * 0.5,
                    y: canvasRect.top + (btnRect.top - rootRect.top) + btnRect.height * 0.5,
                };
            });
            if (!clickTarget) {
                throw new Error('Could not locate Overview Clicks button coordinates for WebGPU canvas click.');
            }
            const beforeCanvasPng = await page.locator('#ravia-webgpu-canvas').screenshot();
            await page.mouse.click(clickTarget.x, clickTarget.y);
            await settleFrames(page);
            const afterCanvasPng = await page.locator('#ravia-webgpu-canvas').screenshot();
            if (Buffer.compare(beforeCanvasPng, afterCanvasPng) === 0) {
                // Also verify clicking Tab 1 button directly on the WebGPU canvas changes rendered pixels.
                const tab1Target = await page.evaluate(() => {
                    const htmlBtn = Array.from(document.querySelectorAll('#ravia-html-root button')).find((b) =>
                        (b.textContent || '').includes('WebGPU Atlas (A5a)'),
                    );
                    if (!htmlBtn) return null;
                    const rootRect = document.getElementById('ravia-html-root').getBoundingClientRect();
                    const btnRect = htmlBtn.getBoundingClientRect();
                    const canvasRect = document.getElementById('ravia-webgpu-canvas').getBoundingClientRect();
                    return {
                        x: canvasRect.left + (btnRect.left - rootRect.left) + btnRect.width * 0.5,
                        y: canvasRect.top + (btnRect.top - rootRect.top) + btnRect.height * 0.5,
                    };
                });
                if (!tab1Target) {
                    throw new Error('WebGPU canvas click produced no visual change and Tab 1 target was missing.');
                }
                await page.mouse.click(tab1Target.x, tab1Target.y);
                await settleFrames(page);
                const afterTabCanvasPng = await page.locator('#ravia-webgpu-canvas').screenshot();
                if (Buffer.compare(beforeCanvasPng, afterTabCanvasPng) === 0) {
                    throw new Error('WebGPU canvas pointer clicks produced identical canvas frames.');
                }
                // Click back to Overview tab on WebGPU canvas.
                const tab0Target = await page.evaluate(() => {
                    const htmlBtn = Array.from(document.querySelectorAll('#ravia-html-root button')).find(
                        (b) => (b.textContent || '').trim() === 'Overview',
                    );
                    if (!htmlBtn) return null;
                    const rootRect = document.getElementById('ravia-html-root').getBoundingClientRect();
                    const btnRect = htmlBtn.getBoundingClientRect();
                    const canvasRect = document.getElementById('ravia-webgpu-canvas').getBoundingClientRect();
                    return {
                        x: canvasRect.left + (btnRect.left - rootRect.left) + btnRect.width * 0.5,
                        y: canvasRect.top + (btnRect.top - rootRect.top) + btnRect.height * 0.5,
                    };
                });
                if (tab0Target) {
                    await page.mouse.click(tab0Target.x, tab0Target.y);
                    await settleFrames(page);
                }
            }
            webGpuCanvasClickVerified = true;
        }

        // 4. Step through all 9 tabs (0..8) verifying semantic DOM/ARIA, SPA routing & localStorage bridge.
        const visitedTabs = [];
        for (const tabLabel of SHOWCASE_TABS) {
            const tabBtn = htmlRoot.getByRole('button', { name: tabLabel, exact: true }).first();
            await tabBtn.click();
            await settleFrames(page, 100);
            visitedTabs.push(tabLabel);

            if (tabLabel === 'CSS & SPA Links (B6a)') {
                await htmlRoot.locator('[data-testid="b6a-link-docs"] a, a[data-testid="b6a-link-docs"]').first().click();
                await settleFrames(page);
                const docsPath = await page.evaluate(() => window.location.pathname);
                if (docsPath !== '/docs') {
                    throw new Error(`Expected SPA <NavLink> to push '/docs', observed '${docsPath}'.`);
                }
                await page.goBack();
                await settleFrames(page);
                const backPath = await page.evaluate(() => window.location.pathname);
                if (backPath !== '/') {
                    throw new Error(`Expected history.back() to restore '/', observed '${backPath}'.`);
                }
            } else if (tabLabel === 'Browser Bridges (D5a)') {
                await htmlRoot.getByRole('button', { name: 'Keep Screen On' }).click();
                await settleFrames(page);
                const storedKeys = await page.evaluate(() => {
                    const out = [];
                    for (let i = 0; i < window.localStorage.length; i++) {
                        const k = window.localStorage.key(i);
                        out.push(`${k}=${window.localStorage.getItem(k)}`);
                    }
                    return out;
                });
                if (!storedKeys.some((entry) => entry.includes('last_status') && entry.includes('Wakelock'))) {
                    throw new Error(
                        `Expected Tab 3 Keep Screen On to persist IPreferences in localStorage, observed: ${JSON.stringify(storedKeys)}`,
                    );
                }
            } else if (tabLabel === 'Controls & Nav (C5a)') {
                const ariaCounts = await page.evaluate(() => ({
                    tabs: document.querySelectorAll('#ravia-html-root [role="tab"]').length,
                    switches: document.querySelectorAll('#ravia-html-root [role="switch"]').length,
                    checkboxes: document.querySelectorAll('#ravia-html-root [role="checkbox"]').length,
                    sliders: document.querySelectorAll('#ravia-html-root [role="slider"]').length,
                }));
                if (ariaCounts.tabs === 0 || ariaCounts.switches === 0 || ariaCounts.checkboxes === 0 || ariaCounts.sliders === 0) {
                    throw new Error(`Missing semantic ARIA roles on Controls & Nav tab: ${JSON.stringify(ariaCounts)}`);
                }
            } else if (tabLabel === 'RichText & A2UI (C5b)') {
                const textContent = await htmlRoot.textContent();
                if (!textContent || textContent.trim().length < 20) {
                    throw new Error('RichText & A2UI (C5b) tab rendered empty DOM content.');
                }
            } else if (tabLabel === 'Media & Maps (D5b)') {
                const mediaCount = await page.evaluate(() => document.querySelectorAll('#ravia-html-root video, #ravia-html-root button').length);
                if (mediaCount === 0) {
                    throw new Error('Media & Maps (D5b) tab rendered no controls or media elements.');
                }
            }
        }

        // 5. Return to Overview & verify O(1) Light/Dark theme polarity swap (0 WebGPU relayouts).
        await htmlRoot.getByRole('button', { name: 'Overview', exact: true }).first().click();
        await settleFrames(page, 100);

        let themeSwapVerified = false;
        const canvasBox = gpuReady ? await page.locator('#ravia-webgpu-canvas').boundingBox() : null;
        const paintClip = canvasBox
            ? { x: canvasBox.x, y: canvasBox.y, width: canvasBox.width, height: Math.min(260, canvasBox.height) }
            : null;
        const darkStats = paintClip ? inspectPngBuffer(await page.screenshot({ clip: paintClip })) : null;
        const layoutBefore = await page.evaluate(() => window.__raviaParity.getHostState().webGpuLayoutPassCount);

        await page.locator('#theme-toggle').click();
        await settleFrames(page, 100);

        const lightAttr = await page.evaluate(() => document.documentElement.dataset.raviaTheme);
        if (lightAttr !== 'light') {
            throw new Error(`Expected data-ravia-theme='light' after toggle, observed '${lightAttr}'.`);
        }

        if (gpuReady && paintClip && darkStats) {
            const lightStats = inspectPngBuffer(await page.screenshot({ clip: paintClip }));
            const layoutAfter = await page.evaluate(() => window.__raviaParity.getHostState().webGpuLayoutPassCount);
            if (layoutAfter !== layoutBefore) {
                throw new Error(`O(1) theme swap regression: WebGPU LayoutPassCount changed ${layoutBefore} -> ${layoutAfter}.`);
            }
            if (lightStats.avgLuminance <= darkStats.avgLuminance + 25) {
                throw new Error(
                    `Theme luminance polarity check failed: dark=${darkStats.avgLuminance}, light=${lightStats.avgLuminance}.`,
                );
            }
        }
        themeSwapVerified = true;

        // Toggle back to dark baseline.
        await page.locator('#theme-toggle').click();
        await settleFrames(page, 100);

        // 6. Verify 0 B live Mono WASM steady-state GC + 0 idle RAFs.
        const gc = await assertZeroSteadyStateGc(page);
        await drainAndAssertIdleRaf(page, 350);
        assertNoPageErrors('Suite A (showcase)', consoleErrors, failedRequests);

        console.log(
            `[web-e2e] [Suite A] PASS (tabs=${visitedTabs.length}/9, cssChars=${cssLength}, htmlGC=${gc.htmlBytes}B, gpuGC=${gc.webGpuBytes}B, colors=${canvasStats?.uniqueColorBuckets ?? 0})`,
        );

        return {
            passed: true,
            gpuReady,
            visitedTabsCount: visitedTabs.length,
            cssLength,
            canvasStats,
            webGpuCanvasClickVerified,
            themeSwapVerified,
            gc,
        };
    } finally {
        try {
            if (context) {
                await context.close();
            }
        } finally {
            await server.stop();
        }
    }
}

async function runPackagedSuite(browser, outDir, allowHtmlOnly) {
    const stageDir = fs.realpathSync(fs.mkdtempSync(path.join(os.tmpdir(), 'ravia-web-e2e-')));
    const hiveDir = path.join(stageDir, 'template-hive');
    const appDir = path.join(stageDir, 'WebE2eApp');
    const distDir = path.join(stageDir, 'dist');

    let server = null;
    try {
        const cliDll = findRaviaCliDll();
        console.log('[web-e2e] [Suite B] Scaffolding dotnet new ravia --web --web-renderer both...');
        const templateSrc = path.join(repoRoot, 'templates', 'Ravia.Templates', 'content', 'ravia-app');
        runCommandChecked(
            'dotnet',
            ['new', 'install', templateSrc, '--debug:custom-hive', hiveDir],
            stageDir,
            'dotnet new install ravia-app',
        );
        runCommandChecked(
            'dotnet',
            [
                'new',
                'ravia',
                '-n',
                'WebE2eApp',
                '--web',
                '--web-renderer',
                'both',
                '--ravia-repo',
                repoRoot,
                '-o',
                appDir,
                '--debug:custom-hive',
                hiveDir,
            ],
            stageDir,
            'dotnet new ravia --web',
        );

        const webProj = path.join(appDir, 'WebE2eApp.Web', 'WebE2eApp.Web.csproj');
        console.log('[web-e2e] [Suite B] Running ravia package web --pwa --host-preset all --coop-coep...');
        const pkgStdout = runCommandChecked(
            'dotnet',
            [
                cliDll,
                'package',
                'web',
                '--project',
                webProj,
                '--output',
                distDir,
                '--pwa',
                '--host-preset',
                'all',
                '--coop-coep',
                '--json',
            ],
            appDir,
            'ravia package web',
        );
        const pkgReport = JSON.parse(pkgStdout.trim());
        if (pkgReport.exitCode !== 0 || !pkgReport.pwaEnabled || !pkgReport.coopCoepEnabled) {
            throw new Error(`Unexpected ravia package web report: ${JSON.stringify(pkgReport)}`);
        }

        const requiredFiles = [
            'index.html',
            '_framework/dotnet.js',
            '_content/Ravia.Web/ravia-web.js',
            '_content/Ravia.Web/ravia-web.css',
            '_content/Ravia.WebGpu/ravia-webgpu.js',
            '_content/Ravia.WebGpu/ravia-primitives.wgsl',
            'manifest.webmanifest',
            'sw.js',
            'ravia-web-manifest.json',
            '_headers',
            '_redirects',
            'vercel.json',
            'staticwebapp.config.json',
            'nginx-ravia-web.conf',
        ];
        for (const rel of requiredFiles) {
            if (!fs.existsSync(path.join(distDir, rel))) {
                throw new Error(`Packaged web dist missing required file: ${rel}`);
            }
        }

        let brCount = 0;
        let gzCount = 0;
        const nativeLeaks = [];
        const walk = (dir) => {
            for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
                const full = path.join(dir, entry.name);
                if (entry.isDirectory()) {
                    walk(full);
                } else {
                    if (entry.name.endsWith('.br')) brCount++;
                    if (entry.name.endsWith('.gz')) gzCount++;
                    if (
                        entry.name.startsWith('libravia_native') ||
                        entry.name.endsWith('.dylib') ||
                        entry.name.endsWith('.a') ||
                        entry.name.endsWith('.so')
                    ) {
                        nativeLeaks.push(path.relative(distDir, full));
                    }
                }
            }
        };
        walk(distDir);
        if (brCount === 0 || gzCount === 0) {
            throw new Error(`Expected precompressed sidecars (.br=${brCount}, .gz=${gzCount}).`);
        }
        if (nativeLeaks.length > 0) {
            throw new Error(`Native binaries leaked into packaged web dist: ${nativeLeaks.join(', ')}`);
        }

        server = await startStaticDistServer(distDir);
        console.log(`[web-e2e] [Suite B] Static dist server listening at ${server.url}`);

        const { context, page, consoleErrors, failedRequests } = await createE2ePage(browser, 1360, 860);
        try {
            await page.goto(`${server.url}/`, { waitUntil: 'domcontentloaded', timeout: 35000 });
            await page.waitForFunction(
                () => Boolean(document.documentElement.dataset.raviaRenderer),
                undefined,
                { timeout: 35000 },
            );
            // Wait for PWA service worker precache install (`cache.addAll`) and assert active registration.
            const swReady = await page.evaluate(() =>
                'serviceWorker' in navigator
                    ? Promise.race([
                          navigator.serviceWorker.ready.then((reg) => Boolean(reg && reg.active)),
                          new Promise((resolve) => setTimeout(() => resolve(false), 10000)),
                      ])
                    : false,
            );
            if (!swReady) {
                throw new Error('Expected PWA service worker (sw.js) to become active via navigator.serviceWorker.ready.');
            }
            await settleFrames(page, 120);

            const bootMeta = await page.evaluate(() => ({
                renderer: document.documentElement.dataset.raviaRenderer || '',
                webGpuReady: document.documentElement.dataset.raviaWebgpuReady === '1',
                crossOriginIsolated: Boolean(window.crossOriginIsolated),
                appHtmlLen: (document.getElementById('app')?.innerHTML || '').length,
            }));

            if (!bootMeta.crossOriginIsolated) {
                throw new Error('Expected window.crossOriginIsolated === true from COOP/COEP _headers.');
            }
            if (bootMeta.appHtmlLen < 20) {
                throw new Error(`Expected rendered #app starter UI, observed innerHTML length=${bootMeta.appHtmlLen}.`);
            }
            if (!allowHtmlOnly && (!bootMeta.webGpuReady || bootMeta.renderer !== 'both')) {
                throw new Error(
                    `Expected packaged dual renderer ('both', webGpuReady=true), observed ${JSON.stringify(bootMeta)}.`,
                );
            }

            await page.locator('#ravia-web-shell').screenshot({ path: path.join(outDir, 'packaged-both.png') });

            let canvasStats = null;
            if (bootMeta.webGpuReady) {
                const canvasPng = await page.locator('#ravia-webgpu-canvas').screenshot();
                canvasStats = inspectPngBuffer(canvasPng);
                if (canvasStats.uniqueColorBuckets < 3) {
                    throw new Error(
                        `Packaged #ravia-webgpu-canvas appears blank (${canvasStats.uniqueColorBuckets} color buckets).`,
                    );
                }
            }

            // Exercise interactive starter DOM in #app: open + dismiss New Note sheet, then push Note Inspector.
            const newNoteBtn = page.locator('#app [data-testid="new-note-btn"]').first();
            await newNoteBtn.waitFor({ timeout: 5000 });
            await newNoteBtn.click();
            const newNoteSheet = page.locator('#app [data-testid="new-note-sheet"]').first();
            await newNoteSheet.waitFor({ timeout: 5000 });
            await page.locator('#app [data-testid="sheet-cancel-btn"]').first().click();
            await newNoteSheet.waitFor({ state: 'detached', timeout: 5000 });
            await settleFrames(page, 250);

            const noteRow = page.locator('#app [data-testid="note-row-1"]').first();
            await noteRow.waitFor({ timeout: 5000 });
            await noteRow.click();
            await page.locator('#app [data-testid="inspector-page"]').first().waitFor({ timeout: 5000 });
            // Allow ShellNavHost Cupertino push transition springs to settle before checking 0 idle RAFs.
            await settleFrames(page, 500);

            // Verify 0 idle RAFs before SPA fallback reload.
            await assertZeroIdleRafWindow(page, 350);

            // Verify static-host HTTP 200 SPA index.html fallback + COOP/COEP + clean dual-host boot on /notes/1.
            const reloadResp = await page.goto(`${server.url}/notes/1`, { waitUntil: 'domcontentloaded', timeout: 35000 });
            if (!reloadResp || reloadResp.status() !== 200) {
                throw new Error(`Expected HTTP 200 SPA fallback for /notes/1, got ${reloadResp?.status()}`);
            }
            await page.waitForFunction(
                () => Boolean(document.documentElement.dataset.raviaRenderer),
                undefined,
                { timeout: 35000 },
            );
            await settleFrames(page, 120);

            const reloadMeta = await page.evaluate(() => ({
                pathname: window.location.pathname,
                renderer: document.documentElement.dataset.raviaRenderer || '',
                webGpuReady: document.documentElement.dataset.raviaWebgpuReady === '1',
                crossOriginIsolated: Boolean(window.crossOriginIsolated),
            }));
            if (reloadMeta.pathname !== '/notes/1' || !reloadMeta.crossOriginIsolated) {
                throw new Error(`SPA fallback reload check failed: ${JSON.stringify(reloadMeta)}`);
            }
            if (!allowHtmlOnly && (!reloadMeta.webGpuReady || reloadMeta.renderer !== 'both')) {
                throw new Error(`SPA fallback dual-host remount failed: ${JSON.stringify(reloadMeta)}`);
            }

            await assertZeroIdleRafWindow(page, 350);
            assertNoPageErrors('Suite B (packaged)', consoleErrors, failedRequests);

            console.log(
                `[web-e2e] [Suite B] PASS (assets=${pkgReport.assetCount}, raw=${pkgReport.totalRawBytes}B, br=${pkgReport.totalBrotliBytes}B, crossOriginIsolated=true, colors=${canvasStats?.uniqueColorBuckets ?? 0})`,
            );

            return {
                passed: true,
                bootMeta,
                reloadMeta,
                canvasStats,
                packageStats: {
                    assetCount: pkgReport.assetCount,
                    totalRawBytes: pkgReport.totalRawBytes,
                    totalGzipBytes: pkgReport.totalGzipBytes,
                    totalBrotliBytes: pkgReport.totalBrotliBytes,
                    brSidecars: brCount,
                    gzSidecars: gzCount,
                },
            };
        } finally {
            await context.close();
        }
    } finally {
        try {
            if (server) {
                await server.stop();
            }
        } finally {
            fs.rmSync(stageDir, { recursive: true, force: true });
        }
    }
}

async function main() {
    const { suite, outDir, configuration, allowHtmlOnly } = parseArgs(process.argv.slice(2));
    fs.mkdirSync(outDir, { recursive: true });

    const { browser, executablePath } = await launchWebGpuBrowser();
    console.log(`[web-e2e] Chromium launched: ${executablePath}`);

    const summary = {
        timestamp: new Date().toISOString(),
        suite,
        executablePath,
        allowHtmlOnly,
        results: {},
        passed: true,
    };

    try {
        if (suite === 'all' || suite === 'showcase') {
            try {
                summary.results.showcase = await runShowcaseSuite(browser, outDir, configuration, allowHtmlOnly);
            } catch (err) {
                summary.passed = false;
                summary.results.showcase = { passed: false, error: err?.message || String(err) };
                console.error(`[web-e2e] [Suite A] FAIL:\n${err?.message || err}`);
            }
        }

        if (suite === 'all' || suite === 'packaged') {
            try {
                summary.results.packaged = await runPackagedSuite(browser, outDir, allowHtmlOnly);
            } catch (err) {
                summary.passed = false;
                summary.results.packaged = { passed: false, error: err?.message || String(err) };
                console.error(`[web-e2e] [Suite B] FAIL:\n${err?.message || err}`);
            }
        }
    } finally {
        fs.writeFileSync(path.join(outDir, 'summary.json'), JSON.stringify(summary, null, 2));
        await browser.close();
    }

    if (!summary.passed) {
        console.error(`[web-e2e] FAILED — see ${path.join(outDir, 'summary.json')} and PNG captures in ${outDir}`);
        process.exit(1);
    }

    console.log(`VERIFY_WEB_PASS (suite=${suite}, artifacts in ${outDir})`);
}

main().catch((err) => {
    console.error('[web-e2e] Fatal error:', err);
    process.exit(1);
});
