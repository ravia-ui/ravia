import { assertLandmarkComparison, compareLandmarks, inspectPngBuffer } from '../lib/parity-assertions.mjs';

/**
 * Clicks the center of a landmark inside #ravia-webgpu-canvas using settled WebGPU LayoutBox coordinates.
 */
async function clickWebGpuLandmark(page, label, { offsetXRatio = 0.5, offsetYRatio = 0.5 } = {}) {
    const target = await page.evaluate(
        ({ targetLabel, rx, ry }) => {
            const snap = window.__raviaParity.getWebGpuSnapshot();
            const box = (snap.boxes || []).find((b) => b.label === targetLabel);
            if (!box) return null;
            const canvas = document.getElementById('ravia-webgpu-canvas');
            const rect = canvas.getBoundingClientRect();
            return {
                x: rect.left + box.x + box.width * rx,
                y: rect.top + box.y + box.height * ry,
            };
        },
        { targetLabel: label, rx: offsetXRatio, ry: offsetYRatio },
    );

    if (!target) {
        throw new Error(`WebGPU landmark '${label}' not found for click.`);
    }
    await page.mouse.click(target.x, target.y);
}

/**
 * Moves pointer to a landmark inside #ravia-webgpu-canvas using settled WebGPU LayoutBox coordinates.
 */
async function hoverWebGpuLandmark(page, label, { offsetXRatio = 0.5, offsetYRatio = 0.5 } = {}) {
    const target = await page.evaluate(
        ({ targetLabel, rx, ry }) => {
            const snap = window.__raviaParity.getWebGpuSnapshot();
            const box = (snap.boxes || []).find((b) => b.label === targetLabel);
            if (!box) return null;
            const canvas = document.getElementById('ravia-webgpu-canvas');
            const rect = canvas.getBoundingClientRect();
            return {
                x: rect.left + box.x + box.width * rx,
                y: rect.top + box.y + box.height * ry,
            };
        },
        { targetLabel: label, rx: offsetXRatio, ry: offsetYRatio },
    );

    if (!target) {
        throw new Error(`WebGPU landmark '${label}' not found for hover.`);
    }
    await page.mouse.move(target.x, target.y);
}

/**
 * Waits 2 animation frames after interaction so both HTML and WebGPU hosts flush demand renders.
 */
async function settleInteraction(page) {
    await page.evaluate(
        () =>
            new Promise((resolve) => {
                requestAnimationFrame(() => requestAnimationFrame(() => resolve()));
            }),
    );
    await page.waitForTimeout(80);
}

/**
 * Canonical 8-group M12p/M13/M15 parity scenario descriptors.
 */
