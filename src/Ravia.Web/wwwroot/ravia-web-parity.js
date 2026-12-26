// Ravia UI Phase-2 DOM Parity Helpers:
// - Full WAI-ARIA keyboard & KeyCode mapping
// - Native Top-Layer <dialog> / popover="auto"|"manual" focus-safe lifecycle & drag-out backdrop guard
// - !supportsCssAnchor position:fixed fallback (skipping hidden tooltips until pointerenter/focusin)
// - HTML5 Drag & Drop delegation into Ravia's zero-GC binary inbound channel

export const KIND_POPOVER = 9;
export const KIND_TOOLTIP = 10;
export const KIND_DIALOG = 20;
export const KIND_BOTTOM_SHEET = 21;

export const FLAG_OVERLAY_OPEN = 0x0080;
export const FLAG_OVERLAY_TOOLTIP = 0x0100;
export const FLAG_OVERLAY_DISMISS_OUTSIDE = 0x2000;
export const FLAG_OVERLAY_MODAL = 0x4000;
export const FLAG_OVERLAY_TRAP_FOCUS = 0x8000;

export const DRAG_START = 0;
export const DRAG_OVER = 1;
export const DRAG_LEAVE = 2;
export const DRAG_DROP = 3;
export const DRAG_END = 4;

export const EV_CLICK = 1 << 0;
export const EV_POINTER_DOWN = 1 << 1;
export const EV_POINTER_MOVE = 1 << 2;
export const EV_POINTER_UP = 1 << 3;
export const EV_POINTER_CANCEL = 1 << 4;
export const EV_FOCUS = 1 << 5;
export const EV_BLUR = 1 << 6;
export const EV_KEY_DOWN = 1 << 7;
export const EV_KEY_UP = 1 << 8;
export const EV_WHEEL = 1 << 9;
export const EV_CONTEXT_MENU = 1 << 10;

const CODE_TO_KEYCODE = {
    KeyT: 1, KeyQ: 2, Escape: 3, Space: 4, Enter: 5, NumpadEnter: 5, Tab: 6,
    ArrowLeft: 7, ArrowRight: 8, ArrowUp: 9, ArrowDown: 10,
    Backspace: 11, Delete: 12, Home: 13, End: 14, PageUp: 15, PageDown: 16,
    KeyA: 17, KeyC: 18, KeyV: 19, KeyX: 20, KeyZ: 21, BrowserBack: 22, F12: 23,
    KeyB: 24, KeyD: 25, KeyE: 26, KeyF: 27, KeyG: 28, KeyH: 29, KeyI: 30,
    KeyJ: 31, KeyK: 32, KeyL: 33, KeyM: 34, KeyN: 35, KeyO: 36, KeyP: 37,
    KeyR: 38, KeyS: 39, KeyU: 40, KeyW: 41, KeyY: 42,
    Digit0: 43, Digit1: 44, Digit2: 45, Digit3: 46, Digit4: 47,
    Digit5: 48, Digit6: 49, Digit7: 50, Digit8: 51, Digit9: 52,
    Numpad0: 43, Numpad1: 44, Numpad2: 45, Numpad3: 46, Numpad4: 47,
    Numpad5: 48, Numpad6: 49, Numpad7: 50, Numpad8: 51, Numpad9: 52,
    F1: 53, F2: 54, F3: 55, F4: 56, F5: 57, F6: 58,
    F7: 59, F8: 60, F9: 61, F10: 62, F11: 63,
    Minus: 64, Equal: 65, BracketLeft: 66, BracketRight: 67,
    Semicolon: 68, Quote: 69, Comma: 70, Period: 71,
    Slash: 72, Backslash: 73, Backquote: 74, CapsLock: 75,
};

const KEY_FALLBACK_TO_KEYCODE = {
    Escape: 3, ' ': 4, Enter: 5, Tab: 6,
    ArrowLeft: 7, ArrowRight: 8, ArrowUp: 9, ArrowDown: 10,
    Backspace: 11, Delete: 12, Home: 13, End: 14, PageUp: 15, PageDown: 16,
};

