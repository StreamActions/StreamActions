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

using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Counters;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Overlays;
using StreamActions.Core.Polls;
using StreamActions.Core.Queues;
using StreamActions.Core.Raffles;
using StreamActions.Core.SongRequests;
using StreamActions.Core.Timers;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Web.Overlays;

/// <summary>
/// Shared resolution and snapshot projection helpers used by <see cref="Hubs.OverlayHub"/> and <see cref="Endpoints.OverlayEndpoints"/>.
/// </summary>
internal static class OverlayResolverHelper
{
    /// <summary>
    /// Resolves a <see cref="WorkspaceOverlay"/> and its owning <see cref="Workspace"/> by <paramref name="overlayId"/> alone.
    /// </summary>
    /// <param name="services">The request or hub service provider.</param>
    /// <param name="overlayId">The overlay identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The resolved overlay and optional workspace, or <see langword="null"/> if not found.</returns>
    public static async ValueTask<(WorkspaceOverlay Overlay, Workspace? Workspace)?> ResolveOverlayByIdAsync(
        IServiceProvider services,
        Guid overlayId,
        CancellationToken cancellationToken)
    {
        if (overlayId == Guid.Empty)
        {
            return null;
        }

        IWorkspaceOverlayService? overlayService = services.GetService<IWorkspaceOverlayService>();
        if (overlayService is null)
        {
            return null;
        }

        IWorkspaceStore? workspaceStore = services.GetService<IWorkspaceStore>();
        if (workspaceStore is not null)
        {
            IReadOnlyList<Workspace> workspaces = await workspaceStore.GetAllAsync(cancellationToken).ConfigureAwait(false);
            foreach (Workspace workspace in workspaces)
            {
                WorkspaceOverlay? match = await overlayService
                    .GetByIdAsync(workspace.Id, overlayId, cancellationToken)
                    .ConfigureAwait(false);
                if (match is not null)
                {
                    return (match, workspace);
                }
            }
        }

        WorkspaceOverlay? fallback = await overlayService
            .GetByIdAsync(Guid.Empty, overlayId, cancellationToken)
            .ConfigureAwait(false);
        return fallback is null ? null : (fallback, null);
    }

