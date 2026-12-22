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

using StreamActions.Common;
using StreamActions.Core.Triggers;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Core.Overlays;

/// <summary>
/// Action Block handler pausing the workspace overlay announcement queue (<c>overlay.pause_queue</c>).
/// </summary>
internal sealed class OverlayPauseQueueActionHandler : IPlatformActionHandler
{
    /// <inheritdoc/>
    public string ActionId => "overlay.pause_queue";

    /// <inheritdoc/>
    public string PlatformId => "core";

    /// <inheritdoc/>
    public IReadOnlyList<string> CategoryPath => ["Overlays", "Alert Queue"];

    /// <inheritdoc/>
    public string DisplayName => "Pause Overlay Alert Queue";

    /// <inheritdoc/>
    public string RequiredPermissionKey => BuiltInPermissionKeys.ActionOverlayPauseQueue;

    /// <inheritdoc/>
    public IReadOnlyList<ActionParameterSchema> Parameters =>
    [
        new(
            "reason",
            "Pause Reason",
            ActionInputKind.SelectList,
            IsRequired: false,
            DefaultValue: nameof(QueuePauseReason.SceneRule),
            AllowedValues:
            [
                nameof(QueuePauseReason.SceneRule),
                nameof(QueuePauseReason.Manual),
                nameof(QueuePauseReason.BurstShield),
                nameof(QueuePauseReason.NoVisibleRenderer),
            ]),
        new("channel", "Channel (optional)", ActionInputKind.TemplateString, IsRequired: false),
        new("duration", "Duration (optional, e.g. 5m)", ActionInputKind.TemplateString, IsRequired: false),
    ];

    /// <inheritdoc/>
    public async ValueTask<string?> ExecuteAsync(
        IActionExecutionContext context,
        IReadOnlyDictionary<string, string> resolvedParameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolvedParameters);

        QueuePauseReason reason = OverlayQueueActionParsing.ParsePauseReason(resolvedParameters.GetValueOrDefault("reason"));
        string? channel = OverlayQueueActionParsing.NormalizeOptionalChannel(resolvedParameters.GetValueOrDefault("channel"));
        AnnouncementHoldScope scope = channel is not null ? AnnouncementHoldScope.Channel : AnnouncementHoldScope.All;
        TimeSpan? duration = OverlayQueueActionParsing.ParseOptionalDuration(resolvedParameters.GetValueOrDefault("duration"));

        if (context.DryRun)
        {
            return reason.ToString();
        }

        if (context.ServiceProvider?.GetService(typeof(ITimedAnnouncementQueueScheduler)) is ITimedAnnouncementQueueScheduler scheduler)
        {
            await scheduler.PauseQueueAsync(context.WorkspaceId, reason, scope, channel, duration, cancellationToken).ConfigureAwait(false);
            return reason.ToString();
        }

        if (context.ServiceProvider?.GetService(typeof(IAnnouncementQueueService)) is IAnnouncementQueueService queueService)
        {
            await queueService.SetHoldReasonAsync(context.WorkspaceId, reason, scope, channel, cancellationToken).ConfigureAwait(false);
            return reason.ToString();
        }

        throw new InvalidOperationException("IAnnouncementQueueService is not registered.");
    }
}

/// <summary>
/// Action Block handler resuming the workspace overlay announcement queue (<c>overlay.resume_queue</c>).
/// </summary>
internal sealed class OverlayResumeQueueActionHandler : IPlatformActionHandler
{
    /// <inheritdoc/>
    public string ActionId => "overlay.resume_queue";

    /// <inheritdoc/>
    public string PlatformId => "core";

    /// <inheritdoc/>
    public IReadOnlyList<string> CategoryPath => ["Overlays", "Alert Queue"];

    /// <inheritdoc/>
    public string DisplayName => "Resume Overlay Alert Queue";

    /// <inheritdoc/>
    public string RequiredPermissionKey => BuiltInPermissionKeys.ActionOverlayResumeQueue;

    /// <inheritdoc/>
    public IReadOnlyList<ActionParameterSchema> Parameters =>
    [
        new(
            "reason",
            "Pause Reason",
            ActionInputKind.SelectList,
            IsRequired: false,
            DefaultValue: nameof(QueuePauseReason.SceneRule),
            AllowedValues:
            [
                nameof(QueuePauseReason.SceneRule),
                nameof(QueuePauseReason.Manual),
                nameof(QueuePauseReason.BurstShield),
                nameof(QueuePauseReason.NoVisibleRenderer),
            ]),
        new("channel", "Channel (optional)", ActionInputKind.TemplateString, IsRequired: false),
    ];

    /// <inheritdoc/>
    public async ValueTask<string?> ExecuteAsync(
        IActionExecutionContext context,
        IReadOnlyDictionary<string, string> resolvedParameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolvedParameters);

