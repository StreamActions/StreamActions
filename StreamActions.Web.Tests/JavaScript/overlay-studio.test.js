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

const { describe, it, before, after } = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { pathToFileURL } = require("node:url");

const SOURCE_PATH = path.resolve(__dirname, "..", "..", "StreamActions.Web", "wwwroot", "js", "overlay-studio.js");

function createFakeElement(tagName) {
    const attrs = new Map();
    const listeners = new Map();
    const children = [];
    const el = {
        tagName: String(tagName || "div").toUpperCase(),
        className: "",
        hidden: false,
        value: "",
        href: "",
        download: "",
        style: {},
        dataset: {},
        children,
        clicked: false,
        selected: false,
        setAttribute(name, value) {
            attrs.set(name, String(value));
        },
        getAttribute(name) {
            return attrs.has(name) ? attrs.get(name) : null;
        },
        appendChild(child) {
            children.push(child);
            return child;
        },
        removeChild(child) {
            const idx = children.indexOf(child);
            if (idx >= 0) {
                children.splice(idx, 1);
            }
            return child;
        },
        addEventListener(type, handler) {
            if (!listeners.has(type)) {
                listeners.set(type, []);
            }
            listeners.get(type).push(handler);
        },
        removeEventListener(type, handler) {
            const list = listeners.get(type);
            if (!list) {
                return;
            }
            const idx = list.indexOf(handler);
            if (idx >= 0) {
                list.splice(idx, 1);
            }
        },
        dispatch(type, event) {
            const list = (listeners.get(type) || []).slice();
            for (const handler of list) {
                handler(event);
            }
        },
        listenerCount(type) {
            return (listeners.get(type) || []).length;
        },
        querySelector(selector) {
            if (selector === "[data-studio-guide-x]") {
                return children.find((c) => c.getAttribute("data-studio-guide-x") !== null) || null;
            }
            if (selector === "[data-studio-guide-y]") {
                return children.find((c) => c.getAttribute("data-studio-guide-y") !== null) || null;
            }
            const match = /^\[data-editor-component-id="(.+)"\]$/.exec(selector);
            if (match) {
                return children.find((c) => c.getAttribute("data-editor-component-id") === match[1]) || null;
            }
            return null;
        },
        querySelectorAll(selector) {
            if (selector === "[data-editor-component-id]") {
                return children.filter((c) => c.getAttribute("data-editor-component-id") !== null);
            }
            return [];
        },
        closest(selector) {
            if (selector === "[data-editor-component-id]" && el.getAttribute("data-editor-component-id") !== null) {
                return el;
            }
            if (selector === "[data-resize-handle]" && el.getAttribute("data-resize-handle") !== null) {
                return el;
            }
            return null;
        },
        setPointerCapture() { },
        hasPointerCapture() {
            return false;
        },
        releasePointerCapture() { },
        select() {
            el.selected = true;
        },
        click() {
            el.clicked = true;
        }
    };
    return el;
}

function withGlobalOverrides(overrides, fn) {
    const saved = new Map();
    for (const [key, value] of Object.entries(overrides)) {
        saved.set(key, Object.getOwnPropertyDescriptor(globalThis, key));
        Object.defineProperty(globalThis, key, {
            value,
            configurable: true,
            writable: true
        });
    }

    const restore = () => {
        for (const [key, descriptor] of saved.entries()) {
            if (descriptor) {
                Object.defineProperty(globalThis, key, descriptor);
            } else {
                delete globalThis[key];
            }
        }
    };

    try {
        const result = fn();
        if (result && typeof result.then === "function") {
            return result.finally(restore);
        }
        restore();
        return result;
    } catch (err) {
        restore();
        throw err;
    }
}

