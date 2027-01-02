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

(function () {
    "use strict";

    let nextWatcherId = 1;
    let nextTrapId = 1;
    const viewportWatchers = new Map();
    const focusTraps = new Map();

    function getViewportWidth() {
        return window.innerWidth || document.documentElement.clientWidth || 0;
    }

    function registerViewportWatcher(dotNetRef, minWidthPx) {
        const id = "vw-" + nextWatcherId++;
        const query = typeof minWidthPx === "number" && minWidthPx > 0
            ? window.matchMedia("(min-width: " + minWidthPx + "px)")
            : null;

        let lastWidth = getViewportWidth();
        const notify = function () {
            const width = getViewportWidth();
            if (width > 0 && width !== lastWidth) {
                lastWidth = width;
                dotNetRef.invokeMethodAsync("OnViewportWidthChanged", width).catch(function () { });
            }
        };

        const mediaHandler = function () {
            notify();
        };
        const resizeHandler = function () {
            notify();
        };

        if (query && typeof query.addEventListener === "function") {
            query.addEventListener("change", mediaHandler);
        }
        window.addEventListener("resize", resizeHandler, { passive: true });

        viewportWatchers.set(id, { query, mediaHandler, resizeHandler });
        return { id: id, width: lastWidth };
    }

    function unregisterViewportWatcher(id) {
        const entry = viewportWatchers.get(id);
        if (!entry) {
            return;
        }
        viewportWatchers.delete(id);
        if (entry.query && typeof entry.query.removeEventListener === "function") {
            entry.query.removeEventListener("change", entry.mediaHandler);
        }
        window.removeEventListener("resize", entry.resizeHandler);
    }

    function getFocusableElements(container) {
        if (!container) {
            return [];
        }
        const selector = "a[href], button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex='-1'])";
        return Array.prototype.slice.call(container.querySelectorAll(selector)).filter(function (el) {
            return el.offsetParent !== null || el === document.activeElement;
        });
    }

    function activateFocusTrap(containerSelector, dotNetRef, escapeMethodName) {
        const container = document.querySelector(containerSelector);
        if (!container) {
            return null;
        }

        const id = "ft-" + nextTrapId++;
        const previousFocus = document.activeElement;

        const keyHandler = function (event) {
            if (event.key === "Escape") {
                if (dotNetRef && escapeMethodName) {
                    event.preventDefault();
                    dotNetRef.invokeMethodAsync(escapeMethodName).catch(function () { });
                }
                return;
            }

            if (event.key !== "Tab") {
                return;
            }

            const focusable = getFocusableElements(container);
            if (focusable.length === 0) {
                event.preventDefault();
                return;
            }

            event.preventDefault();
            const currentIndex = focusable.indexOf(document.activeElement);
            const nextIndex = event.shiftKey
                ? (currentIndex <= 0 ? focusable.length - 1 : currentIndex - 1)
                : (currentIndex < 0 || currentIndex >= focusable.length - 1 ? 0 : currentIndex + 1);

            const target = focusable[nextIndex];
            if (target && typeof target.focus === "function") {
                target.focus();
            }
        };

        document.addEventListener("keydown", keyHandler);

        const initialFocusable = getFocusableElements(container);
        if (initialFocusable.length > 0 && typeof initialFocusable[0].focus === "function") {
            initialFocusable[0].focus();
        }

        focusTraps.set(id, { keyHandler, previousFocus });
        return id;
    }

    function deactivateFocusTrap(id) {
        const trap = focusTraps.get(id);
        if (!trap) {
            return;
        }
        focusTraps.delete(id);
        document.removeEventListener("keydown", trap.keyHandler);
        if (trap.previousFocus && typeof trap.previousFocus.focus === "function") {
            trap.previousFocus.focus();
        }
    }

    async function copyText(text) {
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
            textarea.className = "sa-sr-only";
            document.body.appendChild(textarea);
            textarea.select();
            const copied = document.execCommand("copy");
            document.body.removeChild(textarea);
            return Boolean(copied);
        } catch {
            return false;
        }
    }

    function setTheme(theme) {
        if (!theme || theme === "system") {
            document.documentElement.setAttribute("data-theme", "system");
        } else {
            document.documentElement.setAttribute("data-theme", theme);
        }
    }

    window.streamActionsShell = {
        getViewportWidth: getViewportWidth,
        registerViewportWatcher: registerViewportWatcher,
        unregisterViewportWatcher: unregisterViewportWatcher,
        activateFocusTrap: activateFocusTrap,
        deactivateFocusTrap: deactivateFocusTrap,
        copyText: copyText,
        setTheme: setTheme
    };
})();
