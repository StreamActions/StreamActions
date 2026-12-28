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

    const DEFAULT_CHART_COLORS = [
        "#9146ff",
        "#00b5ad",
        "#f59e0b",
        "#ec4899",
        "#3b82f6",
        "#10b981",
        "#ef4444",
        "#8b5cf6"
    ];

    const SVG_NS = "http://www.w3.org/2000/svg";

    const state = {
        overlayId: "",
        workspaceId: "",
        verifierToken: null,
        isEditorPreview: false,
        snapshot: null,
        connection: null,
        botCulture: "en-US",
        direction: "ltr",
        timeZoneId: "UTC",
        isVisible: document.visibilityState !== "hidden",
        isProgramActive: true,
        customStyleSheet: null,
        timerInterval: null,
        activeAlertCleanup: null,
        pendingUnmuteReplay: null,
        hiddenLayers: new Set(),
        componentVisibilityOverrides: new Map(),
        flyingEmotesParticles: [],
        flyingEmotesRafId: null,
        cupInstances: new Map()
    };

    const VALID_CSS_CLASS_REGEX = /^[a-zA-Z_-][a-zA-Z0-9_-]*$/;

    function getMetaContent(name) {
        const el = document.querySelector('meta[name="' + name + '"]');
        return el ? el.getAttribute("content") : null;
    }

    function extractFragmentToken() {
        const hash = globalScope.location.hash || "";
        if (!hash || hash.length < 2) {
            return null;
        }
        const params = new URLSearchParams(hash.slice(1));
        return params.get("token");
    }

    function isPreviewMode() {
        const params = new URLSearchParams(globalScope.location.search || "");
        return params.get("preview") === "true" || params.get("editorPreview") === "1";
    }

    function createNumberFormatter() {
        try {
            return new Intl.NumberFormat(state.botCulture || "en-US");
        } catch (_err) {
            return new Intl.NumberFormat("en-US");
        }
    }

    function formatNumber(value) {
        return createNumberFormatter().format(Number(value) || 0);
    }

    function formatPercent(value) {
        try {
            return new Intl.NumberFormat(state.botCulture || "en-US", {
                style: "percent",
                maximumFractionDigits: 1
            }).format((Number(value) || 0) / 100);
        } catch (_err) {
            return (Number(value) || 0).toFixed(1) + "%";
        }
    }

    function formatDateTime(isoString) {
        if (!isoString) {
            return "";
        }
        try {
            return new Intl.DateTimeFormat(state.botCulture || "en-US", {
                timeZone: state.timeZoneId || "UTC",
                dateStyle: "short",
                timeStyle: "medium"
            }).format(new Date(isoString));
        } catch (_err) {
            return new Date(isoString).toISOString();
        }
    }

    function formatDurationSeconds(totalSeconds) {
        const clamped = Math.trunc(Number(totalSeconds) || 0);
        const sign = clamped < 0 ? "-" : "";
        const abs = Math.abs(clamped);
        const hours = Math.floor(abs / 3600);
        const minutes = Math.floor((abs % 3600) / 60);
        const seconds = abs % 60;
        const pad = function (n) { return n < 10 ? "0" + n : String(n); };
        return sign + pad(hours) + ":" + pad(minutes) + ":" + pad(seconds);
    }

    function parseConfig(configJson) {
        if (!configJson) {
            return {};
        }
        try {
            const parsed = JSON.parse(configJson);
            return parsed && typeof parsed === "object" ? parsed : {};
        } catch (_err) {
            return {};
        }
    }

    function applyLocalization(botCulture, direction, timeZoneId) {
        state.botCulture = botCulture || "en-US";
        state.direction = direction || "ltr";
        state.timeZoneId = timeZoneId || "UTC";
        document.documentElement.lang = state.botCulture;
        document.documentElement.dir = state.direction;
    }

    function applySanitizedCss(snapshot) {
        const parts = [];
        if (snapshot.sanitizedCanvasCss) {
            parts.push(snapshot.sanitizedCanvasCss);
        }
        if (snapshot.scopedComponentCss) {
            const keys = Object.keys(snapshot.scopedComponentCss);
            for (let i = 0; i < keys.length; i++) {
                const css = snapshot.scopedComponentCss[keys[i]];
                if (css) {
                    parts.push(css);
                }
            }
        }
        const combined = parts.join("\n");

        if (typeof globalScope.CSSStyleSheet === "function" && Array.isArray(document.adoptedStyleSheets)) {
            if (!state.customStyleSheet) {
                state.customStyleSheet = new globalScope.CSSStyleSheet();
                document.adoptedStyleSheets = document.adoptedStyleSheets.concat([state.customStyleSheet]);
            }
            state.customStyleSheet.replaceSync(combined);
        }
    }

    function updateCanvasScale() {
        const root = document.getElementById("overlay-root");
        const canvas = document.getElementById("overlay-canvas");
        if (!root || !canvas || !state.snapshot) {
            return;
        }

        const scalingMode = state.snapshot.scalingMode === 1 || state.snapshot.scalingMode === "Native1To1"
            ? "Native1To1"
            : "ProportionalFit";
        root.setAttribute("data-scaling-mode", scalingMode);

        if (scalingMode === "Native1To1") {
            canvas.style.transform = "none";
            return;
        }

        const vw = globalScope.innerWidth || document.documentElement.clientWidth || state.snapshot.width;
        const vh = globalScope.innerHeight || document.documentElement.clientHeight || state.snapshot.height;
        const scaleX = vw / Math.max(1, state.snapshot.width);
        const scaleY = vh / Math.max(1, state.snapshot.height);
        const scale = Math.min(scaleX, scaleY);
        canvas.style.transform = "scale(" + scale.toFixed(6) + ")";
    }

    function isComponentEffectivelyVisible(comp) {
        if (state.componentVisibilityOverrides.has(comp.id)) {
            return Boolean(state.componentVisibilityOverrides.get(comp.id));
        }
        if (comp.layerGroupId && state.hiddenLayers.has(comp.layerGroupId)) {
            return false;
        }
        return comp.isVisible !== false;
    }

    function createSvgElement(tag, attrs) {
        const el = document.createElementNS(SVG_NS, tag);
        if (attrs) {
            const keys = Object.keys(attrs);
            for (let i = 0; i < keys.length; i++) {
                el.setAttribute(keys[i], String(attrs[keys[i]]));
            }
        }
        return el;
    }

    function buildPollChartElement(poll) {
        const section = document.createElement("section");
        section.className = "sa-poll-chart";
        section.setAttribute("data-poll-id", poll.pollId);

        const header = document.createElement("div");
        header.className = "sa-poll-chart-header";

        const title = document.createElement("h3");
        title.className = "sa-poll-chart-title";
        title.textContent = poll.title || "Poll";
        header.appendChild(title);

        if (poll.status === 2 || poll.status === "Locked") {
            const badge = document.createElement("span");
            badge.className = "sa-poll-locked-badge";
            badge.textContent = "Locked";
            header.appendChild(badge);
        }

        section.appendChild(header);

        if (!poll.resultsVisible) {
            const hiddenMsg = document.createElement("p");
            hiddenMsg.className = "sa-poll-chart-hidden";
            hiddenMsg.textContent = "Results will be revealed when the poll closes.";
            section.appendChild(hiddenMsg);
            return section;
        }

        const options = poll.options || [];
        if (options.length === 0) {
            const empty = document.createElement("p");
            empty.textContent = "No options available.";
            section.appendChild(empty);
            return section;
        }

        const displayType = poll.displayType;
        const isPie = displayType === 1 || displayType === "PieChart";
        const isDonut = displayType === 2 || displayType === "DonutChart";

        if (!isPie && !isDonut) {
            const list = document.createElement("ul");
            list.className = "sa-poll-chart-bars";
            list.setAttribute("data-poll-chart-type", "bar");

            for (let i = 0; i < options.length; i++) {
                const opt = options[i];
                const color = DEFAULT_CHART_COLORS[i % DEFAULT_CHART_COLORS.length];

                const li = document.createElement("li");
                li.className = "sa-poll-chart-bar-item";

                const rowHeader = document.createElement("div");
                rowHeader.className = "sa-poll-chart-bar-header";

                const labelWrap = document.createElement("span");
                labelWrap.className = "sa-poll-chart-bar-label";
                const swatch = createSvgElement("svg", { class: "sa-poll-chart-swatch", viewBox: "0 0 12 12", "aria-hidden": "true" });
                swatch.appendChild(createSvgElement("rect", { width: 12, height: 12, rx: 3, fill: color }));
                labelWrap.appendChild(swatch);

                const labelText = document.createElement("span");
                labelText.textContent = opt.label;
                labelWrap.appendChild(labelText);
                rowHeader.appendChild(labelWrap);

                if (poll.showVoteCount || poll.showVotePercent) {
                    const metrics = document.createElement("span");
                    metrics.className = "sa-poll-chart-bar-value";
                    metrics.textContent = formatPollMetrics(opt.voteCount, opt.votePercent, poll.showVoteCount, poll.showVotePercent);
                    rowHeader.appendChild(metrics);
                }

                li.appendChild(rowHeader);

                const barSvg = createSvgElement("svg", { class: "sa-poll-chart-bar-svg", viewBox: "0 0 100 8", preserveAspectRatio: "none" });
                barSvg.appendChild(createSvgElement("rect", { x: 0, y: 0, width: 100, height: 8, rx: 4, class: "sa-poll-chart-bar-track" }));
                if (opt.votePercent > 0) {
                    barSvg.appendChild(createSvgElement("rect", { x: 0, y: 0, width: Math.min(100, Math.max(0, opt.votePercent)).toFixed(2), height: 8, rx: 4, fill: color }));
                }
                li.appendChild(barSvg);
                list.appendChild(li);
            }

            section.appendChild(list);
            return section;
        }

        const circular = document.createElement("div");
        circular.className = "sa-poll-chart-circular";
        circular.setAttribute("data-poll-chart-type", isDonut ? "donut" : "pie");

        const svg = createSvgElement("svg", { class: "sa-poll-chart-svg", viewBox: "0 0 200 200", role: "img" });
        const nonZero = options.filter(function (o) { return (o.voteCount || 0) > 0; });
        const totalVotes = poll.totalVotes || 0;

        if (totalVotes <= 0 || nonZero.length === 0) {
            if (isDonut) {
                svg.appendChild(createSvgElement("circle", { cx: 100, cy: 100, r: 70, fill: "none", "stroke-width": 36, class: "sa-poll-chart-empty-stroke" }));
            } else {
                svg.appendChild(createSvgElement("circle", { cx: 100, cy: 100, r: 88, class: "sa-poll-chart-empty-ring" }));
            }
        } else if (nonZero.length === 1) {
            const idx = options.indexOf(nonZero[0]);
            const singleColor = DEFAULT_CHART_COLORS[idx % DEFAULT_CHART_COLORS.length];
            if (isDonut) {
                svg.appendChild(createSvgElement("circle", { cx: 100, cy: 100, r: 70, fill: "none", stroke: singleColor, "stroke-width": 36 }));
            } else {
                svg.appendChild(createSvgElement("circle", { cx: 100, cy: 100, r: 88, fill: singleColor }));
            }
        } else {
            let angle = -Math.PI / 2;
            const outerR = 88;
            const innerR = 52;
            for (let i = 0; i < options.length; i++) {
                const slice = options[i];
                if ((slice.voteCount || 0) <= 0) {
                    continue;
                }
                const color = DEFAULT_CHART_COLORS[i % DEFAULT_CHART_COLORS.length];
                const sweep = (slice.voteCount / totalVotes) * 2 * Math.PI;
                const endAngle = angle + sweep;
                const largeArc = sweep > Math.PI ? 1 : 0;

                const ox1 = 100 + outerR * Math.cos(angle);
                const oy1 = 100 + outerR * Math.sin(angle);
                const ox2 = 100 + outerR * Math.cos(endAngle);
                const oy2 = 100 + outerR * Math.sin(endAngle);

                let d;
                if (isDonut) {
                    const ix2 = 100 + innerR * Math.cos(endAngle);
                    const iy2 = 100 + innerR * Math.sin(endAngle);
                    const ix1 = 100 + innerR * Math.cos(angle);
                    const iy1 = 100 + innerR * Math.sin(angle);
                    d = "M " + ox1.toFixed(3) + " " + oy1.toFixed(3) +
                        " A " + outerR + " " + outerR + " 0 " + largeArc + " 1 " + ox2.toFixed(3) + " " + oy2.toFixed(3) +
                        " L " + ix2.toFixed(3) + " " + iy2.toFixed(3) +
                        " A " + innerR + " " + innerR + " 0 " + largeArc + " 0 " + ix1.toFixed(3) + " " + iy1.toFixed(3) + " Z";
                } else {
                    d = "M 100 100 L " + ox1.toFixed(3) + " " + oy1.toFixed(3) +
                        " A " + outerR + " " + outerR + " 0 " + largeArc + " 1 " + ox2.toFixed(3) + " " + oy2.toFixed(3) + " Z";
                }
                svg.appendChild(createSvgElement("path", { d: d, fill: color }));
                angle = endAngle;
            }
        }

        if (isDonut && poll.showVoteCount) {
            const valText = createSvgElement("text", { x: 100, y: 96, "text-anchor": "middle", class: "sa-poll-chart-center-value" });
            valText.textContent = formatNumber(totalVotes);
            svg.appendChild(valText);

            const lblText = createSvgElement("text", { x: 100, y: 114, "text-anchor": "middle", class: "sa-poll-chart-center-label" });
            lblText.textContent = totalVotes === 1 ? "vote" : "votes";
            svg.appendChild(lblText);
        }

        circular.appendChild(svg);

        const legend = document.createElement("ul");
        legend.className = "sa-poll-chart-legend";
        for (let i = 0; i < options.length; i++) {
            const opt = options[i];
            const color = DEFAULT_CHART_COLORS[i % DEFAULT_CHART_COLORS.length];
            const li = document.createElement("li");
            li.className = "sa-poll-chart-legend-item";

            const swatch = createSvgElement("svg", { class: "sa-poll-chart-swatch", viewBox: "0 0 12 12", "aria-hidden": "true" });
            swatch.appendChild(createSvgElement("rect", { width: 12, height: 12, rx: 3, fill: color }));
            li.appendChild(swatch);

            const lbl = document.createElement("span");
            lbl.textContent = opt.label;
            li.appendChild(lbl);

            if (poll.showVoteCount || poll.showVotePercent) {
                const meta = document.createElement("span");
                meta.className = "sa-poll-chart-legend-meta";
                meta.textContent = formatPollMetrics(opt.voteCount, opt.votePercent, poll.showVoteCount, poll.showVotePercent);
                li.appendChild(meta);
            }
            legend.appendChild(li);
        }

        circular.appendChild(legend);
        section.appendChild(circular);
        return section;
    }

    function formatPollMetrics(votes, percent, showCount, showPercent) {
        if (showCount && showPercent) {
            return formatNumber(votes) + " (" + formatPercent(percent) + ")";
        }
        if (showCount) {
            return formatNumber(votes);
        }
        if (showPercent) {
            return formatPercent(percent);
        }
        return "";
    }

    function renderComponentContent(comp, container) {
        const cfg = parseConfig(comp.configJson);
        const type = (comp.componentType || "").toLowerCase();

        if (type === "alert_box") {
            const alertHost = document.createElement("div");
            alertHost.className = "sa-alert-container";
            alertHost.setAttribute("data-alert-host", "true");
            container.appendChild(alertHost);
            return;
        }

        if (type === "countdown_timer") {
            const timers = (state.snapshot && state.snapshot.countdownTimers) || [];
            const match = cfg.timerId
                ? timers.find(function (t) { return t.timerId === cfg.timerId; })
                : timers[0];

            const card = document.createElement("div");
            card.className = "sa-card sa-timer-card";

            if (cfg.showLabel !== false) {
                const lbl = document.createElement("div");
                lbl.className = "sa-timer-label";
                lbl.textContent = match ? match.name : (comp.name || "Countdown");
                card.appendChild(lbl);
            }

            const val = document.createElement("div");
            val.className = "sa-timer-value";
            val.setAttribute("data-timer-id", match ? match.timerId : "");
            val.textContent = match ? (match.formattedRemaining || formatDurationSeconds(match.remainingSeconds)) : "00:00:00";
            card.appendChild(val);
            container.appendChild(card);
            return;
        }

        if (type === "animated_counter") {
            const counters = (state.snapshot && state.snapshot.counters) || [];
            const targetName = cfg.counterName || "";
            const match = targetName
                ? counters.find(function (c) { return (c.counterName || "").toLowerCase() === targetName.toLowerCase(); })
                : counters[0];

            const card = document.createElement("div");
            card.className = "sa-card sa-counter-card";

            const lbl = document.createElement("div");
            lbl.className = "sa-timer-label";
            lbl.textContent = match ? match.counterName : (targetName || comp.name || "Counter");
            card.appendChild(lbl);

            const odometer = document.createElement("div");
            odometer.className = "sa-counter-odometer";
            odometer.setAttribute("data-counter-name", match ? match.counterName : targetName);
            odometer.textContent = (cfg.prefix || "") + formatNumber(match ? match.currentValue : 0) + (cfg.suffix || "");
            card.appendChild(odometer);
            container.appendChild(card);
            return;
        }

        if (type === "poll_prediction") {
            const polls = (state.snapshot && state.snapshot.polls) || [];
            const match = cfg.pollId
                ? polls.find(function (p) { return p.pollId === cfg.pollId; })
                : polls.find(function (p) { return p.isPrimary; }) || polls[0];

            if (!match) {
                if (cfg.hideWhenInactive !== true) {
                    const emptyCard = document.createElement("div");
                    emptyCard.className = "sa-card";
                    emptyCard.textContent = "No active poll.";
                    container.appendChild(emptyCard);
                }
                return;
            }

            container.appendChild(buildPollChartElement(match));
            return;
        }

        if (type === "viewer_queue") {
            const queues = (state.snapshot && state.snapshot.queues) || [];
            const match = cfg.queueId
                ? queues.find(function (q) { return q.queueId === cfg.queueId; })
                : queues.find(function (q) { return q.isPrimary; }) || queues[0];

            const card = document.createElement("div");
            card.className = "sa-card";
            const heading = document.createElement("div");
            heading.className = "sa-poll-chart-title";
            heading.textContent = match ? match.title + " (" + formatNumber(match.waitingCount) + ")" : "Viewer Queue";
            card.appendChild(heading);

            if (match && match.entries && match.entries.length > 0) {
                const maxEntries = cfg.maxVisibleEntries || 10;
                const ul = document.createElement("ul");
                ul.className = "sa-poll-chart-legend";
                for (let i = 0; i < Math.min(maxEntries, match.entries.length); i++) {
                    const li = document.createElement("li");
                    li.textContent = (cfg.showPosition !== false ? "#" + formatNumber(match.entries[i].position) + " " : "") + match.entries[i].displayName;
                    ul.appendChild(li);
                }
                card.appendChild(ul);
            }
            container.appendChild(card);
            return;
        }

        if (type === "raffle_giveaway") {
            const raffles = (state.snapshot && state.snapshot.raffles) || [];
            const match = cfg.raffleId
                ? raffles.find(function (r) { return r.raffleId === cfg.raffleId; })
                : raffles.find(function (r) { return r.isPrimary; }) || raffles[0];

            const card = document.createElement("div");
            card.className = "sa-card";
            const title = document.createElement("div");
            title.className = "sa-poll-chart-title";
            title.textContent = match ? match.title : "Giveaway";
            card.appendChild(title);

            const meta = document.createElement("div");
            meta.className = "sa-now-playing-meta";
            if (match) {
                meta.textContent = (match.keyword ? "Type " + match.keyword + " | " : "") +
                    formatNumber(match.entryCount) + " entries" +
                    (match.latestWinnerDisplayName ? " | Winner: " + match.latestWinnerDisplayName : "");
            } else {
                meta.textContent = "No active giveaway";
            }
            card.appendChild(meta);
            container.appendChild(card);
            return;
        }

        if (type === "now_playing") {
            const np = state.snapshot && state.snapshot.nowPlaying;
            if (!np && cfg.hideWhenEmpty !== false) {
                return;
            }
            const card = document.createElement("div");
            card.className = "sa-card sa-now-playing-card";
            const title = document.createElement("div");
            title.className = "sa-now-playing-title";
            title.textContent = np ? np.title : "Nothing playing";
            card.appendChild(title);

            if (np) {
                const meta = document.createElement("div");
                meta.className = "sa-now-playing-meta";
                meta.textContent = np.channelTitle +
                    (cfg.showRequester !== false && np.requesterDisplayName ? " | Requested by " + np.requesterDisplayName : "");
                card.appendChild(meta);
            }
            container.appendChild(card);
            return;
        }

        if (type === "goal_bar") {
            const card = document.createElement("div");
            card.className = "sa-card";
            const current = Number(cfg.currentValue) || 0;
            const target = Math.max(1, Number(cfg.targetValue) || 100);
            const pct = Math.min(100, Math.max(0, (current / target) * 100));

            const label = document.createElement("div");
            label.className = "sa-poll-chart-bar-header";
            label.textContent = (comp.name || "Goal") + ": " + formatNumber(current) + " / " + formatNumber(target);
            card.appendChild(label);

            const track = document.createElement("div");
            track.className = "sa-goal-bar-track";
            const fill = document.createElement("div");
            fill.className = "sa-goal-bar-fill";
            fill.style.width = pct.toFixed(1) + "%";
            if (cfg.barColor) {
                fill.style.background = cfg.barColor;
            }
            track.appendChild(fill);
            card.appendChild(track);
            container.appendChild(card);
            return;
        }

        if (type === "image_gif" && cfg.mediaAssetId) {
            const img = document.createElement("img");
            img.className = "sa-media-element sa-media-fit-" + (cfg.fitMode || "contain");
            img.src = "/overlay/" + encodeURIComponent(state.overlayId) + "/media/" + encodeURIComponent(cfg.mediaAssetId);
            img.alt = cfg.altText || "";
            container.appendChild(img);
            return;
        }

        if (type === "looping_video" && cfg.mediaAssetId) {
            const video = document.createElement("video");
            video.className = "sa-media-element sa-media-fit-" + (cfg.fitMode || "cover");
            video.src = "/overlay/" + encodeURIComponent(state.overlayId) + "/media/" + encodeURIComponent(cfg.mediaAssetId);
            video.loop = cfg.loop !== false;
            video.muted = cfg.muted !== false;
            video.autoplay = true;
            video.playsInline = true;
            container.appendChild(video);
            return;
        }

        if (type === "shape_box") {
            const box = document.createElement("div");
            box.className = "sa-shape-box";
            if (cfg.fillColor) {
                box.style.backgroundColor = cfg.fillColor;
            }
            if (cfg.borderColor) {
                box.style.borderStyle = "solid";
                box.style.borderColor = cfg.borderColor;
                box.style.borderWidth = (Number(cfg.borderWidthPx) || 0) + "px";
            }
            if (cfg.borderRadiusPx !== undefined) {
                box.style.borderRadius = (Number(cfg.borderRadiusPx) || 0) + "px";
            }
            container.appendChild(box);
            return;
        }

        if (type === "text_label") {
            const label = document.createElement("div");
            label.className = "sa-card";
            label.style.textAlign = cfg.textAlign || "left";
            if (cfg.fontSizePx) {
                label.style.fontSize = cfg.fontSizePx + "px";
            }
            if (cfg.color) {
                label.style.color = cfg.color;
            }
            label.textContent = comp.textTemplate || comp.name || "";
            container.appendChild(label);
            return;
        }

        if (type === "raid_clip_player") {
            const clipHost = document.createElement("div");
            clipHost.className = "sa-alert-container";
            clipHost.setAttribute("data-raid-clip-host", "true");
            container.appendChild(clipHost);
            return;
        }

        if (type === "flying_emotes") {
            const emoteHost = document.createElement("div");
            emoteHost.className = "sa-flying-emotes-host";
            emoteHost.setAttribute("data-flying-emotes-host", "true");
            emoteHost.setAttribute("data-component-id", comp.id || "");
            container.appendChild(emoteHost);
            return;
        }

        if (type === "bits_cup") {
            const cupSlug = (cfg.cupSlug || "default").toLowerCase();
            const cupHost = document.createElement("div");
            cupHost.className = "sa-bits-cup-host";
            cupHost.setAttribute("data-bits-cup-host", "true");
            cupHost.setAttribute("data-cup-slug", cupSlug);
            container.appendChild(cupHost);

            if (globalScope.StreamActionsCupPhysics) {
                const cupInstance = globalScope.StreamActionsCupPhysics.createCup(cupHost, {
                    overlayId: state.overlayId,
                    cupSlug: cupSlug,
                    containerPreset: cfg.cupShape || cfg.containerPreset || "pint",
                    maxActiveBodies: Number(cfg.maxItems || cfg.maxActiveBodies) || 150,
                    overflowBehavior: cfg.overflowBehavior || "SpillOver",
                    backgroundAssetId: cfg.cupBackgroundAssetId || cfg.backgroundAssetId || null,
                    foregroundAssetId: cfg.cupForegroundAssetId || cfg.foregroundAssetId || null,
                    enableSleeping: true
                });

                const cups = (state.snapshot && state.snapshot.cups) || [];
                const persistedCup = cups.find(function (c) {
                    return (c.componentId && c.componentId === comp.id) || (c.cupSlug || "").toLowerCase() === cupSlug;
                });
                if (persistedCup) {
                    cupInstance.hydrateState(persistedCup);
                }

                state.cupInstances.set(cupSlug, cupInstance);
            }
        }
    }

    function destroyCupInstances() {
        state.cupInstances.forEach(function (instance) {
            if (instance && typeof instance.destroy === "function") {
                instance.destroy();
            }
        });
        state.cupInstances.clear();
    }

    function spawnEmoteBurst(burst) {
        if (!burst || !Array.isArray(burst.particles) || burst.particles.length === 0) {
            return;
        }

        const host = document.querySelector('[data-flying-emotes-host="true"]') || document.getElementById("overlay-canvas") || document.getElementById("overlay-root");
        if (!host) {
            return;
        }

        const hostWidth = Math.max(200, host.clientWidth || (state.snapshot && state.snapshot.width) || 1280);
        const hostHeight = Math.max(200, host.clientHeight || (state.snapshot && state.snapshot.height) || 720);
        const maxSimultaneous = Math.max(1, Number(burst.maxSimultaneousOnScreen) || 40);
        const motionMode = String(burst.motionMode || "center-burst").toLowerCase();
        const force = Math.max(0.1, Number(burst.force) || 1.0);
        const gravity = Number(burst.gravity !== undefined ? burst.gravity : 0.25);
        const enableSpin = burst.spin !== false;
        const lifetimeMs = Math.max(400, Number(burst.lifetimeMs) || 3500);
        const fadeMs = Math.max(100, Math.min(lifetimeMs - 100, Number(burst.fadeMs) || 500));
        const nowMs = globalScope.performance ? globalScope.performance.now() : Date.now();

        for (let i = 0; i < burst.particles.length; i++) {
            const p = burst.particles[i];
            if (!p || !p.imageUrl) {
                continue;
            }

            while (state.flyingEmotesParticles.length >= maxSimultaneous) {
                const oldest = state.flyingEmotesParticles.shift();
                if (oldest && oldest.el && oldest.el.parentNode) {
                    oldest.el.parentNode.removeChild(oldest.el);
                }
            }

            const sizePx = Math.max(16, Math.min(256, Number(p.sizePx) || 56));
            const img = document.createElement("img");
            img.className = "sa-flying-emote-particle";
            if (p.cssClass && VALID_CSS_CLASS_REGEX.test(p.cssClass)) {
                img.classList.add(p.cssClass);
            }
            img.src = p.imageUrl;
            img.alt = p.code || "";
            img.width = sizePx;
            img.height = sizePx;
            img.style.width = sizePx + "px";
            img.style.height = sizePx + "px";
            img.setAttribute("data-emote-provider", p.platformId || "");
            img.setAttribute("data-emote-code", p.code || "");
            img.setAttribute("data-emote-id", p.emoteId || "");

            const spawn = computeEmoteSpawn(motionMode, hostWidth, hostHeight, sizePx, force);
            host.appendChild(img);

            state.flyingEmotesParticles.push({
                el: img,
                x: spawn.x,
                y: spawn.y,
                vx: spawn.vx,
                vy: spawn.vy,
                gravity: gravity,
                angle: 0,
                spinRate: enableSpin ? (Math.random() - 0.5) * 6 : 0,
                bornAtMs: nowMs,
                lifetimeMs: lifetimeMs,
                fadeMs: fadeMs
            });
        }

        ensureFlyingEmotesLoop();
    }

    function computeEmoteSpawn(motionMode, width, height, sizePx, force) {
        let edge = motionMode;
        if (edge === "edges" || edge === "random-edge") {
            const choices = ["top", "bottom", "left", "right"];
            edge = choices[Math.floor(Math.random() * choices.length)];
        }

        if (edge === "top") {
            return {
                x: Math.random() * Math.max(1, width - sizePx),
                y: -sizePx,
                vx: (Math.random() - 0.5) * 4 * force,
                vy: (2.5 + Math.random() * 4) * force
            };
        }
        if (edge === "bottom") {
            return {
                x: Math.random() * Math.max(1, width - sizePx),
                y: height,
                vx: (Math.random() - 0.5) * 4 * force,
                vy: -(6 + Math.random() * 6) * force
            };
        }
        if (edge === "left") {
            return {
                x: -sizePx,
                y: Math.random() * Math.max(1, height - sizePx),
                vx: (4 + Math.random() * 5) * force,
                vy: -(2 + Math.random() * 4) * force
            };
        }
        if (edge === "right") {
            return {
                x: width,
                y: Math.random() * Math.max(1, height - sizePx),
                vx: -(4 + Math.random() * 5) * force,
                vy: -(2 + Math.random() * 4) * force
            };
        }

        const theta = Math.random() * Math.PI * 2;
        const speed = (3 + Math.random() * 6) * force;
        return {
            x: (width - sizePx) * 0.5,
            y: (height - sizePx) * 0.5,
            vx: Math.cos(theta) * speed,
            vy: Math.sin(theta) * speed - 2.5 * force
        };
    }

    function ensureFlyingEmotesLoop() {
        if (state.flyingEmotesRafId !== null || state.flyingEmotesParticles.length === 0) {
            return;
        }

        function step(nowMs) {
            const list = state.flyingEmotesParticles;
            for (let i = list.length - 1; i >= 0; i--) {
                const p = list[i];
                const ageMs = nowMs - p.bornAtMs;
                if (ageMs >= p.lifetimeMs) {
                    if (p.el && p.el.parentNode) {
                        p.el.parentNode.removeChild(p.el);
                    }
                    list.splice(i, 1);
                    continue;
                }

                p.vy += p.gravity;
                p.x += p.vx;
                p.y += p.vy;
                p.angle += p.spinRate;

                const fadeStart = p.lifetimeMs - p.fadeMs;
                const opacity = ageMs > fadeStart
                    ? Math.max(0, (p.lifetimeMs - ageMs) / Math.max(1, p.fadeMs))
                    : 1;

                p.el.style.opacity = opacity.toFixed(3);
                p.el.style.transform = "translate3d(" + p.x.toFixed(1) + "px, " + p.y.toFixed(1) + "px, 0) rotate(" + p.angle.toFixed(1) + "deg)";
            }

            if (list.length > 0) {
                state.flyingEmotesRafId = globalScope.requestAnimationFrame(step);
            } else {
                state.flyingEmotesRafId = null;
            }
        }

        state.flyingEmotesRafId = globalScope.requestAnimationFrame(step);
    }

    function handleCupUpdatedEvent(cupEvent) {
        if (!cupEvent) {
            return;
        }

        const slug = (cupEvent.cupSlug || "default").toLowerCase();
        if (state.snapshot) {
            const list = Array.isArray(state.snapshot.cups) ? state.snapshot.cups.slice() : [];
            const idx = list.findIndex(function (c) { return (c.cupSlug || "").toLowerCase() === slug; });
            if (cupEvent.snapshot && !cupEvent.isTest) {
                if (idx >= 0) {
                    list[idx] = cupEvent.snapshot;
                } else {
                    list.push(cupEvent.snapshot);
                }
                state.snapshot.cups = list;
            }
        }

        const instance = state.cupInstances.get(slug) || state.cupInstances.values().next().value;
        if (!instance) {
            return;
        }

        if (cupEvent.isCleared) {
            instance.clear();
            return;
        }

        if (Array.isArray(cupEvent.addedTokens) && cupEvent.addedTokens.length > 0) {
            instance.dropTokens(cupEvent.addedTokens);
        } else if (cupEvent.snapshot) {
            instance.hydrateState(cupEvent.snapshot);
        }
    }

    function renderSnapshot() {
        const root = document.getElementById("overlay-root");
        if (!root || !state.snapshot) {
            return;
        }

        applyLocalization(state.snapshot.botCulture, state.snapshot.direction, state.snapshot.timeZoneId);
        applySanitizedCss(state.snapshot);

        state.hiddenLayers.clear();
        destroyCupInstances();
        const layers = (state.snapshot.definition && state.snapshot.definition.layers) || [];
        for (let i = 0; i < layers.length; i++) {
            if (layers[i].isVisible === false) {
                state.hiddenLayers.add(layers[i].id);
            }
        }

        root.innerHTML = "";
        const canvas = document.createElement("div");
        canvas.id = "overlay-canvas";
        canvas.className = "sa-overlay-canvas";
        canvas.style.width = Math.max(1, state.snapshot.width) + "px";
        canvas.style.height = Math.max(1, state.snapshot.height) + "px";

        const components = (state.snapshot.definition && state.snapshot.definition.components) || [];
        for (let i = 0; i < components.length; i++) {
            const comp = components[i];
            const el = document.createElement("div");
            el.className = "sa-overlay-component";
            el.setAttribute("data-component-id", comp.id);
            el.setAttribute("data-component-type", comp.componentType || "");
            if (comp.layerGroupId) {
                el.setAttribute("data-layer-group-id", comp.layerGroupId);
            }
            el.setAttribute("data-visible", isComponentEffectivelyVisible(comp) ? "true" : "false");

            el.style.left = (comp.x || 0) + "px";
            el.style.top = (comp.y || 0) + "px";
            el.style.width = (comp.width || 320) + "px";
            el.style.height = (comp.height || 120) + "px";
            el.style.zIndex = String(comp.zIndex || 0);
            el.style.opacity = String(comp.opacity !== undefined ? comp.opacity : 1);
            if (comp.rotationDeg) {
                el.style.transform = "rotate(" + comp.rotationDeg + "deg)";
            }

            renderComponentContent(comp, el);
            canvas.appendChild(el);
        }

        root.appendChild(canvas);
        updateCanvasScale();
        startLocalCountdownTick();
    }

    function startLocalCountdownTick() {
        if (state.timerInterval !== null) {
            globalScope.clearInterval(state.timerInterval);
            state.timerInterval = null;
        }
        if (!state.snapshot || !state.snapshot.countdownTimers || state.snapshot.countdownTimers.length === 0) {
            return;
        }

        state.timerInterval = globalScope.setInterval(function () {
            const timers = (state.snapshot && state.snapshot.countdownTimers) || [];
            const nowMs = Date.now();
            for (let i = 0; i < timers.length; i++) {
                const timer = timers[i];
                if (!timer.targetEndUtc) {
                    continue;
                }
                const el = document.querySelector('[data-timer-id="' + timer.timerId + '"]');
                if (!el) {
                    continue;
                }
                const diffSeconds = Math.round((Date.parse(timer.targetEndUtc) - nowMs) / 1000);
                el.textContent = formatDurationSeconds(diffSeconds);
            }
        }, 250);
    }

    function cleanupMediaElement(mediaEl) {
        if (!mediaEl) {
            return;
        }
        try {
            mediaEl.pause();
            mediaEl.removeAttribute("src");
            mediaEl.load();
        } catch (_err) {
            // Ignore CEF decoder teardown errors.
        }
    }

    function showUnmuteBanner(onUnmute) {
        const banner = document.getElementById("overlay-unmute-banner");
        if (!banner) {
            return;
        }
        state.pendingUnmuteReplay = onUnmute;
        banner.hidden = false;
    }

    function playMediaWithAutoplayGuard(mediaEl) {
        if (!mediaEl || typeof mediaEl.play !== "function") {
            return;
        }
        const promise = mediaEl.play();
        if (promise && typeof promise.catch === "function") {
            promise.catch(function (err) {
                if (err && err.name === "NotAllowedError") {
                    showUnmuteBanner(function () {
                        mediaEl.muted = false;
                        mediaEl.play().catch(function () { });
                    });
                }
            });
        }
    }

    function showAlertOverlay(alertPayload) {
        if (state.activeAlertCleanup) {
            state.activeAlertCleanup();
            state.activeAlertCleanup = null;
        }

        const host = document.querySelector('[data-alert-host="true"]') || document.getElementById("overlay-canvas") || document.getElementById("overlay-root");
        if (!host) {
            return;
        }

        const card = document.createElement("div");
        card.className = "sa-alert-card";
        card.setAttribute("data-text-position", "below");
        card.setAttribute("data-overlay-anim", "fade");

        let mediaEl = null;
        if (alertPayload.file) {
            const mediaWrap = document.createElement("div");
            mediaWrap.className = "sa-alert-media-wrap";
            const mediaUrl = "/overlay/" + encodeURIComponent(state.overlayId) + "/media/" + encodeURIComponent(alertPayload.file);

            if (/\.(mp3|wav|ogg|opus)$/i.test(alertPayload.file)) {
                mediaEl = document.createElement("audio");
                mediaEl.src = mediaUrl;
                mediaEl.volume = Math.min(1, Math.max(0, Number(alertPayload.volume) || 1));
                mediaWrap.appendChild(mediaEl);
                playMediaWithAutoplayGuard(mediaEl);
            } else if (/\.(mp4|webm)$/i.test(alertPayload.file)) {
                mediaEl = document.createElement("video");
                mediaEl.src = mediaUrl;
                mediaEl.volume = Math.min(1, Math.max(0, Number(alertPayload.volume) || 1));
                mediaEl.playsInline = true;
                mediaWrap.appendChild(mediaEl);
                playMediaWithAutoplayGuard(mediaEl);
            } else {
                const img = document.createElement("img");
                img.src = mediaUrl;
                img.alt = "";
                mediaWrap.appendChild(img);
            }
            card.appendChild(mediaWrap);
        }

        if (alertPayload.message || alertPayload.isTest) {
            const textEl = document.createElement("div");
            textEl.className = "sa-alert-text";
            if (alertPayload.isTest) {
                const testBadge = document.createElement("span");
                testBadge.className = "sa-alert-test-badge";
                testBadge.textContent = "Test";
                textEl.appendChild(testBadge);
            }
            textEl.appendChild(document.createTextNode(alertPayload.message || ""));
            card.appendChild(textEl);
        }

        host.appendChild(card);

        const durationMs = Math.max(500, Math.round((Number(alertPayload.durationSeconds) || 5) * 1000));
        let cleaned = false;

        const finish = function (skipAck) {
            if (cleaned) {
                return;
            }
            cleaned = true;
            globalScope.clearTimeout(timerId);
            cleanupMediaElement(mediaEl);
            if (card.parentNode) {
                card.parentNode.removeChild(card);
            }
            if (state.activeAlertCleanup === finish) {
                state.activeAlertCleanup = null;
            }
            if (!skipAck && !alertPayload.isTest && alertPayload.alertId && state.connection) {
                state.connection.invoke("AcknowledgeAlertCompletedAsync", state.overlayId, alertPayload.alertId).catch(function () { });
            }
        };

        const timerId = globalScope.setTimeout(function () {
            finish(false);
        }, durationMs);

        state.activeAlertCleanup = function () {
            finish(true);
        };
    }

    function reportVisibility() {
        if (!state.connection || !state.overlayId) {
            return;
        }
        state.connection.invoke("ReportVisibilityAsync", state.overlayId, state.isVisible, state.isProgramActive)
            .catch(function () { });
    }

    function bindVisibilityTelemetry() {
        document.addEventListener("visibilitychange", function () {
            state.isVisible = document.visibilityState !== "hidden";
            reportVisibility();
        });

        if (globalScope.obsstudio) {
            globalScope.obsstudio.onVisibilityChange = function (visible) {
                state.isVisible = Boolean(visible);
                reportVisibility();
            };
            globalScope.obsstudio.onActiveChange = function (active) {
                state.isProgramActive = Boolean(active);
                reportVisibility();
            };
        }
    }

    async function exchangeSessionCookie() {
        if (!state.verifierToken) {
            return;
        }
        const response = await fetch("/overlay/" + encodeURIComponent(state.overlayId) + "/session", {
            method: "POST",
            credentials: "same-origin",
            headers: {
                "Content-Type": "application/json"
            },
            body: JSON.stringify({ token: state.verifierToken })
        });
        if (!response.ok) {
            throw new Error("Failed to establish overlay session (" + response.status + ").");
        }
    }

    async function connectAndRender() {
        if (!state.overlayId || !globalScope.StreamActionsSignalR) {
            return;
        }

        await exchangeSessionCookie();

        const conn = globalScope.StreamActionsSignalR.createConnection("/hubs/overlay");
        state.connection = conn;

        conn.on("OverlayUpdated", async function (updatedOverlayId) {
            if (updatedOverlayId !== state.overlayId) {
                return;
            }
            const refreshed = await conn.invoke("GetOverlaySnapshotAsync", state.overlayId);
            state.snapshot = refreshed;
            renderSnapshot();
        });

        conn.on("OnOverlayAlertAsync", function (alertPayload) {
            showAlertOverlay(alertPayload);
        });

        conn.on("OnOverlayAlertTextAsync", function (alertPayload) {
            showAlertOverlay(alertPayload);
        });

        conn.on("OnOverlaySoundAsync", function (soundPayload) {
            if (!soundPayload || !soundPayload.hook) {
                return;
            }
            const audio = document.createElement("audio");
            audio.src = "/overlay/" + encodeURIComponent(state.overlayId) + "/media/" + encodeURIComponent(soundPayload.hook);
            audio.volume = Math.min(1, Math.max(0, Number(soundPayload.volume) || 1));
            audio.onended = function () { cleanupMediaElement(audio); };
            playMediaWithAutoplayGuard(audio);
        });

        conn.on("OnOverlayControlAsync", function (controlEvent) {
            if (!controlEvent) {
                return;
            }
            if (controlEvent.actionType === "skip_alert" && state.activeAlertCleanup) {
                state.activeAlertCleanup();
                return;
            }
            if (controlEvent.actionType === "overlay_updated") {
                conn.invoke("GetOverlaySnapshotAsync", state.overlayId).then(function (refreshed) {
                    state.snapshot = refreshed;
                    renderSnapshot();
                }).catch(function () { });
                return;
            }
            if (controlEvent.actionType === "show_layer" && controlEvent.targetId) {
                state.hiddenLayers.delete(controlEvent.targetId);
                renderSnapshot();
            } else if (controlEvent.actionType === "hide_layer" && controlEvent.targetId) {
                state.hiddenLayers.add(controlEvent.targetId);
                renderSnapshot();
            } else if (controlEvent.actionType === "toggle_component" && controlEvent.targetId) {
                const nextVisible = controlEvent.isVisible !== undefined && controlEvent.isVisible !== null
                    ? Boolean(controlEvent.isVisible)
                    : !Boolean(state.componentVisibilityOverrides.get(controlEvent.targetId));
                state.componentVisibilityOverrides.set(controlEvent.targetId, nextVisible);
                renderSnapshot();
            }
        });

        conn.on("OnWorkspaceLocalizationUpdatedAsync", function (workspaceId, botCulture, direction, timeZoneId) {
            if (workspaceId === state.workspaceId) {
                applyLocalization(botCulture, direction, timeZoneId);
                renderSnapshot();
            }
        });

        conn.on("OnCountdownTimerChangedAsync", function (_wsId, timerId, changeType, snapshot) {
            if (!state.snapshot) {
                return;
            }
            const list = state.snapshot.countdownTimers ? state.snapshot.countdownTimers.slice() : [];
            const idx = list.findIndex(function (t) { return t.timerId === timerId; });
            if (changeType === "Deleted") {
                if (idx >= 0) {
                    list.splice(idx, 1);
                }
            } else if (snapshot) {
                if (idx >= 0) {
                    list[idx] = snapshot;
                } else {
                    list.push(snapshot);
                }
            }
            state.snapshot.countdownTimers = list;
            renderSnapshot();
        });

        conn.on("OnCounterUpdatedAsync", function (evt) {
            if (!state.snapshot || !evt) {
                return;
            }
            const counters = state.snapshot.counters ? state.snapshot.counters.slice() : [];
            const idx = counters.findIndex(function (c) {
                return (c.counterName || "").toLowerCase() === (evt.counterName || "").toLowerCase();
            });
            if (evt.currentValue === null || evt.currentValue === undefined) {
                if (idx >= 0) {
                    counters.splice(idx, 1);
                }
            } else if (idx >= 0) {
                counters[idx] = Object.assign({}, counters[idx], { currentValue: evt.currentValue });
            } else {
                counters.push({
                    counterName: evt.counterName,
                    scopeMode: evt.scopeMode,
                    gameCategory: evt.gameCategory || "",
                    currentValue: evt.currentValue
                });
            }
            state.snapshot.counters = counters;
            renderSnapshot();
        });

        conn.on("OnPollUpdatedAsync", function () {
            conn.invoke("GetOverlaySnapshotAsync", state.overlayId).then(function (refreshed) {
                state.snapshot = refreshed;
                renderSnapshot();
            }).catch(function () { });
        });

        conn.on("OnViewerQueueUpdatedAsync", function () {
            conn.invoke("GetOverlaySnapshotAsync", state.overlayId).then(function (refreshed) {
                state.snapshot = refreshed;
                renderSnapshot();
            }).catch(function () { });
        });

        conn.on("OnRaffleUpdatedAsync", function () {
            conn.invoke("GetOverlaySnapshotAsync", state.overlayId).then(function (refreshed) {
                state.snapshot = refreshed;
                renderSnapshot();
            }).catch(function () { });
        });

        conn.on("OnSongQueueUpdatedAsync", function (evt) {
            if (!state.snapshot || !evt) {
                return;
            }
            state.snapshot.nowPlaying = evt.currentSong
                ? {
                    itemId: evt.currentSong.id,
                    title: evt.currentSong.title,
                    channelTitle: evt.currentSong.channelTitle,
                    requesterDisplayName: evt.currentSong.requesterDisplayName,
                    durationSeconds: evt.currentSong.durationSeconds,
                    queuedCount: evt.queuedCount || 0
                }
                : null;
            renderSnapshot();
        });

        conn.on("OnEmoteBurstAsync", function (burst) {
            spawnEmoteBurst(burst);
        });

        conn.on("OnCupUpdatedAsync", function (cupEvent) {
            handleCupUpdatedEvent(cupEvent);
        });

        conn.on("OnGoalBarUpdatedAsync", function (evt) {
            if (!state.snapshot || !state.snapshot.definition || !Array.isArray(state.snapshot.definition.components) || !evt) {
                return;
            }
            const targetGoalType = (evt.goalType || "").toLowerCase();
            if (!targetGoalType) {
                return;
            }
            let changed = false;
            const components = state.snapshot.definition.components;
            for (let i = 0; i < components.length; i++) {
                const comp = components[i];
                if (!comp || (comp.componentType || "").toLowerCase() !== "goal_bar") {
                    continue;
                }
                const cfg = parseConfig(comp.configJson);
                if ((cfg.goalType || "").toLowerCase() !== targetGoalType) {
                    continue;
                }
                cfg.currentValue = evt.currentValue;
                if (evt.targetValue !== null && evt.targetValue !== undefined) {
                    cfg.targetValue = evt.targetValue;
                }
                if (evt.currency) {
                    cfg.currency = evt.currency;
                }
                comp.configJson = JSON.stringify(cfg);
                changed = true;
            }
            if (changed) {
                renderSnapshot();
            }
        });

        conn.onreconnected(async function () {
            const snapshot = await conn.invoke("JoinOverlayAsync", state.overlayId, state.verifierToken, state.isEditorPreview);
            state.snapshot = snapshot;
            renderSnapshot();
            reportVisibility();
        });

        await conn.start();
        const initialSnapshot = await conn.invoke("JoinOverlayAsync", state.overlayId, state.verifierToken, state.isEditorPreview);
        state.snapshot = initialSnapshot;
        renderSnapshot();
        reportVisibility();
    }

    function init() {
        const root = document.getElementById("overlay-root");
        state.overlayId = (root && root.getAttribute("data-overlay-id")) || getMetaContent("overlay-id") || "";
        state.workspaceId = (root && root.getAttribute("data-workspace-id")) || getMetaContent("workspace-id") || "";
        state.verifierToken = extractFragmentToken();
        state.isEditorPreview = isPreviewMode();

        applyLocalization(
            getMetaContent("bot-culture") || document.documentElement.lang || "en-US",
            document.documentElement.dir || "ltr",
            getMetaContent("time-zone") || "UTC");

        const unmuteBanner = document.getElementById("overlay-unmute-banner");
        if (unmuteBanner) {
            unmuteBanner.addEventListener("click", function () {
                unmuteBanner.hidden = true;
                if (typeof state.pendingUnmuteReplay === "function") {
                    const replay = state.pendingUnmuteReplay;
                    state.pendingUnmuteReplay = null;
                    replay();
                }
            });
        }

        globalScope.addEventListener("resize", updateCanvasScale, { passive: true });
        bindVisibilityTelemetry();
        connectAndRender().catch(function () {
            // Reconnects or retries handled by connection lifecycle.
        });
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", init);
    } else {
        init();
    }
})(window);