        QueuePauseReason reason = OverlayQueueActionParsing.ParsePauseReason(resolvedParameters.GetValueOrDefault("reason"));
        string? channel = OverlayQueueActionParsing.NormalizeOptionalChannel(resolvedParameters.GetValueOrDefault("channel"));
        AnnouncementHoldScope scope = channel is not null ? AnnouncementHoldScope.Channel : AnnouncementHoldScope.All;

        if (context.DryRun)
        {
            return reason.ToString();
        }

        if (context.ServiceProvider?.GetService(typeof(ITimedAnnouncementQueueScheduler)) is ITimedAnnouncementQueueScheduler scheduler)
        {
            await scheduler.ResumeQueueAsync(context.WorkspaceId, reason, scope, channel, cancellationToken).ConfigureAwait(false);
            return reason.ToString();
        }

        if (context.ServiceProvider?.GetService(typeof(IAnnouncementQueueService)) is IAnnouncementQueueService queueService)
        {
            await queueService.ClearHoldReasonAsync(context.WorkspaceId, reason, scope, channel, cancellationToken).ConfigureAwait(false);
            return reason.ToString();
        }

        throw new InvalidOperationException("IAnnouncementQueueService is not registered.");
    }
}

/// <summary>
/// Action Block handler showing a target overlay layer (<c>overlay.show_layer</c>).
/// </summary>
internal sealed class OverlayShowLayerActionHandler : IPlatformActionHandler
{
    /// <inheritdoc/>
    public string ActionId => "overlay.show_layer";

    /// <inheritdoc/>
    public string PlatformId => "core";

    /// <inheritdoc/>
    public IReadOnlyList<string> CategoryPath => ["Overlays", "Layers"];

    /// <inheritdoc/>
    public string DisplayName => "Show Overlay Layer";

    /// <inheritdoc/>
    public string RequiredPermissionKey => BuiltInPermissionKeys.ActionOverlayShowLayer;

    /// <inheritdoc/>
    public IReadOnlyList<ActionParameterSchema> Parameters =>
    [
        new("overlay_id", "Overlay ID", ActionInputKind.TemplateString, IsRequired: true),
        new("layer_id", "Layer ID", ActionInputKind.TemplateString, IsRequired: true),
    ];

    /// <inheritdoc/>
    public async ValueTask<string?> ExecuteAsync(
        IActionExecutionContext context,
        IReadOnlyDictionary<string, string> resolvedParameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolvedParameters);

        Guid overlayId = OverlayQueueActionParsing.ParseRequiredGuid(resolvedParameters.GetValueOrDefault("overlay_id"), "overlay_id");
        string layerId = OverlayQueueActionParsing.RequireNonEmpty(resolvedParameters.GetValueOrDefault("layer_id"), "layer_id");

        if (context.DryRun)
        {
            return layerId;
        }

        IEventBus eventBus = OverlayQueueActionParsing.RequireEventBus(context);
        DateTimeOffset now = OverlayQueueActionParsing.ResolveTimeProvider(context).GetUtcNow();

        await eventBus.PublishAsync(
            new OverlayControlEvent(
                context.WorkspaceId,
                overlayId,
                "show_layer",
                layerId,
                IsVisible: true,
                PayloadJson: null,
                IsTest: false,
                now),
            cancellationToken).ConfigureAwait(false);

        return layerId;
    }
}

/// <summary>
/// Action Block handler hiding a target overlay layer (<c>overlay.hide_layer</c>).
/// </summary>
internal sealed class OverlayHideLayerActionHandler : IPlatformActionHandler
{
    /// <inheritdoc/>
    public string ActionId => "overlay.hide_layer";

    /// <inheritdoc/>
    public string PlatformId => "core";

    /// <inheritdoc/>
    public IReadOnlyList<string> CategoryPath => ["Overlays", "Layers"];

    /// <inheritdoc/>
    public string DisplayName => "Hide Overlay Layer";

    /// <inheritdoc/>
    public string RequiredPermissionKey => BuiltInPermissionKeys.ActionOverlayHideLayer;

    /// <inheritdoc/>
    public IReadOnlyList<ActionParameterSchema> Parameters =>
    [
        new("overlay_id", "Overlay ID", ActionInputKind.TemplateString, IsRequired: true),
        new("layer_id", "Layer ID", ActionInputKind.TemplateString, IsRequired: true),
    ];

    /// <inheritdoc/>
    public async ValueTask<string?> ExecuteAsync(
        IActionExecutionContext context,
        IReadOnlyDictionary<string, string> resolvedParameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolvedParameters);

