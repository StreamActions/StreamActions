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

"use strict";

const { describe, it } = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");

const SOURCE_PATH = path.resolve(__dirname, "..", "..", "StreamActions.Web", "wwwroot", "js", "overlay-renderer.js");
const SOURCE = fs.readFileSync(SOURCE_PATH, "utf8");

function loadRenderer(locationOverrides) {
    const closingPattern = /\}\)\(window\);\s*$/;
    assert.match(SOURCE, closingPattern);

    const instrumented = SOURCE.replace(
        closingPattern,
        `    globalScope.__overlayRendererTestHooks = {
        extractFragmentToken: extractFragmentToken,
        isPreviewMode: isPreviewMode,
        formatNumber: formatNumber,
        formatPercent: formatPercent,
        formatDateTime: formatDateTime,
        formatDurationSeconds: formatDurationSeconds,
        parseConfig: parseConfig,
        formatPollMetrics: formatPollMetrics,
        computeEmoteSpawn: computeEmoteSpawn,
        spawnEmoteBurst: spawnEmoteBurst,
        applyLocalization: applyLocalization,
        VALID_CSS_CLASS_REGEX: VALID_CSS_CLASS_REGEX
    };
})(window);`
    );

    const hostChildren = [];
    const createElement = (tag) => {
        const attrs = new Map();
        const classes = new Set();
        return {
            tagName: String(tag).toUpperCase(),
            className: "",
            style: {},
            src: "",
            alt: "",
            width: 0,
            height: 0,
            parentNode: null,
            classList: {
                add: (c) => classes.add(c),
                contains: (c) => classes.has(c)
            },
            setAttribute: (k, v) => attrs.set(k, String(v)),
            getAttribute: (k) => attrs.has(k) ? attrs.get(k) : null,
            appendChild(child) {
                child.parentNode = this;
                hostChildren.push(child);
                return child;
            },
            removeChild(child) {
                const idx = hostChildren.indexOf(child);
                if (idx >= 0) {
                    hostChildren.splice(idx, 1);
                }
                child.parentNode = null;
            }
        };
    };

    const hostEl = {
        clientWidth: 1280,
        clientHeight: 720,
        appendChild(child) {
            child.parentNode = hostEl;
            hostChildren.push(child);
            return child;
        },
        removeChild(child) {
            const idx = hostChildren.indexOf(child);
            if (idx >= 0) {
                hostChildren.splice(idx, 1);
            }
            child.parentNode = null;
        }
    };

    const deterministicMath = Object.create(Math);
    deterministicMath.random = () => 0.25;

    const windowObj = {
        location: Object.assign({ hash: "", search: "", href: "http://localhost:5000/overlay/1" }, locationOverrides || {}),
        performance: { now: () => 1000 },
        requestAnimationFrame: () => 1,
        cancelAnimationFrame: () => { },
        setInterval: () => 1,
        clearInterval: () => { },
        setTimeout: () => 1,
        clearTimeout: () => { },
        addEventListener: () => { }
    };

    const document = {
        readyState: "loading",
        visibilityState: "visible",
        documentElement: { lang: "en-US", dir: "ltr" },
        addEventListener: () => { },
        createElement,
        querySelector: (selector) => selector === '[data-flying-emotes-host="true"]' ? hostEl : null,
        getElementById: () => null
    };

    const context = vm.createContext({
        window: windowObj,
        document,
        URLSearchParams,
        Intl,
        Date,
        JSON,
        Map,
        Set,
        Math: deterministicMath,
        Number,
        String,
        Array,
        Object,
        RegExp,
        encodeURIComponent
    });

    vm.runInContext(instrumented, context, { filename: "overlay-renderer.js" });
    return {
        hooks: windowObj.__overlayRendererTestHooks,
        hostChildren
    };
}