    /// <summary>
    /// Evaluates whether <see cref="BuiltInPermissionKeys.FeatureOverlaysExternalFonts"/> is granted for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="services">The service provider.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="workspace">Optional already-loaded workspace entity.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> if external fonts are granted; otherwise <see langword="false"/>.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
    public static async ValueTask<bool> IsExternalFontsGrantedAsync(
        IServiceProvider services,
        Guid workspaceId,
        Workspace? workspace,
        CancellationToken cancellationToken)
    {
        IPermissionService? permissionService = services.GetService<IPermissionService>();
        if (permissionService is null)
        {
            return false;
        }

        string platformId = string.IsNullOrWhiteSpace(workspace?.PrimaryPlatformId)
            ? "portal"
            : workspace.PrimaryPlatformId.Trim().ToLowerInvariant();

        PlatformUserIdentity featureActor = new(
            PlatformId: platformId,
            PlatformUserId: "__workspace__",
            Username: "workspace",
            Designations: PlatformUserDesignations.Broadcaster);

        return await permissionService
            .IsAllowedAsync(workspaceId, featureActor, BuiltInPermissionKeys.FeatureOverlaysExternalFonts, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Resolves normalized BCP-47 culture code, writing direction (<c>ltr</c> or <c>rtl</c>), and timezone identifier for <paramref name="workspace"/>.
    /// </summary>
    /// <param name="workspace">The workspace entity, if available.</param>
    /// <returns>The resolved culture, direction, and timezone tuple.</returns>
    public static (string BotCulture, string Direction, string TimeZoneId) ResolveLocalization(Workspace? workspace)
    {
        string botCulture = string.IsNullOrWhiteSpace(workspace?.BotCulture)
            ? "en-US"
            : workspace.BotCulture.Trim();

        string direction = ResolveDirection(botCulture);
        string timeZoneId = string.IsNullOrWhiteSpace(workspace?.TimeZoneId)
            ? "UTC"
            : workspace.TimeZoneId.Trim();

        return (botCulture, direction, timeZoneId);
    }

    /// <summary>
    /// Resolves the HTML <c>dir</c> attribute (<c>rtl</c> or <c>ltr</c>) for a BCP-47 culture tag.
    /// </summary>
    /// <param name="cultureName">The BCP-47 culture name.</param>
    /// <returns><c>rtl</c> for right-to-left cultures; otherwise <c>ltr</c>.</returns>
    public static string ResolveDirection(string? cultureName)
    {
        if (string.IsNullOrWhiteSpace(cultureName))
        {
            return "ltr";
        }

        try
        {
            CultureInfo culture = CultureInfo.GetCultureInfo(cultureName.Trim());
            return culture.TextInfo.IsRightToLeft ? "rtl" : "ltr";
        }
        catch (CultureNotFoundException)
        {
            string normalized = cultureName.Trim();
            return normalized.StartsWith("ar", StringComparison.OrdinalIgnoreCase)
                || normalized.StartsWith("he", StringComparison.OrdinalIgnoreCase)
                || normalized.StartsWith("fa", StringComparison.OrdinalIgnoreCase)
                || normalized.StartsWith("ur", StringComparison.OrdinalIgnoreCase)
                ? "rtl"
                : "ltr";
        }
    }

    /// <summary>
    /// Builds a complete <see cref="OverlaySnapshotDto"/> for <paramref name="overlay"/> including sanitized CSS,
    /// workspace localization settings, and initial live data bindings.
    /// </summary>
    /// <param name="services">The service provider.</param>
    /// <param name="overlay">The overlay entity.</param>
    /// <param name="workspace">The owning workspace entity, if loaded.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The constructed <see cref="OverlaySnapshotDto"/>.</returns>
    public static async ValueTask<OverlaySnapshotDto> BuildSnapshotAsync(
        IServiceProvider services,
        WorkspaceOverlay overlay,
        Workspace? workspace,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(overlay);

        if (workspace is null)
        {
            IWorkspaceStore? workspaceStore = services.GetService<IWorkspaceStore>();
            if (workspaceStore is not null)
            {
                workspace = await workspaceStore.GetByIdAsync(overlay.WorkspaceId, cancellationToken).ConfigureAwait(false);
            }
        }

        bool externalFontsGranted = await IsExternalFontsGrantedAsync(services, overlay.WorkspaceId, workspace, cancellationToken)
            .ConfigureAwait(false);
        (string botCulture, string direction, string timeZoneId) = ResolveLocalization(workspace);

        OverlayCssSanitizer cssSanitizer = services.GetService<OverlayCssSanitizer>() ?? new OverlayCssSanitizer();
        OverlayDefinitionDocument definition = DeserializeDefinitionSafe(overlay.DefinitionJson);

        string sanitizedCanvasCss = cssSanitizer.SanitizeCanvasCss(overlay.CustomCss, externalFontsGranted).SanitizedCss;
        Dictionary<Guid, string> scopedComponentCss = [];
        foreach (OverlayComponentDefinition component in definition.Components)
        {
            if (component.Id == Guid.Empty || string.IsNullOrWhiteSpace(component.CustomCss))
            {
                continue;
            }

            CssSanitizationResult scopedResult = cssSanitizer.SanitizeAndScopeComponentCss(
                component.Id,
                component.CustomCss,
                externalFontsGranted);
            if (!string.IsNullOrWhiteSpace(scopedResult.SanitizedCss))
            {
                scopedComponentCss[component.Id] = scopedResult.SanitizedCss;
            }
        }

        IReadOnlyList<string> externalFontUrls = externalFontsGranted
            ? OverlayCspBuilder.DeserializeExternalFontUrls(overlay.ExternalFontUrlsJson)
            : [];

        TimeProvider timeProvider = services.GetService<TimeProvider>() ?? TimeProvider.System;
        DateTimeOffset now = timeProvider.GetUtcNow();

        IReadOnlyList<OverlayCountdownTimerDto> timers = await LoadCountdownTimersAsync(services, overlay.WorkspaceId, now, cancellationToken)
            .ConfigureAwait(false);
        IReadOnlyList<OverlayCounterDto> counters = await LoadCountersAsync(services, overlay.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);
        IReadOnlyList<OverlayPollSnapshotDto> polls = await LoadPollsAsync(services, overlay.WorkspaceId, definition, cancellationToken)
            .ConfigureAwait(false);
        IReadOnlyList<OverlayViewerQueueSnapshotDto> queues = await LoadQueuesAsync(services, overlay.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);
        IReadOnlyList<OverlayRaffleSnapshotDto> raffles = await LoadRafflesAsync(services, overlay.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);
        OverlayNowPlayingDto? nowPlaying = await LoadNowPlayingAsync(services, overlay.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);
        IReadOnlyList<CupStateSnapshot> cups = await LoadCupsAsync(services, overlay.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);

        return new OverlaySnapshotDto(
            OverlayId: overlay.Id,
            WorkspaceId: overlay.WorkspaceId,
            Name: overlay.Name,
            Slug: overlay.Slug,
            Width: overlay.Width,
            Height: overlay.Height,
            ScalingMode: overlay.ScalingMode,
            Revision: overlay.Revision,
            BotCulture: botCulture,
            Direction: direction,
            TimeZoneId: timeZoneId,
            SanitizedCanvasCss: sanitizedCanvasCss,
            ScopedComponentCss: scopedComponentCss,
            ExternalFontUrls: externalFontUrls,
            Definition: definition,
            CountdownTimers: timers,
            Counters: counters,
            Polls: polls,
            Queues: queues,
            Raffles: raffles,
            NowPlaying: nowPlaying,
            Cups: cups);
    }

    /// <summary>
    /// Converts a <see cref="CountdownTimerSnapshot"/> to <see cref="OverlayCountdownTimerDto"/>.
    /// </summary>
    /// <param name="snapshot">The core timer snapshot.</param>
    /// <param name="now">Current UTC timestamp.</param>
    /// <returns>The projected <see cref="OverlayCountdownTimerDto"/>.</returns>
    public static OverlayCountdownTimerDto ToCountdownTimerDto(CountdownTimerSnapshot snapshot, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        DateTimeOffset? targetEndUtc = snapshot.Timer.RunStatus == CountdownTimerRunStatus.Running
            ? now.AddSeconds(snapshot.RemainingSeconds)
            : null;

        return new OverlayCountdownTimerDto(
            TimerId: snapshot.Timer.Id,
            Name: snapshot.Timer.Name,
            Slug: snapshot.Timer.TimerSlug,
            RunStatus: snapshot.Timer.RunStatus,
            RemainingSeconds: snapshot.RemainingSeconds,
            FormattedRemaining: snapshot.FormattedRemaining,
            FormattedDisplayText: snapshot.FormattedDisplayText,
            TargetEndUtc: targetEndUtc);
    }

    /// <summary>
    /// Safely deserializes an <see cref="OverlayDefinitionDocument"/> from JSON.
    /// </summary>
    /// <param name="definitionJson">The serialized JSON string.</param>
    /// <returns>The parsed <see cref="OverlayDefinitionDocument"/>.</returns>
    private static OverlayDefinitionDocument DeserializeDefinitionSafe(string? definitionJson)
    {
        if (string.IsNullOrWhiteSpace(definitionJson))
        {
            return new OverlayDefinitionDocument();
        }

        try
        {
            return OverlayJson.DeserializeDefinition(definitionJson);
        }
        catch (JsonException)
        {
            return new OverlayDefinitionDocument();
        }
    }

    /// <summary>
    /// Loads live countdown timer snapshots when <see cref="ICountdownTimerService"/> is registered.
    /// </summary>
    private static async ValueTask<IReadOnlyList<OverlayCountdownTimerDto>> LoadCountdownTimersAsync(
        IServiceProvider services,
        Guid workspaceId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ICountdownTimerService? timerService = services.GetService<ICountdownTimerService>();
        if (timerService is null)
        {
            return [];
        }

        IReadOnlyList<CountdownTimerSnapshot> timers = await timerService
            .ListTimersAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);
        return [.. timers.Select(t => ToCountdownTimerDto(t, now))];
    }

    /// <summary>
    /// Loads workspace counter snapshots when <see cref="ICounterService"/> is registered.
    /// </summary>
    private static async ValueTask<IReadOnlyList<OverlayCounterDto>> LoadCountersAsync(
        IServiceProvider services,
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        ICounterService? counterService = services.GetService<ICounterService>();
        if (counterService is null)
        {
            return [];
        }

        IReadOnlyList<WorkspaceCounterInfo> counters = await counterService
            .GetAllAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);
        return [.. counters.Select(static c => new OverlayCounterDto(c.Id, c.CounterName, c.ScopeMode, c.GameCategory, c.CurrentValue))];
    }

