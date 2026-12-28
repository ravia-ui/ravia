import zlib from 'node:zlib';

/**
 * Waits until the WASM parity bridge is booted and asserts WebGPU initialized cleanly.
 */
export async function waitForParityBoot(page, timeoutMs = 30000) {
    await page.waitForFunction(
        () => Boolean(window.__raviaParity && (window.__raviaParity.ready || window.__raviaParity.error)),
        undefined,
        { timeout: timeoutMs },
    );

    const bootInfo = await page.evaluate(() => ({
        ready: Boolean(window.__raviaParity?.ready),
        error: window.__raviaParity?.error || null,
        gpuReady: Boolean(window.__raviaParity?.isWebGpuReady?.()),
    }));

    if (!bootInfo.ready) {
        throw new Error(`Ravia WASM parity boot failed: ${bootInfo.error || 'unknown error'}`);
    }
    if (!bootInfo.gpuReady) {
        throw new Error(
            'WebGPU adapter unavailable in Chromium (IsWebGpuReady() === false). Refusing to silently skip WebGPU parity.',
        );
    }
}

/**
 * Drains 2 animation frames and verifies 0 idle requestAnimationFrame callbacks fire
 * during quietMs. Works on any Ravia web page (no window.__raviaParity dependency).
 */
export async function assertZeroIdleRafWindow(page, quietMs = 350, getDiagnostics = null) {
    // Drain 2 animation frames so post-mount/post-scroll DOM measurement RAFs finish.
    await page.evaluate(
        () =>
            new Promise((resolve) => {
                requestAnimationFrame(() => requestAnimationFrame(() => resolve()));
            }),
    );

    await page.evaluate(() => {
        window.__raviaRafCount = 0;
    });
    await page.waitForTimeout(quietMs);

    const rafCount = await page.evaluate(() => window.__raviaRafCount || 0);
    if (rafCount > 0) {
        const extra = getDiagnostics ? ` (${await getDiagnostics()})` : '';
        throw new Error(
            `Idle CPU violation: observed ${rafCount} requestAnimationFrame callback(s) during ${quietMs}ms idle window${extra}.`,
        );
    }
}

/**
 * Drains until both hosts report NeedsFrame === false + 2 RAF ticks, then verifies
 * 0 idle requestAnimationFrame callbacks fire over quietMs.
 */
export async function drainAndAssertIdleRaf(page, quietMs = 350) {
    await page.waitForFunction(
        () => {
            const st = window.__raviaParity?.getHostState?.();
            return Boolean(st && !st.htmlNeedsFrame && !st.webGpuNeedsFrame);
        },
        undefined,
        { timeout: 10000 },
    );

    await assertZeroIdleRafWindow(page, quietMs, async () => {
        const state = await page.evaluate(() => window.__raviaParity.getHostState());
        return `htmlNeedsFrame=${state.htmlNeedsFrame}, webGpuNeedsFrame=${state.webGpuNeedsFrame}`;
    });
}

/**
 * Asserts 0 B steady-state GC across 5 explicitly dirtied and rendered frames on both hosts.
 */
export async function assertZeroSteadyStateGc(page) {
    const gc = await page.evaluate(() => window.__raviaParity.measureSteadyStateGc());
    if (gc.htmlFrames !== 5) {
        throw new Error(`Expected 5 rendered HTML steady-state frames, observed ${gc.htmlFrames}.`);
    }
    if (gc.webGpuFrames !== 5) {
        throw new Error(`Expected 5 rendered WebGPU steady-state frames, observed ${gc.webGpuFrames}.`);
    }
    if (gc.htmlBytes !== 0) {
        throw new Error(`HTML host steady-state GC allocation failure: ${gc.htmlBytes} B across 5 frames (expected 0 B).`);
    }
    if (gc.webGpuBytes !== 0) {
        throw new Error(`WebGPU host steady-state GC allocation failure: ${gc.webGpuBytes} B across 5 frames (expected 0 B).`);
    }
    return gc;
}

/**
 * Compares all unique `p:*` landmarks between #ravia-html-root DOM rects and WebGPU LayoutBoxes.
 */
