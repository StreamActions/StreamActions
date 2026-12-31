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

const SHELL_PATH = path.resolve(__dirname, "..", "..", "StreamActions.Web", "wwwroot", "js", "shell.js");
const SONGS_PATH = path.resolve(__dirname, "..", "..", "StreamActions.Web", "wwwroot", "js", "songs.js");
const SHELL_SOURCE = fs.readFileSync(SHELL_PATH, "utf8");
const SONGS_SOURCE = fs.readFileSync(SONGS_PATH, "utf8");

function createShellHarness(options) {
    const opts = options || {};
    const windowListeners = new Map();
    const documentListeners = new Map();
    const mediaListeners = [];
    const docAttrs = new Map();

    const addTo = (map, type, handler) => {
        if (!map.has(type)) {
            map.set(type, []);
        }
        map.get(type).push(handler);
    };
    const removeFrom = (map, type, handler) => {
        const list = map.get(type);
        if (!list) {
            return;
        }
        const idx = list.indexOf(handler);
        if (idx >= 0) {
            list.splice(idx, 1);
        }
    };

    const windowObj = {
        innerWidth: opts.innerWidth ?? 0,
        matchMedia: (query) => {
            const entry = {
                query,
                handlers: [],
                addEventListener(type, handler) {
                    if (type === "change") {
                        entry.handlers.push(handler);
                    }
                },
                removeEventListener(type, handler) {
                    const idx = entry.handlers.indexOf(handler);
                    if (idx >= 0) {
                        entry.handlers.splice(idx, 1);
                    }
                }
            };
            mediaListeners.push(entry);
            return entry;
        },
        addEventListener: (type, handler) => addTo(windowListeners, type, handler),
        removeEventListener: (type, handler) => removeFrom(windowListeners, type, handler),
        dispatchResize() {
            for (const handler of (windowListeners.get("resize") || []).slice()) {
                handler();
            }
        }
    };

    const document = {
        activeElement: opts.initialFocus || null,
        documentElement: {
            clientWidth: opts.clientWidth ?? 0,
            setAttribute: (k, v) => docAttrs.set(k, String(v)),
            getAttribute: (k) => docAttrs.get(k) || null
        },
        querySelector: opts.querySelector || (() => null),
        addEventListener: (type, handler) => addTo(documentListeners, type, handler),
        removeEventListener: (type, handler) => removeFrom(documentListeners, type, handler),
        dispatchKeyDown(event) {
            for (const handler of (documentListeners.get("keydown") || []).slice()) {
                handler(event);
            }
        }
    };

    const context = vm.createContext({
        window: windowObj,
        document,
        Map,
        Array,
        Object
    });

    vm.runInContext(SHELL_SOURCE, context, { filename: "shell.js" });

    return {
        api: windowObj.streamActionsShell,
        windowObj,
        document,
        windowListeners,
        documentListeners,
        mediaListeners,
        docAttrs
    };
}

function createSongsHarness(innerWidth, clientWidth) {
    const windowObj = { innerWidth };
    const document = { documentElement: { clientWidth } };
    const context = vm.createContext({ window: windowObj, document });
    vm.runInContext(SONGS_SOURCE, context, { filename: "songs.js" });
    return { api: windowObj.streamActionsSongs, windowObj, document };
}

