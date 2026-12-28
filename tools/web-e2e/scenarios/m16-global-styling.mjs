import { assertLandmarkComparison, compareLandmarks, decodePngBuffer } from '../lib/parity-assertions.mjs';
import { clickWebGpuLandmark, settleInteraction } from '../lib/parity-interactions.mjs';

const BUTTON_LABELS = [
    'p:btn-local', 'p:btn-global', 'p:btn-primary', 'p:btn-clear', 'p:btn-unstyled', 'p:btn-scoped',
    'p:acme-local', 'p:acme-global',
];

/** Text size and line height match, but WebGPU text is slightly narrower. The offsets add up along a row of buttons. */
const COMPARE_OPTIONS = { defaultTolerancePx: 1.5, relaxedTextLabels: BUTTON_LABELS, relaxedTextPx: 6 };

/** Compact buttons have a fixed width. Only the unstyled button, and the scoped one after it, depend on text. */
const COMPACT_COMPARE_OPTIONS = { ...COMPARE_OPTIONS, relaxedTextLabels: ['p:btn-unstyled', 'p:btn-scoped'] };

/** Values written in samples/Ravia.Samples.M16.Web/Styles. `horizontal` applies without a local class. */
const SYSTEMS = {
    default: { vertical: 6, horizontal: 12, scoped: '5px 10px', width: null, meter: 140, surface: 12, glass: false },
    glass: { vertical: 10, horizontal: 16, scoped: '7px 14px', width: null, meter: 180, surface: 16, glass: true },
    compact: { vertical: 4, horizontal: 8, scoped: '2px 6px', width: 120, meter: 96, surface: 8, glass: false },
};

/** Collected so that one run reports every difference. Thrown together at the end of `interact`. */
let failures = [];

function check(condition, message) {
    if (!condition) failures.push(message);
}

const hostState = (page) => page.evaluate(() => window.__raviaParity.getHostState());

async function readDom(page) {
    return page.evaluate(() => {
        const root = document.getElementById('ravia-html-root');
        const read = (label) => {
            const el = root.querySelector(`[aria-label="${label}"]`);
            if (!el) throw new Error(`missing landmark ${label}`);
            const cs = getComputedStyle(el);
            return {
                padding: cs.padding,
                top: parseFloat(cs.paddingTop),
                bottom: parseFloat(cs.paddingBottom),
                left: parseFloat(cs.paddingLeft),
                right: parseFloat(cs.paddingRight),
                width: el.getBoundingClientRect().width,
                background: cs.backgroundColor,
                backdrop: cs.backdropFilter || 'none',
                radius: cs.borderTopLeftRadius,
                fontSize: cs.fontSize,
                borderColor: cs.borderTopColor,
                borderWidth: cs.borderTopWidth,
                color: cs.color,
            };
        };
        const labels = [...root.querySelectorAll('[aria-label^="p:"]')].map((el) => el.getAttribute('aria-label'));
        const part = (label, el) => {
            const owner = root.querySelector(`[aria-label="${label}"]`).getBoundingClientRect();
            const rect = el.getBoundingClientRect();
            return {
                background: getComputedStyle(el).backgroundColor,
                x: rect.x - owner.x, y: rect.y - owner.y, width: rect.width, height: rect.height,
            };
        };
        const meterFill = (label) => part(label, root.querySelector(`[aria-label="${label}"]`).firstElementChild);
        // The slider paints its track and fill first and its round thumb last.
        const thumb = part('p:slider', [...root.querySelectorAll('[aria-label="p:slider"] *')].at(-1));
        return {
            system: root.dataset.raviaSystem || root.closest('[data-ravia-system]')?.dataset.raviaSystem || '',
            styles: Object.fromEntries(labels.map((label) => [label, read(label)])),
            meterFills: { 'p:acme-meter': meterFill('p:acme-meter'), 'p:acme-meter-local': meterFill('p:acme-meter-local') },
            thumb,
        };
    });
}