describe("overlay-studio.js", () => {
    let mod;
    let tmpDir;

    before(async () => {
        tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "sa-overlay-studio-"));
        const tmpMjs = path.join(tmpDir, "overlay-studio.mjs");
        fs.copyFileSync(SOURCE_PATH, tmpMjs);
        mod = await import(pathToFileURL(tmpMjs).href);
    });

    after(() => {
        if (tmpDir) {
            fs.rmSync(tmpDir, { recursive: true, force: true });
        }
    });

    describe("pure helpers", () => {
        it("roundTo rounds values to the nearest step", () => {
            assert.equal(mod.roundTo(23, 10), 20);
            assert.equal(mod.roundTo(25, 10), 30);
            assert.equal(mod.roundTo(-14, 5), -15);
            assert.equal(mod.roundTo(1.26, 0.5), 1.5);
        });

        it("clamp bounds values within [min, max]", () => {
            assert.equal(mod.clamp(-5, 0, 10), 0);
            assert.equal(mod.clamp(4, 0, 10), 4);
            assert.equal(mod.clamp(42, 0, 10), 10);
            assert.equal(mod.clamp(7, 5, 5), 5);
        });

        it("collectSnapTargets includes canvas anchors and sibling bounds while skipping dragged and id-less items", () => {
            const canvas = createFakeElement("div");
            const dragged = createFakeElement("div");
            dragged.setAttribute("data-editor-component-id", "comp-drag");
            dragged.dataset = { x: "100", y: "200", w: "50", h: "40" };

            const idLess = createFakeElement("div");
            idLess.setAttribute("data-editor-component-id", "");
            idLess.dataset = { x: "300", y: "300", w: "80", h: "80" };

            const sibling = createFakeElement("div");
            sibling.setAttribute("data-editor-component-id", "comp-other");
            sibling.dataset = { x: "120", y: "60", w: "100", h: "80" };

            const invalid = createFakeElement("div");
            invalid.setAttribute("data-editor-component-id", "comp-invalid");
            invalid.dataset = { x: "abc", y: "", w: "bad", h: undefined };

            canvas.appendChild(dragged);
            canvas.appendChild(idLess);
            canvas.appendChild(sibling);
            canvas.appendChild(invalid);

            const targets = mod.collectSnapTargets(canvas, "comp-drag", 1920, 1080);
            assert.deepEqual(targets.xTargets, [0, 960, 1920, 120, 170, 220, 0, 0, 0]);
            assert.deepEqual(targets.yTargets, [0, 540, 1080, 60, 100, 140, 0, 0, 0]);
        });

        it("findSmartSnap picks the closest target within threshold or returns null guide", () => {
            assert.deepEqual(mod.findSmartSnap([100, 150, 200], [500, 960], 6), { delta: 0, guide: null });
            assert.deepEqual(mod.findSmartSnap([94, 144, 194], [100, 147], 6), { delta: 3, guide: 147 });
            assert.deepEqual(mod.findSmartSnap([106, 156], [100], 6), { delta: -6, guide: 100 });
            assert.deepEqual(mod.findSmartSnap([107], [100], 6), { delta: 0, guide: null });
        });
    });

    describe("network, clipboard, and download helpers", () => {
        it("saveOverlayPut sends PUT JSON request and returns response metadata", async () => {
            let captured = null;
            await withGlobalOverrides({
                fetch: async (url, init) => {
                    captured = { url, init };
                    return { ok: true, status: 200, text: async () => "{\"saved\":true}" };
                }
            }, async () => {
                const res = await mod.saveOverlayPut("/api/overlays/1", "{\"name\":\"Main\"}");
                assert.deepEqual(captured, {
                    url: "/api/overlays/1",
                    init: {
                        method: "PUT",
                        credentials: "same-origin",
                        headers: { "Content-Type": "application/json" },
                        body: "{\"name\":\"Main\"}"
                    }
                });
                assert.deepEqual(res, { ok: true, status: 200, bodyText: "{\"saved\":true}" });
            });
        });

        it("sendTestAlertPost sends POST request and defaults empty payload to {}", async () => {
            const calls = [];
            await withGlobalOverrides({
                fetch: async (url, init) => {
                    calls.push({ url, init });
                    return { ok: false, status: 400, text: async () => "bad request" };
                }
            }, async () => {
                const res1 = await mod.sendTestAlertPost("/api/overlays/1/test", "");
                const res2 = await mod.sendTestAlertPost("/api/overlays/1/test", "{\"type\":\"sub\"}");

                assert.equal(calls[0].init.method, "POST");
                assert.equal(calls[0].init.credentials, "same-origin");
                assert.equal(calls[0].init.headers["Content-Type"], "application/json");
                assert.equal(calls[0].init.body, "{}");
                assert.deepEqual(res1, { ok: false, status: 400, bodyText: "bad request" });

                assert.equal(calls[1].init.body, "{\"type\":\"sub\"}");
                assert.deepEqual(res2, { ok: false, status: 400, bodyText: "bad request" });
            });
        });

        it("copyText returns false for empty text and uses clipboard API when available", async () => {
            let written = null;
            await withGlobalOverrides({
                navigator: {
                    clipboard: {
                        writeText: async (text) => {
                            written = text;
                        }
                    }
                }
            }, async () => {
                assert.equal(await mod.copyText(""), false);
                assert.equal(await mod.copyText("hello"), true);
                assert.equal(written, "hello");
            });
        });

        it("copyText falls back to textarea execCommand when clipboard is unavailable or rejects", async () => {
            const body = createFakeElement("body");
            let execCommandCalled = false;
            const fakeDocument = {
                body,
                createElement: (tag) => createFakeElement(tag),
                execCommand: (cmd) => {
                    execCommandCalled = cmd === "copy";
                    return true;
                }
            };

            await withGlobalOverrides({
                navigator: {
                    clipboard: {
                        writeText: async () => {
                            throw new Error("denied");
                        }
                    }
                },
                document: fakeDocument
            }, async () => {
                assert.equal(await mod.copyText("fallback-text"), true);
                assert.equal(execCommandCalled, true);
                assert.equal(body.children.length, 0);
            });

            fakeDocument.execCommand = () => {
                throw new Error("blocked");
            };
            await withGlobalOverrides({
                navigator: {},
                document: fakeDocument
            }, async () => {
                assert.equal(await mod.copyText("will-fail"), false);
            });
        });

        it("downloadJson creates a JSON blob anchor, clicks it, and schedules object URL revocation", async () => {
            const body = createFakeElement("body");
            let createdAnchor = null;
            let blobInfo = null;
            const revoked = [];
            const timeouts = [];

            class FakeBlob {
                constructor(parts, opts) {
                    this.parts = parts;
                    this.opts = opts;
                    blobInfo = { parts, opts };
                }
            }

            await withGlobalOverrides({
                Blob: FakeBlob,
                URL: {
                    createObjectURL: () => "blob:test-url",
                    revokeObjectURL: (u) => revoked.push(u)
                },
                document: {
                    body,
                    createElement: (tag) => {
                        const el = createFakeElement(tag);
                        createdAnchor = el;
                        return el;
                    }
                },
                window: {
                    setTimeout: (fn, delay) => {
                        timeouts.push({ fn, delay });
                        return 1;
                    }
                }
            }, () => {
                mod.downloadJson("", "");
                assert.deepEqual(blobInfo, {
                    parts: ["{}"],
                    opts: { type: "application/json;charset=utf-8" }
                });
                assert.equal(createdAnchor.href, "blob:test-url");
                assert.equal(createdAnchor.download, "overlay.json");
                assert.equal(createdAnchor.clicked, true);
                assert.equal(body.children.length, 0);
                assert.equal(timeouts.length, 1);
                assert.equal(timeouts[0].delay, 1000);
                timeouts[0].fn();
                assert.deepEqual(revoked, ["blob:test-url"]);
            });
        });
    });

    describe("canvas controller lifecycle", () => {
        it("initCanvas returns null when element is missing", () => {
            assert.equal(mod.initCanvas(null, null, {}), null);
        });

        it("initCanvas, updateCanvasOptions, pointer drag, keyboard nudge, and disposeCanvas work end to end", () => {
            const canvas = createFakeElement("div");
            const comp = createFakeElement("div");
            comp.setAttribute("data-editor-component-id", "comp-1");
            comp.dataset = { x: "100", y: "100", w: "200", h: "100" };
            canvas.appendChild(comp);

            const locked = createFakeElement("div");
            locked.setAttribute("data-editor-component-id", "comp-locked");
            locked.setAttribute("data-locked", "true");
            locked.dataset = { x: "0", y: "0", w: "50", h: "50" };
            canvas.appendChild(locked);

            const invoked = [];
            const dotNetRef = {
                invokeMethodAsync: (...args) => {
                    invoked.push(args);
                    return Promise.resolve();
                }
            };

            const rafQueue = new Map();
            let nextRaf = 1;
            const cancelledRaf = [];

            withGlobalOverrides({
                CSS: { escape: (v) => v },
                document: { createElement: (tag) => createFakeElement(tag) },
                window: {
                    requestAnimationFrame: (cb) => {
                        const id = nextRaf++;
                        rafQueue.set(id, cb);
                        return id;
                    },
                    cancelAnimationFrame: (id) => {
                        cancelledRaf.push(id);
                        rafQueue.delete(id);
                    }
                }
            }, () => {
                const controllerId = mod.initCanvas(canvas, dotNetRef, {
                    zoom: 1,
                    panX: 10,
                    panY: 20,
                    snapToGrid: true,
                    gridSize: 10,
                    canvasWidth: 400,
                    canvasHeight: 300,
                    selectedComponentId: "comp-1"
                });

                assert.ok(controllerId);
                assert.equal(canvas.style.transform, "translate(10.0px, 20.0px) scale(1.0000)");
                assert.ok(canvas.querySelector("[data-studio-guide-x]"));
                assert.ok(canvas.querySelector("[data-studio-guide-y]"));
                assert.equal(canvas.listenerCount("pointerdown"), 1);
                assert.equal(canvas.listenerCount("keydown"), 1);

                mod.updateCanvasOptions(controllerId, { zoom: 99, panX: -5, panY: 15 });
                assert.equal(canvas.style.transform, "translate(-5.0px, 15.0px) scale(2.5000)");
                mod.updateCanvasOptions("missing-id", { zoom: 0.5 });
                mod.updateCanvasOptions(controllerId, { zoom: 1 });

                // Locked component ignores pointer drag.
                canvas.dispatch("pointerdown", {
                    pointerId: 10,
                    button: 0,
                    pointerType: "mouse",
                    clientX: 10,
                    clientY: 10,
                    target: locked,
                    preventDefault() { }
                });
                canvas.dispatch("pointermove", { pointerId: 10, clientX: 60, clientY: 60 });
                canvas.dispatch("pointerup", { pointerId: 10 });
                assert.equal(invoked.length, 0);

                // Drag unlocked component to snap onto canvas center X (200) and grid Y.
                canvas.dispatch("pointerdown", {
                    pointerId: 1,
                    button: 0,
                    pointerType: "mouse",
                    clientX: 100,
                    clientY: 100,
                    target: comp,
                    preventDefault() { }
                });
                canvas.dispatch("pointermove", { pointerId: 1, clientX: 102, clientY: 120 });
                assert.equal(rafQueue.size, 1);

                const [rafId, flush] = rafQueue.entries().next().value;
                rafQueue.delete(rafId);
                flush();

                assert.equal(comp.dataset.x, "100");
                assert.equal(comp.dataset.y, "120");
                assert.equal(canvas.querySelector("[data-studio-guide-x]").hidden, false);

                canvas.dispatch("pointerup", { pointerId: 1 });
                assert.equal(canvas.querySelector("[data-studio-guide-x]").hidden, true);
                assert.deepEqual(invoked.at(-1), ["CommitComponentGeometryAsync", "comp-1", 100, 120, 200, 100]);

                // Keyboard arrow nudge and undo/redo shortcuts.
                canvas.dispatch("keydown", {
                    key: "ArrowRight",
                    shiftKey: true,
                    ctrlKey: false,
                    metaKey: false,
                    target: canvas,
                    preventDefault() { }
                });
                assert.equal(comp.dataset.x, "110");
                assert.deepEqual(invoked.at(-1), ["CommitComponentGeometryAsync", "comp-1", 110, 120, 200, 100]);

                canvas.dispatch("keydown", {
                    key: "z",
                    shiftKey: false,
                    ctrlKey: true,
                    metaKey: false,
                    target: canvas,
                    preventDefault() { }
                });
                assert.deepEqual(invoked.at(-1), ["TriggerUndoAsync"]);

                canvas.dispatch("keydown", {
                    key: "y",
                    shiftKey: false,
                    ctrlKey: true,
                    metaKey: false,
                    target: canvas,
                    preventDefault() { }
                });
                assert.deepEqual(invoked.at(-1), ["TriggerRedoAsync"]);

                // Ignored inside form controls.
                const beforeCount = invoked.length;
                canvas.dispatch("keydown", {
                    key: "z",
                    ctrlKey: true,
                    target: { tagName: "INPUT" },
                    preventDefault() { }
                });
                assert.equal(invoked.length, beforeCount);

                // Queue a frame then dispose to confirm rAF cancellation and listener cleanup.
                canvas.dispatch("pointerdown", {
                    pointerId: 2,
                    button: 0,
                    pointerType: "mouse",
                    clientX: 110,
                    clientY: 120,
                    target: comp,
                    preventDefault() { }
                });
                canvas.dispatch("pointermove", { pointerId: 2, clientX: 130, clientY: 140 });
                mod.disposeCanvas(controllerId);
                mod.disposeCanvas(controllerId);

                assert.equal(cancelledRaf.length, 1);
                assert.equal(canvas.listenerCount("pointerdown"), 0);
                assert.equal(canvas.listenerCount("pointermove"), 0);
                assert.equal(canvas.listenerCount("pointerup"), 0);
                assert.equal(canvas.listenerCount("pointercancel"), 0);
                assert.equal(canvas.listenerCount("keydown"), 0);
            });
        });
    });
});