describe("overlay-renderer.js", () => {
    it("extractFragmentToken parses token from URL hash fragment", () => {
        assert.equal(loadRenderer({ hash: "" }).hooks.extractFragmentToken(), null);
        assert.equal(loadRenderer({ hash: "#" }).hooks.extractFragmentToken(), null);
        assert.equal(loadRenderer({ hash: "#foo=bar" }).hooks.extractFragmentToken(), null);
        assert.equal(loadRenderer({ hash: "#token=abc%2B123&other=1" }).hooks.extractFragmentToken(), "abc+123");
    });

    it("isPreviewMode detects supported preview query parameters", () => {
        assert.equal(loadRenderer({ search: "" }).hooks.isPreviewMode(), false);
        assert.equal(loadRenderer({ search: "?preview=false" }).hooks.isPreviewMode(), false);
        assert.equal(loadRenderer({ search: "?editorPreview=0" }).hooks.isPreviewMode(), false);
        assert.equal(loadRenderer({ search: "?preview=true" }).hooks.isPreviewMode(), true);
        assert.equal(loadRenderer({ search: "?editorPreview=1" }).hooks.isPreviewMode(), true);
    });

    it("formats numbers, percentages, datetimes, and durations accurately with safe fallbacks", () => {
        const { hooks } = loadRenderer();
        hooks.applyLocalization("en-US", "ltr", "UTC");

        assert.equal(hooks.formatNumber(12345.5), "12,345.5");
        assert.equal(hooks.formatNumber(null), "0");
        assert.equal(hooks.formatPercent(42.5), "42.5%");
        assert.equal(hooks.formatDateTime(""), "");

        const utcFormatted = hooks.formatDateTime("2026-01-15T12:00:00Z");
        assert.ok(utcFormatted.length > 0);
        hooks.applyLocalization("en-US", "ltr", "Invalid/Zone");
        assert.equal(hooks.formatDateTime("2026-01-15T12:00:00Z"), "2026-01-15T12:00:00.000Z");

        assert.equal(hooks.formatDurationSeconds(0), "00:00:00");
        assert.equal(hooks.formatDurationSeconds(3661.9), "01:01:01");
        assert.equal(hooks.formatDurationSeconds(-65), "-00:01:05");
        assert.equal(hooks.formatDurationSeconds(360000), "100:00:00");
    });

    it("parseConfig returns parsed object or empty object on invalid input", () => {
        const { hooks } = loadRenderer();
        assert.deepEqual(JSON.parse(JSON.stringify(hooks.parseConfig(""))), {});
        assert.deepEqual(JSON.parse(JSON.stringify(hooks.parseConfig(null))), {});
        assert.deepEqual(JSON.parse(JSON.stringify(hooks.parseConfig("{not-json"))), {});
        assert.deepEqual(JSON.parse(JSON.stringify(hooks.parseConfig("42"))), {});
        assert.deepEqual(JSON.parse(JSON.stringify(hooks.parseConfig("null"))), {});
        assert.deepEqual(JSON.parse(JSON.stringify(hooks.parseConfig("{\"goalType\":\"subs\",\"targetValue\":50}"))), {
            goalType: "subs",
            targetValue: 50
        });
    });

    it("formatPollMetrics handles all visibility flag combinations", () => {
        const { hooks } = loadRenderer();
        hooks.applyLocalization("en-US", "ltr", "UTC");

        assert.equal(hooks.formatPollMetrics(1200, 60, true, true), "1,200 (60%)");
        assert.equal(hooks.formatPollMetrics(1200, 60, true, false), "1,200");
        assert.equal(hooks.formatPollMetrics(1200, 60, false, true), "60%");
        assert.equal(hooks.formatPollMetrics(1200, 60, false, false), "");
    });

    it("computeEmoteSpawn computes positions and velocities for all motion modes", () => {
        const { hooks } = loadRenderer();

        const top = hooks.computeEmoteSpawn("top", 1000, 600, 50, 2);
        assert.equal(top.y, -50);
        assert.ok(top.vy > 0);

        const bottom = hooks.computeEmoteSpawn("bottom", 1000, 600, 50, 2);
        assert.equal(bottom.y, 600);
        assert.ok(bottom.vy < 0);

        const left = hooks.computeEmoteSpawn("left", 1000, 600, 50, 2);
        assert.equal(left.x, -50);
        assert.ok(left.vx > 0);

        const right = hooks.computeEmoteSpawn("right", 1000, 600, 50, 2);
        assert.equal(right.x, 1000);
        assert.ok(right.vx < 0);

        // Deterministic random 0.25 selects index 1 ("bottom") for edges / random-edge.
        const edges = hooks.computeEmoteSpawn("edges", 1000, 600, 50, 1);
        assert.equal(edges.y, 600);
        const randomEdge = hooks.computeEmoteSpawn("random-edge", 1000, 600, 50, 1);
        assert.equal(randomEdge.y, 600);

        const center = hooks.computeEmoteSpawn("center-burst", 1000, 600, 50, 1);
        assert.equal(center.x, 475);
        assert.equal(center.y, 275);
    });

    it("sanitizes emote CSS classes against VALID_CSS_CLASS_REGEX during spawn", () => {
        const { hooks, hostChildren } = loadRenderer();

        for (const valid of ["bounce", "_spin-1", "-flip", "sa_emote-2"]) {
            assert.equal(hooks.VALID_CSS_CLASS_REGEX.test(valid), true);
        }
        for (const invalid of ["", "1bad", "has space", "a.b", "a;color:red", "a\"b", "a/b"]) {
            assert.equal(hooks.VALID_CSS_CLASS_REGEX.test(invalid), false);
        }

        hooks.spawnEmoteBurst({
            motionMode: "center-burst",
            particles: [
                { imageUrl: "https://cdn.example/1.png", cssClass: "valid_class-1", code: "ok" },
                { imageUrl: "https://cdn.example/2.png", cssClass: "bad class;x", code: "nope" }
            ]
        });

        assert.equal(hostChildren.length, 2);
        assert.equal(hostChildren[0].classList.contains("valid_class-1"), true);
        assert.equal(hostChildren[1].classList.contains("bad class;x"), false);
    });
});