function parseRgb(css) {
    const parts = css.match(/[\d.]+/g)?.map(Number) || [];
    check(parts.length >= 3, `cannot parse color '${css}'`);
    return { rgb: parts.slice(0, 3), alpha: parts[3] ?? 1 };
}

/** Takes one canvas screenshot and returns a function that reads its pixels by landmark. */
async function captureCanvas(page) {
    const png = decodePngBuffer(await page.locator('#ravia-webgpu-canvas').screenshot());
    const { boxes, rect } = await page.evaluate(() => {
        const { width, height } = document.getElementById('ravia-webgpu-canvas').getBoundingClientRect();
        return { boxes: window.__raviaParity.getWebGpuSnapshot().boxes, rect: { width, height } };
    });
    // Offsets are measured from the top left of the landmark; without them the center is used.
    return (label, { offsetX = null, offsetY = null } = {}) => {
        const box = boxes.find((b) => b.label === label);
        if (!box) throw new Error(`missing WebGPU landmark ${label}`);
        const x = Math.floor(((box.x + (offsetX ?? box.width / 2)) / rect.width) * png.width);
        const y = Math.floor(((box.y + (offsetY ?? box.height / 2)) / rect.height) * png.height);
        const at = y * png.stride + x * png.bpp;
        return [...png.pixels.subarray(at, at + 3)];
    };
}

function checkPixel(message, css, canvas, limit) {
    const { rgb } = parseRgb(css);
    const drift = Math.max(...rgb.map((v, i) => Math.abs(v - canvas[i])));
    check(drift <= limit, `${message} differs, html=${rgb} webGpu=${canvas}`);
}

/** Geometry can match while paint differs, so compare real canvas pixels with the computed CSS colors. */
async function assertPaintMatches(page, tag, dom, withBorder) {
    const pixel = await captureCanvas(page);
    checkPixel(`${tag}: brand color`, dom.styles['p:brand'].background, pixel('p:brand'), 6);
    checkPixel(`${tag}: primary button`, dom.styles['p:btn-primary'].background, pixel('p:btn-primary', { offsetX: 10 }), 6); // between inner shadow and text
    const { thumb } = dom;
    checkPixel(`${tag}: slider thumb`, thumb.background, pixel('p:slider', { offsetX: thumb.x + thumb.width / 2, offsetY: thumb.y + thumb.height / 2 }), 6);
    for (const [label, fill] of Object.entries(dom.meterFills)) {
        // Three pixels on each side of the end of the fill, so its color and its width are both checked.
        checkPixel(`${tag}: ${label} fill`, fill.background, pixel(label, { offsetX: fill.width - 3 }), 6);
        checkPixel(`${tag}: ${label} track`, dom.styles[label].background, pixel(label, { offsetX: fill.width + 3 }), 6);
    }
    if (withBorder) checkPixel(`${tag}: .surface border`, dom.styles['p:surface'].borderColor, pixel('p:surface', { offsetY: 0.5 }), 6);
}