export function mapDomKeyCode(e) {
    if (e.code && CODE_TO_KEYCODE[e.code] !== undefined) {
        return CODE_TO_KEYCODE[e.code];
    }
    if (e.key && KEY_FALLBACK_TO_KEYCODE[e.key] !== undefined) {
        return KEY_FALLBACK_TO_KEYCODE[e.key];
    }
    if (e.key && e.key.length === 1) {
        const up = e.key.toUpperCase();
        const code = CODE_TO_KEYCODE[`Key${up}`];
        if (code !== undefined) return code;
    }
    return 0;
}

export function extractKeyModifiers(e) {
    let m = 0;
    if (e.shiftKey) m |= 1;
    if (e.ctrlKey) m |= 2;
    if (e.altKey) m |= 4;
    if (e.metaKey) m |= 8;
    return m;
}

export function shouldActivateAriaRoleOnKeyDown(el, e) {
    if (!el || e.repeat || e.defaultPrevented || e.altKey || e.ctrlKey || e.metaKey) {
        return false;
    }
    const tag = el.tagName;
    if (tag === 'BUTTON' || tag === 'A' || tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') {
        return false;
    }
    const role = el.getAttribute('role');
    if (role === 'link') {
        return e.key === 'Enter';
    }
    if (role === 'button' || role === 'switch' || role === 'checkbox' || role === 'radio') {
        if (e.key === ' ' || e.code === 'Space') {
            e.preventDefault();
            return true;
        }
        return e.key === 'Enter';
    }
    return false;
}

