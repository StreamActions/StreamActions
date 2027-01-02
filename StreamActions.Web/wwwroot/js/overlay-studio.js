/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
 *
 * StreamActions is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Affero General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * StreamActions is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU Affero General Public License for more details.
 *
 * You should have received a copy of the GNU Affero General Public License
 * along with StreamActions.  If not, see <https://www.gnu.org/licenses/>.
 */

const controllers = new Map();
let nextControllerId = 1;

export function roundTo(value, step) {
    return Math.round(value / step) * step;
}

export function clamp(value, min, max) {
    return Math.min(max, Math.max(min, value));
}

export function collectSnapTargets(canvasEl, draggedId, canvasWidth, canvasHeight) {
    const xTargets = [0, canvasWidth / 2, canvasWidth];
    const yTargets = [0, canvasHeight / 2, canvasHeight];
    const children = canvasEl.querySelectorAll("[data-editor-component-id]");
    for (const child of children) {
        const id = child.getAttribute("data-editor-component-id");
        if (!id || id === draggedId) {
            continue;
        }
        const x = Number.parseFloat(child.dataset.x || "0") || 0;
        const y = Number.parseFloat(child.dataset.y || "0") || 0;
        const w = Number.parseFloat(child.dataset.w || "0") || 0;
        const h = Number.parseFloat(child.dataset.h || "0") || 0;
        xTargets.push(x, x + w / 2, x + w);
        yTargets.push(y, y + h / 2, y + h);
    }
    return { xTargets, yTargets };
}

export function findSmartSnap(candidateEdges, targets, threshold) {
    let bestDelta = null;
    let bestTarget = null;
    for (const edge of candidateEdges) {
        for (const target of targets) {
            const delta = target - edge;
            if (Math.abs(delta) <= threshold && (bestDelta === null || Math.abs(delta) < Math.abs(bestDelta))) {
                bestDelta = delta;
                bestTarget = target;
            }
        }
    }
    return { delta: bestDelta ?? 0, guide: bestTarget };
}

function ensureGuideElements(canvasEl) {
    let guideX = canvasEl.querySelector("[data-studio-guide-x]");
    if (!guideX) {
        guideX = document.createElement("div");
        guideX.className = "sa-studio-guide-x";
        guideX.setAttribute("data-studio-guide-x", "true");
        guideX.hidden = true;
        canvasEl.appendChild(guideX);
    }

    let guideY = canvasEl.querySelector("[data-studio-guide-y]");
    if (!guideY) {
        guideY = document.createElement("div");
        guideY.className = "sa-studio-guide-y";
        guideY.setAttribute("data-studio-guide-y", "true");
        guideY.hidden = true;
        canvasEl.appendChild(guideY);
    }

    return { guideX, guideY };
}