export const PARITY_SCENARIOS = [
    {
        slug: 'layout-flex-grid',
        viewports: [
            { width: 390, height: 680 },
            { width: 600, height: 680 },
            { width: 1024, height: 680 },
            { width: 1280, height: 680 },
        ],
        tolerancePx: 3.0,
        relaxedHeightLabels: ['p:root'],
        async interact(page, viewport) {
            // Only run toggle click interaction at the primary 600px viewport.
            if (viewport.width !== 600) return;

            await page.locator('#ravia-html-root [aria-label="p:grid-toggle"]').click();
            await clickWebGpuLandmark(page, 'p:grid-toggle');
            await settleInteraction(page);

            const st = await page.evaluate(() => window.__raviaParity.getHostState());
            if (st.htmlState !== 'grid=autofit' || st.webGpuState !== 'grid=autofit') {
                throw new Error(
                    `layout-flex-grid toggle state mismatch: html='${st.htmlState}', webGpu='${st.webGpuState}' (expected 'grid=autofit').`,
                );
            }
        },
    },
    {
        slug: 'typography-icons-media',
        viewports: [{ width: 600, height: 640 }],
        tolerancePx: 3.0,
        relaxedHeightLabels: ['p:title-row', 'p:title-wrap', 'p:text-card', 'p:media-row', 'p:image-frame', 'p:svg-badge', 'p:canvas-2d', 'p:action-row'],
        relaxedTextLabels: ['p:canvas-toggle'],
        ignoreLabels: ['p:image-crop'],
        async interact(page) {
            await page.locator('#ravia-html-root [aria-label="p:canvas-toggle"]').click();
            await clickWebGpuLandmark(page, 'p:canvas-toggle');
            await settleInteraction(page);

            const st = await page.evaluate(() => window.__raviaParity.getHostState());
            if (st.htmlState !== 'highlight=on' || st.webGpuState !== 'highlight=on') {
                throw new Error(
                    `typography-icons-media toggle mismatch: html='${st.htmlState}', webGpu='${st.webGpuState}'.`,
                );
            }
        },
    },
    {
        slug: 'clip-effects-theme',
        viewports: [{ width: 600, height: 620 }],
        tolerancePx: 3.0,
        relaxedHeightLabels: ['p:root'],
        async interact(page) {
            const darkPng = await page.locator('#ravia-webgpu-canvas').screenshot();
            const darkStats = inspectPngBuffer(darkPng);
            const layoutBefore = await page.evaluate(() => window.__raviaParity.getHostState().webGpuLayoutPassCount);

            await page.evaluate(() => window.__raviaParity.setThemeDark(false));
            await settleInteraction(page);

            const lightPng = await page.locator('#ravia-webgpu-canvas').screenshot();
            const lightStats = inspectPngBuffer(lightPng);
            const layoutAfter = await page.evaluate(() => window.__raviaParity.getHostState().webGpuLayoutPassCount);

            if (layoutAfter !== layoutBefore) {
                throw new Error(
                    `O(1) theme swap regression: WebGPU LayoutPassCount increased from ${layoutBefore} to ${layoutAfter} (expected 0 relayouts).`,
                );
            }
            if (lightStats.avgLuminance <= darkStats.avgLuminance + 25) {
                throw new Error(
                    `Theme toggle luminance polarity check failed: dark avgLuminance=${darkStats.avgLuminance}, light avgLuminance=${lightStats.avgLuminance}.`,
                );
            }

            // Toggle back to dark so final steady-state capture matches dark baseline.
            await page.evaluate(() => window.__raviaParity.setThemeDark(true));
            await settleInteraction(page);
        },
    },
    {
        slug: 'scroll-virtualize',
        viewports: [{ width: 600, height: 560 }],
        tolerancePx: 3.0,
        relaxedHeightLabels: ['p:root', 'p:scroll-hdr', 'p:scroll-jump', 'p:scroll-v', 'p:scroll-h'],
        async interact(page) {
            await page.locator('#ravia-html-root [aria-label="p:scroll-jump"]').click();
            await clickWebGpuLandmark(page, 'p:scroll-jump');
            await settleInteraction(page);

            // Also verify wheel scrolling works cleanly on both panes without errors.
            const htmlScrollBox = await page.locator('#ravia-html-root [aria-label="p:scroll-v"]').boundingBox();
            if (htmlScrollBox) {
                await page.mouse.move(htmlScrollBox.x + htmlScrollBox.width * 0.5, htmlScrollBox.y + htmlScrollBox.height * 0.5);
                await page.mouse.wheel(0, 120);
            }

            const gpuScrollTarget = await page.evaluate(() => {
                const snap = window.__raviaParity.getWebGpuSnapshot();
                const box = (snap.boxes || []).find((b) => b.label === 'p:scroll-v');
                const canvas = document.getElementById('ravia-webgpu-canvas').getBoundingClientRect();
                return box ? { x: canvas.left + box.x + box.width * 0.5, y: canvas.top + box.y + box.height * 0.5 } : null;
            });
            if (gpuScrollTarget) {
                await page.mouse.move(gpuScrollTarget.x, gpuScrollTarget.y);
                await page.mouse.wheel(0, 120);
            }
            await settleInteraction(page);

            const st = await page.evaluate(() => window.__raviaParity.getHostState());
            if (!st.htmlState.includes('ensureIdx=40') || !st.webGpuState.includes('ensureIdx=40')) {
                throw new Error(
                    `scroll-virtualize state mismatch: html='${st.htmlState}', webGpu='${st.webGpuState}'.`,
                );
            }
        },
    },
    {
        slug: 'nav-input-overlays',
        viewports: [{ width: 600, height: 620 }],
        tolerancePx: 3.5,
        relaxedHeightLabels: ['p:btn-row', 'p:input-line', 'p:input-area', 'p:nav-row'],
        relaxedTextLabels: ['p:btn-click', 'p:popover-anchor', 'p:btn-popover', 'p:tooltip-anchor', 'p:guard-toggle', 'p:link-docs', 'p:link-settings'],
        ignoreLabels: ['p:popover-panel', 'p:tooltip-panel'],
        async interact(page) {
            // 1. Button click parity
            await page.locator('#ravia-html-root [aria-label="p:btn-click"]').click();
            await clickWebGpuLandmark(page, 'p:btn-click');
            await settleInteraction(page);

            // 2. TextInput typing parity (HTML fill + WebGPU canvas click -> hidden IME keyboard.type)
            const htmlInput = page.locator('#ravia-html-root [aria-label="p:input-line"]');
            await htmlInput.click();
            await page.keyboard.type('Ravia');

            await clickWebGpuLandmark(page, 'p:input-line');
            await page.waitForTimeout(40);
            await page.keyboard.type('Ravia');
            await settleInteraction(page);

            // 3. Popover toggle parity (open -> assert open -> close cleanly before link click)
            await page.locator('#ravia-html-root [aria-label="p:btn-popover"]').click();
            await clickWebGpuLandmark(page, 'p:btn-popover');
            await settleInteraction(page);

            const stOpen = await page.evaluate(() => window.__raviaParity.getHostState());
            if (!stOpen.htmlState.includes('popover=open') || !stOpen.webGpuState.includes('popover=open')) {
                throw new Error(
                    `nav-input-overlays popover open mismatch:\n  html:   ${stOpen.htmlState}\n  webGpu: ${stOpen.webGpuState}`,
                );
            }

            await page.locator('#ravia-html-root [aria-label="p:btn-popover"]').click();
            await clickWebGpuLandmark(page, 'p:btn-popover');
            await settleInteraction(page);

            // 4. Hover-gated <Tooltip> parity on both HTML (CSS :hover) and WebGPU (FrameBuilder hover portal)
            await page.locator('#ravia-html-root [aria-label="p:tooltip-anchor"]').hover();
            await page.waitForFunction(
                () => {
                    const tip = document.querySelector('#ravia-html-root [aria-label="p:tooltip-panel"]');
                    if (!tip) return false;
                    const cs = getComputedStyle(tip);
                    return cs.display !== 'none' && cs.visibility !== 'hidden' && parseFloat(cs.opacity) > 0.5;
                },
                undefined,
                { timeout: 1000 },
            );

            await hoverWebGpuLandmark(page, 'p:tooltip-anchor');
            await settleInteraction(page);
            const gpuTipBox = await page.evaluate(() => {
                const snap = window.__raviaParity.getWebGpuSnapshot();
                return (snap.boxes || []).find((b) => b.label === 'p:tooltip-panel') || null;
            });
            if (!gpuTipBox || gpuTipBox.width <= 1 || gpuTipBox.height <= 1) {
                throw new Error(`nav-input-overlays WebGPU hover <Tooltip> did not render on hover: ${JSON.stringify(gpuTipBox)}`);
            }

            // Move pointer off anchor to dismiss hover tooltip cleanly.
            await page.mouse.move(4, 4);
            await settleInteraction(page);

            // 5. SPA NavLink Push (/docs) + ICanDeactivate leave-guard block & unblock (Replace -> /settings)
            await page.locator('#ravia-html-root [aria-label="p:link-docs"] a').click();
            await clickWebGpuLandmark(page, 'p:link-docs');
            await settleInteraction(page);

            const stDocs = await page.evaluate(() => window.__raviaParity.getHostState());
            if (!stDocs.htmlState.includes('route=/docs') || !stDocs.webGpuState.includes('route=/docs')) {
                throw new Error(
                    `nav-input-overlays /docs push mismatch:\n  html:   ${stDocs.htmlState}\n  webGpu: ${stDocs.webGpuState}`,
                );
            }

            // Enable ICanDeactivate guard -> Replace to /settings MUST remain blocked on /docs on both hosts.
            await page.locator('#ravia-html-root [aria-label="p:guard-toggle"]').click();
            await clickWebGpuLandmark(page, 'p:guard-toggle');
            await settleInteraction(page);

            await page.locator('#ravia-html-root [aria-label="p:link-settings"] a').click();
            await clickWebGpuLandmark(page, 'p:link-settings');
            await settleInteraction(page);

            const stBlocked = await page.evaluate(() => window.__raviaParity.getHostState());
            if (
                !stBlocked.htmlState.includes('guard=on') ||
                !stBlocked.htmlState.includes('route=/docs') ||
                !stBlocked.webGpuState.includes('guard=on') ||
                !stBlocked.webGpuState.includes('route=/docs')
            ) {
                throw new Error(
                    `nav-input-overlays ICanDeactivate guard failed to block Replace:\n  html:   ${stBlocked.htmlState}\n  webGpu: ${stBlocked.webGpuState}`,
                );
            }

            // Disable ICanDeactivate guard -> Replace to /settings MUST succeed on both hosts.
            await page.locator('#ravia-html-root [aria-label="p:guard-toggle"]').click();
            await clickWebGpuLandmark(page, 'p:guard-toggle');
            await settleInteraction(page);

            await page.locator('#ravia-html-root [aria-label="p:link-settings"] a').click();
            await clickWebGpuLandmark(page, 'p:link-settings');
            await settleInteraction(page);

            const st = await page.evaluate(() => window.__raviaParity.getHostState());
            if (st.htmlState !== st.webGpuState) {
                throw new Error(
                    `nav-input-overlays state mismatch:\n  html:   ${st.htmlState}\n  webGpu: ${st.webGpuState}`,
                );
            }
            const expectedState = 'clicks=1;popover=closed;guard=off;line=Ravia;area=;route=/settings';
            if (st.htmlState !== expectedState) {
                throw new Error(`nav-input-overlays unexpected final state: '${st.htmlState}' (expected '${expectedState}')`);
            }
        },
    },
    {
        slug: 'controls-rich',
        viewports: [{ width: 600, height: 820 }],
        tolerancePx: 3.5,
        relaxedHeightLabels: ['p:tabs-wrap', 'p:toggles-row', 'p:slider-wrap', 'p:datagrid-wrap', 'p:richtext-wrap', 'p:a2ui-wrap'],
        relaxedTextLabels: ['p:switch-wrap', 'p:checkbox-wrap'],
        async interact(page) {
            // 1. Switch TabBar to tab #1 ("Display") on both HTML and WebGPU.
            await page.locator('#ravia-html-root [role="tab"]').nth(1).click();
            await clickWebGpuLandmark(page, 'p:tabs-wrap', { offsetXRatio: 0.5, offsetYRatio: 0.5 });
            await settleInteraction(page);

            // 2. Toggle Switch on both HTML and WebGPU.
            await page.locator('#ravia-html-root [role="switch"]').click();
            await clickWebGpuLandmark(page, 'p:switch-wrap', { offsetXRatio: 0.25, offsetYRatio: 0.5 });
            await settleInteraction(page);

            // 3. Toggle Checkbox on both HTML and WebGPU.
            await page.locator('#ravia-html-root [role="checkbox"]').click();
            await clickWebGpuLandmark(page, 'p:checkbox-wrap', { offsetXRatio: 0.25, offsetYRatio: 0.5 });
            await settleInteraction(page);

            // 4. Trigger A2UI Ping Agent button on both HTML and WebGPU.
            await page.locator('#ravia-html-root [aria-label="p:a2ui-wrap"] button').first().click();
            await clickWebGpuLandmark(page, 'p:a2ui-wrap', { offsetXRatio: 0.34, offsetYRatio: 0.5 });
            await settleInteraction(page);

            const st = await page.evaluate(() => window.__raviaParity.getHostState());
            if (st.htmlState !== st.webGpuState) {
                throw new Error(
                    `controls-rich interaction state mismatch:\n  html:   ${st.htmlState}\n  webGpu: ${st.webGpuState}`,
                );
            }
            const expectedState = 'tab=1;switch=0;check=1;slider=40;docEdits=0;a2ui=1';
            if (st.htmlState !== expectedState) {
                throw new Error(
                    `controls-rich unexpected post-interaction state: '${st.htmlState}' (expected '${expectedState}').`,
                );
            }
        },
    },
    {
        slug: 'visual-fx-glass-light',
        viewports: [{ width: 600, height: 520 }],
        tolerancePx: 3.5,
        relaxedHeightLabels: ['p:root'],
        relaxedTextLabels: ['p:fx-toggle'],
        async interact(page) {
            await page.locator('#ravia-html-root [aria-label="p:fx-toggle"]').click();
            await clickWebGpuLandmark(page, 'p:fx-toggle');
            await settleInteraction(page);

            const st = await page.evaluate(() => window.__raviaParity.getHostState());
            const expectedState = 'visual-fx-glass-light=boosted:1';
            if (st.htmlState !== expectedState || st.webGpuState !== expectedState) {
                throw new Error(
                    `visual-fx-glass-light toggle mismatch: html='${st.htmlState}', webGpu='${st.webGpuState}' (expected '${expectedState}').`,
                );
            }
        },
    },
    {
        slug: 'm15-authoring-canvas',
        viewports: [{ width: 600, height: 560 }],
        tolerancePx: 3.5,
        relaxedHeightLabels: ['p:root', 'p:stepper-row', 'p:frag-header', 'p:frag-list', 'p:canvas-row'],
        relaxedTextLabels: ['p:stepper-a-up', 'p:stepper-b-up', 'p:frag-swap', 'p:frag-row-101', 'p:frag-row-102'],
        async interact(page) {
            // 1. Click Stepper B '+' (shared local key 2u must increment only Stepper B).
            await page.locator('#ravia-html-root [aria-label="p:stepper-b-up"]').click();
            await clickWebGpuLandmark(page, 'p:stepper-b-up');
            await settleInteraction(page);

            // 2. Capture pre-swap row vertical positions on both hosts, then swap fragment rows ([101, 102] -> [102, 101]).
            const getRowPositions = async () =>
                page.evaluate(() => {
                    const html101 = document
                        .querySelector('#ravia-html-root [aria-label="p:frag-row-101"]')
                        ?.getBoundingClientRect();
                    const html102 = document
                        .querySelector('#ravia-html-root [aria-label="p:frag-row-102"]')
                        ?.getBoundingClientRect();
                    const boxes = window.__raviaParity.getWebGpuSnapshot().boxes || [];
                    const gpu101 = boxes.find((b) => b.label === 'p:frag-row-101');
                    const gpu102 = boxes.find((b) => b.label === 'p:frag-row-102');
                    return {
                        html101Y: html101 ? html101.top : null,
                        html102Y: html102 ? html102.top : null,
                        gpu101Y: gpu101 ? gpu101.y : null,
                        gpu102Y: gpu102 ? gpu102.y : null,
                    };
                });

            const beforeSwap = await getRowPositions();
            if (
                beforeSwap.html101Y === null ||
                beforeSwap.html102Y === null ||
                beforeSwap.gpu101Y === null ||
                beforeSwap.gpu102Y === null ||
                !(beforeSwap.html101Y < beforeSwap.html102Y) ||
                !(beforeSwap.gpu101Y < beforeSwap.gpu102Y)
            ) {
                throw new Error(`m15-authoring-canvas expected row 101 above row 102 before swap: ${JSON.stringify(beforeSwap)}`);
            }

            await page.locator('#ravia-html-root [aria-label="p:frag-swap"]').click();
            await clickWebGpuLandmark(page, 'p:frag-swap');
            await settleInteraction(page);

            const afterSwap = await getRowPositions();
            if (
                afterSwap.html101Y === null ||
                afterSwap.html102Y === null ||
                afterSwap.gpu101Y === null ||
                afterSwap.gpu102Y === null ||
                !(afterSwap.html102Y < afterSwap.html101Y) ||
                !(afterSwap.gpu102Y < afterSwap.gpu101Y)
            ) {
                throw new Error(`m15-authoring-canvas expected row 102 above row 101 after swap: ${JSON.stringify(afterSwap)}`);
            }

            // Re-verify HTML <-> WebGPU landmark geometry & overlap parity after fragment reorder.
            const postSwapCmp = await compareLandmarks(page, {
                defaultTolerancePx: 3.5,
                relaxedHeightLabels: ['p:root', 'p:stepper-row', 'p:frag-header', 'p:frag-list', 'p:canvas-row'],
                relaxedTextLabels: ['p:stepper-a-up', 'p:stepper-b-up', 'p:frag-swap', 'p:frag-row-101', 'p:frag-row-102'],
            });
            assertLandmarkComparison(postSwapCmp, 'm15-authoring-canvas:post-swap');

            // 3. Click item 101's parent-owned button after reorder.
            await page.locator('#ravia-html-root [aria-label="p:frag-row-101"]').click();
            await clickWebGpuLandmark(page, 'p:frag-row-101');
            await settleInteraction(page);

            // 4. Click the interactive CanvasScope surface.
            await page.locator('#ravia-html-root [aria-label="p:m15-canvas-click"]').click();
            await clickWebGpuLandmark(page, 'p:m15-canvas-click');
            await settleInteraction(page);

            const st = await page.evaluate(() => window.__raviaParity.getHostState());
            const expectedState = 'stepperA=0;stepperB=1;order=102,101;i101=1;i102=0;canvas=1';
            if (st.htmlState !== expectedState || st.webGpuState !== expectedState) {
                throw new Error(
                    `m15-authoring-canvas interaction mismatch: html='${st.htmlState}', webGpu='${st.webGpuState}' (expected '${expectedState}').`,
                );
            }
        },
    },
];

export const VALID_SCENARIO_SLUGS = PARITY_SCENARIOS.map((s) => s.slug);
