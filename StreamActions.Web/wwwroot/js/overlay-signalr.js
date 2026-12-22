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

    const RECORD_SEPARATOR = "\x1e";
    const KEEP_ALIVE_MS = 15000;
    const BASE_RECONNECT_MS = 1000;
    const MAX_RECONNECT_MS = 30000;

    function toWebSocketUrl(hubUrl, connectionToken) {
        const resolved = new URL(hubUrl, globalScope.location.href);
        resolved.protocol = resolved.protocol === "https:" ? "wss:" : "ws:";
        if (connectionToken) {
            resolved.searchParams.set("id", connectionToken);
        }
        return resolved.toString();
    }

    function createConnection(hubUrl) {
        const handlers = new Map();
        const pendingInvocations = new Map();
        let closeCallbacks = [];
        let reconnectedCallbacks = [];
        let ws = null;
        let nextInvocationId = 1;
        let keepAliveTimer = null;
        let reconnectTimer = null;
        let reconnectAttempt = 0;
        let stopped = false;
        let hasConnectedOnce = false;

        function clearTimers() {
            if (keepAliveTimer !== null) {
                globalScope.clearInterval(keepAliveTimer);
                keepAliveTimer = null;
            }
            if (reconnectTimer !== null) {
                globalScope.clearTimeout(reconnectTimer);
                reconnectTimer = null;
            }
        }

        function rejectAllPending(reason) {
            pendingInvocations.forEach(function (entry) {
                entry.reject(reason);
            });
            pendingInvocations.clear();
        }

        function sendFrame(payload) {
            if (!ws || ws.readyState !== WebSocket.OPEN) {
                throw new Error("SignalR WebSocket is not connected.");
            }
            ws.send(JSON.stringify(payload) + RECORD_SEPARATOR);
        }

        function dispatchInvocation(target, args) {
            if (!target) {
                return;
            }
            const list = handlers.get(target.toLowerCase());
            if (!list) {
                return;
            }
            for (let i = 0; i < list.length; i++) {
                try {
                    list[i].apply(null, args || []);
                } catch (_err) {
                    // Isolate individual client handler failures.
                }
            }
        }

        function handleMessageData(rawText) {
            const frames = String(rawText).split(RECORD_SEPARATOR);
            for (let i = 0; i < frames.length; i++) {
                const frame = frames[i];
                if (!frame) {
                    continue;
                }
                let msg;
                try {
                    msg = JSON.parse(frame);
                } catch (_err) {
                    continue;
                }

                if (msg.type === 1) {
                    dispatchInvocation(msg.target, msg.arguments);
                } else if (msg.type === 3 && msg.invocationId) {
                    const pending = pendingInvocations.get(msg.invocationId);
                    if (pending) {
                        pendingInvocations.delete(msg.invocationId);
                        if (msg.error) {
                            pending.reject(new Error(msg.error));
                        } else {
                            pending.resolve(msg.result);
                        }
                    }
                } else if (msg.type === 7) {
                    if (ws) {
                        ws.close();
                    }
                }
            }
        }

        async function negotiateAndConnect() {
            const negotiateUrl = new URL(hubUrl + "/negotiate", globalScope.location.href);
            negotiateUrl.searchParams.set("negotiateVersion", "1");

            const response = await fetch(negotiateUrl.toString(), {
                method: "POST",
                credentials: "same-origin"
            });

            if (!response.ok) {
                throw new Error("SignalR negotiate failed with status " + response.status);
            }

            const negotiatePayload = await response.json();
            const token = negotiatePayload.connectionToken || negotiatePayload.connectionId;
            const socketUrl = toWebSocketUrl(hubUrl, token);

            return new Promise(function (resolve, reject) {
                let handshakeCompleted = false;
                const socket = new WebSocket(socketUrl);
                ws = socket;

                socket.onopen = function () {
                    socket.send(JSON.stringify({ protocol: "json", version: 1 }) + RECORD_SEPARATOR);
                };

                socket.onmessage = function (event) {
                    if (!handshakeCompleted) {
                        const text = String(event.data || "");
                        const sepIndex = text.indexOf(RECORD_SEPARATOR);
                        const handshakeFrame = sepIndex >= 0 ? text.slice(0, sepIndex) : text;
                        let handshakeResponse = {};
                        try {
                            handshakeResponse = JSON.parse(handshakeFrame || "{}");
                        } catch (_err) {
                            handshakeResponse = { error: "Invalid SignalR handshake response." };
                        }

                        if (handshakeResponse.error) {
                            socket.close();
                            reject(new Error(handshakeResponse.error));
                            return;
                        }

                        handshakeCompleted = true;
                        reconnectAttempt = 0;
                        keepAliveTimer = globalScope.setInterval(function () {
                            if (ws && ws.readyState === WebSocket.OPEN) {
                                try {
                                    ws.send(JSON.stringify({ type: 6 }) + RECORD_SEPARATOR);
                                } catch (_err) {
                                    // Ignore ping errors on closing socket.
                                }
                            }
                        }, KEEP_ALIVE_MS);

                        resolve();

                        if (sepIndex >= 0 && sepIndex + 1 < text.length) {
                            handleMessageData(text.slice(sepIndex + 1));
                        }
                        return;
                    }

                    handleMessageData(event.data);
                };

                socket.onerror = function () {
                    if (!handshakeCompleted) {
                        reject(new Error("SignalR WebSocket connection error."));
                    }
                };

                socket.onclose = function () {
                    clearTimers();
                    rejectAllPending(new Error("SignalR connection closed."));
                    if (!handshakeCompleted) {
                        reject(new Error("SignalR connection closed during handshake."));
                    }

                    for (let i = 0; i < closeCallbacks.length; i++) {
                        try {
                            closeCallbacks[i]();
                        } catch (_err) {
                            // Ignore listener errors.
                        }
                    }

                    if (!stopped && hasConnectedOnce) {
                        scheduleReconnect();
                    }
                };
            });
        }

        function scheduleReconnect() {
            if (stopped || reconnectTimer !== null) {
                return;
            }
            const delay = Math.min(MAX_RECONNECT_MS, BASE_RECONNECT_MS * Math.pow(2, reconnectAttempt));
            reconnectAttempt = Math.min(reconnectAttempt + 1, 10);
            reconnectTimer = globalScope.setTimeout(async function () {
                reconnectTimer = null;
                if (stopped) {
                    return;
                }
                try {
                    await negotiateAndConnect();
                    for (let i = 0; i < reconnectedCallbacks.length; i++) {
                        try {
                            await reconnectedCallbacks[i]();
                        } catch (_err) {
                            // Ignore callback errors.
                        }
                    }
                } catch (_err) {
                    scheduleReconnect();
                }
            }, delay);
        }

        return {
            on: function (methodName, callback) {
                if (!methodName || typeof callback !== "function") {
                    return;
                }
                const key = String(methodName).toLowerCase();
                if (!handlers.has(key)) {
                    handlers.set(key, []);
                }
                handlers.get(key).push(callback);
            },

            onclose: function (callback) {
                if (typeof callback === "function") {
                    closeCallbacks.push(callback);
                }
            },

            onreconnected: function (callback) {
                if (typeof callback === "function") {
                    reconnectedCallbacks.push(callback);
                }
            },

            start: async function () {
                stopped = false;
                await negotiateAndConnect();
                hasConnectedOnce = true;
            },

            invoke: function (methodName) {
                const args = Array.prototype.slice.call(arguments, 1);
                const invocationId = String(nextInvocationId++);
                return new Promise(function (resolve, reject) {
                    pendingInvocations.set(invocationId, { resolve: resolve, reject: reject });
                    try {
                        sendFrame({
                            type: 1,
                            invocationId: invocationId,
                            target: methodName,
                            arguments: args
                        });
                    } catch (err) {
                        pendingInvocations.delete(invocationId);
                        reject(err);
                    }
                });
            },

            send: function (methodName) {
                const args = Array.prototype.slice.call(arguments, 1);
                sendFrame({
                    type: 1,
                    target: methodName,
                    arguments: args
                });
            },

            stop: function () {
                stopped = true;
                clearTimers();
                rejectAllPending(new Error("SignalR client stopped."));
                if (ws) {
                    ws.close();
                    ws = null;
                }
            }
        };
    }

    globalScope.StreamActionsSignalR = {
        createConnection: createConnection
    };
})(window);
