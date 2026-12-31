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

"use strict";

const { describe, it } = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");

const SOURCE_PATH = path.resolve(__dirname, "..", "..", "StreamActions.Web", "wwwroot", "js", "overlay-cup-physics.js");
const SOURCE = fs.readFileSync(SOURCE_PATH, "utf8");

function createFakeElement(tagName) {
    const attrs = new Map();
    const classes = new Set();
    const children = [];
    return {
        tagName: String(tagName || "div").toUpperCase(),
        className: "",
        alt: "",
        src: "",
        hidden: false,
        innerHTML: "",
        width: 0,
        height: 0,
        clientWidth: 360,
        clientHeight: 420,
        children,
        classList: {
            add: (name) => classes.add(name),
            contains: (name) => classes.has(name)
        },
        setAttribute(name, value) {
            attrs.set(name, String(value));
        },
        getAttribute(name) {
            return attrs.has(name) ? attrs.get(name) : null;
        },
        removeAttribute(name) {
            attrs.delete(name);
            if (name === "src") {
                this.src = "";
            }
        },
        appendChild(child) {
            children.push(child);
            return child;
        },
        getContext(type) {
            assert.equal(type, "2d");
            return this._ctx;
        }
    };
}

function createHarness() {
    const rafQueue = new Map();
    let nextRafId = 1;
    const createdImages = [];
    const containerPoints = [];
    const drawnPositions = [];
    let drawImageCalls = 0;
    let arcCalls = 0;
    let currentTranslate = null;
    let recordingContainer = false;

    const fakeCtx = {
        fillStyle: "",
        strokeStyle: "",
        lineWidth: 0,
        lineJoin: "",
        save() { },
        restore() {
            currentTranslate = null;
        },
        clearRect() {
            drawnPositions.length = 0;
            containerPoints.length = 0;
            drawImageCalls = 0;
            arcCalls = 0;
        },
        beginPath() {
            recordingContainer = false;
        },
        moveTo(x, y) {
            if (containerPoints.length === 0) {
                recordingContainer = true;
                containerPoints.push({ x, y });
            }
        },
        lineTo(x, y) {
            if (recordingContainer) {
                containerPoints.push({ x, y });
            }
        },
        fill() {
            recordingContainer = false;
        },
        stroke() {
            recordingContainer = false;
        },
        translate(x, y) {
            currentTranslate = { x, y };
            drawnPositions.push({ x, y });
        },
        rotate() { },
        drawImage() {
            drawImageCalls += 1;
        },
        arc() {
            arcCalls += 1;
        }
    };

    const document = {
        createElement(tag) {
            const el = createFakeElement(tag);
            if (tag === "canvas") {
                el._ctx = fakeCtx;
            }
            return el;
        }
    };

    class FakeImage {
        constructor() {
            this.src = "";
            this.onload = null;
            this.onerror = null;
            createdImages.push(this);
        }
    }

    const deterministicMath = Object.create(Math);
    deterministicMath.random = () => 0.5;

    const windowObj = {
        requestAnimationFrame(cb) {
            const id = nextRafId++;
            rafQueue.set(id, cb);
            return id;
        },
        cancelAnimationFrame(id) {
            rafQueue.delete(id);
        }
    };

    const context = vm.createContext({
        window: windowObj,
        document,
        Image: FakeImage,
        Math: deterministicMath,
        Map,
        Object,
        Array,
        String,
        Number,
        encodeURIComponent
    });

    vm.runInContext(SOURCE, context, { filename: "overlay-cup-physics.js" });

    function stepFrames(count) {
        for (let i = 0; i < count; i++) {
            const entry = rafQueue.entries().next().value;
            if (!entry) {
                return i;
            }
            const [id, cb] = entry;
            rafQueue.delete(id);
            cb();
        }
        return count;
    }

    return {
        api: windowObj.StreamActionsCupPhysics,
        createHost: () => createFakeElement("div"),
        createdImages,
        containerPoints,
        drawnPositions,
        getDrawImageCalls: () => drawImageCalls,
        getArcCalls: () => arcCalls,
        getPendingRafCount: () => rafQueue.size,
        stepFrames
    };
}