        Guid overlayId = OverlayQueueActionParsing.ParseRequiredGuid(resolvedParameters.GetValueOrDefault("overlay_id"), "overlay_id");
        string layerId = OverlayQueueActionParsing.RequireNonEmpty(resolvedParameters.GetValueOrDefault("layer_id"), "layer_id");

        if (context.DryRun)
        {
            return layerId;
        }

        IEventBus eventBus = OverlayQueueActionParsing.RequireEventBus(context);
        DateTimeOffset now = OverlayQueueActionParsing.ResolveTimeProvider(context).GetUtcNow();

        await eventBus.PublishAsync(
            new OverlayControlEvent(
                context.WorkspaceId,
                overlayId,
                "hide_layer",
                layerId,
                IsVisible: false,
                PayloadJson: null,
                IsTest: false,
                now),
            cancellationToken).ConfigureAwait(false);

        return layerId;
    }
}

/// <summary>
/// Action Block handler toggling or setting an overlay component's visibility (<c>overlay.toggle_component</c>).
/// </summary>
internal sealed class OverlayToggleComponentActionHandler : IPlatformActionHandler
{
    /// <inheritdoc/>
    public string ActionId => "overlay.toggle_component";

    /// <inheritdoc/>
    public string PlatformId => "core";

    /// <inheritdoc/>
    public IReadOnlyList<string> CategoryPath => ["Overlays", "Components"];

    /// <inheritdoc/>
    public string DisplayName => "Toggle Overlay Component";

    /// <inheritdoc/>
    public string RequiredPermissionKey => BuiltInPermissionKeys.ActionOverlayToggleComponent;

    /// <inheritdoc/>
    public IReadOnlyList<ActionParameterSchema> Parameters =>
    [
        new("overlay_id", "Overlay ID", ActionInputKind.TemplateString, IsRequired: true),
        new("component_id", "Component ID", ActionInputKind.TemplateString, IsRequired: true),
        new("visible", "Visible (optional)", ActionInputKind.SelectList, IsRequired: false, DefaultValue: "toggle", AllowedValues: ["toggle", "true", "false"]),
    ];

    /// <inheritdoc/>
    public async ValueTask<string?> ExecuteAsync(
        IActionExecutionContext context,
        IReadOnlyDictionary<string, string> resolvedParameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolvedParameters);

        Guid overlayId = OverlayQueueActionParsing.ParseRequiredGuid(resolvedParameters.GetValueOrDefault("overlay_id"), "overlay_id");
        string componentId = OverlayQueueActionParsing.RequireNonEmpty(resolvedParameters.GetValueOrDefault("component_id"), "component_id");
        bool? isVisible = OverlayQueueActionParsing.ParseOptionalVisibility(resolvedParameters.GetValueOrDefault("visible"));

        if (context.DryRun)
        {
            return isVisible?.ToString() ?? "toggle";
        }

        IEventBus eventBus = OverlayQueueActionParsing.RequireEventBus(context);
        DateTimeOffset now = OverlayQueueActionParsing.ResolveTimeProvider(context).GetUtcNow();

        await eventBus.PublishAsync(
            new OverlayControlEvent(
                context.WorkspaceId,
                overlayId,
                "toggle_component",
                componentId,
                isVisible,
                PayloadJson: null,
                IsTest: false,
                now),
            cancellationToken).ConfigureAwait(false);

        return isVisible?.ToString() ?? "toggle";
    }
}

/// <summary>
/// Action Block handler triggering a custom alert through the workspace announcement queue (<c>overlay.trigger_custom_alert</c>).
/// </summary>
internal sealed class OverlayTriggerCustomAlertActionHandler : IPlatformActionHandler
{
    /// <inheritdoc/>
    public string ActionId => "overlay.trigger_custom_alert";

    /// <inheritdoc/>
    public string PlatformId => "core";

    /// <inheritdoc/>
    public IReadOnlyList<string> CategoryPath => ["Overlays", "Alert Queue"];

    /// <inheritdoc/>
    public string DisplayName => "Trigger Custom Overlay Alert";

    /// <inheritdoc/>
    public string RequiredPermissionKey => BuiltInPermissionKeys.ActionOverlayTriggerCustomAlert;

    /// <inheritdoc/>
    public IReadOnlyList<ActionParameterSchema> Parameters =>
    [
        new("message", "Alert Message", ActionInputKind.TemplateString, IsRequired: true),
        new("media_file", "Media File Key (optional)", ActionInputKind.TemplateString, IsRequired: false),
        new("duration_seconds", "Duration Seconds (optional)", ActionInputKind.Decimal, IsRequired: false, DefaultValue: "5"),
        new("volume", "Volume (0-1, optional)", ActionInputKind.Decimal, IsRequired: false, DefaultValue: "1"),
        new("channel_name", "Channel Name (optional)", ActionInputKind.TemplateString, IsRequired: false),
        new("overlay_id", "Target Overlay ID (optional)", ActionInputKind.TemplateString, IsRequired: false),
        new("is_test", "Test Dispatch Only (optional)", ActionInputKind.Boolean, IsRequired: false, DefaultValue: "false"),
    ];

