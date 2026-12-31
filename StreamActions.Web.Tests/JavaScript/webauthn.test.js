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

const SOURCE_PATH = path.resolve(__dirname, "..", "..", "StreamActions.Web", "wwwroot", "js", "webauthn.js");
const SOURCE = fs.readFileSync(SOURCE_PATH, "utf8");

function createHarness(options) {
    const opts = options || {};
    const assignedUrls = [];
    const fetchCalls = [];
    const elementsById = opts.elementsById || new Map();
    const clickHandlers = [];

    const windowObj = {
        location: {
            assign: (url) => assignedUrls.push(url)
        },
        PublicKeyCredential: opts.hasWebAuthn === false ? undefined : {
            parseCreationOptionsFromJSON: (raw) => ({ parsedCreation: raw }),
            parseRequestOptionsFromJSON: (raw) => ({ parsedRequest: raw })
        }
    };

    const navigator = {
        credentials: opts.hasWebAuthn === false ? undefined : {
            create: opts.createCredential || (async () => null),
            get: opts.getCredential || (async () => null)
        }
    };

    const document = {
        getElementById: (id) => elementsById.get(id) || null,
        querySelector: opts.querySelector || (() => null),
        addEventListener: (type, handler) => {
            if (type === "click") {
                clickHandlers.push(handler);
            }
        }
    };

    const context = vm.createContext({
        window: windowObj,
        navigator,
        document,
        PublicKeyCredential: windowObj.PublicKeyCredential,
        fetch: async (url, init) => {
            fetchCalls.push({ url, init });
            return opts.fetchImpl(url, init);
        },
        btoa: (binary) => Buffer.from(binary, "binary").toString("base64"),
        Uint8Array,
        JSON,
        encodeURIComponent,
        Error,
        String
    });

    vm.runInContext(SOURCE, context, { filename: "webauthn.js" });

    return {
        api: windowObj.streamActionsWebAuthn,
        assignedUrls,
        fetchCalls,
        clickHandlers
    };
}

function createResponse(ok, payload) {
    return {
        ok,
        text: async () => typeof payload === "string" ? payload : JSON.stringify(payload),
        json: async () => payload
    };
}