export function createTopLayerManager(getIsApplyingPatches, dispatchClose) {
    const supportsCssAnchor = typeof CSS !== 'undefined' &&
        typeof CSS.supports === 'function' &&
        CSS.supports('anchor-name', '--ravia-probe');
    const savedFocusMap = new WeakMap();
    const overlayMeta = new WeakMap();
    const suppressedCloseToggles = new WeakMap();
    const activeFallbackPopovers = new Set();
    const openTrapOverlays = new Set();
    let repositionRaf = false;

    const FOCUSABLE_SELECTOR = 'a[href], button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';

    function suppressNextCloseToggle(el) {
        suppressedCloseToggles.set(el, (suppressedCloseToggles.get(el) || 0) + 1);
    }

    function consumeSuppressedCloseToggle(el) {
        const count = suppressedCloseToggles.get(el) || 0;
        if (count > 0) {
            if (count === 1) suppressedCloseToggles.delete(el);
            else suppressedCloseToggles.set(el, count - 1);
            return true;
        }
        return false;
    }

    function isPopoverOpen(el) {
        try { return !!(el && el.matches && el.matches(':popover-open')); } catch { return false; }
    }

    function restoreSavedFocus(overlayEl) {
        const prev = savedFocusMap.get(overlayEl);
        savedFocusMap.delete(overlayEl);
        if (!prev || !prev.isConnected || typeof prev.focus !== 'function') {
            return;
        }
        const active = document.activeElement;
        if (active === null || active === document.body || overlayEl.contains(active)) {
            try { prev.focus({ preventScroll: true }); } catch {}
        }
    }

    function handleTrapKeyDown(e) {
        if (e.key !== 'Tab' || openTrapOverlays.size === 0) return false;
        let activeTrap = null;
        for (const ov of openTrapOverlays) {
            if (!ov.isConnected) {
                openTrapOverlays.delete(ov);
                continue;
            }
            activeTrap = ov;
        }
        if (!activeTrap) return false;

        const candidates = activeTrap.querySelectorAll(FOCUSABLE_SELECTOR);
        const focusables = [];
        for (let i = 0; i < candidates.length; i++) {
            const c = candidates[i];
            if (c.getAttribute('aria-disabled') === 'true') continue;
            if (c.offsetParent !== null || c === document.activeElement) focusables.push(c);
        }
        if (focusables.length === 0) {
            e.preventDefault();
            return true;
        }
        const first = focusables[0];
        const last = focusables[focusables.length - 1];
        const active = document.activeElement;
        if (e.shiftKey) {
            if (active === first || !activeTrap.contains(active)) {
                e.preventDefault();
                try { last.focus(); } catch {}
                return true;
            }
        } else if (active === last || !activeTrap.contains(active)) {
            e.preventDefault();
            try { first.focus(); } catch {}
            return true;
        }
        return false;
    }

    function attachDialogHandlers(dialogEl) {
        if (dialogEl._raviaDialogWired) return;
        dialogEl._raviaDialogWired = true;
        let pointerDownOutsideDialog = false;

        dialogEl.addEventListener('cancel', (e) => {
            e.preventDefault();
            if (!getIsApplyingPatches()) {
                dispatchClose(dialogEl);
            }
        });

        dialogEl.addEventListener('pointerdown', (e) => {
            if (e.target !== dialogEl) {
                pointerDownOutsideDialog = false;
                return;
            }
            const rect = dialogEl.getBoundingClientRect();
            pointerDownOutsideDialog =
                e.clientX < rect.left || e.clientX > rect.right ||
                e.clientY < rect.top || e.clientY > rect.bottom;
        });

        dialogEl.addEventListener('click', (e) => {
            const wasOutside = pointerDownOutsideDialog;
            pointerDownOutsideDialog = false;
            if (!wasOutside || e.target !== dialogEl || getIsApplyingPatches()) {
                return;
            }
            const meta = overlayMeta.get(dialogEl);
            if (meta && (meta.flags & FLAG_OVERLAY_DISMISS_OUTSIDE) !== 0) {
                dispatchClose(dialogEl);
            }
        });
    }

    function attachPopoverHandlers(popEl) {
        if (popEl._raviaPopoverWired) return;
        popEl._raviaPopoverWired = true;
        popEl.addEventListener('toggle', (e) => {
            if (e.newState === 'open') {
                suppressedCloseToggles.delete(popEl);
                return;
            }
            if (e.newState !== 'closed') return;
            if (consumeSuppressedCloseToggle(popEl) || getIsApplyingPatches() || !popEl.isConnected) {
                return;
            }
            activeFallbackPopovers.delete(popEl);
            openTrapOverlays.delete(popEl);
            restoreSavedFocus(popEl);
            dispatchClose(popEl);
        });
    }

    function parsePlacement(spec) {
        if (!spec) return { placement: 1, offset: 6 };
        const sep = spec.indexOf('|');
        if (sep < 0) return { placement: Number(spec) || 1, offset: 6 };
        return {
            placement: Number(spec.slice(0, sep)) || 1,
            offset: Number(spec.slice(sep + 1)) || 0,
        };
    }

    function positionFallbackElement(el) {
        if (supportsCssAnchor || !el || !el.isConnected) return;
        const anchor = el.parentElement;
        if (!anchor) return;
        const meta = overlayMeta.get(el);
        const { placement, offset } = meta || { placement: 1, offset: 6 };

        el.dataset.raviaAnchorFallback = '1';
        const ar = anchor.getBoundingClientRect();
        const er = el.getBoundingClientRect();
        const vw = window.innerWidth || 1280;
        const vh = window.innerHeight || 720;
        const ew = er.width || el.offsetWidth || 160;
        const eh = er.height || el.offsetHeight || 40;

        let top = ar.bottom + offset;
        let left = ar.left;

        switch (placement) {
            case 2: left = ar.left + (ar.width - ew) * 0.5; break;
            case 3: left = ar.right - ew; break;
            case 4: top = ar.top - eh - offset; left = ar.left; break;
            case 5: top = ar.top - eh - offset; left = ar.left + (ar.width - ew) * 0.5; break;
            case 6: top = ar.top - eh - offset; left = ar.right - ew; break;
            case 7: top = ar.top + (ar.height - eh) * 0.5; left = ar.left - ew - offset; break;
            case 8: top = ar.top + (ar.height - eh) * 0.5; left = ar.right + offset; break;
            default: break;
        }

        // Flip block axis if overflowing viewport.
        if (top + eh > vh - 4 && ar.top - eh - offset >= 4) {
            top = ar.top - eh - offset;
        } else if (top < 4 && ar.bottom + eh + offset <= vh - 4) {
            top = ar.bottom + offset;
        }

        left = Math.max(4, Math.min(left, vw - ew - 4));
        top = Math.max(4, Math.min(top, vh - eh - 4));
        el.style.margin = '0px';
        el.style.top = `${Math.round(top)}px`;
        el.style.left = `${Math.round(left)}px`;
    }

    function wireTooltipAnchorFallback(tooltipEl) {
        if (supportsCssAnchor || !tooltipEl) return;
        const anchor = tooltipEl.parentElement;
        if (!anchor || anchor._raviaTooltipAnchorWired) return;
        anchor._raviaTooltipAnchorWired = true;
        const onShow = () => {
            for (let i = 0; i < anchor.children.length; i++) {
                const child = anchor.children[i];
                if (child.getAttribute && child.getAttribute('role') === 'tooltip') {
                    positionFallbackElement(child);
                }
            }
        };
        anchor.addEventListener('pointerenter', onShow);
        anchor.addEventListener('focusin', onShow);
    }

    function syncOverlay(el, kind, flags, anchorVar, placementSpec) {
        if (!el) return;
        const { placement, offset } = parsePlacement(placementSpec);
        overlayMeta.set(el, { kind, flags, anchorVar, placement, offset });
        const isOpen = (flags & FLAG_OVERLAY_OPEN) !== 0;

        if (kind === KIND_DIALOG || kind === KIND_BOTTOM_SHEET) {
            attachDialogHandlers(el);
            const isModal = (flags & FLAG_OVERLAY_MODAL) !== 0;
            const trapFocus = (flags & FLAG_OVERLAY_TRAP_FOCUS) !== 0;
            if (isOpen) {
                if (!el.open) {
                    if (!savedFocusMap.has(el)) savedFocusMap.set(el, document.activeElement);
                    try {
                        if (isModal && typeof el.showModal === 'function') el.showModal();
                        else if (typeof el.show === 'function') el.show();
                        else el.setAttribute('open', '');
                    } catch {
                        el.setAttribute('open', '');
                    }
                }
                if (trapFocus && !isModal) openTrapOverlays.add(el);
                else openTrapOverlays.delete(el);
            } else {
                openTrapOverlays.delete(el);
                if (el.open) {
                    try { el.close(); } catch { el.removeAttribute('open'); }
                    restoreSavedFocus(el);
                }
            }
            return;
        }

        if (kind === KIND_POPOVER) {
            attachPopoverHandlers(el);
            const nextMode = (flags & FLAG_OVERLAY_DISMISS_OUTSIDE) !== 0 ? 'auto' : 'manual';
            const trapFocus = (flags & FLAG_OVERLAY_TRAP_FOCUS) !== 0;
            if (el.getAttribute('popover') !== nextMode) {
                if (isPopoverOpen(el)) suppressNextCloseToggle(el);
                el.setAttribute('popover', nextMode);
            }
            if (isOpen) {
                if (!isPopoverOpen(el)) {
                    if (!savedFocusMap.has(el)) savedFocusMap.set(el, document.activeElement);
                    if (typeof el.showPopover === 'function') {
                        try {
                            el.showPopover();
                            suppressedCloseToggles.delete(el);
                        } catch {}
                    }
                }
                if (trapFocus) openTrapOverlays.add(el);
                else openTrapOverlays.delete(el);
                if (!supportsCssAnchor) {
                    activeFallbackPopovers.add(el);
                    positionFallbackElement(el);
                }
            } else {
                activeFallbackPopovers.delete(el);
                openTrapOverlays.delete(el);
                if (isPopoverOpen(el) && typeof el.hidePopover === 'function') {
                    suppressNextCloseToggle(el);
                    try {
                        el.hidePopover();
                    } catch {
                        consumeSuppressedCloseToggle(el);
                    }
                }
                restoreSavedFocus(el);
            }
            return;
        }

        if (kind === KIND_TOOLTIP && !supportsCssAnchor) {
            // Skip immediate layout measurement for hidden tooltips; position lazily on hover/focus.
            wireTooltipAnchorFallback(el);
        }
    }

    function cleanupRemovedOverlay(el) {
        if (!el) return;
        activeFallbackPopovers.delete(el);
        openTrapOverlays.delete(el);
        if (el.tagName === 'DIALOG' && el.open) {
            try { el.close(); } catch { el.removeAttribute('open'); }
            restoreSavedFocus(el);
        } else if (el.hasAttribute && el.hasAttribute('popover')) {
            if (isPopoverOpen(el) && typeof el.hidePopover === 'function') {
                suppressNextCloseToggle(el);
                try {
                    el.hidePopover();
                } catch {
                    consumeSuppressedCloseToggle(el);
                }
            }
            restoreSavedFocus(el);
        }
    }

    function scheduleRepositionOpenFallbacks() {
        if (supportsCssAnchor || activeFallbackPopovers.size === 0 || repositionRaf) return;
        repositionRaf = true;
        requestAnimationFrame(() => {
            repositionRaf = false;
            for (const el of activeFallbackPopovers) {
                if (el.isConnected) positionFallbackElement(el);
                else activeFallbackPopovers.delete(el);
            }
        });
    }

    function resetAll() {
        activeFallbackPopovers.clear();
        openTrapOverlays.clear();
        repositionRaf = false;
    }

    return {
        syncOverlay,
        cleanupRemovedOverlay,
        scheduleRepositionOpenFallbacks,
        repositionFallback: positionFallbackElement,
        handleTrapKeyDown,
        resetAll,
    };
}