    /// <inheritdoc/>
    public async ValueTask<string?> ExecuteAsync(
        IActionExecutionContext context,
        IReadOnlyDictionary<string, string> resolvedParameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolvedParameters);

        string? message = OverlayQueueActionParsing.NormalizeOptionalChannel(resolvedParameters.GetValueOrDefault("message"));
        string? mediaFile = OverlayQueueActionParsing.NormalizeOptionalChannel(resolvedParameters.GetValueOrDefault("media_file"));
        if (message is null && mediaFile is null)
        {
            throw new ArgumentException("Either 'message' or 'media_file' is required.", nameof(resolvedParameters));
        }

        double durationSeconds = OverlayQueueActionParsing.ParsePositiveDoubleOrDefault(resolvedParameters.GetValueOrDefault("duration_seconds"), 5d, "duration_seconds");
        double volume = OverlayQueueActionParsing.ParseNonNegativeDoubleOrDefault(resolvedParameters.GetValueOrDefault("volume"), 1d, "volume");
        string? channelName = OverlayQueueActionParsing.NormalizeOptionalChannel(resolvedParameters.GetValueOrDefault("channel_name"));
        Guid? overlayId = OverlayQueueActionParsing.ParseOptionalGuid(resolvedParameters.GetValueOrDefault("overlay_id"), "overlay_id");
        bool isTest = OverlayQueueActionParsing.ParseOptionalBoolean(resolvedParameters.GetValueOrDefault("is_test"));

        if (context.DryRun)
        {
            return message ?? mediaFile;
        }

        if (context.ServiceProvider?.GetService(typeof(IAnnouncementQueueService)) is not IAnnouncementQueueService queueService)
        {
            throw new InvalidOperationException("IAnnouncementQueueService is not registered.");
        }

        DateTimeOffset now = OverlayQueueActionParsing.ResolveTimeProvider(context).GetUtcNow();
        AnnouncementEnqueueRequest request = new(
            context.WorkspaceId,
            "core",
            channelName ?? "default",
            "custom_alert",
            ChannelName: channelName,
            OverlayMessage: message,
            OverlayFile: mediaFile,
            OverlayDurationSeconds: durationSeconds,
            OverlayVolume: volume,
            TargetOverlayIds: overlayId is Guid targetId ? [targetId] : null,
            IsTest: isTest,
            BypassManualPauseOnTest: isTest,
            OccurredAtUtc: now);

        AnnouncementEnqueueResult result = await queueService
            .EnqueueAsync(request, cancellationToken)
            .ConfigureAwait(false);

        if (result.DispatchedImmediately
            && context.ServiceProvider?.GetService(typeof(IEventBus)) is IEventBus eventBus)
        {
            string payloadJson = JsonSerializer.Serialize(new
            {
                message,
                mediaFile,
                durationSeconds,
                volume,
                channelName,
            });

            await eventBus.PublishAsync(
                new OverlayControlEvent(
                    context.WorkspaceId,
                    overlayId,
                    "trigger_custom_alert",
                    result.ItemId.ToString("D"),
                    IsVisible: true,
                    payloadJson,
                    isTest,
                    now),
                cancellationToken).ConfigureAwait(false);
        }

        return result.ItemId.ToString("D");
    }
}

/// <summary>
/// Action Block handler skipping the currently active overlay alert (<c>overlay.skip_alert</c>).
/// </summary>
internal sealed class OverlaySkipAlertActionHandler : IPlatformActionHandler
{
    /// <inheritdoc/>
    public string ActionId => "overlay.skip_alert";

    /// <inheritdoc/>
    public string PlatformId => "core";

    /// <inheritdoc/>
    public IReadOnlyList<string> CategoryPath => ["Overlays", "Alert Queue"];

    /// <inheritdoc/>
    public string DisplayName => "Skip Active Overlay Alert";

    /// <inheritdoc/>
    public string RequiredPermissionKey => BuiltInPermissionKeys.ActionOverlaySkipAlert;

    /// <inheritdoc/>
    public IReadOnlyList<ActionParameterSchema> Parameters =>
    [
        new("overlay_id", "Target Overlay ID (optional)", ActionInputKind.TemplateString, IsRequired: false),
    ];

    /// <inheritdoc/>
    public async ValueTask<string?> ExecuteAsync(
        IActionExecutionContext context,
        IReadOnlyDictionary<string, string> resolvedParameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolvedParameters);

        Guid? overlayId = OverlayQueueActionParsing.ParseOptionalGuid(resolvedParameters.GetValueOrDefault("overlay_id"), "overlay_id");

