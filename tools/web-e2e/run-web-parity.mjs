import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createParityPage, launchWebGpuBrowser } from './lib/browser-launcher.mjs';
import { startDevHostServer } from './lib/devhost-server.mjs';
import {
    assertZeroSteadyStateGc,
    compareLandmarks,
    drainAndAssertIdleRaf,
    inspectPngBuffer,
    waitForParityBoot,
} from './lib/parity-assertions.mjs';
import { PARITY_SCENARIOS, VALID_SCENARIO_SLUGS } from './scenarios/parity-scenarios.mjs';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const repoRoot = path.resolve(__dirname, '../..');

function parseArgs(argv) {
    let scenario = '';
    let outDir = path.join(repoRoot, 'artifacts', 'web-parity');
    let configuration = 'Debug';

    for (let i = 0; i < argv.length; i++) {
        const arg = argv[i];
        if (arg === '--scenario' && i + 1 < argv.length) {
            scenario = argv[++i].trim();
        } else if (arg === '--out' && i + 1 < argv.length) {
            outDir = path.resolve(argv[++i]);
        } else if (arg === '--configuration' && i + 1 < argv.length) {
            configuration = argv[++i].trim();
        } else {
            throw new Error(`Unknown argument '${arg}'. Usage: run-web-parity.mjs [--scenario <name>] [--out <dir>]`);
        }
    }

    return { scenario, outDir, configuration };
}

