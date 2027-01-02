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

(function () {
    "use strict";

    function triggerDownload(url) {
        if (!url || typeof url !== "string") {
            return false;
        }

        const anchor = document.createElement("a");
        anchor.href = url;
        anchor.download = "";
        anchor.rel = "noopener";
        document.body.appendChild(anchor);
        anchor.click();
        document.body.removeChild(anchor);
        return true;
    }

    function readAntiforgeryToken(formId) {
        if (formId) {
            const form = document.getElementById(formId);
            if (form) {
                const scopedInput = form.querySelector("input[name='__RequestVerificationToken']");
                if (scopedInput && scopedInput.value) {
                    return scopedInput.value;
                }
            }
        }

        const globalInput = document.querySelector("input[name='__RequestVerificationToken']");
        return globalInput && globalInput.value ? globalInput.value : "";
    }

    function uploadBackup(endpointUrl, fileInputId, formId, conflictMode, dotNetRef) {
        const input = document.getElementById(fileInputId);
        if (!input || !input.files || input.files.length === 0) {
            return Promise.resolve({
                ok: false,
                status: 0,
                json: null,
                error: "Select a .sabackup archive file before restoring."
            });
        }

        const file = input.files[0];
        const formData = new FormData();
        formData.append("conflictMode", conflictMode || "SkipExisting");
        formData.append("file", file, file.name);

        const token = readAntiforgeryToken(formId);

        return new Promise(function (resolve) {
            const xhr = new XMLHttpRequest();
            xhr.open("POST", endpointUrl, true);
            xhr.withCredentials = true;
            if (token) {
                xhr.setRequestHeader("RequestVerificationToken", token);
            }

            if (xhr.upload && dotNetRef && typeof dotNetRef.invokeMethodAsync === "function") {
                xhr.upload.addEventListener("progress", function (event) {
                    if (event.lengthComputable && event.total > 0) {
                        const percent = Math.min(100, Math.max(0, Math.round((event.loaded / event.total) * 100)));
                        dotNetRef.invokeMethodAsync("OnUploadProgress", percent).catch(function () { });
                    }
                });
            }

            xhr.addEventListener("load", function () {
                const bodyText = xhr.responseText || "";
                if (xhr.status >= 200 && xhr.status < 300) {
                    resolve({
                        ok: true,
                        status: xhr.status,
                        json: bodyText,
                        error: null
                    });
                    return;
                }

                let errorMessage = "Backup upload failed (HTTP " + xhr.status + ").";
                if (bodyText) {
                    try {
                        const parsed = JSON.parse(bodyText);
                        if (parsed && typeof parsed.error === "string" && parsed.error.length > 0) {
                            errorMessage = parsed.error;
                        }
                    } catch (_) {
                        errorMessage = bodyText;
                    }
                }

                resolve({
                    ok: false,
                    status: xhr.status,
                    json: null,
                    error: errorMessage
                });
            });

            xhr.addEventListener("error", function () {
                resolve({
                    ok: false,
                    status: 0,
                    json: null,
                    error: "Network error while uploading backup archive."
                });
            });

            xhr.send(formData);
        });
    }

    window.streamActionsBackup = {
        triggerDownload: triggerDownload,
        uploadBackup: uploadBackup
    };
})();