        if (context.DryRun)
        {
            return "skipped";
        }

        if (context.ServiceProvider?.GetService(typeof(IAnnouncementQueueService)) is not IAnnouncementQueueService queueService)
        {
            throw new InvalidOperationException("IAnnouncementQueueService is not registered.");
        }

        bool skipped = await queueService
            .SkipCurrentAsync(context.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);

        if (context.ServiceProvider?.GetService(typeof(IEventBus)) is IEventBus eventBus)
        {
            DateTimeOffset now = OverlayQueueActionParsing.ResolveTimeProvider(context).GetUtcNow();
            await eventBus.PublishAsync(
                new OverlayControlEvent(
                    context.WorkspaceId,
                    overlayId,
                    "skip_alert",
                    TargetId: null,
                    IsVisible: null,
                    PayloadJson: null,
                    IsTest: false,
                    now),
                cancellationToken).ConfigureAwait(false);
        }

        return skipped ? "skipped" : "none";
    }
}

/// <summary>
/// Action Block handler clearing all queued (non-held) overlay alerts (<c>overlay.clear_queue</c>).
/// </summary>
internal sealed class OverlayClearQueueActionHandler : IPlatformActionHandler
{
    /// <inheritdoc/>
    public string ActionId => "overlay.clear_queue";

    /// <inheritdoc/>
    public string PlatformId => "core";

    /// <inheritdoc/>
    public IReadOnlyList<string> CategoryPath => ["Overlays", "Alert Queue"];

    /// <inheritdoc/>
    public string DisplayName => "Clear Overlay Alert Queue";

    /// <inheritdoc/>
    public string RequiredPermissionKey => BuiltInPermissionKeys.ActionOverlayClearQueue;

    /// <inheritdoc/>
    public IReadOnlyList<ActionParameterSchema> Parameters => [];

    /// <inheritdoc/>
    public async ValueTask<string?> ExecuteAsync(
        IActionExecutionContext context,
        IReadOnlyDictionary<string, string> resolvedParameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolvedParameters);

        if (context.DryRun)
        {
            return "0";
        }

        if (context.ServiceProvider?.GetService(typeof(IAnnouncementQueueService)) is not IAnnouncementQueueService queueService)
        {
            throw new InvalidOperationException("IAnnouncementQueueService is not registered.");
        }

        int cleared = await queueService
            .ClearQueuedAsync(context.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);

        return cleared.ToString(CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// Action Block handler immediately playing the next queued overlay alert (<c>overlay.play_next_queued</c>).
/// </summary>
internal sealed class OverlayPlayNextQueuedActionHandler : IPlatformActionHandler
{
    /// <inheritdoc/>
    public string ActionId => "overlay.play_next_queued";

    /// <inheritdoc/>
    public string PlatformId => "core";

    /// <inheritdoc/>
    public IReadOnlyList<string> CategoryPath => ["Overlays", "Alert Queue"];

    /// <inheritdoc/>
    public string DisplayName => "Play Next Queued Overlay Alert";

    /// <inheritdoc/>
    public string RequiredPermissionKey => BuiltInPermissionKeys.ActionOverlayPlayNextQueued;

    /// <inheritdoc/>
    public IReadOnlyList<ActionParameterSchema> Parameters => [];

    /// <inheritdoc/>
    public async ValueTask<string?> ExecuteAsync(
        IActionExecutionContext context,
        IReadOnlyDictionary<string, string> resolvedParameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolvedParameters);

        if (context.DryRun)
        {
            return "next";
        }

        if (context.ServiceProvider?.GetService(typeof(IAnnouncementQueueService)) is not IAnnouncementQueueService queueService)
        {
            throw new InvalidOperationException("IAnnouncementQueueService is not registered.");
        }

        IReadOnlyList<AnnouncementQueueItem> queued = await queueService
            .GetItemsAsync(context.WorkspaceId, AnnouncementItemStatus.Queued, cancellationToken)
            .ConfigureAwait(false);

        if (queued.Count == 0)
        {
            return "none";
        }

        AnnouncementQueueItem next = queued[0];
        bool played = await queueService
            .PlayNextNowAsync(context.WorkspaceId, next.ItemId, cancellationToken)
            .ConfigureAwait(false);

        return played ? next.ItemId.ToString("D") : "none";
    }
}

/// <summary>
/// Action Block handler dropping one or more validated visual tokens into an overlay physics cup (<c>overlay.cup_drop</c>).
/// </summary>
internal sealed class OverlayCupDropActionHandler : IPlatformActionHandler
{
    /// <inheritdoc/>
    public string ActionId => "overlay.cup_drop";

    /// <inheritdoc/>
    public string PlatformId => "core";