export function createDragDropController(getRootEl, dispatchDrag) {
    let activeDragEl = null;
    let activeDropEl = null;

    function findMarkedAncestor(target, attrName) {
        const root = getRootEl();
        let cur = target instanceof Element ? target : (target && target.parentElement ? target.parentElement : null);
        while (cur && cur !== root) {
            if (cur.getAttribute && cur.getAttribute(attrName) === '1') {
                return cur;
            }
            cur = cur.parentElement;
        }
        return null;
    }

    function clearDropHighlight() {
        if (activeDropEl) {
            delete activeDropEl.dataset.raviaDropActive;
            activeDropEl = null;
        }
    }

    function onDragStart(e) {
        const src = findMarkedAncestor(e.target, 'data-ravia-draggable');
        if (!src) return;
        activeDragEl = src;
        src.dataset.raviaDragging = '1';
        if (e.dataTransfer) {
            e.dataTransfer.effectAllowed = 'all';
            try { e.dataTransfer.setData('text/plain', src.dataset.raviaKey || 'ravia-drag'); } catch {}
        }
        const rect = src.getBoundingClientRect();
        dispatchDrag(DRAG_START, src, e, rect);
    }

    function onDragOver(e) {
        const tgt = findMarkedAncestor(e.target, 'data-ravia-droptarget');
        if (!tgt) {
            if (activeDropEl) {
                const prev = activeDropEl;
                clearDropHighlight();
                dispatchDrag(DRAG_LEAVE, prev, e, prev.getBoundingClientRect());
            }
            return;
        }
        const rect = tgt.getBoundingClientRect();
        const accepted = dispatchDrag(DRAG_OVER, tgt, e, rect);
        if (accepted) {
            e.preventDefault();
            if (e.dataTransfer) e.dataTransfer.dropEffect = 'move';
            if (activeDropEl !== tgt) {
                clearDropHighlight();
                activeDropEl = tgt;
            }
            tgt.dataset.raviaDropActive = '1';
        } else if (activeDropEl === tgt) {
            clearDropHighlight();
        }
    }

    function onDragLeave(e) {
        const tgt = findMarkedAncestor(e.target, 'data-ravia-droptarget');
        if (!tgt || tgt !== activeDropEl) return;
        if (e.relatedTarget && tgt.contains(e.relatedTarget)) return;
        clearDropHighlight();
        dispatchDrag(DRAG_LEAVE, tgt, e, tgt.getBoundingClientRect());
    }

    function onDrop(e) {
        const tgt = findMarkedAncestor(e.target, 'data-ravia-droptarget');
        if (!tgt) return;
        e.preventDefault();
        clearDropHighlight();
        dispatchDrag(DRAG_DROP, tgt, e, tgt.getBoundingClientRect());
    }

    function onDragEnd(e) {
        clearDropHighlight();
        const src = activeDragEl || findMarkedAncestor(e.target, 'data-ravia-draggable');
        if (activeDragEl) {
            delete activeDragEl.dataset.raviaDragging;
            activeDragEl = null;
        }
        if (src) {
            dispatchDrag(DRAG_END, src, e, src.getBoundingClientRect());
        }
    }

    return {
        onDragStart,
        onDragOver,
        onDragLeave,
        onDrop,
        onDragEnd,
        reset() {
            clearDropHighlight();
            if (activeDragEl) {
                delete activeDragEl.dataset.raviaDragging;
                activeDragEl = null;
            }
        },
    };
}