export function initCanvas(canvasEl, dotNetRef, options) {
    if (!canvasEl) {
        return null;
    }

    const id = "studio-" + nextControllerId++;
    const state = {
        canvasEl,
        dotNetRef,
        zoom: Number(options?.zoom) || 1,
        panX: Number(options?.panX) || 0,
        panY: Number(options?.panY) || 0,
        snapToGrid: options?.snapToGrid !== false,
        gridSize: Math.max(2, Number(options?.gridSize) || 10),
        canvasWidth: Math.max(1, Number(options?.canvasWidth) || 1920),
        canvasHeight: Math.max(1, Number(options?.canvasHeight) || 1080),
        selectedComponentId: options?.selectedComponentId || null,
        activePointers: new Map(),
        interaction: null,
        pinchState: null,
        rafId: null,
        pendingDraw: null
    };

    const { guideX, guideY } = ensureGuideElements(canvasEl);

    function applyCanvasTransform() {
        canvasEl.style.transform = `translate(${state.panX.toFixed(1)}px, ${state.panY.toFixed(1)}px) scale(${state.zoom.toFixed(4)})`;
    }

    function hideGuides() {
        guideX.hidden = true;
        guideY.hidden = true;
    }

    function showGuides(gx, gy) {
        if (gx !== null && gx !== undefined) {
            guideX.style.left = `${gx}px`;
            guideX.hidden = false;
        } else {
            guideX.hidden = true;
        }

        if (gy !== null && gy !== undefined) {
            guideY.style.top = `${gy}px`;
            guideY.hidden = false;
        } else {
            guideY.hidden = true;
        }
    }

    function flushFrame() {
        state.rafId = null;
        if (!state.pendingDraw) {
            return;
        }
        const draw = state.pendingDraw;
        state.pendingDraw = null;

        if (draw.kind === "component" && draw.el) {
            draw.el.style.left = `${draw.x}px`;
            draw.el.style.top = `${draw.y}px`;
            draw.el.style.width = `${draw.w}px`;
            draw.el.style.height = `${draw.h}px`;
            draw.el.dataset.x = String(draw.x);
            draw.el.dataset.y = String(draw.y);
            draw.el.dataset.w = String(draw.w);
            draw.el.dataset.h = String(draw.h);
            showGuides(draw.guideX, draw.guideY);
        } else if (draw.kind === "transform") {
            applyCanvasTransform();
        }
    }

    function scheduleDraw(draw) {
        state.pendingDraw = draw;
        if (state.rafId === null) {
            state.rafId = window.requestAnimationFrame(flushFrame);
        }
    }

    function onPointerDown(event) {
        state.activePointers.set(event.pointerId, { x: event.clientX, y: event.clientY });

        if (state.activePointers.size === 2) {
            state.interaction = null;
            hideGuides();
            const pts = Array.from(state.activePointers.values());
            const dist = Math.hypot(pts[1].x - pts[0].x, pts[1].y - pts[0].y);
            const midX = (pts[0].x + pts[1].x) / 2;
            const midY = (pts[0].y + pts[1].y) / 2;
            state.pinchState = {
                startDist: Math.max(1, dist),
                startZoom: state.zoom,
                startMidX: midX,
                startMidY: midY,
                startPanX: state.panX,
                startPanY: state.panY
            };
            return;
        }

        if (event.button !== 0 && event.pointerType === "mouse") {
            return;
        }

        const handleEl = event.target.closest("[data-resize-handle]");
        const compEl = event.target.closest("[data-editor-component-id]");
        if (!compEl) {
            return;
        }

        const componentId = compEl.getAttribute("data-editor-component-id");
        state.selectedComponentId = componentId;

        if (compEl.getAttribute("data-locked") === "true") {
            return;
        }

        event.preventDefault();
        try {
            canvasEl.setPointerCapture(event.pointerId);
        } catch {
            // Pointer capture optional in synthetic test environments.
        }

        const startX = Number.parseFloat(compEl.dataset.x || "0") || 0;
        const startY = Number.parseFloat(compEl.dataset.y || "0") || 0;
        const startW = Math.max(16, Number.parseFloat(compEl.dataset.w || "100") || 100);
        const startH = Math.max(16, Number.parseFloat(compEl.dataset.h || "60") || 60);
        const targets = collectSnapTargets(canvasEl, componentId, state.canvasWidth, state.canvasHeight);

        state.interaction = {
            pointerId: event.pointerId,
            componentId,
            el: compEl,
            mode: handleEl ? "resize" : "drag",
            handle: handleEl ? handleEl.getAttribute("data-resize-handle") : null,
            originClientX: event.clientX,
            originClientY: event.clientY,
            startX,
            startY,
            startW,
            startH,
            currentX: startX,
            currentY: startY,
            currentW: startW,
            currentH: startH,
            targets,
            moved: false
        };
    }

    function onPointerMove(event) {
        if (state.activePointers.has(event.pointerId)) {
            state.activePointers.set(event.pointerId, { x: event.clientX, y: event.clientY });
        }

        if (state.activePointers.size === 2 && state.pinchState) {
            const pts = Array.from(state.activePointers.values());
            const dist = Math.hypot(pts[1].x - pts[0].x, pts[1].y - pts[0].y);
            const midX = (pts[0].x + pts[1].x) / 2;
            const midY = (pts[0].y + pts[1].y) / 2;
            state.zoom = clamp(state.pinchState.startZoom * (dist / state.pinchState.startDist), 0.15, 2.5);
            state.panX = state.pinchState.startPanX + (midX - state.pinchState.startMidX);
            state.panY = state.pinchState.startPanY + (midY - state.pinchState.startMidY);
            scheduleDraw({ kind: "transform" });
            return;
        }

        const inter = state.interaction;
        if (!inter || inter.pointerId !== event.pointerId) {
            return;
        }

        const scale = Math.max(0.05, state.zoom);
        const dx = (event.clientX - inter.originClientX) / scale;
        const dy = (event.clientY - inter.originClientY) / scale;
        if (Math.abs(dx) > 0.5 || Math.abs(dy) > 0.5) {
            inter.moved = true;
        }

        let nextX = inter.startX;
        let nextY = inter.startY;
        let nextW = inter.startW;
        let nextH = inter.startH;
        let matchedGuideX = null;
        let matchedGuideY = null;

        if (inter.mode === "drag") {
            nextX = inter.startX + dx;
            nextY = inter.startY + dy;

            if (state.snapToGrid) {
                nextX = roundTo(nextX, state.gridSize);
                nextY = roundTo(nextY, state.gridSize);
            }

            const snapX = findSmartSnap([nextX, nextX + nextW / 2, nextX + nextW], inter.targets.xTargets, 6);
            if (snapX.guide !== null) {
                nextX += snapX.delta;
                matchedGuideX = snapX.guide;
            }

            const snapY = findSmartSnap([nextY, nextY + nextH / 2, nextY + nextH], inter.targets.yTargets, 6);
            if (snapY.guide !== null) {
                nextY += snapY.delta;
                matchedGuideY = snapY.guide;
            }
        } else {
            const h = inter.handle || "se";
            if (h.includes("e")) {
                nextW = Math.max(16, inter.startW + dx);
            }
            if (h.includes("s")) {
                nextH = Math.max(16, inter.startH + dy);
            }
            if (h.includes("w")) {
                const candidateW = Math.max(16, inter.startW - dx);
                nextX = inter.startX + (inter.startW - candidateW);
                nextW = candidateW;
            }
            if (h.includes("n")) {
                const candidateH = Math.max(16, inter.startH - dy);
                nextY = inter.startY + (inter.startH - candidateH);
                nextH = candidateH;
            }

            if (state.snapToGrid) {
                nextW = Math.max(16, roundTo(nextW, state.gridSize));
                nextH = Math.max(16, roundTo(nextH, state.gridSize));
                if (h.includes("w")) {
                    nextX = roundTo(nextX, state.gridSize);
                }
                if (h.includes("n")) {
                    nextY = roundTo(nextY, state.gridSize);
                }
            }
        }

        inter.currentX = Math.round(nextX);
        inter.currentY = Math.round(nextY);
        inter.currentW = Math.round(nextW);
        inter.currentH = Math.round(nextH);

        scheduleDraw({
            kind: "component",
            el: inter.el,
            x: inter.currentX,
            y: inter.currentY,
            w: inter.currentW,
            h: inter.currentH,
            guideX: matchedGuideX,
            guideY: matchedGuideY
        });
    }

    function endPointer(event) {
        state.activePointers.delete(event.pointerId);
        if (state.activePointers.size < 2) {
            state.pinchState = null;
        }

        const inter = state.interaction;
        if (!inter || inter.pointerId !== event.pointerId) {
            return;
        }

        state.interaction = null;
        hideGuides();

        try {
            if (canvasEl.hasPointerCapture(event.pointerId)) {
                canvasEl.releasePointerCapture(event.pointerId);
            }
        } catch {
            // Optional in synthetic environments.
        }

        if (inter.moved && state.dotNetRef) {
            state.dotNetRef.invokeMethodAsync(
                "CommitComponentGeometryAsync",
                inter.componentId,
                inter.currentX,
                inter.currentY,
                inter.currentW,
                inter.currentH
            ).catch(() => { });
        }
    }

    function onKeyDown(event) {
        const tag = event.target?.tagName?.toLowerCase();
        if (tag === "input" || tag === "textarea" || tag === "select") {
            return;
        }

        if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "z") {
            event.preventDefault();
            if (state.dotNetRef) {
                const method = event.shiftKey ? "TriggerRedoAsync" : "TriggerUndoAsync";
                state.dotNetRef.invokeMethodAsync(method).catch(() => { });
            }
            return;
        }

        if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "y") {
            event.preventDefault();
            if (state.dotNetRef) {
                state.dotNetRef.invokeMethodAsync("TriggerRedoAsync").catch(() => { });
            }
            return;
        }

        if (!state.selectedComponentId) {
            return;
        }

        const selectedEl = canvasEl.querySelector(`[data-editor-component-id="${CSS.escape(state.selectedComponentId)}"]`);
        if (!selectedEl || selectedEl.getAttribute("data-locked") === "true") {
            return;
        }

        const step = event.shiftKey ? 10 : 1;
        let dx = 0;
        let dy = 0;
        if (event.key === "ArrowLeft") dx = -step;
        else if (event.key === "ArrowRight") dx = step;
        else if (event.key === "ArrowUp") dy = -step;
        else if (event.key === "ArrowDown") dy = step;
        else return;

        event.preventDefault();
        const x = Math.round((Number.parseFloat(selectedEl.dataset.x || "0") || 0) + dx);
        const y = Math.round((Number.parseFloat(selectedEl.dataset.y || "0") || 0) + dy);
        const w = Math.round(Number.parseFloat(selectedEl.dataset.w || "100") || 100);
        const h = Math.round(Number.parseFloat(selectedEl.dataset.h || "60") || 60);

        selectedEl.style.left = `${x}px`;
        selectedEl.style.top = `${y}px`;
        selectedEl.dataset.x = String(x);
        selectedEl.dataset.y = String(y);

        if (state.dotNetRef) {
            state.dotNetRef.invokeMethodAsync(
                "CommitComponentGeometryAsync",
                state.selectedComponentId,
                x,
                y,
                w,
                h
            ).catch(() => { });
        }
    }

    applyCanvasTransform();
    canvasEl.addEventListener("pointerdown", onPointerDown);
    canvasEl.addEventListener("pointermove", onPointerMove);
    canvasEl.addEventListener("pointerup", endPointer);
    canvasEl.addEventListener("pointercancel", endPointer);
    canvasEl.addEventListener("keydown", onKeyDown);

    controllers.set(id, {
        state,
        applyCanvasTransform,
        dispose() {
            if (state.rafId !== null) {
                window.cancelAnimationFrame(state.rafId);
                state.rafId = null;
            }
            canvasEl.removeEventListener("pointerdown", onPointerDown);
            canvasEl.removeEventListener("pointermove", onPointerMove);
            canvasEl.removeEventListener("pointerup", endPointer);
            canvasEl.removeEventListener("pointercancel", endPointer);
            canvasEl.removeEventListener("keydown", onKeyDown);
        }
    });

    return id;
}