describe("webauthn.js", () => {
    it("reports missing WebAuthn support and updates error element on verification/login", async () => {
        const errEl = { textContent: "", hidden: true };
        const harness = createHarness({
            hasWebAuthn: false,
            elementsById: new Map([["mfa-err", errEl]])
        });

        await assert.rejects(harness.api.registerPasskey("Key", "/done"), /not supported/);

        await assert.rejects(harness.api.verifyPasskey("/done", "mfa-err", "ws-1"), /not supported/);
        assert.equal(errEl.textContent, "WebAuthn passkeys are not supported by this browser.");
        assert.equal(errEl.hidden, false);

        errEl.textContent = "";
        errEl.hidden = true;
        await assert.rejects(harness.api.loginWithPasskey("/home", "mfa-err"), /not supported/);
        assert.equal(errEl.textContent, "WebAuthn passkeys are not supported by this browser.");
        assert.equal(errEl.hidden, false);
    });

    it("serializes creation credentials with base64url fallback encoding and registers passkey", async () => {
        const harness = createHarness({
            createCredential: async () => ({
                id: "cred-1",
                rawId: new Uint8Array([0xfb, 0xff, 0xfe, 0x61]).buffer,
                type: "public-key",
                authenticatorAttachment: "platform",
                getClientExtensionResults: () => ({ credProps: { rk: true } }),
                response: {
                    clientDataJSON: new Uint8Array([0x01, 0x02]).buffer,
                    attestationObject: new Uint8Array([0xfb, 0xef]).buffer,
                    getTransports: () => ["internal"]
                }
            }),
            fetchImpl: async (url) => {
                if (url === "/auth/mfa/passkey/create-options") {
                    return createResponse(true, { challenge: "abc" });
                }
                return createResponse(true, { ok: true });
            }
        });

        const result = await harness.api.registerPasskey("  Laptop  ", "");
        assert.deepEqual(result, { ok: true });
        assert.deepEqual(harness.assignedUrls, ["/account/mfa"]);

        const registerBody = JSON.parse(harness.fetchCalls[1].init.body);
        assert.equal(registerBody.name, "Laptop");
        assert.equal(registerBody.returnUrl, null);
        const cred = JSON.parse(registerBody.credentialJson);
        assert.equal(cred.rawId, "-__-YQ");
        assert.equal(cred.response.clientDataJSON, "AQI");
        assert.equal(cred.response.attestationObject, "--8");
        assert.equal(/[+/=]/.test(cred.rawId), false);
        assert.deepEqual(cred.response.transports, ["internal"]);
        assert.deepEqual(cred.clientExtensionResults, { credProps: { rk: true } });
    });

    it("serializes assertion credentials with fallback serializer and passes workspaceId on verifyPasskey", async () => {
        const harness = createHarness({
            getCredential: async () => ({
                id: "cred-2",
                rawId: new Uint8Array([0x61]).buffer,
                type: "public-key",
                response: {
                    clientDataJSON: new Uint8Array([0x62]).buffer,
                    authenticatorData: new Uint8Array([0x63]).buffer,
                    signature: new Uint8Array([0xfb, 0xff]).buffer,
                    userHandle: null
                }
            }),
            fetchImpl: async (url) => {
                if (url.startsWith("/auth/mfa/passkey/request-options")) {
                    return createResponse(true, { challenge: "xyz" });
                }
                return createResponse(true, { returnUrl: "/after-verify" });
            }
        });

        await harness.api.verifyPasskey("/fallback", null, " ws 1 ");
        assert.equal(harness.fetchCalls[0].url, "/auth/mfa/passkey/request-options?workspaceId=ws%201");
        assert.deepEqual(harness.assignedUrls, ["/after-verify"]);

        const verifyBody = JSON.parse(harness.fetchCalls[1].init.body);
        const cred = JSON.parse(verifyBody.credentialJson);
        assert.equal(cred.rawId, "YQ");
        assert.equal(cred.response.clientDataJSON, "Yg");
        assert.equal(cred.response.authenticatorData, "Yw");
        assert.equal(cred.response.signature, "-_8");
        assert.equal(cred.response.userHandle, null);
    });

    it("uses credential.toJSON and handles JSON redirects and error extraction in loginWithPasskey", async () => {
        const redirectHarness = createHarness({
            fetchImpl: async () => createResponse(false, { redirectUrl: "/mfa/step-up" })
        });
        const redirectedResult = await redirectHarness.api.loginWithPasskey("/home", null);
        assert.equal(redirectedResult, null);
        assert.deepEqual(redirectHarness.assignedUrls, ["/mfa/step-up"]);

        const jsonErrorHarness = createHarness({
            fetchImpl: async () => createResponse(false, { error: "locked" })
        });
        await assert.rejects(jsonErrorHarness.api.loginWithPasskey("/home", null), /\{"error":"locked"\}/);

        const emptyErrorHarness = createHarness({
            fetchImpl: async () => createResponse(false, "   ")
        });
        await assert.rejects(emptyErrorHarness.api.loginWithPasskey("/home", null), /Failed to obtain passkey sign-in options\./);

        const successHarness = createHarness({
            getCredential: async () => ({ toJSON: () => ({ id: "json-cred" }) }),
            fetchImpl: async (url) => url === "/auth/passkey/request-options"
                ? createResponse(true, { challenge: "c" })
                : createResponse(true, {})
        });
        await successHarness.api.loginWithPasskey("/dashboard", null);
        assert.deepEqual(successHarness.assignedUrls, ["/dashboard"]);
        const body = JSON.parse(successHarness.fetchCalls[1].init.body);
        assert.deepEqual(JSON.parse(body.credentialJson), { id: "json-cred" });
    });

    it("extracts trimmed error messages or fallbacks for TOTP enrollment endpoints", async () => {
        const errHarness = createHarness({
            fetchImpl: async (url) => {
                if (url === "/auth/mfa/totp/enroll/begin") {
                    return createResponse(false, "  rate limited  ");
                }
                return {
                    ok: false,
                    text: async () => {
                        throw new Error("stream error");
                    }
                };
            }
        });
        await assert.rejects(errHarness.api.beginTotpEnrollment(), /^Error: rate limited$/);
        await assert.rejects(errHarness.api.confirmTotpEnrollment("123456"), /Invalid TOTP verification code\./);

        const okHarness = createHarness({
            fetchImpl: async () => createResponse(true, { enrolled: true })
        });
        assert.deepEqual(await okHarness.api.beginTotpEnrollment(), { enrolled: true });
        assert.deepEqual(await okHarness.api.confirmTotpEnrollment("654321"), { enrolled: true });
        assert.deepEqual(JSON.parse(okHarness.fetchCalls[1].init.body), { code: "654321" });
    });

    it("toggles MFA method forms, clears code inputs, updates aria-expanded, focuses input, and delegates clicks", () => {
        const makeInput = (initial) => ({
            value: initial,
            focused: false,
            focus() { this.focused = true; }
        });
        const makeToggle = () => {
            const attrs = new Map();
            return {
                setAttribute: (k, v) => attrs.set(k, String(v)),
                getAttribute: (k) => attrs.get(k) || null
            };
        };

        const totpInput = makeInput("111111");
        const recoveryInput = makeInput("aaaa-bbbb");
        const totpForm = { hidden: false, querySelector: () => totpInput };
        const recoveryForm = { hidden: true, querySelector: () => recoveryInput };
        const totpToggle = makeToggle();
        const recoveryToggle = makeToggle();

        const container = {
            querySelector: (sel) => {
                if (sel.includes("data-mfa-totp]")) return totpForm;
                if (sel.includes("data-mfa-recovery]")) return recoveryForm;
                if (sel.includes("data-mfa-toggle-totp")) return totpToggle;
                if (sel.includes("data-mfa-toggle-recovery")) return recoveryToggle;
                return null;
            },
            querySelectorAll: () => [totpInput, recoveryInput]
        };

        const harness = createHarness({
            querySelector: (sel) => sel === "#mfa-box" ? container : null
        });

        // Missing container is a no-op.
        harness.api.showMfaMethod("#missing", "recovery");
        assert.equal(totpForm.hidden, false);

        // Delegated click switches to recovery.
        const trigger = {
            getAttribute: (name) => name === "data-mfa-container" ? "#mfa-box" : "recovery"
        };
        harness.clickHandlers[0]({
            target: {
                closest: (sel) => sel === "[data-mfa-target-method]" ? trigger : null
            }
        });

        assert.equal(totpInput.value, "");
        assert.equal(recoveryInput.value, "");
        assert.equal(totpForm.hidden, true);
        assert.equal(recoveryForm.hidden, false);
        assert.equal(totpToggle.getAttribute("aria-expanded"), "false");
        assert.equal(recoveryToggle.getAttribute("aria-expanded"), "true");
        assert.equal(recoveryInput.focused, true);

        recoveryInput.focused = false;
        harness.api.showMfaMethod("#mfa-box", "totp");
        assert.equal(totpForm.hidden, false);
        assert.equal(recoveryForm.hidden, true);
        assert.equal(totpToggle.getAttribute("aria-expanded"), "true");
        assert.equal(recoveryToggle.getAttribute("aria-expanded"), "false");
        assert.equal(totpInput.focused, true);
    });
});