export function writeViewportPayload(view, tag, w, h, dpr, isTouch, sa) {
    view.setUint8(0, tag);
    view.setUint8(1, isTouch ? 1 : 0);
    view.setUint16(2, 0, true);
    view.setFloat32(4, w, true);
    view.setFloat32(8, h, true);
    view.setFloat32(12, dpr, true);
    view.setFloat32(16, sa.top, true);
    view.setFloat32(20, sa.right, true);
    view.setFloat32(24, sa.bottom, true);
    view.setFloat32(28, sa.left, true);
    view.setFloat32(32, 0, true);
    return 36;
}

export function writeMediaPrefsPayload(view, tag, flags) {
    view.setUint8(0, tag);
    view.setUint8(1, flags);
    view.setUint16(2, 0, true);
    view.setFloat32(4, 1.0, true);
    return 8;
}

export function writeRichEventPayload(view, tag, el, kind, keyCode, modifiers, px, py, sdx, sdy, dx, dy, isRepeat) {
    view.setUint8(0, tag);
    view.setUint8(1, kind & 0xFF);
    view.setUint8(2, modifiers & 0xFF);
    view.setUint8(3, isRepeat ? 1 : 0);
    view.setUint32(4, Number(el.dataset.raviaComp) || 0, true);
    view.setUint32(8, Number(el.dataset.raviaKey) || 0, true);
    view.setUint16(12, Number(el.dataset.raviaSlot) || 0, true);
    view.setUint16(14, keyCode & 0xFFFF, true);
    view.setFloat32(16, px || 0, true);
    view.setFloat32(20, py || 0, true);
    view.setFloat32(24, sdx || 0, true);
    view.setFloat32(28, sdy || 0, true);
    view.setFloat32(32, dx || 0, true);
    view.setFloat32(36, dy || 0, true);
    view.setUint32(40, 0, true);
    return 44;
}