export async function compareLandmarks(
    page,
    { defaultTolerancePx = 3.0, relaxedHeightLabels = [], relaxedTextLabels = [], relaxedTextPx = null, ignoreLabels = [] } = {},
) {
    const relaxedSet = new Set(relaxedHeightLabels);
    const relaxedTextSet = new Set(relaxedTextLabels);
    const ignoreSet = new Set(ignoreLabels);

    const data = await page.evaluate(() => {
        const root = document.getElementById('ravia-html-root');
        const rootRect = root.getBoundingClientRect();
        const parentIds = new Map();
        let nextParentId = 1;
        const getParentId = (el) => {
            if (!el) return 0;
            let id = parentIds.get(el);
            if (!id) {
                id = nextParentId++;
                parentIds.set(el, id);
            }
            return id;
        };

        const isFlowOverlapCandidate = (el, rect) => {
            if (rect.width <= 1 || rect.height <= 1) return false;
            if (el.hasAttribute('popover') || el.getAttribute('role') === 'tooltip') return false;
            const cs = getComputedStyle(el);
            if (cs.display === 'none' || cs.display === 'contents' || cs.visibility === 'hidden') return false;
            if (cs.position === 'absolute' || cs.position === 'fixed') return false;
            if (cs.transform && cs.transform !== 'none') return false;
            if (
                parseFloat(cs.marginTop) < -0.5 ||
                parseFloat(cs.marginRight) < -0.5 ||
                parseFloat(cs.marginBottom) < -0.5 ||
                parseFloat(cs.marginLeft) < -0.5
            ) {
                return false;
            }
            return true;
        };

        const domNodes = Array.from(root.querySelectorAll('[aria-label^="p:"]'));
        const htmlBoxes = domNodes.map((el) => {
            const r = el.getBoundingClientRect();
            return {
                label: el.getAttribute('aria-label') || '',
                x: r.left - rootRect.left,
                y: r.top - rootRect.top,
                width: r.width,
                height: r.height,
                parentGroupId: getParentId(el.parentElement),
                parentLabel: el.parentElement?.getAttribute('aria-label') || el.parentElement?.tagName.toLowerCase() || 'root',
                isFlow: isFlowOverlapCandidate(el, r),
            };
        });

        // Detect flow-sibling overlaps across all direct child groups under #ravia-html-root.
        const htmlSiblingOverlaps = [];
        const containers = [root, ...Array.from(root.querySelectorAll('*'))];
        for (const container of containers) {
            const csParent = getComputedStyle(container);
            if (csParent.display === 'none' || csParent.display === 'contents' || csParent.visibility === 'hidden') {
                continue;
            }
            const flowChildren = [];
            for (const child of Array.from(container.children)) {
                const r = child.getBoundingClientRect();
                if (!isFlowOverlapCandidate(child, r)) continue;
                flowChildren.push({
                    tag: child.getAttribute('aria-label') || child.tagName.toLowerCase(),
                    left: r.left - rootRect.left,
                    top: r.top - rootRect.top,
                    right: r.right - rootRect.left,
                    bottom: r.bottom - rootRect.top,
                });
            }
            for (let i = 0; i < flowChildren.length; i++) {
                const a = flowChildren[i];
                for (let j = i + 1; j < flowChildren.length; j++) {
                    const b = flowChildren[j];
                    const ovX = Math.min(a.right, b.right) - Math.max(a.left, b.left);
                    const ovY = Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top);
                    if (ovX > 1.5 && ovY > 1.5) {
                        htmlSiblingOverlaps.push({
                            host: 'html',
                            parent: container.getAttribute('aria-label') || container.tagName.toLowerCase(),
                            first: a.tag,
                            second: b.tag,
                            overlapX: Math.round(ovX * 100) / 100,
                            overlapY: Math.round(ovY * 100) / 100,
                        });
                    }
                }
            }
        }

        const gpuSnap = window.__raviaParity.getWebGpuSnapshot();
        const gpuBoxes = (gpuSnap.boxes || []).filter((b) => typeof b.label === 'string' && b.label.startsWith('p:'));
        return { htmlBoxes, gpuBoxes, gpuSnap, htmlSiblingOverlaps };
    });

    const htmlMap = new Map();
    const duplicates = [];
    for (const box of data.htmlBoxes) {
        if (ignoreSet.has(box.label)) continue;
        if (htmlMap.has(box.label)) {
            duplicates.push(`HTML duplicate landmark '${box.label}'`);
        } else {
            htmlMap.set(box.label, box);
        }
    }

    const gpuMap = new Map();
    for (const box of data.gpuBoxes) {
        if (ignoreSet.has(box.label)) continue;
        if (gpuMap.has(box.label)) {
            duplicates.push(`WebGPU duplicate landmark '${box.label}'`);
        } else {
            gpuMap.set(box.label, box);
        }
    }

    if (duplicates.length > 0) {
        throw new Error(`Duplicate parity landmarks detected: ${duplicates.join('; ')}`);
    }

    const missing = [];
    for (const label of htmlMap.keys()) {
        if (!gpuMap.has(label)) missing.push(`Missing in WebGPU: ${label}`);
    }
    for (const label of gpuMap.keys()) {
        if (!htmlMap.has(label)) missing.push(`Missing in HTML: ${label}`);
    }
    if (missing.length > 0) {
        throw new Error(`Landmark presence mismatch:\n  ${missing.join('\n  ')}`);
    }

    const diffs = [];
    let maxStructuralDrift = 0;
    for (const [label, hb] of htmlMap.entries()) {
        const gb = gpuMap.get(label);
        const dx = Math.abs(hb.x - gb.x);
        const dy = Math.abs(hb.y - gb.y);
        const dw = Math.abs(hb.width - gb.width);
        const dh = Math.abs(hb.height - gb.height);

        const isRelaxedH = relaxedSet.has(label);
        const isRelaxedText = relaxedTextSet.has(label);
        const maxPosDim = isRelaxedH || isRelaxedText ? Math.max(dx, dw) : Math.max(dx, dy, dw, dh);
        if (!isRelaxedH && !isRelaxedText && maxPosDim > maxStructuralDrift) {
            maxStructuralDrift = maxPosDim;
        }

        // With relaxedTextPx, text may differ only horizontally and only by that much.
        const isTallText = isRelaxedText && relaxedTextPx === null;
        const xLimit = isRelaxedText ? relaxedTextPx ?? 16.0 : defaultTolerancePx;
        const wLimit = isRelaxedText ? relaxedTextPx ?? 16.0 : defaultTolerancePx;
        const heightLimit = isRelaxedH || isTallText ? 36.0 : defaultTolerancePx;
        const yLimit = isRelaxedH || isTallText ? 36.0 : defaultTolerancePx;
        if (dx > xLimit || dw > wLimit || dy > yLimit || dh > heightLimit) {
            diffs.push({
                label,
                html: roundBox(hb),
                webGpu: roundBox(gb),
                dx: round2(dx),
                dy: round2(dy),
                dw: round2(dw),
                dh: round2(dh),
            });
        }
    }

    // Detect shared-parent flow-sibling overlaps among matched WebGPU parity landmarks.
    const gpuFlowGroups = new Map();
    for (const [label, hb] of htmlMap.entries()) {
        if (!hb.isFlow || !hb.parentGroupId) continue;
        const gb = gpuMap.get(label);
        if (!gb || gb.width <= 1 || gb.height <= 1) continue;
        let group = gpuFlowGroups.get(hb.parentGroupId);
        if (!group) {
            group = [];
            gpuFlowGroups.set(hb.parentGroupId, group);
        }
        group.push({
            label,
            parentLabel: hb.parentLabel || 'root',
            x: gb.x,
            y: gb.y,
            right: gb.x + gb.width,
            bottom: gb.y + gb.height,
        });
    }

    const overlaps = [...(data.htmlSiblingOverlaps || [])];
    for (const group of gpuFlowGroups.values()) {
        for (let i = 0; i < group.length; i++) {
            const a = group[i];
            for (let j = i + 1; j < group.length; j++) {
                const b = group[j];
                const ovX = Math.min(a.right, b.right) - Math.max(a.x, b.x);
                const ovY = Math.min(a.bottom, b.bottom) - Math.max(a.y, b.y);
                if (ovX > 1.5 && ovY > 1.5) {
                    overlaps.push({
                        host: 'webgpu',
                        parent: a.parentLabel,
                        first: a.label,
                        second: b.label,
                        overlapX: round2(ovX),
                        overlapY: round2(ovY),
                    });
                }
            }
        }
    }

    return {
        landmarkCount: htmlMap.size,
        maxStructuralDrift: round2(maxStructuralDrift),
        diffs,
        overlaps,
        htmlMap,
        gpuMap,
        gpuSnap: data.gpuSnap,
    };
}

