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

const SOURCE_PATH = path.resolve(__dirname, "..", "..", "StreamActions.Web", "wwwroot", "js", "overlay-signalr.js");
const SOURCE = fs.readFileSync(SOURCE_PATH, "utf8");
const RS = "\x1e";

function createHarness(pageHref, fetchImpl) {
    const sockets = [];
    const fetchCalls = [];
    const timeouts = [];
    const intervals = [];
    let nextTimerId = 1;

    class FakeWebSocket {
        constructor(url) {
            this.url = url;
            this.readyState = 0;
            this.sent = [];
            this.closed = false;
            this.onopen = null;
            this.onmessage = null;
            this.onerror = null;
            this.onclose = null;
            sockets.push(this);
        }

        send(data) {
            this.sent.push(data);
        }

        close() {
            this.closed = true;
            this.readyState = FakeWebSocket.CLOSED;
            const self = this;
            queueMicrotask(() => {
                if (self.onclose) {
                    self.onclose();
                }
            });
        }

        triggerOpen() {
            this.readyState = FakeWebSocket.OPEN;
            if (this.onopen) {
                this.onopen();
            }
        }

        triggerMessage(data) {
            if (this.onmessage) {
                this.onmessage({ data });
            }
        }
    }
    FakeWebSocket.OPEN = 1;
    FakeWebSocket.CLOSED = 3;

    const windowObj = {
        location: { href: pageHref || "http://localhost:5000/overlay/1" },
        setTimeout(cb, delay) {
            const id = nextTimerId++;
            const entry = { id, cb, delay, cleared: false };
            timeouts.push(entry);
            return id;
        },
        clearTimeout(id) {
            const entry = timeouts.find((t) => t.id === id);
            if (entry) {
                entry.cleared = true;
            }
        },
        setInterval(cb, delay) {
            const id = nextTimerId++;
            const entry = { id, cb, delay, cleared: false };
            intervals.push(entry);
            return id;
        },
        clearInterval(id) {
            const entry = intervals.find((t) => t.id === id);
            if (entry) {
                entry.cleared = true;
            }
        }
    };

    const context = vm.createContext({
        window: windowObj,
        URL,
        WebSocket: FakeWebSocket,
        fetch: async (url, init) => {
            fetchCalls.push({ url, init });
            return fetchImpl(url, init);
        },
        JSON,
        Map,
        Math,
        Promise,
        Error,
        String,
        Array
    });

    vm.runInContext(SOURCE, context, { filename: "overlay-signalr.js" });

    async function waitForSocket(minCount) {
        for (let i = 0; i < 20 && sockets.length < minCount; i++) {
            await Promise.resolve();
        }
        assert.ok(sockets.length >= minCount, `Expected at least ${minCount} socket(s), got ${sockets.length}.`);
        return sockets[minCount - 1];
    }

    async function completeHandshake(socket, trailingFrame) {
        socket.triggerOpen();
        socket.triggerMessage("{}" + RS + (trailingFrame || ""));
    }

    return {
        api: windowObj.StreamActionsSignalR,
        sockets,
        fetchCalls,
        timeouts,
        intervals,
        waitForSocket,
        completeHandshake
    };
}