export function writeDragPayload(view, tag, dragKind, el, e, rect, rootRect) {
    const ox = rootRect ? rootRect.left : 0;
    const oy = rootRect ? rootRect.top : 0;
    view.setUint8(0, tag);
    view.setUint8(1, dragKind & 0xFF);
    view.setUint8(2, extractKeyModifiers(e));
    view.setUint8(3, 0);
    view.setUint32(4, Number(el.dataset.raviaComp) || 0, true);
    view.setUint32(8, Number(el.dataset.raviaKey) || 0, true);
    view.setFloat32(12, (e.clientX || 0) - ox, true);
    view.setFloat32(16, (e.clientY || 0) - oy, true);
    view.setFloat32(20, rect ? (rect.left - ox) : 0, true);
    view.setFloat32(24, rect ? (rect.top - oy) : 0, true);
    view.setFloat32(28, rect ? rect.width : 0, true);
    view.setFloat32(32, rect ? rect.height : 0, true);
    view.setUint32(36, 0, true);
    return 40;
}

export function writeScrollSyncPayload(view, tag, el) {
    view.setUint8(0, tag);
    view.setUint8(1, 0);
    view.setUint16(2, 0, true);
    view.setUint32(4, Number(el.dataset.raviaComp) || 0, true);
    view.setUint32(8, Number(el.dataset.raviaKey) || 0, true);
    view.setFloat32(12, el.scrollLeft || 0, true);
    view.setFloat32(16, el.scrollTop || 0, true);
    view.setFloat32(20, el.clientWidth || 0, true);
    view.setFloat32(24, el.clientHeight || 0, true);
    view.setFloat32(28, el.scrollWidth || 0, true);
    view.setFloat32(32, el.scrollHeight || 0, true);
    return 36;
}