export function updateCanvasOptions(id, options) {
    const controller = controllers.get(id);
    if (!controller) {
        return;
    }
    const s = controller.state;
    if (options?.zoom !== undefined && options?.zoom !== null) {
        s.zoom = clamp(Number(options.zoom) || 1, 0.15, 2.5);
    }
    if (options?.panX !== undefined && options?.panX !== null) {
        s.panX = Number(options.panX) || 0;
    }
    if (options?.panY !== undefined && options?.panY !== null) {
        s.panY = Number(options.panY) || 0;
    }
    if (options?.snapToGrid !== undefined) {
        s.snapToGrid = Boolean(options.snapToGrid);
    }
    if (options?.gridSize !== undefined) {
        s.gridSize = Math.max(2, Number(options.gridSize) || 10);
    }
    if (options?.canvasWidth !== undefined) {
        s.canvasWidth = Math.max(1, Number(options.canvasWidth) || 1920);
    }
    if (options?.canvasHeight !== undefined) {
        s.canvasHeight = Math.max(1, Number(options.canvasHeight) || 1080);
    }
    if (options?.selectedComponentId !== undefined) {
        s.selectedComponentId = options.selectedComponentId;
    }
    controller.applyCanvasTransform();
}

export function disposeCanvas(id) {
    const controller = controllers.get(id);
    if (!controller) {
        return;
    }
    controllers.delete(id);
    controller.dispose();
}

