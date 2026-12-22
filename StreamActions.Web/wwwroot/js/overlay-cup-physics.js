/*
 * This file is part of StreamActions.
 * Copyright © 2019-2026 StreamActions Team (streamactions.github.io)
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

(function (globalScope) {
    "use strict";

    const PRESETS = {
        glass: {
            topWidthRatio: 0.76,
            bottomWidthRatio: 0.54,
            topYRatio: 0.24,
            bottomYRatio: 0.91
        },
        cup: {
            topWidthRatio: 0.80,
            bottomWidthRatio: 0.62,
            topYRatio: 0.24,
            bottomYRatio: 0.91
        },
        pint: {
            topWidthRatio: 0.82,
            bottomWidthRatio: 0.58,
            topYRatio: 0.22,
            bottomYRatio: 0.91
        },
        jar: {
            topWidthRatio: 0.64,
            bottomWidthRatio: 0.78,
            topYRatio: 0.25,
            bottomYRatio: 0.91
        }
    };

    const imageCache = new Map();

    function getCachedImage(url, onLoad) {
        if (!url) {
            return null;
        }
        let entry = imageCache.get(url);
        if (!entry) {
            const img = new Image();
            entry = { img: img, loaded: false, failed: false };
            img.onload = function () {
                entry.loaded = true;
                if (typeof onLoad === "function") {
                    onLoad();
                }
            };
            img.onerror = function () {
                entry.failed = true;
            };
            img.src = url;
            imageCache.set(url, entry);
        }
        return entry;
    }

    function normalizePresetName(name) {
        const key = String(name || "pint").trim().toLowerCase();
        return Object.prototype.hasOwnProperty.call(PRESETS, key) ? key : "pint";
    }

    function normalizeOverflowBehavior(behavior) {
        if (behavior === 1 || String(behavior).toLowerCase() === "autodrainoldest") {
            return "AutoDrainOldest";
        }
        return "SpillOver";
    }

    function resolveTokenImageUrl(token, overlayId) {
        if (token && token.mediaAssetId && overlayId) {
            return "/overlay/" + encodeURIComponent(overlayId) + "/media/" + encodeURIComponent(token.mediaAssetId);
        }
        return (token && token.resolvedImageUrl) || "";
    }

    function createCup(hostElement, initialOptions) {
        const opts = Object.assign({
            overlayId: "",
            cupSlug: "default",
            containerPreset: "pint",
            maxActiveBodies: 150,
            overflowBehavior: "SpillOver",
            backgroundAssetId: null,
            foregroundAssetId: null,
            enableSleeping: true
        }, initialOptions || {});

        hostElement.innerHTML = "";
        hostElement.classList.add("sa-bits-cup-host");
        hostElement.setAttribute("data-cup-slug", opts.cupSlug);
        hostElement.setAttribute("data-container-preset", normalizePresetName(opts.containerPreset));
        hostElement.setAttribute("data-enable-sleeping", opts.enableSleeping ? "true" : "false");

        const bgImg = document.createElement("img");
        bgImg.className = "sa-bits-cup-bg";
        bgImg.alt = "";
        bgImg.hidden = true;
        hostElement.appendChild(bgImg);

        const canvas = document.createElement("canvas");
        canvas.className = "sa-bits-cup-canvas";
        hostElement.appendChild(canvas);

        const fgImg = document.createElement("img");
        fgImg.className = "sa-bits-cup-fg";
        fgImg.alt = "";
        fgImg.hidden = true;
        hostElement.appendChild(fgImg);

        const ctx = canvas.getContext("2d");
        const bodies = [];
        let rafId = null;
        let destroyed = false;
        let width = Math.max(120, hostElement.clientWidth || 360);
        let height = Math.max(140, hostElement.clientHeight || 420);

        function syncCanvasDimensions() {
            width = Math.max(120, hostElement.clientWidth || 360);
            height = Math.max(140, hostElement.clientHeight || 420);
            if (canvas.width !== width || canvas.height !== height) {
                canvas.width = width;
                canvas.height = height;
            }
        }

        function updateMediaLayers() {
            if (opts.backgroundAssetId && opts.overlayId) {
                bgImg.src = "/overlay/" + encodeURIComponent(opts.overlayId) + "/media/" + encodeURIComponent(opts.backgroundAssetId);
                bgImg.hidden = false;
            } else {
                bgImg.hidden = true;
                bgImg.removeAttribute("src");
            }

            if (opts.foregroundAssetId && opts.overlayId) {
                fgImg.src = "/overlay/" + encodeURIComponent(opts.overlayId) + "/media/" + encodeURIComponent(opts.foregroundAssetId);
                fgImg.hidden = false;
            } else {
                fgImg.hidden = true;
                fgImg.removeAttribute("src");
            }
        }

        function getGeometry() {
            const preset = PRESETS[normalizePresetName(opts.containerPreset)];
            const cx = width * 0.5;
            const topHalf = (width * preset.topWidthRatio) * 0.5;
            const bottomHalf = (width * preset.bottomWidthRatio) * 0.5;
            const topY = height * preset.topYRatio;
            const bottomY = height * preset.bottomYRatio;

            return {
                cx: cx,
                topY: topY,
                bottomY: bottomY,
                topLeftX: cx - topHalf,
                topRightX: cx + topHalf,
                bottomLeftX: cx - bottomHalf,
                bottomRightX: cx + bottomHalf
            };
        }

        function interpolateWallX(y, topX, bottomX, topY, bottomY) {
            const span = Math.max(1, bottomY - topY);
            const t = Math.min(1.15, Math.max(-0.2, (y - topY) / span));
            return topX + (bottomX - topX) * t;
        }

        function wakeAll() {
            for (let i = 0; i < bodies.length; i++) {
                bodies[i].sleeping = false;
                bodies[i].sleepFrames = 0;
            }
        }

        function constrainToWallSegment(body, x1, y1, x2, y2, inwardSign) {
            const dx = x2 - x1;
            const dy = y2 - y1;
            const lenSq = dx * dx + dy * dy;
            if (lenSq <= 0.0001) {
                return;
            }

            const t = Math.max(0, Math.min(1, ((body.x - x1) * dx + (body.y - y1) * dy) / lenSq));
            const closestX = x1 + dx * t;
            const closestY = y1 + dy * t;
            const distX = body.x - closestX;
            const distY = body.y - closestY;
            const distSq = distX * distX + distY * distY;

            if (distSq < body.r * body.r && distSq > 0.00001) {
                const dist = Math.sqrt(distSq);
                let nx = distX / dist;
                let ny = distY / dist;
                // Keep normal pointing inward if body penetrated slightly.
                if (inwardSign !== 0 && nx * inwardSign < 0 && body.y > y1 + 4) {
                    nx = -nx;
                    ny = -ny;
                }
                const overlap = body.r - dist;
                body.x += nx * overlap;
                body.y += ny * overlap;

                const vn = body.vx * nx + body.vy * ny;
                if (vn < 0) {
                    const restitution = 0.34;
                    body.vx -= (1 + restitution) * vn * nx;
                    body.vy -= (1 + restitution) * vn * ny;
                    body.vx *= 0.94;
                    body.omega += (body.vx * 0.002);
                }
            }
        }

        function stepPhysics() {
            const geom = getGeometry();
            const gravity = 0.42;
            const damping = 0.992;
            const sleepVelSq = 0.09;
            const sleepSpin = 0.005;
            const behavior = normalizeOverflowBehavior(opts.overflowBehavior);

            for (let i = 0; i < bodies.length; i++) {
                const b = bodies[i];
                if (b.sleeping) {
                    continue;
                }

                b.vy += gravity;
                b.vx *= damping;
                b.vy *= damping;
                b.omega *= 0.96;

                b.x += b.vx;
                b.y += b.vy;
                b.angle += b.omega;
            }

            // Two solver iterations for stable stacking.
            for (let iter = 0; iter < 2; iter++) {
                for (let i = 0; i < bodies.length; i++) {
                    const a = bodies[i];
                    for (let j = i + 1; j < bodies.length; j++) {
                        const b = bodies[j];
                        if (a.sleeping && b.sleeping) {
                            continue;
                        }

                        const dx = b.x - a.x;
                        const dy = b.y - a.y;
                        const minDist = a.r + b.r;
                        const distSq = dx * dx + dy * dy;
                        if (distSq >= minDist * minDist) {
                            continue;
                        }

                        const dist = distSq > 0.0001 ? Math.sqrt(distSq) : 0.01;
                        const nx = dx / dist;
                        const ny = dy / dist;
                        const overlap = (minDist - dist) * 0.5;

                        const aMov = a.sleeping ? 0.25 : 1;
                        const bMov = b.sleeping ? 0.25 : 1;
                        const totalMov = aMov + bMov;

                        a.x -= nx * overlap * (aMov / totalMov) * 2;
                        a.y -= ny * overlap * (aMov / totalMov) * 2;
                        b.x += nx * overlap * (bMov / totalMov) * 2;
                        b.y += ny * overlap * (bMov / totalMov) * 2;

                        const rvx = b.vx - a.vx;
                        const rvy = b.vy - a.vy;
                        const velAlongNormal = rvx * nx + rvy * ny;

                        if (velAlongNormal < 0) {
                            if (Math.abs(velAlongNormal) > 0.45) {
                                a.sleeping = false;
                                a.sleepFrames = 0;
                                b.sleeping = false;
                                b.sleepFrames = 0;
                            }

                            const impulse = -(1 + 0.32) * velAlongNormal * 0.5;
                            a.vx -= impulse * nx;
                            a.vy -= impulse * ny;
                            b.vx += impulse * nx;
                            b.vy += impulse * ny;

                            const tx = -ny;
                            const ty = nx;
                            const tangentialVel = rvx * tx + rvy * ty;
                            a.omega -= tangentialVel * 0.0025;
                            b.omega += tangentialVel * 0.0025;
                        }
                    }

                    if (!a.sleeping) {
                        // Left & right cup wall collisions when below rim or inside horizontal span.
                        if (a.y + a.r >= geom.topY) {
                            constrainToWallSegment(a, geom.topLeftX, geom.topY, geom.bottomLeftX, geom.bottomY, 1);
                            constrainToWallSegment(a, geom.topRightX, geom.topY, geom.bottomRightX, geom.bottomY, -1);

                            const leftAtY = interpolateWallX(a.y, geom.topLeftX, geom.bottomLeftX, geom.topY, geom.bottomY);
                            const rightAtY = interpolateWallX(a.y, geom.topRightX, geom.bottomRightX, geom.topY, geom.bottomY);
                            const insideSpan = a.x >= leftAtY - a.r && a.x <= rightAtY + a.r;

                            if (insideSpan && a.y + a.r > geom.bottomY) {
                                a.y = geom.bottomY - a.r;
                                if (a.vy > 0) {
                                    a.vy = -a.vy * 0.32;
                                    if (Math.abs(a.vy) < 0.35) {
                                        a.vy = 0;
                                    }
                                }
                                a.vx *= 0.88;
                                a.omega *= 0.88;
                            }
                        }

                        if (a.x - a.r < 0) {
                            a.x = a.r;
                            a.vx = Math.abs(a.vx) * 0.4;
                        } else if (a.x + a.r > width) {
                            a.x = width - a.r;
                            a.vx = -Math.abs(a.vx) * 0.4;
                        }
                    }
                }
            }

            // Cull spilled-over bodies that fall off the bottom of the canvas.
            for (let i = bodies.length - 1; i >= 0; i--) {
                if (bodies[i].y - bodies[i].r > height + 40) {
                    bodies.splice(i, 1);
                }
            }

            // Enforce MaxActiveBodies cap.
            if (bodies.length > opts.maxActiveBodies) {
                if (behavior === "AutoDrainOldest") {
                    bodies.splice(0, bodies.length - opts.maxActiveBodies);
                } else if (bodies.length > opts.maxActiveBodies + 24) {
                    bodies.splice(0, bodies.length - (opts.maxActiveBodies + 24));
                }
            }

            // Update sleep states when enableSleeping is enabled.
            let anyAwake = false;
            for (let i = 0; i < bodies.length; i++) {
                const b = bodies[i];
                if (!opts.enableSleeping) {
                    anyAwake = true;
                    continue;
                }

                if (b.sleeping) {
                    continue;
                }

                const speedSq = b.vx * b.vx + b.vy * b.vy;
                if (speedSq < sleepVelSq && Math.abs(b.omega) < sleepSpin) {
                    b.sleepFrames += 1;
                    if (b.sleepFrames >= 18) {
                        b.sleeping = true;
                        b.vx = 0;
                        b.vy = 0;
                        b.omega = 0;
                        continue;
                    }
                } else {
                    b.sleepFrames = 0;
                }
                anyAwake = true;
            }

            return anyAwake;
        }

        function drawContainer(geom) {
            if (opts.backgroundAssetId || opts.foregroundAssetId) {
                return;
            }

            ctx.save();
            ctx.beginPath();
            ctx.moveTo(geom.topLeftX, geom.topY);
            ctx.lineTo(geom.bottomLeftX, geom.bottomY);
            ctx.lineTo(geom.bottomRightX, geom.bottomY);
            ctx.lineTo(geom.topRightX, geom.topY);

            ctx.fillStyle = "rgba(15, 23, 42, 0.28)";
            ctx.fill();

            ctx.lineWidth = 4;
            ctx.lineJoin = "round";
            ctx.strokeStyle = "rgba(226, 232, 240, 0.65)";
            ctx.stroke();

            // Subtle glass highlight
            ctx.beginPath();
            ctx.moveTo(geom.topLeftX + 10, geom.topY + 12);
            ctx.lineTo(geom.bottomLeftX + 10, geom.bottomY - 12);
            ctx.lineWidth = 2;
            ctx.strokeStyle = "rgba(255, 255, 255, 0.22)";
            ctx.stroke();
            ctx.restore();
        }

        function drawBodies() {
            for (let i = 0; i < bodies.length; i++) {
                const b = bodies[i];
                ctx.save();
                ctx.translate(b.x, b.y);
                ctx.rotate(b.angle);

                const imgEntry = b.imageUrl ? getCachedImage(b.imageUrl, scheduleRenderOnly) : null;
                if (imgEntry && imgEntry.loaded && !imgEntry.failed) {
                    ctx.drawImage(imgEntry.img, -b.r, -b.r, b.r * 2, b.r * 2);
                } else {
                    ctx.beginPath();
                    ctx.arc(0, 0, b.r, 0, Math.PI * 2);
                    ctx.fillStyle = b.tintColor || "#9146ff";
                    ctx.fill();
                    ctx.lineWidth = 2;
                    ctx.strokeStyle = "rgba(255, 255, 255, 0.7)";
                    ctx.stroke();
                }
                ctx.restore();
            }
        }

        function renderFrame() {
            if (!ctx || destroyed) {
                return;
            }
            syncCanvasDimensions();
            ctx.clearRect(0, 0, width, height);
            const geom = getGeometry();
            drawContainer(geom);
            drawBodies();
        }

        function scheduleRenderOnly() {
            if (!rafId && !destroyed) {
                renderFrame();
            }
        }

        function tick() {
            if (destroyed) {
                rafId = null;
                return;
            }

            const anyAwake = stepPhysics();
            renderFrame();

            if (anyAwake && bodies.length > 0) {
                rafId = globalScope.requestAnimationFrame(tick);
            } else {
                rafId = null;
                hostElement.setAttribute("data-physics-sleeping", "true");
            }
        }

        function ensureRunning() {
            if (destroyed) {
                return;
            }
            hostElement.setAttribute("data-physics-sleeping", "false");
            if (rafId === null) {
                rafId = globalScope.requestAnimationFrame(tick);
            }
        }

        function dropTokens(tokens) {
            if (!Array.isArray(tokens) || tokens.length === 0) {
                return;
            }

            syncCanvasDimensions();
            const geom = getGeometry();
            const spawnLeft = geom.topLeftX + 20;
            const spawnSpan = Math.max(24, (geom.topRightX - geom.topLeftX) - 40);

            wakeAll();
            for (let i = 0; i < tokens.length; i++) {
                const token = tokens[i];
                const radius = Math.max(8, Math.min(48, Math.round((Number(token.sizePx) || 32) * 0.5)));
                const x = spawnLeft + Math.random() * spawnSpan;
                const y = Math.max(radius + 2, geom.topY - 24 - (i % 6) * (radius * 1.4));

                bodies.push({
                    id: token.id || ("tok-" + i),
                    x: x,
                    y: y,
                    vx: (Math.random() - 0.5) * 2.4,
                    vy: Math.random() * 1.5,
                    r: radius,
                    angle: (Math.random() - 0.5) * 0.5,
                    omega: (Math.random() - 0.5) * 0.08,
                    sleeping: false,
                    sleepFrames: 0,
                    imageUrl: resolveTokenImageUrl(token, opts.overlayId),
                    tintColor: token.tintColor || null,
                    label: token.label || ""
                });
            }

            ensureRunning();
        }

        function hydrateState(snapshot) {
            if (!snapshot) {
                return;
            }

            if (snapshot.containerPreset) {
                opts.containerPreset = normalizePresetName(snapshot.containerPreset);
                hostElement.setAttribute("data-container-preset", opts.containerPreset);
            }
            if (snapshot.maxActiveBodies) {
                opts.maxActiveBodies = Math.max(1, Number(snapshot.maxActiveBodies) || 150);
            }
            if (snapshot.overflowBehavior !== undefined && snapshot.overflowBehavior !== null) {
                opts.overflowBehavior = normalizeOverflowBehavior(snapshot.overflowBehavior);
            }
            if (snapshot.backgroundAssetId !== undefined) {
                opts.backgroundAssetId = snapshot.backgroundAssetId;
            }
            if (snapshot.foregroundAssetId !== undefined) {
                opts.foregroundAssetId = snapshot.foregroundAssetId;
            }

            updateMediaLayers();
            syncCanvasDimensions();
            bodies.length = 0;

            const active = Array.isArray(snapshot.activeTokens) ? snapshot.activeTokens : [];
            if (active.length === 0) {
                renderFrame();
                hostElement.setAttribute("data-physics-sleeping", "true");
                return;
            }

            const geom = getGeometry();
            let cursorY = geom.bottomY - 18;
            let rowLeft = interpolateWallX(cursorY, geom.topLeftX, geom.bottomLeftX, geom.topY, geom.bottomY) + 18;
            let rowRight = interpolateWallX(cursorY, geom.topRightX, geom.bottomRightX, geom.topY, geom.bottomY) - 18;
            let cursorX = rowLeft;
            let rowMaxR = 16;

            const capped = active.slice(-opts.maxActiveBodies);
            for (let i = 0; i < capped.length; i++) {
                const token = capped[i];
                const radius = Math.max(8, Math.min(48, Math.round((Number(token.sizePx) || 32) * 0.5)));
                if (cursorX + radius > rowRight) {
                    cursorY = Math.max(geom.topY + radius, cursorY - rowMaxR * 1.85);
                    rowLeft = interpolateWallX(cursorY, geom.topLeftX, geom.bottomLeftX, geom.topY, geom.bottomY) + radius + 4;
                    rowRight = interpolateWallX(cursorY, geom.topRightX, geom.bottomRightX, geom.topY, geom.bottomY) - radius - 4;
                    cursorX = rowLeft;
                    rowMaxR = radius;
                }

                bodies.push({
                    id: token.id || ("hydrated-" + i),
                    x: Math.min(rowRight, Math.max(rowLeft, cursorX + radius)),
                    y: cursorY,
                    vx: 0,
                    vy: 0,
                    r: radius,
                    angle: 0,
                    omega: 0,
                    sleeping: opts.enableSleeping,
                    sleepFrames: 20,
                    imageUrl: resolveTokenImageUrl(token, opts.overlayId),
                    tintColor: token.tintColor || null,
                    label: token.label || ""
                });

                cursorX += radius * 2 + 2;
                rowMaxR = Math.max(rowMaxR, radius);
            }

            renderFrame();
            hostElement.setAttribute("data-physics-sleeping", opts.enableSleeping ? "true" : "false");
            if (!opts.enableSleeping) {
                ensureRunning();
            }
        }

        function clear() {
            bodies.length = 0;
            if (rafId !== null) {
                globalScope.cancelAnimationFrame(rafId);
                rafId = null;
            }
            renderFrame();
            hostElement.setAttribute("data-physics-sleeping", "true");
        }

        function destroy() {
            destroyed = true;
            if (rafId !== null) {
                globalScope.cancelAnimationFrame(rafId);
                rafId = null;
            }
            bodies.length = 0;
        }

        updateMediaLayers();
        syncCanvasDimensions();
        renderFrame();

        return {
            dropTokens: dropTokens,
            hydrateState: hydrateState,
            clear: clear,
            destroy: destroy,
            getActiveBodyCount: function () { return bodies.length; },
            isSleeping: function () { return rafId === null; }
        };
    }

    globalScope.StreamActionsCupPhysics = {
        createCup: createCup
    };
})(window);