export function writeLayoutMeasurePayload(view, tag, el, rootRect) {
    const r = el.getBoundingClientRect();
    const ox = rootRect ? rootRect.left : 0;
    const oy = rootRect ? rootRect.top : 0;
    view.setUint8(0, tag);
    view.setUint8(1, 0);
    view.setUint16(2, 0, true);
    view.setUint32(4, Number(el.dataset.raviaComp) || 0, true);
    view.setUint32(8, Number(el.dataset.raviaKey) || 0, true);
    view.setFloat32(12, r.left - ox, true);
    view.setFloat32(16, r.top - oy, true);
    view.setFloat32(20, r.width, true);
    view.setFloat32(24, r.height, true);
    return 28;
}

export function hasScrollableDescendantForWheel(containerEl, target, dx, dy) {
    let cur = target instanceof Element ? target : (target && target.parentElement ? target.parentElement : null);
    while (cur && cur !== containerEl) {
        if (cur.getAttribute && cur.getAttribute('data-ravia-scroll') === '1') {
            if ((dy > 0 && cur.scrollTop + cur.clientHeight < cur.scrollHeight - 1) ||
                (dy < 0 && cur.scrollTop > 1) ||
                (dx > 0 && cur.scrollLeft + cur.clientWidth < cur.scrollWidth - 1) ||
                (dx < 0 && cur.scrollLeft > 1)) {
                return true;
            }
        }
        cur = cur.parentElement;
    }
    return false;
}

export function findRaviaTarget(rootEl, target, requiredEvBit = 0, allowLegacyUnmasked = true) {
    let cur = target instanceof Element ? target : (target && target.parentElement ? target.parentElement : null);
    while (cur && cur !== rootEl) {
        if (cur.dataset && cur.dataset.raviaSlot && cur.dataset.raviaSlot !== '0') {
            if (requiredEvBit === 0) return cur;
            if (cur.hasAttribute('data-ravia-ev')) {
                const mask = Number(cur.getAttribute('data-ravia-ev')) || 0;
                if ((mask & requiredEvBit) !== 0) return cur;
            } else if (allowLegacyUnmasked) {
                return cur;
            }
        }
        cur = cur.parentElement;
    }
    return null;
}