export async function saveOverlayPut(url, payloadJson) {
    const response = await fetch(url, {
        method: "PUT",
        credentials: "same-origin",
        headers: {
            "Content-Type": "application/json"
        },
        body: payloadJson
    });

    return {
        ok: response.ok,
        status: response.status,
        bodyText: await response.text()
    };
}

export async function sendTestAlertPost(url, payloadJson) {
    const response = await fetch(url, {
        method: "POST",
        credentials: "same-origin",
        headers: {
            "Content-Type": "application/json"
        },
        body: payloadJson || "{}"
    });

    return {
        ok: response.ok,
        status: response.status,
        bodyText: await response.text()
    };
}

export async function copyText(text) {
    if (!text) {
        return false;
    }

    if (navigator.clipboard && typeof navigator.clipboard.writeText === "function") {
        try {
            await navigator.clipboard.writeText(text);
            return true;
        } catch {
            // Fall through to execCommand fallback.
        }
    }

    try {
        const textarea = document.createElement("textarea");
        textarea.value = text;
        textarea.setAttribute("readonly", "");
        textarea.style.position = "fixed";
        textarea.style.opacity = "0";
        document.body.appendChild(textarea);
        textarea.select();
        const copied = document.execCommand("copy");
        document.body.removeChild(textarea);
        return Boolean(copied);
    } catch {
        return false;
    }
}

export function downloadJson(filename, jsonText) {
    const blob = new Blob([jsonText || "{}"], { type: "application/json;charset=utf-8" });
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = filename || "overlay.json";
    document.body.appendChild(link);
    link.click();
    document.body.removeChild(link);
    window.setTimeout(() => URL.revokeObjectURL(url), 1000);
}