/**
 * Throws if a `compareLandmarks()` result reports any geometry drift or flow-sibling overlaps.
 */
export function assertLandmarkComparison(cmp, runTag) {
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
}

/**
 * Decodes a PNG Buffer (8-bit RGB/RGBA, non-interlaced) using Node built-in zlib.
 */
export function decodePngBuffer(pngBuffer) {
    if (pngBuffer.length < 33 || pngBuffer.readUInt32BE(0) !== 0x89504e47) {
        throw new Error('Invalid PNG buffer captured from browser.');
    }

    let width = 0;
    let height = 0;
    let colorType = 6;
    const idatChunks = [];
    let offset = 8;

    while (offset + 8 <= pngBuffer.length) {
        const len = pngBuffer.readUInt32BE(offset);
        const type = pngBuffer.toString('ascii', offset + 4, offset + 8);
        const dataStart = offset + 8;
        if (type === 'IHDR') {
            width = pngBuffer.readUInt32BE(dataStart);
            height = pngBuffer.readUInt32BE(dataStart + 4);
            colorType = pngBuffer[dataStart + 9];
        } else if (type === 'IDAT') {
            idatChunks.push(pngBuffer.subarray(dataStart, dataStart + len));
        } else if (type === 'IEND') {
            break;
        }
        offset = dataStart + len + 4;
    }

    const bpp = colorType === 2 ? 3 : 4;
    const stride = width * bpp;
    const raw = zlib.inflateSync(Buffer.concat(idatChunks));
    const recon = Buffer.alloc(height * stride);

    for (let y = 0; y < height; y++) {
        const filter = raw[y * (stride + 1)];
        const rowSrc = y * (stride + 1) + 1;
        const rowDst = y * stride;
        for (let x = 0; x < stride; x++) {
            const val = raw[rowSrc + x];
            const a = x >= bpp ? recon[rowDst + x - bpp] : 0;
            const b = y > 0 ? recon[rowDst - stride + x] : 0;
            const c = x >= bpp && y > 0 ? recon[rowDst - stride + x - bpp] : 0;
            let out;
            if (filter === 0) out = val;
            else if (filter === 1) out = (val + a) & 0xff;
            else if (filter === 2) out = (val + b) & 0xff;
            else if (filter === 3) out = (val + ((a + b) >> 1)) & 0xff;
            else out = (val + paeth(a, b, c)) & 0xff;
            recon[rowDst + x] = out;
        }
    }

    return { width, height, bpp, stride, pixels: recon };
}