export function isSafeIconUrl(url) {
    if (!url || typeof url !== 'string') return false;
    const trimmed = url.trim();
    if (!trimmed) return false;
    const lower = trimmed.toLowerCase();
    if (lower.startsWith('javascript:') || lower.startsWith('vbscript:')) return false;
    if (lower.startsWith('data:')) {
        let payload = null;
        if (lower.startsWith('data:image/svg+xml;utf8,')) payload = trimmed.slice('data:image/svg+xml;utf8,'.length);
        else if (lower.startsWith('data:image/svg+xml;base64,')) payload = trimmed.slice('data:image/svg+xml;base64,'.length);
        else if (lower.startsWith('data:image/svg+xml,')) payload = trimmed.slice('data:image/svg+xml,'.length);
        else return false;
        return !!payload && !/[\u0000-\u001f"'\\);]/.test(payload);
    }
    return !/[\u0000-\u001f"'\\);]/.test(trimmed);
}

export function syncIconMaskStyle(el) {
    if (!el || !el.getAttribute) return;
    const iconSrc = el.getAttribute('data-ravia-icon-src');
    const trimmed = typeof iconSrc === 'string' ? iconSrc.trim() : '';
    if (trimmed && isSafeIconUrl(trimmed)) {
        el.style.setProperty('--ravia-icon-url', `url("${trimmed}")`);
        el.classList.add('ravia-icon-mask');
    } else {
        el.style.removeProperty('--ravia-icon-url');
        el.classList.remove('ravia-icon-mask');
    }
}

export function createMapRegistry() {
    const maps = new Map();
    return {
        sync(domId, container, payloadJson) {
            if (!payloadJson) return;
            let spec;
            try { spec = JSON.parse(payloadJson); } catch { return; }

            if (globalThis.maplibregl && typeof globalThis.maplibregl.Map === 'function') {
                let entry = maps.get(domId);
                if (!entry) {
                    const instance = new globalThis.maplibregl.Map({
                        container,
                        style: spec.styleUrl || 'https://tiles.openfreemap.org/styles/liberty',
                        center: [spec.lon || 0, spec.lat || 0],
                        zoom: spec.zoom || 10,
                        bearing: spec.bearing || 0,
                        pitch: spec.pitch || 0,
                    });
                    entry = { instance, markers: [] };
                    maps.set(domId, entry);
                } else {
                    entry.instance.jumpTo({
                        center: [spec.lon || 0, spec.lat || 0],
                        zoom: spec.zoom || 10,
                        bearing: spec.bearing || 0,
                        pitch: spec.pitch || 0,
                    });
                }
                for (const m of entry.markers) m.remove();
                entry.markers = [];
                for (const m of spec.markers || []) {
                    const el = document.createElement('div');
                    el.className = 'ravia-map-marker';
                    el.textContent = m.label || '';
                    const marker = new globalThis.maplibregl.Marker({ element: el }).setLngLat([m.lon, m.lat]).addTo(entry.instance);
                    entry.markers.push(marker);
                }
                return;
            }

            container.dataset.mapSync = payloadJson;
            container.innerHTML = '';
            const hdr = document.createElement('div');
            hdr.className = 'ravia-map-fallback-hud';
            hdr.textContent = `MapLibre (${(spec.lat || 0).toFixed(4)}, ${(spec.lon || 0).toFixed(4)}) z=${(spec.zoom || 10).toFixed(1)}`;
            container.appendChild(hdr);
            for (const m of spec.markers || []) {
                const pin = document.createElement('span');
                pin.className = 'ravia-map-marker';
                pin.textContent = m.label || 'Marker';
                container.appendChild(pin);
            }
        },
        remove(domId) {
            const m = maps.get(domId);
            if (m) {
                if (m.instance && m.instance.remove) m.instance.remove();
                maps.delete(domId);
            }
        },
        disposeAll() {
            for (const entry of maps.values()) {
                if (entry.instance && entry.instance.remove) entry.instance.remove();
            }
            maps.clear();
        },
    };
}

export function tryForwardCustomTextKey(el, e, emitDelegatedEvent) {
    if (!el || !e || e.ctrlKey || e.metaKey || e.altKey || !e.key || e.key.length !== 1) return false;
    const role = el.getAttribute('role') || '';
    const isCustomEditable = role === 'textbox' || !!el.querySelector('[role="textbox"]');
    if (!isCustomEditable) return false;
    if (e.key === ' ') e.preventDefault();
    emitDelegatedEvent(el, 251, e.key);
    return true;
}

export function preserveFocusOnNonFocusableButton(el, mask, e) {
    if (el && el.tagName === 'BUTTON' && (mask & EV_FOCUS) === 0 && e && e.button === 0) {
        e.preventDefault();
    }
}

function setOrDeleteDatasetFlag(el, key, enabled) {
    if (enabled) el.dataset[key] = '1';
    else delete el.dataset[key];
}

export function applyEnvironmentPrefs(rootEl, flags, themeText, systemName) {
    if (!rootEl) return;
    rootEl.dataset.raviaTheme = (flags & 1) !== 0 || themeText === 'dark' ? 'dark' : 'light';
    setOrDeleteDatasetFlag(rootEl, 'raviaReducedMotion', (flags & 2) !== 0);
    setOrDeleteDatasetFlag(rootEl, 'raviaReducedTransparency', (flags & 4) !== 0);
    setOrDeleteDatasetFlag(rootEl, 'raviaHighContrast', (flags & 8) !== 0);
    setOrDeleteDatasetFlag(rootEl, 'raviaInvertColors', (flags & 16) !== 0);
    if ((flags & 32) !== 0 && systemName) {
        rootEl.dataset.raviaSystem = systemName;
    } else {
        delete rootEl.dataset.raviaSystem;
    }
    if ((flags & 64) !== 0) {
        rootEl.setAttribute('dir', (flags & 128) !== 0 ? 'rtl' : 'ltr');
    } else {
        rootEl.removeAttribute('dir');
    }
}