    /// <inheritdoc/>
    public IReadOnlyList<string> CategoryPath => ["Overlays", "Bits Cup"];

    /// <inheritdoc/>
    public string DisplayName => "Drop Tokens into Overlay Cup";

    /// <inheritdoc/>
    public string RequiredPermissionKey => BuiltInPermissionKeys.ActionOverlayCupDrop;

    /// <inheritdoc/>
    public IReadOnlyList<ActionParameterSchema> Parameters =>
    [
        new("cup_slug", "Cup Slug or ID", ActionInputKind.TemplateString, IsRequired: false, DefaultValue: "default"),
        new("provider_icon_key", "Provider Icon Key (optional)", ActionInputKind.TemplateString, IsRequired: false, DefaultValue: "builtin:coin"),
        new("media_asset_id", "Media Asset ID (optional)", ActionInputKind.TemplateString, IsRequired: false),
        new("count", "Token Count", ActionInputKind.Integer, IsRequired: false, DefaultValue: "1"),
        new("amount", "Amount (optional)", ActionInputKind.Decimal, IsRequired: false),
        new("actor_display_name", "Actor Display Name (optional)", ActionInputKind.TemplateString, IsRequired: false),
        new("label", "Token Label (optional)", ActionInputKind.TemplateString, IsRequired: false),
        new("size_px", "Token Size px (optional)", ActionInputKind.Integer, IsRequired: false),
        new("tint_color", "Tint Color (optional)", ActionInputKind.TemplateString, IsRequired: false),
        new("is_test", "Test Dispatch Only (optional)", ActionInputKind.Boolean, IsRequired: false, DefaultValue: "false"),
    ];

    /// <inheritdoc/>
    public async ValueTask<string?> ExecuteAsync(
        IActionExecutionContext context,
        IReadOnlyDictionary<string, string> resolvedParameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolvedParameters);

        string cupSlug = OverlayQueueActionParsing.NormalizeOptionalChannel(resolvedParameters.GetValueOrDefault("cup_slug")) ?? "default";
        Guid? mediaAssetId = OverlayQueueActionParsing.ParseOptionalGuid(resolvedParameters.GetValueOrDefault("media_asset_id"), "media_asset_id");
        string? providerIconKey = OverlayQueueActionParsing.NormalizeOptionalChannel(resolvedParameters.GetValueOrDefault("provider_icon_key"));
        if (mediaAssetId is null && providerIconKey is null)
        {
            providerIconKey = "builtin:coin";
        }

        int count = OverlayQueueActionParsing.ParsePositiveIntOrDefault(resolvedParameters.GetValueOrDefault("count"), 1, "count");
        decimal? amount = OverlayQueueActionParsing.ParseOptionalDecimal(resolvedParameters.GetValueOrDefault("amount"), "amount");
        string? actorDisplayName = OverlayQueueActionParsing.NormalizeOptionalChannel(resolvedParameters.GetValueOrDefault("actor_display_name"));
        string? label = OverlayQueueActionParsing.NormalizeOptionalChannel(resolvedParameters.GetValueOrDefault("label"));
        int? sizePx = OverlayQueueActionParsing.ParseOptionalPositiveInt(resolvedParameters.GetValueOrDefault("size_px"), "size_px");
        string? tintColor = OverlayQueueActionParsing.NormalizeOptionalChannel(resolvedParameters.GetValueOrDefault("tint_color"));
        bool isTest = OverlayQueueActionParsing.ParseOptionalBoolean(resolvedParameters.GetValueOrDefault("is_test"));

        if (context.DryRun)
        {
            return count.ToString(CultureInfo.InvariantCulture);
        }

        if (context.ServiceProvider?.GetService(typeof(IOverlayCupService)) is not IOverlayCupService cupService)
        {
            throw new InvalidOperationException("IOverlayCupService is not registered.");
        }

        CupTokenVisual visual = new(
            MediaAssetId: mediaAssetId,
            ProviderIconKey: mediaAssetId is null ? providerIconKey : null,
            Label: label,
            SizePx: sizePx,
            TintColor: tintColor);

        int cappedCount = Math.Min(count, 200);
        List<CupTokenVisual> tokens = new(cappedCount);
        for (int i = 0; i < cappedCount; i++)
        {
            tokens.Add(visual);
        }

        CupDropResult result = await cupService
            .DropTokensAsync(
                new CupDropRequest(
                    WorkspaceId: context.WorkspaceId,
                    CupSlugOrId: cupSlug,
                    Tokens: tokens.AsReadOnly(),
                    ActorDisplayName: actorDisplayName,
                    Amount: amount,
                    SourcePlatform: context.PlatformId,
                    IsTest: isTest),
                cancellationToken)
            .ConfigureAwait(false);