/**
 * Computes average luminance and non-blank unique color count of a PNG Buffer.
 */
export function inspectPngBuffer(pngBuffer) {
    const { width, height, bpp, stride, pixels: recon } = decodePngBuffer(pngBuffer);
    let lumSum = 0;
    let samples = 0;
    const colorBuckets = new Set();
    const stepY = Math.max(1, Math.floor(height / 80));
    const stepX = Math.max(1, Math.floor(width / 80));

    for (let y = 0; y < height; y += stepY) {
        const row = y * stride;
        for (let x = 0; x < width; x += stepX) {
            const p = row + x * bpp;
            const r = recon[p];
            const g = recon[p + 1];
            const b = recon[p + 2];
            lumSum += 0.2126 * r + 0.7152 * g + 0.0722 * b;
            samples++;
            colorBuckets.add(((r >> 4) << 8) | ((g >> 4) << 4) | (b >> 4));
        }
    }

    return {
        width,
        height,
        avgLuminance: samples > 0 ? round2(lumSum / samples) : 0,
        uniqueColorBuckets: colorBuckets.size,
    };
}

function paeth(a, b, c) {
    const p = a + b - c;
    const pa = Math.abs(p - a);
    const pb = Math.abs(p - b);
    const pc = Math.abs(p - c);
    if (pa <= pb && pa <= pc) return a;
    if (pb <= pc) return b;
    return c;
}

function round2(n) {
    return Math.round(n * 100) / 100;
}

function roundBox(b) {
    return { x: round2(b.x), y: round2(b.y), width: round2(b.width), height: round2(b.height) };
}