describe("shell.js", () => {
    it("getViewportWidth prefers innerWidth, falls back to clientWidth, then 0", () => {
        const harness = createShellHarness({ innerWidth: 1024, clientWidth: 800 });
        assert.equal(harness.api.getViewportWidth(), 1024);

        harness.windowObj.innerWidth = 0;
        assert.equal(harness.api.getViewportWidth(), 800);

        harness.document.documentElement.clientWidth = 0;
        assert.equal(harness.api.getViewportWidth(), 0);
    });

    it("registers viewport watchers, deduplicates width notifications, and unregisters cleanly", () => {
        const harness = createShellHarness({ innerWidth: 900, clientWidth: 900 });
        const notified = [];
        const dotNetRef = {
            invokeMethodAsync: (method, width) => {
                notified.push({ method, width });
                return Promise.resolve();
            }
        };

        const watcher = harness.api.registerViewportWatcher(dotNetRef, 768);
        assert.equal(watcher.width, 900);
        assert.equal(harness.mediaListeners.length, 1);
        assert.equal(harness.mediaListeners[0].query, "(min-width: 768px)");
        assert.equal(harness.mediaListeners[0].handlers.length, 1);
        assert.equal(harness.windowListeners.get("resize").length, 1);

        // Same width and zero width are ignored.
        harness.windowObj.dispatchResize();
        harness.windowObj.innerWidth = 0;
        harness.document.documentElement.clientWidth = 0;
        harness.mediaListeners[0].handlers[0]();
        assert.equal(notified.length, 0);

        // Distinct positive width notifies once.
        harness.windowObj.innerWidth = 1280;
        harness.windowObj.dispatchResize();
        harness.mediaListeners[0].handlers[0]();
        assert.deepEqual(notified, [{ method: "OnViewportWidthChanged", width: 1280 }]);

        // Unregister removes listeners; unknown id is a no-op.
        harness.api.unregisterViewportWatcher("unknown");
        harness.api.unregisterViewportWatcher(watcher.id);
        assert.equal(harness.mediaListeners[0].handlers.length, 0);
        assert.equal(harness.windowListeners.get("resize").length, 0);

        // Skipping minWidthPx does not create a matchMedia watcher.
        const resizeOnly = harness.api.registerViewportWatcher(dotNetRef, 0);
        assert.equal(harness.mediaListeners.length, 1);
        harness.api.unregisterViewportWatcher(resizeOnly.id);
    });

    it("activates and deactivates focus trap with Tab/Shift+Tab wrapping and Escape callback", () => {
        const docRef = { current: null };
        const makeFocusable = (label, visible) => {
            const el = {
                label,
                offsetParent: visible ? {} : null,
                focusedCount: 0,
                focus() {
                    el.focusedCount += 1;
                    docRef.current.activeElement = el;
                }
            };
            return el;
        };

        const opener = makeFocusable("opener", true);
        const first = makeFocusable("first", true);
        const hidden = makeFocusable("hidden", false);
        const last = makeFocusable("last", true);
        const container = {
            querySelectorAll: () => [first, hidden, last]
        };

        const harness = createShellHarness({
            initialFocus: opener,
            querySelector: (sel) => sel === "#dialog" ? container : null
        });
        docRef.current = harness.document;

        assert.equal(harness.api.activateFocusTrap("#missing", null, null), null);

        const escapes = [];
        const trapId = harness.api.activateFocusTrap(
            "#dialog",
            {
                invokeMethodAsync: (method) => {
                    escapes.push(method);
                    return Promise.resolve();
                }
            },
            "CloseDialogAsync"
        );
        assert.ok(trapId);
        assert.equal(harness.document.activeElement, first);

        let prevented = 0;
        const evt = (key, shiftKey) => ({
            key,
            shiftKey: Boolean(shiftKey),
            preventDefault() { prevented += 1; }
        });

        harness.document.dispatchKeyDown(evt("Tab", false));
        assert.equal(harness.document.activeElement, last);

        harness.document.dispatchKeyDown(evt("Tab", false));
        assert.equal(harness.document.activeElement, first);

        harness.document.dispatchKeyDown(evt("Tab", true));
        assert.equal(harness.document.activeElement, last);

        harness.document.dispatchKeyDown(evt("Escape", false));
        assert.deepEqual(escapes, ["CloseDialogAsync"]);
        assert.equal(prevented, 4);

        harness.api.deactivateFocusTrap("missing");
        harness.api.deactivateFocusTrap(trapId);
        assert.equal(harness.document.activeElement, opener);
        assert.equal(harness.documentListeners.get("keydown").length, 0);
    });

    it("setTheme defaults falsy and system values to system and applies explicit themes", () => {
        const harness = createShellHarness();
        harness.api.setTheme("");
        assert.equal(harness.docAttrs.get("data-theme"), "system");

        harness.api.setTheme(null);
        assert.equal(harness.docAttrs.get("data-theme"), "system");

        harness.api.setTheme("system");
        assert.equal(harness.docAttrs.get("data-theme"), "system");

        harness.api.setTheme("dark");
        assert.equal(harness.docAttrs.get("data-theme"), "dark");
    });
});

describe("songs.js", () => {
    it("getViewportWidth prefers innerWidth, falls back to clientWidth, then 0", () => {
        const harness = createSongsHarness(1280, 640);
        assert.equal(harness.api.getViewportWidth(), 1280);

        harness.windowObj.innerWidth = 0;
        assert.equal(harness.api.getViewportWidth(), 640);

        harness.document.documentElement.clientWidth = 0;
        assert.equal(harness.api.getViewportWidth(), 0);
    });
});