async function main() {
    const { scenario, outDir, configuration } = parseArgs(process.argv.slice(2));

    let selected = PARITY_SCENARIOS;
    if (scenario) {
        const match = PARITY_SCENARIOS.find((s) => s.slug.toLowerCase() === scenario.toLowerCase());
        if (!match) {
            console.error(
                `error: unknown parity scenario '${scenario}'. Valid scenarios: ${VALID_SCENARIO_SLUGS.join(', ')}`,
            );
            process.exit(2);
        }
        selected = [match];
    }

    fs.mkdirSync(outDir, { recursive: true });

    console.log(`[web-parity] Starting Ravia.Web.DevHost (${configuration})...`);
    const server = await startDevHostServer({
        repoRoot,
        projectRelPath: 'samples/Ravia.Samples.M7d.Web.Browser/Ravia.Samples.M7d.Web.Browser.csproj',
        configuration,
    });
    console.log(`[web-parity] DevHost listening at ${server.url}`);

    const { browser, executablePath } = await launchWebGpuBrowser();
    console.log(`[web-parity] Chromium launched: ${executablePath}`);

    const summary = {
        timestamp: new Date().toISOString(),
        serverUrl: server.url,
        executablePath,
        scenarios: [],
        passed: true,
    };

    try {
        for (const spec of selected) {
            for (const vp of spec.viewports) {
                const runTag = spec.viewports.length > 1 ? `${spec.slug}@${vp.width}px` : spec.slug;
                const scenarioOutDir = path.join(outDir, runTag);
                fs.mkdirSync(scenarioOutDir, { recursive: true });

                const browserWinW = vp.width >= 900 ? Math.max(vp.width + 96, 1360) : Math.max(vp.width * 2 + 96, 1340);
                const browserWinH = Math.max(vp.height + 220, 900);
                const { context, page, consoleErrors } = await createParityPage(browser, browserWinW, browserWinH);

                const result = {
                    slug: spec.slug,
                    runTag,
                    viewport: vp,
                    passed: false,
                    errors: [],
                    landmarks: null,
                    gc: null,
                    canvasStats: null,
                };

                try {
                    const url = `${server.url}/?parity=${encodeURIComponent(spec.slug)}&width=${vp.width}&height=${vp.height}&theme=dark`;
                    await page.goto(url, { waitUntil: 'domcontentloaded', timeout: 30000 });
                    await waitForParityBoot(page);
                    await drainAndAssertIdleRaf(page, 350);

                    // Capture initial baseline screenshots + verify WebGPU canvas is non-blank.
                    const sideBySidePath = path.join(scenarioOutDir, 'side-by-side.png');
                    const htmlPath = path.join(scenarioOutDir, 'html.png');
                    const webGpuPath = path.join(scenarioOutDir, 'webgpu.png');

                    const htmlPng = await page.locator('#ravia-html-root').screenshot({ path: htmlPath });
                    const gpuPng = await page.locator('#ravia-webgpu-canvas').screenshot({ path: webGpuPath });
                    await page.locator('main').screenshot({ path: sideBySidePath });

                    const canvasStats = inspectPngBuffer(gpuPng);
                    result.canvasStats = canvasStats;
                    if (canvasStats.uniqueColorBuckets < 3) {
                        throw new Error(
                            `WebGPU canvas appears blank/solid (${canvasStats.uniqueColorBuckets} unique color bucket(s), avgLum=${canvasStats.avgLuminance}).`,
                        );
                    }
                    void htmlPng;

                    // Geometry landmark parity check.
                    const cmp = await compareLandmarks(page, {
                        defaultTolerancePx: spec.tolerancePx,
                        relaxedHeightLabels: spec.relaxedHeightLabels,
                        relaxedTextLabels: spec.relaxedTextLabels,
                        ignoreLabels: spec.ignoreLabels,
                    });
                    result.landmarks = {
                        count: cmp.landmarkCount,
                        maxStructuralDriftPx: cmp.maxStructuralDrift,
                        diffCount: cmp.diffs.length,
                        overlapCount: cmp.overlaps.length,
                        diffs: cmp.diffs,
                        overlaps: cmp.overlaps,
                    };
                    if (cmp.diffs.length > 0) {
                        const formatted = cmp.diffs
                            .slice(0, 8)
                            .map(
                                (d) =>
                                    `  ${d.label}: html=(${d.html.x},${d.html.y},${d.html.width}x${d.html.height}) vs gpu=(${d.webGpu.x},${d.webGpu.y},${d.webGpu.width}x${d.webGpu.height}) [dx=${d.dx},dy=${d.dy},dw=${d.dw},dh=${d.dh}]`,
                            )
                            .join('\n');
                        throw new Error(`Landmark geometry drift in '${runTag}':\n${formatted}`);
                    }
                    if (cmp.overlaps.length > 0) {
                        const formatted = cmp.overlaps
                            .slice(0, 8)
                            .map(
                                (o) =>
                                    `  [${o.host}] parent=${o.parent}: '${o.first}' overlaps '${o.second}' by ${o.overlapX}x${o.overlapY}px`,
                            )
                            .join('\n');
                        throw new Error(`Flow-sibling overlap detected in '${runTag}':\n${formatted}`);
                    }

                    // Scripted scenario interactions on both HTML and WebGPU.
                    if (spec.interact) {
                        await spec.interact(page, vp);
                        await drainAndAssertIdleRaf(page, 350);
                        await page.locator('main').screenshot({
                            path: path.join(scenarioOutDir, 'side-by-side-after.png'),
                        });
                    }

                    // Zero steady-state GC across 5 explicitly dirtied frames on both hosts.
                    result.gc = await assertZeroSteadyStateGc(page);

                    // Zero console/page errors.
                    if (consoleErrors.length > 0) {
                        throw new Error(`Console/page errors in '${runTag}':\n  ${consoleErrors.join('\n  ')}`);
                    }

                    result.passed = true;
                    console.log(
                        `[web-parity] PASS ${runTag} (landmarks=${cmp.landmarkCount}, maxDrift=${cmp.maxStructuralDrift}px, htmlGC=${result.gc.htmlBytes}B, gpuGC=${result.gc.webGpuBytes}B, colors=${canvasStats.uniqueColorBuckets})`,
                    );
                } catch (err) {
                    result.passed = false;
                    result.errors.push(err?.message || String(err));
                    summary.passed = false;
                    console.error(`[web-parity] FAIL ${runTag}:\n${err?.message || err}`);
                } finally {
                    summary.scenarios.push(result);
                    await context.close();
                }
            }
        }
    } finally {
        fs.writeFileSync(path.join(outDir, 'summary.json'), JSON.stringify(summary, null, 2));
        await browser.close();
        await server.stop();
    }

    if (!summary.passed) {
        console.error(`[web-parity] FAILED — see ${path.join(outDir, 'summary.json')} and PNG captures in ${outDir}`);
        process.exit(1);
    }

    console.log(`WEB_PARITY_PASS (${summary.scenarios.length} scenario run(s), artifacts in ${outDir})`);
}

main().catch((err) => {
    console.error('[web-parity] Fatal error:', err);
    process.exit(1);
});