    /// <summary>
    /// Loads active polls plus any poll identifiers explicitly pinned in <c>poll_prediction</c> components.
    /// </summary>
    private static async ValueTask<IReadOnlyList<OverlayPollSnapshotDto>> LoadPollsAsync(
        IServiceProvider services,
        Guid workspaceId,
        OverlayDefinitionDocument definition,
        CancellationToken cancellationToken)
    {
        IPollService? pollService = services.GetService<IPollService>();
        if (pollService is null)
        {
            return [];
        }

        IReadOnlyList<WorkspacePoll> activePolls = await pollService
            .ListByWorkspaceAsync(workspaceId, includeClosed: false, includeDetails: true, cancellationToken)
            .ConfigureAwait(false);

        Dictionary<Guid, WorkspacePoll> byId = [];
        foreach (WorkspacePoll poll in activePolls)
        {
            byId[poll.Id] = poll;
        }

        foreach (OverlayComponentDefinition component in definition.Components)
        {
            if (!string.Equals(component.ComponentType, "poll_prediction", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (TryExtractGuidConfigProperty(component.ConfigJson, "pollId", out Guid pinnedPollId)
                && !byId.ContainsKey(pinnedPollId))
            {
                WorkspacePoll? pinned = await pollService
                    .GetByIdAsync(workspaceId, pinnedPollId, includeDetails: true, cancellationToken)
                    .ConfigureAwait(false);
                if (pinned is not null)
                {
                    byId[pinned.Id] = pinned;
                }
            }
        }

        return [.. byId.Values.Select(ProjectPollSnapshot)];
    }

    /// <summary>
    /// Projects a <see cref="WorkspacePoll"/> entity into an <see cref="OverlayPollSnapshotDto"/> respecting visibility rules.
    /// </summary>
    private static OverlayPollSnapshotDto ProjectPollSnapshot(WorkspacePoll poll)
    {
        bool resultsVisible = poll.ResultsVisibility == PollResultsVisibility.Live
            || poll.Status == EngagementInstanceStatus.Closed;

        Dictionary<Guid, int> voteCounts = [];
        foreach (WorkspacePollVote vote in poll.Votes)
        {
            _ = voteCounts.TryGetValue(vote.OptionId, out int count);
            voteCounts[vote.OptionId] = count + 1;
        }

        int totalVotes = resultsVisible ? poll.Votes.Count : 0;
        List<OverlayPollOptionDto> options = new(poll.Options.Count);
        foreach (WorkspacePollOption option in poll.Options.OrderBy(static o => o.OptionNumber))
        {
            int count = resultsVisible ? voteCounts.GetValueOrDefault(option.Id) : 0;
            double percent = resultsVisible && totalVotes > 0 ? count * 100d / totalVotes : 0d;
            options.Add(new OverlayPollOptionDto(option.Id, option.OptionNumber, option.Label, count, percent));
        }

        return new OverlayPollSnapshotDto(
            PollId: poll.Id,
            Title: poll.Title,
            Slug: poll.Slug,
            IsPrimary: poll.IsPrimary,
            Status: poll.Status,
            DisplayType: poll.DisplayType,
            ResultsVisibility: poll.ResultsVisibility,
            ShowVoteCount: poll.ShowVoteCount,
            ShowVotePercent: poll.ShowVotePercent,
            ResultsVisible: resultsVisible,
            TotalVotes: totalVotes,
            ClosesAtUtc: poll.ClosesAtUtc,
            PausedRemainingSeconds: poll.PausedRemainingSeconds,
            Options: options.AsReadOnly());
    }

    /// <summary>
    /// Loads active viewer queues when <see cref="IViewerQueueService"/> is registered.
    /// </summary>
    private static async ValueTask<IReadOnlyList<OverlayViewerQueueSnapshotDto>> LoadQueuesAsync(
        IServiceProvider services,
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        IViewerQueueService? queueService = services.GetService<IViewerQueueService>();
        if (queueService is null)
        {
            return [];
        }

        IReadOnlyList<WorkspaceViewerQueue> queues = await queueService
            .ListByWorkspaceAsync(workspaceId, includeClosed: false, includeEntries: true, cancellationToken)
            .ConfigureAwait(false);

        List<OverlayViewerQueueSnapshotDto> results = new(queues.Count);
        foreach (WorkspaceViewerQueue queue in queues)
        {
            List<OverlayViewerQueueEntryDto> waiting =
            [
                .. queue.Entries
                    .Where(static e => e.Status == ViewerQueueEntryStatus.Waiting)
                    .OrderBy(static e => e.Position)
                    .Select(static e => new OverlayViewerQueueEntryDto(e.Position, e.DisplayName)),
            ];
            results.Add(new OverlayViewerQueueSnapshotDto(
                queue.Id,
                queue.Title,
                queue.Slug,
                queue.IsPrimary,
                queue.Status,
                waiting.Count,
                waiting.AsReadOnly()));
        }

        return results.AsReadOnly();
    }

    /// <summary>
    /// Loads active raffles when <see cref="IRaffleService"/> is registered.
    /// </summary>
    private static async ValueTask<IReadOnlyList<OverlayRaffleSnapshotDto>> LoadRafflesAsync(
        IServiceProvider services,
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        IRaffleService? raffleService = services.GetService<IRaffleService>();
        if (raffleService is null)
        {
            return [];
        }

        IReadOnlyList<WorkspaceRaffle> raffles = await raffleService
            .ListByWorkspaceAsync(workspaceId, includeClosed: false, includeDetails: true, cancellationToken)
            .ConfigureAwait(false);

        return
        [
            .. raffles.Select(static r => new OverlayRaffleSnapshotDto(
                r.Id,
                r.Title,
                r.Slug,
                r.IsPrimary,
                r.Status,
                r.Keyword,
                r.Entries.Count,
                r.Winners.OrderByDescending(static w => w.DrawSequence).FirstOrDefault()?.DisplayName)),
        ];
    }

    /// <summary>
    /// Loads metadata-only currently playing song information when <see cref="ISongRequestService"/> is registered.
    /// </summary>
    private static async ValueTask<OverlayNowPlayingDto?> LoadNowPlayingAsync(
        IServiceProvider services,
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        ISongRequestService? songService = services.GetService<ISongRequestService>();
        if (songService is null)
        {
            return null;
        }

        SongQueueSnapshot snapshot = await songService.GetQueueAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        return snapshot.CurrentSong is null
            ? null
            : new OverlayNowPlayingDto(
                ItemId: snapshot.CurrentSong.Id,
                Title: snapshot.CurrentSong.Title,
                ChannelTitle: snapshot.CurrentSong.ChannelTitle,
                RequesterDisplayName: snapshot.CurrentSong.RequesterDisplayName,
                DurationSeconds: snapshot.CurrentSong.DurationSeconds,
                QueuedCount: snapshot.QueuedSongs.Count);
    }

    /// <summary>
    /// Loads persisted Bits Cup states when <see cref="IOverlayCupService"/> is registered.
    /// </summary>
    private static async ValueTask<IReadOnlyList<CupStateSnapshot>> LoadCupsAsync(
        IServiceProvider services,
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        IOverlayCupService? cupService = services.GetService<IOverlayCupService>();
        return cupService is null
            ? []
            : await cupService.ListCupsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Attempts to read a <see cref="Guid"/> property from a component <c>ConfigJson</c> payload.
    /// </summary>
    private static bool TryExtractGuidConfigProperty(string? configJson, string propertyName, out Guid value)
    {
        value = Guid.Empty;
        if (string.IsNullOrWhiteSpace(configJson))
        {
            return false;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(configJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase)
                    && prop.Value.ValueKind == JsonValueKind.String
                    && Guid.TryParse(prop.Value.GetString(), out Guid parsed)
                    && parsed != Guid.Empty)
                {
                    value = parsed;
                    return true;
                }
            }
        }
        catch (JsonException)
        {
            return false;
        }

        return false;
    }
}
