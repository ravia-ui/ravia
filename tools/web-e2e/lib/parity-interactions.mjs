/**
 * Clicks the center of a landmark inside #ravia-webgpu-canvas using settled WebGPU LayoutBox coordinates.
 */
export async function clickWebGpuLandmark(page, label, { offsetXRatio = 0.5, offsetYRatio = 0.5 } = {}) {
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
export async function hoverWebGpuLandmark(page, label, { offsetXRatio = 0.5, offsetYRatio = 0.5 } = {}) {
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
export async function settleInteraction(page) {
    await page.evaluate(
        () =>
            new Promise((resolve) => {
                requestAnimationFrame(() => requestAnimationFrame(() => resolve()));
            }),
    );
    await page.waitForTimeout(80);
}