async function assertSystem(page, name) {
    const expected = SYSTEMS[name];
    const dom = await readDom(page);
    check(dom.system === name, `expected data-ravia-system='${name}', got '${dom.system}'`);

    for (const prefix of ['btn', 'acme']) {
        const local = dom.styles[`p:${prefix}-local`];
        const global = dom.styles[`p:${prefix}-global`];
        for (const [kind, style, horizontal] of [['local', local, 20], ['global', global, expected.horizontal]]) {
            check(
                style.top === expected.vertical && style.bottom === expected.vertical &&
                    style.left === horizontal && style.right === horizontal,
                `${name}: ${prefix}-${kind} padding is ${style.padding}, expected ${expected.vertical}px ${horizontal}px`,
            );
            if (expected.width !== null) {
                check(Math.abs(style.width - expected.width) < 0.5, `${name}: ${prefix}-${kind} width is ${style.width}`);
            }
        }
        check(
            (local.backdrop !== 'none') === expected.glass && (global.backdrop !== 'none') === expected.glass,
            `${name}: ${prefix} glass is '${global.backdrop}'`,
        );
    }

    for (const label of BUTTON_LABELS) {
        check(dom.styles[label].fontSize === '14px', `${name}: ${label} text is ${dom.styles[label].fontSize}, WebGPU uses 14px`);
    }

    check(dom.styles['p:btn-clear'].backdrop === 'none', `${name}: explicit clear kept glass`);
    check(dom.styles['p:btn-clear'].borderWidth === '0px', `${name}: explicit clear kept a ${dom.styles['p:btn-clear'].borderWidth} border`);
    check(dom.styles['p:btn-unstyled'].backdrop === 'none', `${name}: Unstyled kept glass`);
    check(dom.styles['p:btn-unstyled'].padding === '0px 20px', `${name}: Unstyled padding is ${dom.styles['p:btn-unstyled'].padding}`);
    check(Math.abs(dom.styles['p:btn-unstyled'].width - 120) > 1, `${name}: Unstyled got the system width`);
    check(dom.styles['p:btn-primary'].background === dom.styles['p:brand'].background, `${name}: primary is ${dom.styles['p:btn-primary'].background}`);
    check(dom.styles['p:acme-panel'].padding === `${expected.surface}px`, `${name}: panel padding is ${dom.styles['p:acme-panel'].padding}`);
    check((dom.styles['p:acme-panel'].backdrop !== 'none') === expected.glass, `${name}: panel glass is '${dom.styles['p:acme-panel'].backdrop}'`);
    const thumb = name === 'compact' ? dom.styles['p:btn-global'].color : dom.styles['p:brand'].background;
    check(dom.thumb.background === thumb, `${name}: slider thumb is ${dom.thumb.background}, expected ${thumb}`);
    check(dom.thumb.width > 0 && Math.abs(dom.thumb.width - dom.thumb.height) < 0.5, `${name}: the last slider part is not the round thumb`);
    check(dom.styles['p:btn-scoped'].padding === expected.scoped, `${name}: scoped padding is ${dom.styles['p:btn-scoped'].padding}`);
    check(dom.styles['p:surface'].padding === `${expected.surface}px`, `${name}: .surface padding is ${dom.styles['p:surface'].padding}`);
    check(dom.styles['p:surface'].radius === '14px', `${name}: local rounded-xl was lost (${dom.styles['p:surface'].radius})`);
    check((dom.styles['p:surface'].backdrop !== 'none') === expected.glass, `${name}: .surface glass is '${dom.styles['p:surface'].backdrop}'`);
    check(Math.abs(dom.styles['p:acme-meter'].width - expected.meter) < 0.5, `${name}: meter width is ${dom.styles['p:acme-meter'].width}`);
    check(Math.abs(dom.styles['p:acme-meter-local'].width - 160) < 0.5, `${name}: local meter width is ${dom.styles['p:acme-meter-local'].width}`);
    for (const [label, fill] of Object.entries(dom.meterFills)) {
        check(fill.background === dom.styles['p:brand'].background, `${name}: ${label} fill is ${fill.background}`);
        check(Math.abs(fill.width - dom.styles[label].width * 0.6) < 0.5, `${name}: ${label} fill is ${fill.width} px wide`);
    }

    const blurs = (await hostState(page)).webGpuBackdropBlurCount;
    check(blurs > 0 === expected.glass, `${name}: WebGPU backdrop blur count is ${blurs}`);

    // Same expectations on WebGPU, where layout boxes carry the result of padding and width.
    const comparison = await compareLandmarks(page, name === 'compact' ? COMPACT_COMPARE_OPTIONS : COMPARE_OPTIONS);
    try {
        assertLandmarkComparison(comparison, name);
    } catch (error) {
        check(false, error.message);
    }

    await assertPaintMatches(page, name, dom, name === 'default');
}