describe("overlay-signalr.js", () => {
    it("constructs ws and wss URLs with connectionToken and completes negotiate + handshake", async () => {
        const httpHarness = createHarness("http://localhost:5000/overlay/42", async () => ({
            ok: true,
            status: 200,
            json: async () => ({ connectionToken: "tok-123" })
        }));
        const conn1 = httpHarness.api.createConnection("/hubs/overlay");
        const start1 = conn1.start();
        const ws1 = await httpHarness.waitForSocket(1);

        assert.equal(httpHarness.fetchCalls[0].url, "http://localhost:5000/hubs/overlay/negotiate?negotiateVersion=1");
        assert.equal(httpHarness.fetchCalls[0].init.method, "POST");
        assert.equal(ws1.url, "ws://localhost:5000/hubs/overlay?id=tok-123");

        await httpHarness.completeHandshake(ws1);
        await start1;
        assert.equal(ws1.sent[0], JSON.stringify({ protocol: "json", version: 1 }) + RS);

        const httpsHarness = createHarness("https://stream.example/overlay/42", async () => ({
            ok: true,
            status: 200,
            json: async () => ({ connectionId: "cid-fallback" })
        }));
        const conn2 = httpsHarness.api.createConnection("/hubs/overlay");
        const start2 = conn2.start();
        const ws2 = await httpsHarness.waitForSocket(1);

        assert.equal(ws2.url, "wss://stream.example/hubs/overlay?id=cid-fallback");
        await httpsHarness.completeHandshake(ws2);
        await start2;
    });

    it("handles handshake errors, trailing frames, malformed frames, and message types 1/3/6/7", async () => {
        const harness = createHarness("http://localhost:5000/", async () => ({
            ok: true,
            status: 200,
            json: async () => ({ connectionToken: "tok" })
        }));

        const conn = harness.api.createConnection("/hubs/overlay");
        const received = [];
        conn.on("OnEvent", () => {
            throw new Error("boom");
        });
        conn.on("onevent", (a, b) => {
            received.push([a, b]);
        });

        const startPromise = conn.start();
        const ws = await harness.waitForSocket(1);
        const trailing = JSON.stringify({ type: 1, target: "ONEVENT", arguments: ["hello", 1] }) + RS;
        await harness.completeHandshake(ws, trailing);
        await startPromise;
        assert.deepEqual(received, [["hello", 1]]);

        // Malformed frame does not break subsequent valid frame.
        ws.triggerMessage("{bad-json" + RS + JSON.stringify({ type: 1, target: "onEvent", arguments: ["ok", 2] }) + RS);
        assert.deepEqual(received, [["hello", 1], ["ok", 2]]);

        // Ping (type 6) is sent on interval.
        const keepAlive = harness.intervals.find((i) => !i.cleared);
        assert.equal(keepAlive.delay, 15000);
        keepAlive.cb();
        assert.equal(ws.sent.at(-1), JSON.stringify({ type: 6 }) + RS);

        // Send (type 1 without invocationId).
        conn.send("PingServer", 99);
        assert.equal(ws.sent.at(-1), JSON.stringify({ type: 1, target: "PingServer", arguments: [99] }) + RS);

        // Invoke resolved and rejected by completion (type 3).
        const okPromise = conn.invoke("GetValue", "x");
        const okFrame = JSON.parse(ws.sent.at(-1).slice(0, -1));
        ws.triggerMessage(JSON.stringify({ type: 3, invocationId: okFrame.invocationId, result: { count: 7 } }) + RS);
        assert.deepEqual(await okPromise, { count: 7 });

        const errPromise = conn.invoke("FailValue");
        const errFrame = JSON.parse(ws.sent.at(-1).slice(0, -1));
        ws.triggerMessage(JSON.stringify({ type: 3, invocationId: errFrame.invocationId, error: "Denied" }) + RS);
        await assert.rejects(errPromise, /Denied/);

        // Close frame (type 7) closes socket.
        ws.triggerMessage(JSON.stringify({ type: 7 }) + RS);
        assert.equal(ws.closed, true);
    });

    it("rejects start on negotiate failure or handshake error and rejects calls when disconnected", async () => {
        const failNegotiate = createHarness("http://localhost:5000/", async () => ({
            ok: false,
            status: 503
        }));
        const c1 = failNegotiate.api.createConnection("/hubs/overlay");
        await assert.rejects(c1.start(), /status 503/);
        await assert.rejects(c1.invoke("Test"), /not connected/);
        assert.throws(() => c1.send("Test"), /not connected/);

        const failHandshake = createHarness("http://localhost:5000/", async () => ({
            ok: true,
            status: 200,
            json: async () => ({ connectionToken: "tok" })
        }));
        const c2 = failHandshake.api.createConnection("/hubs/overlay");
        const p2 = c2.start();
        const ws2 = await failHandshake.waitForSocket(1);
        ws2.triggerOpen();
        ws2.triggerMessage(JSON.stringify({ error: "Protocol rejected" }) + RS);
        await assert.rejects(p2, /Protocol rejected/);
    });

    it("applies exponential reconnect backoff capped at 30s and stops cleanly", async () => {
        let shouldFail = false;
        const harness = createHarness("http://localhost:5000/", async () => {
            if (shouldFail) {
                return { ok: false, status: 500 };
            }
            return { ok: true, status: 200, json: async () => ({ connectionToken: "tok" }) };
        });

        const conn = harness.api.createConnection("/hubs/overlay");
        let closeCount = 0;
        let reconnectCount = 0;
        conn.onclose(() => { closeCount += 1; });
        conn.onreconnected(() => { reconnectCount += 1; });

        const startPromise = conn.start();
        const firstWs = await harness.waitForSocket(1);
        await harness.completeHandshake(firstWs);
        await startPromise;

        const pending = conn.invoke("SlowCall");
        shouldFail = true;
        firstWs.close();
        await assert.rejects(pending, /closed/);
        assert.equal(closeCount, 1);

        const expectedDelays = [1000, 2000, 4000, 8000, 16000, 30000, 30000];
        for (const expected of expectedDelays) {
            const timer = harness.timeouts.at(-1);
            assert.equal(timer.delay, expected);
            await timer.cb();
        }

        // Now allow reconnect to succeed and verify backoff resets to 1000ms.
        shouldFail = false;
        const lastTimer = harness.timeouts.at(-1);
        const reconnectWork = lastTimer.cb();
        const reconnectedWs = await harness.waitForSocket(2);
        await harness.completeHandshake(reconnectedWs);
        await reconnectWork;
        assert.equal(reconnectCount, 1);

        reconnectedWs.close();
        await Promise.resolve();
        assert.equal(harness.timeouts.at(-1).delay, 1000);

        conn.stop();
        assert.equal(harness.timeouts.at(-1).cleared, true);
    });
});