        return !result.Accepted
            ? throw new ArgumentException(result.RejectionReason ?? "Cup drop rejected.", nameof(resolvedParameters))
            : result.DroppedCount.ToString(CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// Action Block handler clearing persisted tokens from an overlay physics cup (<c>overlay.cup_clear</c>).
/// </summary>
internal sealed class OverlayCupClearActionHandler : IPlatformActionHandler
{
    /// <inheritdoc/>
    public string ActionId => "overlay.cup_clear";

    /// <inheritdoc/>
    public string PlatformId => "core";

    /// <inheritdoc/>
    public IReadOnlyList<string> CategoryPath => ["Overlays", "Bits Cup"];

    /// <inheritdoc/>
    public string DisplayName => "Clear Overlay Cup";

    /// <inheritdoc/>
    public string RequiredPermissionKey => BuiltInPermissionKeys.ActionOverlayCupClear;

    /// <inheritdoc/>
    public IReadOnlyList<ActionParameterSchema> Parameters =>
    [
        new("cup_slug", "Cup Slug or ID", ActionInputKind.TemplateString, IsRequired: false, DefaultValue: "default"),
    ];

    /// <inheritdoc/>
    public async ValueTask<string?> ExecuteAsync(
        IActionExecutionContext context,
        IReadOnlyDictionary<string, string> resolvedParameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolvedParameters);

        string cupSlug = OverlayQueueActionParsing.NormalizeOptionalChannel(resolvedParameters.GetValueOrDefault("cup_slug")) ?? "default";

        if (context.DryRun)
        {
            return cupSlug;
        }

        if (context.ServiceProvider?.GetService(typeof(IOverlayCupService)) is not IOverlayCupService cupService)
        {
            throw new InvalidOperationException("IOverlayCupService is not registered.");
        }

        CupStateSnapshot? cleared = await cupService
            .ClearCupAsync(context.WorkspaceId, cupSlug, cancellationToken)
            .ConfigureAwait(false);

        return cleared is not null ? cleared.CupSlug : "none";
    }
}

/// <summary>
/// Shared parameter parsing and service resolution helpers for <c>overlay.*</c> Action Block handlers.
/// </summary>
internal static class OverlayQueueActionParsing
{
    /// <summary>
    /// Parses a <see cref="QueuePauseReason"/> string, defaulting to <see cref="QueuePauseReason.SceneRule"/> when omitted.
    /// </summary>
    public static QueuePauseReason ParsePauseReason(string? rawReason)
    {
        if (string.IsNullOrWhiteSpace(rawReason))
        {
            return QueuePauseReason.SceneRule;
        }

        string trimmed = rawReason.Trim();
        return Enum.TryParse(trimmed, ignoreCase: true, out QueuePauseReason parsed)
            && Enum.IsDefined(parsed)
            && parsed != QueuePauseReason.None
            ? parsed
            : throw new ArgumentOutOfRangeException(
                nameof(rawReason),
                rawReason,
                $"Invalid QueuePauseReason '{trimmed}'.");
    }

    /// <summary>
    /// Trims an optional string parameter, returning <see langword="null"/> when blank.
    /// </summary>
    public static string? NormalizeOptionalChannel(string? rawChannel) =>
        string.IsNullOrWhiteSpace(rawChannel) ? null : rawChannel.Trim();

    /// <summary>
    /// Parses an optional positive duration string via <see cref="Util.DurationStringToTimeSpan"/>.
    /// </summary>
    public static TimeSpan? ParseOptionalDuration(string? rawDuration)
    {
        if (string.IsNullOrWhiteSpace(rawDuration))
        {
            return null;
        }

        TimeSpan parsed = Util.DurationStringToTimeSpan(rawDuration.Trim());
        return parsed > TimeSpan.Zero
            ? parsed
            : throw new ArgumentOutOfRangeException(
                nameof(rawDuration),
                rawDuration,
                "Duration must be positive.");
    }

    /// <summary>
    /// Validates and returns a required non-empty string parameter.
    /// </summary>
    public static string RequireNonEmpty(string? rawValue, string parameterName) =>
        string.IsNullOrWhiteSpace(rawValue)
            ? throw new ArgumentException($"Parameter '{parameterName}' is required.", parameterName)
            : rawValue.Trim();

    /// <summary>
    /// Parses a required <see cref="Guid"/> parameter.
    /// </summary>
    public static Guid ParseRequiredGuid(string? rawGuid, string parameterName)
    {
        string trimmed = RequireNonEmpty(rawGuid, parameterName);
        return Guid.TryParse(trimmed, out Guid parsed)
            ? parsed
            : throw new ArgumentOutOfRangeException(parameterName, rawGuid, $"Parameter '{parameterName}' must be a valid GUID.");
    }