async function switchTo(page, name) {
    const accepted = await page.evaluate((system) => window.__raviaParity.setDesignSystem(system), name);
    await settleInteraction(page);
    return accepted;
}

/** Counts real GPU submissions and DOM changes, including replays that never start a component frame. */
async function countWork(page) {
    await page.evaluate(() => {
        const work = { submits: 0, mutations: 0 };
        window.__m16Work = work;
        const submit = GPUQueue.prototype.submit;
        GPUQueue.prototype.submit = function (...args) {
            work.submits += 1;
            return submit.apply(this, args);
        };
        new MutationObserver((records) => { work.mutations += records.length; }).observe(
            document.documentElement,
            { subtree: true, attributes: true, childList: true, characterData: true },
        );
    });
}

const readWork = (page) => page.evaluate(() => ({ ...window.__m16Work }));

async function assertFocusSurvivesSwitches(page, label) {
    const selector = `#ravia-html-root [aria-label="${label}"]`;
    await page.locator(selector).focus();
    await page.evaluate((s) => { window.__raviaFocusProbe = document.querySelector(s); }, selector);
    for (const name of ['glass', 'compact', 'default']) {
        check(await switchTo(page, name), `${name} was rejected`);
        const kept = await page.evaluate((s) => {
            const el = document.querySelector(s);
            return { sameNode: el === window.__raviaFocusProbe, focused: document.activeElement === el };
        }, selector);
        check(kept.sameNode && kept.focused, `${label} after ${name}: ${JSON.stringify(kept)}`);
    }

    // Clicking the canvas moves browser focus there, so the WebGPU host is checked separately.
    await clickWebGpuLandmark(page, label);
    await settleInteraction(page);
    for (const name of ['glass', 'compact', 'default']) {
        await switchTo(page, name);
        const { webGpuFocus } = await hostState(page);
        check(webGpuFocus === label, `WebGPU focus after ${name} is '${webGpuFocus}', expected '${label}'`);
    }
}

/**
 * Reduced transparency and high contrast each replace glass with a fill of the same color on both hosts. HTML fills are
 * fully solid. WebGPU fills have alpha 240 or 255, which LaneAM16WebGpuStylePerformanceTests checks exactly.
 */
async function assertSolidFallbacks(page, scheme) {
    for (const [mode, reducedTransparency, highContrast] of [
        ['reduced transparency', true, false],
        ['high contrast', false, true],
    ]) {
        const tag = `${scheme}, ${mode}`;
        await page.evaluate(([rt, hc]) => window.__raviaParity.setAccessibility(rt, hc), [reducedTransparency, highContrast]);
        await settleInteraction(page);
        const dom = await readDom(page);
        const pixel = await captureCanvas(page);
        for (const label of ['p:btn-global', 'p:acme-global', 'p:surface', 'p:acme-panel']) {
            const style = dom.styles[label];
            check(style.backdrop === 'none', `${tag}: ${label} still has '${style.backdrop}'`);
            check(parseRgb(style.background).alpha === 1, `${tag}: ${label} background is ${style.background}`);
        }
        // A fill that stayed translucent differs by at least 8 here. A 240/255 fill differs by at most 1.
        for (const label of ['p:surface', 'p:acme-panel']) {
            checkPixel(`${tag}: ${label} fill`, dom.styles[label].background, pixel(label), 3);
        }
        const blurs = (await hostState(page)).webGpuBackdropBlurCount;
        check(blurs === 0, `${tag}: WebGPU still draws ${blurs} backdrop blur(s)`);

        await page.evaluate(() => window.__raviaParity.setAccessibility(false, false));
        await settleInteraction(page);
        check((await hostState(page)).webGpuBackdropBlurCount > 0, `${tag}: glass did not return`);
    }
}