describe("overlay-cup-physics.js", () => {
    it("normalizes container presets and derives matching cup geometry", () => {
        const harness = createHarness();
        const cases = [
            { input: "GLASS", expected: "glass", widerBottom: false },
            { input: "cup", expected: "cup", widerBottom: false },
            { input: "pint", expected: "pint", widerBottom: false },
            { input: "jar", expected: "jar", widerBottom: true },
            { input: "unknown-shape", expected: "pint", widerBottom: false },
            { input: "", expected: "pint", widerBottom: false }
        ];

        for (const tc of cases) {
            const host = harness.createHost();
            harness.api.createCup(host, { containerPreset: tc.input });
            assert.equal(host.getAttribute("data-container-preset"), tc.expected);
            assert.equal(harness.containerPoints.length, 4);

            const [tl, bl, br, tr] = harness.containerPoints;
            const topWidth = tr.x - tl.x;
            const bottomWidth = br.x - bl.x;
            assert.equal(bottomWidth > topWidth, tc.widerBottom);
        }
    });

    it("enforces AutoDrainOldest vs SpillOver caps from normalized overflow behavior", () => {
        const harness = createHarness();
        const drainTokens = Array.from({ length: 12 }, (_, i) => ({ id: "d-" + i, sizePx: 24 }));

        for (const behavior of ["AutoDrainOldest", "autodrainoldest", 1]) {
            const host = harness.createHost();
            const cup = harness.api.createCup(host, { maxActiveBodies: 4, overflowBehavior: behavior });
            cup.dropTokens(drainTokens);
            harness.stepFrames(1);
            assert.equal(cup.getActiveBodyCount(), 4);
            cup.destroy();
        }

        for (const behavior of ["SpillOver", 0, "invalid"]) {
            const host = harness.createHost();
            const cup = harness.api.createCup(host, { maxActiveBodies: 4, overflowBehavior: behavior });
            cup.dropTokens(Array.from({ length: 40 }, (_, i) => ({ id: "s-" + i, sizePx: 24 })));
            harness.stepFrames(1);
            assert.equal(cup.getActiveBodyCount(), 28);
            cup.destroy();
        }
    });

    it("resolves token image URLs with encoding, fallback URL, and circle fallback on missing or failed images", () => {
        const harness = createHarness();
        const host = harness.createHost();
        const cup = harness.api.createCup(host, { overlayId: "ov 1/a" });

        cup.dropTokens([
            { id: "m1", mediaAssetId: "img #1.png", resolvedImageUrl: "https://cdn.example/unused.png", sizePx: 32 },
            { id: "r1", resolvedImageUrl: "https://cdn.example/emote.png", sizePx: 32 },
            { id: "c1", tintColor: "#ff0000", sizePx: 32 }
        ]);
        harness.stepFrames(1);

        assert.equal(harness.createdImages.length, 2);
        assert.equal(harness.createdImages[0].src, "/overlay/ov%201%2Fa/media/img%20%231.png");
        assert.equal(harness.createdImages[1].src, "https://cdn.example/emote.png");
        assert.equal(harness.getDrawImageCalls(), 0);
        assert.equal(harness.getArcCalls(), 3);

        harness.createdImages[0].onload();
        harness.createdImages[1].onerror();
        harness.stepFrames(1);

        assert.equal(harness.getDrawImageCalls(), 1);
        assert.equal(harness.getArcCalls(), 2);
        cup.destroy();
    });

    it("steps physics under gravity, contains bodies inside walls, culls fallen bodies, and sleeps when settled", () => {
        const harness = createHarness();
        const host = harness.createHost();
        const cup = harness.api.createCup(host, {
            overlayId: "ov1",
            containerPreset: "pint",
            backgroundAssetId: "bg-1",
            foregroundAssetId: "fg-1",
            enableSleeping: true
        });

        assert.equal(cup.getActiveBodyCount(), 0);
        assert.equal(cup.isSleeping(), true);
        assert.equal(host.children.length, 3);
        assert.equal(host.children[0].hidden, false);
        assert.equal(host.children[0].src, "/overlay/ov1/media/bg-1");
        assert.equal(host.children[2].hidden, false);
        assert.equal(host.children[2].src, "/overlay/ov1/media/fg-1");

        cup.dropTokens([{ id: "drop-1", sizePx: 200 }]);
        assert.equal(cup.getActiveBodyCount(), 1);
        assert.equal(cup.isSleeping(), false);
        assert.equal(host.getAttribute("data-physics-sleeping"), "false");

        harness.stepFrames(1);
        const firstY = harness.drawnPositions[0].y;
        harness.stepFrames(10);
        const laterY = harness.drawnPositions[0].y;
        assert.ok(laterY > firstY);

        for (const pos of harness.drawnPositions) {
            assert.ok(pos.x >= 48 && pos.x <= 360 - 48);
            assert.ok(pos.y <= 420 * 0.91 - 48 + 0.01);
        }

        // Run until gravity settles the single token and sleep engages.
        harness.stepFrames(240);
        assert.equal(cup.isSleeping(), true);
        assert.equal(host.getAttribute("data-physics-sleeping"), "true");

        cup.destroy();
    });

    it("hydrates snapshots, clears active bodies, and stops cleanly on destroy", () => {
        const harness = createHarness();
        const host = harness.createHost();
        const cup = harness.api.createCup(host, { overlayId: "ov1", enableSleeping: true });

        cup.hydrateState({
            containerPreset: "glass",
            maxActiveBodies: 3,
            overflowBehavior: 1,
            backgroundAssetId: null,
            foregroundAssetId: null,
            activeTokens: [
                { id: "t1", sizePx: 12 },
                { id: "t2", sizePx: 32 },
                { id: "t3", sizePx: 32 },
                { id: "t4", sizePx: 32 }
            ]
        });

        assert.equal(host.getAttribute("data-container-preset"), "glass");
        assert.equal(cup.getActiveBodyCount(), 3);
        assert.equal(cup.isSleeping(), true);
        assert.equal(host.children[0].hidden, true);
        assert.equal(host.children[2].hidden, true);

        cup.hydrateState({ activeTokens: [] });
        assert.equal(cup.getActiveBodyCount(), 0);
        assert.equal(cup.isSleeping(), true);

        cup.dropTokens([{ id: "live", sizePx: 24 }]);
        assert.equal(harness.getPendingRafCount(), 1);
        cup.clear();
        assert.equal(cup.getActiveBodyCount(), 0);
        assert.equal(cup.isSleeping(), true);
        assert.equal(harness.getPendingRafCount(), 0);

        cup.destroy();
        cup.dropTokens([{ id: "ignored", sizePx: 24 }]);
        assert.equal(harness.getPendingRafCount(), 0);
    });
});