    /// <summary>
    /// Parses an optional <see cref="Guid"/> parameter.
    /// </summary>
    public static Guid? ParseOptionalGuid(string? rawGuid, string parameterName) => string.IsNullOrWhiteSpace(rawGuid)
            ? null
            : Guid.TryParse(rawGuid.Trim(), out Guid parsed)
            ? parsed
            : throw new ArgumentOutOfRangeException(parameterName, rawGuid, $"Parameter '{parameterName}' must be a valid GUID.");

    /// <summary>
    /// Parses an optional component visibility mode (<c>"toggle"</c> returns <see langword="null"/>).
    /// </summary>
    public static bool? ParseOptionalVisibility(string? rawVisible) => string.IsNullOrWhiteSpace(rawVisible)
            || string.Equals(rawVisible.Trim(), "toggle", StringComparison.OrdinalIgnoreCase)
            ? null
            : bool.TryParse(rawVisible.Trim(), out bool parsed)
            ? parsed
            : throw new ArgumentOutOfRangeException(nameof(rawVisible), rawVisible, "Visibility must be 'toggle', 'true', or 'false'.");

    /// <summary>
    /// Parses an optional boolean parameter, defaulting to <see langword="false"/>.
    /// </summary>
    public static bool ParseOptionalBoolean(string? rawValue) => !string.IsNullOrWhiteSpace(rawValue) && (bool.TryParse(rawValue.Trim(), out bool parsed)
            ? parsed
            : throw new ArgumentOutOfRangeException(nameof(rawValue), rawValue, "Boolean parameter must be 'true' or 'false'."));

    /// <summary>
    /// Parses an optional positive floating-point value or returns <paramref name="defaultValue"/>.
    /// </summary>
    public static double ParsePositiveDoubleOrDefault(string? rawValue, double defaultValue, string parameterName) => string.IsNullOrWhiteSpace(rawValue)
            ? defaultValue
            : double.TryParse(rawValue.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) && parsed > 0d
            ? parsed
            : throw new ArgumentOutOfRangeException(parameterName, rawValue, $"Parameter '{parameterName}' must be a positive number.");

    /// <summary>
    /// Parses an optional non-negative floating-point value or returns <paramref name="defaultValue"/>.
    /// </summary>
    public static double ParseNonNegativeDoubleOrDefault(string? rawValue, double defaultValue, string parameterName) => string.IsNullOrWhiteSpace(rawValue)
            ? defaultValue
            : double.TryParse(rawValue.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) && parsed >= 0d
            ? parsed
            : throw new ArgumentOutOfRangeException(parameterName, rawValue, $"Parameter '{parameterName}' must be a non-negative number.");

    /// <summary>
    /// Parses an optional positive integer parameter or returns <paramref name="defaultValue"/>.
    /// </summary>
    public static int ParsePositiveIntOrDefault(string? rawValue, int defaultValue, string parameterName) => string.IsNullOrWhiteSpace(rawValue)
            ? defaultValue
            : int.TryParse(rawValue.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed > 0
            ? parsed
            : throw new ArgumentOutOfRangeException(parameterName, rawValue, $"Parameter '{parameterName}' must be a positive integer.");

    /// <summary>
    /// Parses an optional positive integer parameter.
    /// </summary>
    public static int? ParseOptionalPositiveInt(string? rawValue, string parameterName) => string.IsNullOrWhiteSpace(rawValue)
            ? null
            : int.TryParse(rawValue.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed > 0
            ? parsed
            : throw new ArgumentOutOfRangeException(parameterName, rawValue, $"Parameter '{parameterName}' must be a positive integer.");

    /// <summary>
    /// Parses an optional decimal parameter.
    /// </summary>
    public static decimal? ParseOptionalDecimal(string? rawValue, string parameterName) => string.IsNullOrWhiteSpace(rawValue)
            ? null
            : decimal.TryParse(rawValue.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsed)
            ? parsed
            : throw new ArgumentOutOfRangeException(parameterName, rawValue, $"Parameter '{parameterName}' must be a valid decimal number.");

    /// <summary>
    /// Resolves <see cref="IEventBus"/> from <paramref name="context"/> or throws <see cref="InvalidOperationException"/>.
    /// </summary>
    public static IEventBus RequireEventBus(IActionExecutionContext context) =>
        context.ServiceProvider?.GetService(typeof(IEventBus)) is IEventBus eventBus
            ? eventBus
            : throw new InvalidOperationException("IEventBus is not registered.");

    /// <summary>
    /// Resolves <see cref="TimeProvider"/> from <paramref name="context"/>, falling back to <see cref="TimeProvider.System"/>.
    /// </summary>
    public static TimeProvider ResolveTimeProvider(IActionExecutionContext context) =>
        context.ServiceProvider?.GetService(typeof(TimeProvider)) as TimeProvider ?? TimeProvider.System;
}