async function runSteps(page) {
    // State that every later switch must preserve. Both kinds of button are clicked on both hosts.
    for (const label of ['p:btn-local', 'p:acme-local']) {
        await page.locator(`#ravia-html-root [aria-label="${label}"]`).click();
        await clickWebGpuLandmark(page, label);
        await settleInteraction(page);
    }

    await assertSystem(page, 'default');
    for (const name of ['glass', 'compact']) {
        check(await switchTo(page, name), `${name} was rejected`);
        await assertSystem(page, name);
    }

    await assertFocusSurvivesSwitches(page, 'p:btn-local');
    await assertFocusSurvivesSwitches(page, 'p:acme-local');
    const clicked = await hostState(page);
    check(
        clicked.htmlState === 'clicks=2' && clicked.webGpuState === 'clicks=4',
        `state after switches: html='${clicked.htmlState}', webGpu='${clicked.webGpuState}'`,
    );

    // Scheme switch: same system, no WebGPU layout.
    check(await switchTo(page, 'glass'), 'glass was rejected');
    const darkBrand = (await readDom(page)).styles['p:brand'].background;
    const beforeScheme = await hostState(page);
    await page.evaluate(() => window.__raviaParity.setThemeDark(false));
    await settleInteraction(page);
    const afterScheme = await hostState(page);
    check(
        afterScheme.webGpuLayoutPassCount === beforeScheme.webGpuLayoutPassCount,
        `scheme switch ran ${afterScheme.webGpuLayoutPassCount - beforeScheme.webGpuLayoutPassCount} layout pass(es)`,
    );
    check((await readDom(page)).styles['p:brand'].background !== darkBrand, 'scheme switch did not change the brand color');
    await assertSystem(page, 'glass');

    await assertSolidFallbacks(page, 'light');
    await page.evaluate(() => window.__raviaParity.setThemeDark(true));
    await settleInteraction(page);
    await assertSolidFallbacks(page, 'dark');

    // Unknown and repeated systems change nothing. A real switch first proves that the counters see work.
    await countWork(page);
    check(await switchTo(page, 'compact'), 'compact was rejected');
    check(await switchTo(page, 'glass'), 'glass was rejected');
    const work = await readWork(page);
    const switched = await hostState(page);
    check(work.submits > 0 && work.mutations > 0, `a real switch was not counted: ${JSON.stringify(work)}`);
    check(switched.lastSwitchNeededHtmlFrame && switched.lastSwitchNeededWebGpuFrame, 'a real switch did not ask for frames');
    for (const [name, accepted] of [['missing', false], ['glass', true]]) {
        const before = { ...(await hostState(page)), ...(await readWork(page)) };
        check((await switchTo(page, name)) === accepted, `'${name}' should return ${accepted}`);
        const after = { ...(await hostState(page)), ...(await readWork(page)) };
        check(!after.lastSwitchNeededHtmlFrame && !after.lastSwitchNeededWebGpuFrame, `'${name}' asked for a frame`);
        for (const key of ['htmlFrame', 'webGpuFrame', 'webGpuLayoutPassCount', 'submits', 'mutations', 'webGpuSystem', 'htmlState', 'webGpuState']) {
            check(after[key] === before[key], `'${name}' changed ${key} from ${before[key]} to ${after[key]}`);
        }
        await assertSystem(page, 'glass');
    }
}

export const M16_GLOBAL_STYLING = {
    slug: 'm16-global-styling',
    viewports: [{ width: 600, height: 560 }],
    tolerancePx: COMPARE_OPTIONS.defaultTolerancePx,
    relaxedTextLabels: COMPARE_OPTIONS.relaxedTextLabels,
    relaxedTextPx: COMPARE_OPTIONS.relaxedTextPx,
    async interact(page) {
        failures = [];
        try {
            await runSteps(page);
        } catch (error) {
            failures.push(`stopped early: ${error.message}`);
        }

        if (failures.length > 0) {
            throw new Error(`m16-global-styling: ${failures.length} failed check(s)\n  ${failures.join('\n  ')}`);
        }
    },
};
