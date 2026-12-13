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

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Actions;
using StreamActions.Core.Auth;
using StreamActions.Core.Engagement;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;

namespace StreamActions.Web.Portal;

/// <summary>
/// Default implementation of <see cref="IViewerPortalService"/> evaluating Tier-1 global flags,
/// workspace public portal settings, Tier-2 viewer permissions, linked identities, and OAuth login availability.
/// </summary>
public sealed class ViewerPortalService : IViewerPortalService
{
    /// <summary>
    /// The workspace persistence store.
    /// </summary>
    private readonly IWorkspaceStore _workspaceStore;

    /// <summary>
    /// The two-tier permission evaluation service.
    /// </summary>
    private readonly IPermissionService _permissionService;

    /// <summary>
    /// The isolated viewer session cookie helper.
    /// </summary>
    private readonly ViewerSessionCookieHelper _cookieHelper;

    /// <summary>
    /// The OAuth client configuration resolver respecting instance OAuth app policies.
    /// </summary>
    private readonly IOAuthClientConfigResolver _oauthClientConfigResolver;

    /// <summary>
    /// Registered platform OAuth providers.
    /// </summary>
    private readonly IReadOnlyList<IPlatformOAuthProvider> _oauthProviders;

    /// <summary>
    /// Optional canonical viewer identity service.
    /// </summary>
    private readonly IViewerIdentityService? _viewerIdentityService;

    /// <summary>
    /// Optional HTTP context accessor used when reading the viewer session cookie.
    /// </summary>
    private readonly IHttpContextAccessor? _httpContextAccessor;

    /// <summary>
    /// Time provider supplying UTC timestamps for session validation.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="ViewerPortalService"/> class.
    /// </summary>
    /// <param name="workspaceStore">The workspace persistence store.</param>
    /// <param name="permissionService">The permission evaluation service.</param>
    /// <param name="cookieHelper">The isolated viewer session cookie helper.</param>
    /// <param name="oauthClientConfigResolver">The OAuth client configuration resolver.</param>
    /// <param name="oauthProviders">All registered platform OAuth providers.</param>
    /// <param name="viewerIdentityService">Optional canonical viewer identity service.</param>
    /// <param name="httpContextAccessor">Optional HTTP context accessor.</param>
    /// <param name="timeProvider">Optional time provider; defaults to <see cref="TimeProvider.System"/>.</param>
    [ActivatorUtilitiesConstructor]
    public ViewerPortalService(
        IWorkspaceStore workspaceStore,
        IPermissionService permissionService,
        ViewerSessionCookieHelper cookieHelper,
        IOAuthClientConfigResolver oauthClientConfigResolver,
        IEnumerable<IPlatformOAuthProvider> oauthProviders,
        IViewerIdentityService? viewerIdentityService = null,
        IHttpContextAccessor? httpContextAccessor = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(workspaceStore);
        ArgumentNullException.ThrowIfNull(permissionService);
        ArgumentNullException.ThrowIfNull(cookieHelper);
        ArgumentNullException.ThrowIfNull(oauthClientConfigResolver);
        ArgumentNullException.ThrowIfNull(oauthProviders);

        this._workspaceStore = workspaceStore;
        this._permissionService = permissionService;
        this._cookieHelper = cookieHelper;
        this._oauthClientConfigResolver = oauthClientConfigResolver;
        this._oauthProviders = [.. oauthProviders];
        this._viewerIdentityService = viewerIdentityService;
        this._httpContextAccessor = httpContextAccessor;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async ValueTask<PortalPageContext> EvaluatePageAccessAsync(
        string workspaceSlug,
        string pageViewPermissionKey,
        string? interactivePermissionKey = null,
        ViewerSessionCookiePayload? viewerOverride = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(workspaceSlug))
        {
            return CreateNotFoundContext();
        }

        Workspace? workspace = await this._workspaceStore
            .GetBySlugAsync(workspaceSlug.Trim(), ct)
            .ConfigureAwait(false);

        if (workspace is null)
        {
            return CreateNotFoundContext();
        }

        TimeZoneInfo workspaceTimeZone = ScheduleTimeZoneHelper.ResolveEffectiveTimeZone(null, workspace.TimeZoneId);

        ViewerSessionCookiePayload? viewer = viewerOverride is not null
            ? this.ValidateViewerPayload(viewerOverride, workspace.Id)
            : this.GetCurrentViewer(this._httpContextAccessor?.HttpContext, workspace.Id);

        PlatformUserIdentity featureActor = BuildFeatureActor(workspace);
        PlatformUserIdentity anonymousActor = BuildAnonymousActor(workspace);

        PermissionEvaluationResult globalAnonymous = await this._permissionService
            .EvaluateAsync(workspace.Id, featureActor, BuiltInPermissionKeys.FeaturePublicAnonymousAccess, ct)
            .ConfigureAwait(false);
        PermissionEvaluationResult globalViewerLogin = await this._permissionService
            .EvaluateAsync(workspace.Id, featureActor, BuiltInPermissionKeys.FeaturePublicViewerLogin, ct)
            .ConfigureAwait(false);
        PermissionEvaluationResult globalViewerActions = await this._permissionService
            .EvaluateAsync(workspace.Id, featureActor, BuiltInPermissionKeys.FeaturePublicViewerActions, ct)
            .ConfigureAwait(false);

        bool allowAnonymous = globalAnonymous.IsAllowed && workspace.AllowAnonymousPublicPages;
        bool allowViewerLogin = globalViewerLogin.IsAllowed && workspace.AllowViewerLogin;
        bool allowViewerActions = globalViewerActions.IsAllowed;

        ViewerSessionCookiePayload? effectiveViewer = allowViewerLogin ? viewer : null;
        PlatformUserIdentity evaluationActor = effectiveViewer is not null
            ? BuildViewerActor(effectiveViewer)
            : anonymousActor;

        IReadOnlyList<WorkspaceViewerIdentity> linkedIdentities = effectiveViewer is not null && this._viewerIdentityService is not null
            ? await this._viewerIdentityService.GetIdentitiesAsync(workspace.Id, effectiveViewer.ViewerProfileId, ct).ConfigureAwait(false)
            : [];

        IReadOnlyList<PortalOAuthPlatformOption> availablePlatforms = allowViewerLogin
            ? await this.ResolveAvailableOAuthPlatformsAsync(workspace.Id, featureActor, ct).ConfigureAwait(false)
            : [];

        if (effectiveViewer is null && !allowAnonymous)
        {
            PortalAccessStatus status = allowViewerLogin
                ? PortalAccessStatus.RequireViewerLogin
                : PortalAccessStatus.Forbidden;
            string denialReason = allowViewerLogin
                ? "Sign in with a supported platform account to access this workspace portal."
                : "Public portal access is disabled for this workspace.";

            return new PortalPageContext(
                Workspace: workspace,
                Viewer: null,
                LinkedIdentities: [],
                AccessStatus: status,
                CanInteract: false,
                AllowAnonymous: allowAnonymous,
                AllowViewerLogin: allowViewerLogin,
                AllowViewerActions: allowViewerActions,
                EnabledPages: [],
                AvailableOAuthPlatforms: availablePlatforms,
                DenialReason: denialReason,
                WorkspaceTimeZone: workspaceTimeZone);
        }

        string? normalizedPageViewKey = string.IsNullOrWhiteSpace(pageViewPermissionKey)
            ? null
            : pageViewPermissionKey.Trim();

        PermissionEvaluationResult? currentPageViewResult = normalizedPageViewKey is not null
            ? await this._permissionService.EvaluateAsync(workspace.Id, evaluationActor, normalizedPageViewKey, ct).ConfigureAwait(false)
            : null;

        IReadOnlyList<PortalPageLink> enabledPages = await this.ResolveEnabledPagesAsync(
            workspace,
            evaluationActor,
            normalizedPageViewKey,
            currentPageViewResult,
            ct).ConfigureAwait(false);

        if (currentPageViewResult is not null && !currentPageViewResult.IsAllowed)
        {
            return new PortalPageContext(
                Workspace: workspace,
                Viewer: effectiveViewer,
                LinkedIdentities: linkedIdentities,
                AccessStatus: PortalAccessStatus.Forbidden,
                CanInteract: false,
                AllowAnonymous: allowAnonymous,
                AllowViewerLogin: allowViewerLogin,
                AllowViewerActions: allowViewerActions,
                EnabledPages: enabledPages,
                AvailableOAuthPlatforms: availablePlatforms,
                DenialReason: string.IsNullOrWhiteSpace(currentPageViewResult.Reason)
                    ? "You do not have permission to view this public portal page."
                    : currentPageViewResult.Reason,
                WorkspaceTimeZone: workspaceTimeZone);
        }

        if (effectiveViewer is null)
        {
            return new PortalPageContext(
                Workspace: workspace,
                Viewer: null,
                LinkedIdentities: [],
                AccessStatus: PortalAccessStatus.AllowedReadOnly,
                CanInteract: false,
                AllowAnonymous: allowAnonymous,
                AllowViewerLogin: allowViewerLogin,
                AllowViewerActions: allowViewerActions,
                EnabledPages: enabledPages,
                AvailableOAuthPlatforms: availablePlatforms,
                DenialReason: null,
                WorkspaceTimeZone: workspaceTimeZone);
        }

        bool canInteract = allowViewerActions;
        string? interactiveDenialReason = null;

        if (!allowViewerActions)
        {
            canInteract = false;
            interactiveDenialReason = "Interactive viewer actions are disabled for this workspace.";
        }
        else if (!string.IsNullOrWhiteSpace(interactivePermissionKey))
        {
            PermissionEvaluationResult interactiveResult = await this._permissionService
                .EvaluateAsync(workspace.Id, evaluationActor, interactivePermissionKey.Trim(), ct)
                .ConfigureAwait(false);

            canInteract = interactiveResult.IsAllowed;
            if (!canInteract)
            {
                interactiveDenialReason = string.IsNullOrWhiteSpace(interactiveResult.Reason)
                    ? "You do not have permission to perform interactive actions on this page."
                    : interactiveResult.Reason;
            }
        }

        PortalAccessStatus accessStatus = canInteract
            ? PortalAccessStatus.AllowedInteractive
            : PortalAccessStatus.AllowedReadOnly;

        return new PortalPageContext(
            Workspace: workspace,
            Viewer: effectiveViewer,
            LinkedIdentities: linkedIdentities,
            AccessStatus: accessStatus,
            CanInteract: canInteract,
            AllowAnonymous: allowAnonymous,
            AllowViewerLogin: allowViewerLogin,
            AllowViewerActions: allowViewerActions,
            EnabledPages: enabledPages,
            AvailableOAuthPlatforms: availablePlatforms,
            DenialReason: interactiveDenialReason,
            WorkspaceTimeZone: workspaceTimeZone);
    }

    /// <inheritdoc />
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
    public SimulcastPlatformEligibility EvaluateSimulcastEligibility(
        string? eligibilityRulesJson,
        IReadOnlyList<WorkspaceViewerIdentity> linkedIdentities,
        string workspaceSlug)
    {
        EngagementEligibilityRules rules = EngagementEligibilityRules.FromJsonOrDefault(eligibilityRulesJson);
        string[] allowedPlatforms = rules.AllowedPlatformIds is null
            ? []
            : [.. rules.AllowedPlatformIds
                .Where(static id => !string.IsNullOrWhiteSpace(id))
                .Select(static id => id.Trim().ToLowerInvariant())
                .Distinct(StringComparer.OrdinalIgnoreCase)];

        if (allowedPlatforms.Length == 0)
        {
            return new SimulcastPlatformEligibility(
                IsEligible: true,
                HasPlatformRestriction: false,
                AllowedPlatformIds: [],
                BadgeText: null,
                MissingPlatformPrompt: null);
        }

        string[] displayNames = [.. allowedPlatforms.Select(PortalPlatformFormatting.FormatDisplayName)];
        string badgeText = displayNames.Length == 1
            ? $"{displayNames[0]} Only"
            : $"{string.Join(" / ", displayNames)} Only";

        bool isEligible = linkedIdentities is not null
            && linkedIdentities.Any(identity =>
                !string.IsNullOrWhiteSpace(identity.PlatformId)
                && allowedPlatforms.Contains(identity.PlatformId.Trim(), StringComparer.OrdinalIgnoreCase));

        string? missingPrompt = null;
        if (!isEligible)
        {
            string profilePath = string.IsNullOrWhiteSpace(workspaceSlug)
                ? "profile"
                : $"/c/{Uri.EscapeDataString(workspaceSlug.Trim())}/profile";
            string requiredList = string.Join(" or ", displayNames);
            missingPrompt = $"Requires a linked {requiredList} account. Link your account on {profilePath}.";
        }

        return new SimulcastPlatformEligibility(
            IsEligible: isEligible,
            HasPlatformRestriction: true,
            AllowedPlatformIds: allowedPlatforms,
            BadgeText: badgeText,
            MissingPlatformPrompt: missingPrompt);
    }

    /// <inheritdoc />
    public ViewerSessionCookiePayload? GetCurrentViewer(HttpContext? httpContext, Guid workspaceId) =>
        this._cookieHelper.ReadCookie(httpContext, workspaceId);

    /// <summary>
    /// Creates a <see cref="PortalPageContext"/> representing a missing workspace.
    /// </summary>
    /// <returns>A <see cref="PortalAccessStatus.NotFound"/> context.</returns>
    private static PortalPageContext CreateNotFoundContext() => new(
        Workspace: null,
        Viewer: null,
        LinkedIdentities: [],
        AccessStatus: PortalAccessStatus.NotFound,
        CanInteract: false,
        AllowAnonymous: false,
        AllowViewerLogin: false,
        AllowViewerActions: false,
        EnabledPages: [],
        AvailableOAuthPlatforms: [],
        DenialReason: "Workspace not found.",
        WorkspaceTimeZone: TimeZoneInfo.Utc);

    /// <summary>
    /// Builds a workspace-scoped <see cref="PlatformUserIdentity"/> used to evaluate Tier-1 globally gated feature flags.
    /// </summary>
    /// <param name="workspace">The target workspace.</param>
    /// <returns>A workspace-level <see cref="PlatformUserIdentity"/> actor.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
    private static PlatformUserIdentity BuildFeatureActor(Workspace workspace)
    {
        string platformId = string.IsNullOrWhiteSpace(workspace.PrimaryPlatformId)
            ? "portal"
            : workspace.PrimaryPlatformId.Trim().ToLowerInvariant();

        return new PlatformUserIdentity(
            PlatformId: platformId,
            PlatformUserId: "__workspace__",
            Username: "workspace",
            Designations: PlatformUserDesignations.Broadcaster);
    }

    /// <summary>
    /// Builds an anonymous <see cref="PlatformUserIdentity"/> scoped to <see cref="PlatformUserDesignations.Everyone"/>.
    /// </summary>
    /// <param name="workspace">The target workspace.</param>
    /// <returns>An anonymous <see cref="PlatformUserIdentity"/> actor.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
    private static PlatformUserIdentity BuildAnonymousActor(Workspace workspace)
    {
        string platformId = string.IsNullOrWhiteSpace(workspace.PrimaryPlatformId)
            ? "portal"
            : workspace.PrimaryPlatformId.Trim().ToLowerInvariant();

        return new PlatformUserIdentity(
            PlatformId: platformId,
            PlatformUserId: "__anonymous__",
            Username: "anonymous",
            Designations: PlatformUserDesignations.Everyone);
    }

    /// <summary>
    /// Builds a <see cref="PlatformUserIdentity"/> for an authenticated viewer session.
    /// </summary>
    /// <param name="viewer">The validated viewer session payload.</param>
    /// <returns>The viewer <see cref="PlatformUserIdentity"/> actor.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
    private static PlatformUserIdentity BuildViewerActor(ViewerSessionCookiePayload viewer)
    {
        string username = string.IsNullOrWhiteSpace(viewer.Login)
            ? viewer.DisplayName
            : viewer.Login;

        return new PlatformUserIdentity(
            PlatformId: viewer.PlatformId.Trim().ToLowerInvariant(),
            PlatformUserId: viewer.PlatformUserId.Trim(),
            Username: string.IsNullOrWhiteSpace(username) ? viewer.PlatformUserId : username.Trim(),
            Designations: viewer.Designations | PlatformUserDesignations.Everyone);
    }

    /// <summary>
    /// Builds the ordered catalog of Public Viewer Portal navigation pages for <paramref name="workspaceSlug"/>.
    /// </summary>
    /// <param name="workspaceSlug">The workspace URL slug.</param>
    /// <returns>All candidate <see cref="PortalPageLink"/> entries.</returns>
    private static IReadOnlyList<PortalPageLink> BuildPageCatalog(string workspaceSlug)
    {
        string encodedSlug = Uri.EscapeDataString(workspaceSlug.Trim());
        string basePath = $"/c/{encodedSlug}";
        return
        [
            new("commands", "Commands", $"{basePath}/commands", BuiltInPermissionKeys.UiPublicCommandsView, null, "ui.public.nav.commands"),
            new("polls", "Polls", $"{basePath}/polls", BuiltInPermissionKeys.UiPublicPollsView, BuiltInPermissionKeys.UiPublicPollsVote, "ui.public.nav.polls"),
            new("quotes", "Quotes", $"{basePath}/quotes", BuiltInPermissionKeys.UiPublicQuotesView, null, "ui.public.nav.quotes"),
            new("leaderboards", "Leaderboards", $"{basePath}/leaderboards", BuiltInPermissionKeys.UiPublicLeaderboardsView, null, "ui.public.nav.leaderboards"),
            new("queues", "Queues", $"{basePath}/queues", BuiltInPermissionKeys.UiPublicQueueView, BuiltInPermissionKeys.UiPublicQueuesJoin, "ui.public.nav.queues"),
            new("raffles", "Raffles", $"{basePath}/raffles", BuiltInPermissionKeys.UiPublicGiveawayView, BuiltInPermissionKeys.UiPublicRafflesEnter, "ui.public.nav.raffles"),
            new("songs", "Songs", $"{basePath}/songs", BuiltInPermissionKeys.UiPublicSongsView, null, "ui.public.nav.songs"),
            new("store", "Store", $"{basePath}/store", BuiltInPermissionKeys.UiPublicStoreView, BuiltInPermissionKeys.UiPublicStoreRedeem, "ui.public.nav.store"),
            new("profile", "Profile", $"{basePath}/profile", BuiltInPermissionKeys.UiPublicProfileView, BuiltInPermissionKeys.UiPublicProfileLink, "ui.public.nav.profile"),
        ];
    }

    /// <summary>
    /// Validates an explicit viewer session override against workspace scoping and expiration rules.
    /// </summary>
    /// <param name="payload">The candidate viewer session payload.</param>
    /// <param name="expectedWorkspaceId">The target workspace identifier.</param>
    /// <returns>The validated payload, or <see langword="null"/> if mismatched or expired.</returns>
    private ViewerSessionCookiePayload? ValidateViewerPayload(ViewerSessionCookiePayload payload, Guid expectedWorkspaceId) =>
        payload.WorkspaceId == expectedWorkspaceId
        && payload.ViewerProfileId != Guid.Empty
        && !string.IsNullOrWhiteSpace(payload.PlatformId)
        && !string.IsNullOrWhiteSpace(payload.PlatformUserId)
        && payload.ExpiresAtUtc > this._timeProvider.GetUtcNow()
            ? payload
            : null;

    /// <summary>
    /// Evaluates which Public Viewer Portal pages are enabled for <paramref name="actor"/> in <paramref name="workspace"/>.
    /// </summary>
    /// <param name="workspace">The target workspace.</param>
    /// <param name="actor">The visitor actor identity.</param>
    /// <param name="alreadyEvaluatedKey">Optional permission key already evaluated for the current page.</param>
    /// <param name="alreadyEvaluatedResult">Optional evaluation result corresponding to <paramref name="alreadyEvaluatedKey"/>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The ordered list of permitted <see cref="PortalPageLink"/> items.</returns>
    private async ValueTask<IReadOnlyList<PortalPageLink>> ResolveEnabledPagesAsync(
        Workspace workspace,
        PlatformUserIdentity actor,
        string? alreadyEvaluatedKey,
        PermissionEvaluationResult? alreadyEvaluatedResult,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<PortalPageLink> catalog = BuildPageCatalog(workspace.Slug);
        List<PortalPageLink> enabled = new(catalog.Count);

        foreach (PortalPageLink page in catalog)
        {
            bool isAllowed;
            if (alreadyEvaluatedKey is not null
                && alreadyEvaluatedResult is not null
                && string.Equals(page.ViewPermissionKey, alreadyEvaluatedKey, StringComparison.OrdinalIgnoreCase))
            {
                isAllowed = alreadyEvaluatedResult.IsAllowed;
            }
            else
            {
                PermissionEvaluationResult result = await this._permissionService
                    .EvaluateAsync(workspace.Id, actor, page.ViewPermissionKey, cancellationToken)
                    .ConfigureAwait(false);
                isAllowed = result.IsAllowed;
            }

            if (isAllowed)
            {
                enabled.Add(page);
            }
        }

        return enabled;
    }

    /// <summary>
    /// Resolves OAuth platforms available for viewer login and linking in <paramref name="workspaceId"/>
    /// according to <see cref="IOAuthClientConfigResolver"/> and <see cref="InstanceOAuthAppPolicy"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="actor">The actor identity passed to the OAuth config resolver.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The ordered list of configured <see cref="PortalOAuthPlatformOption"/> entries.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
    private async ValueTask<IReadOnlyList<PortalOAuthPlatformOption>> ResolveAvailableOAuthPlatformsAsync(
        Guid workspaceId,
        PlatformUserIdentity actor,
        CancellationToken cancellationToken)
    {
        List<PortalOAuthPlatformOption> options = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (IPlatformOAuthProvider provider in this._oauthProviders)
        {
            if (string.IsNullOrWhiteSpace(provider.PlatformId))
            {
                continue;
            }

            string normalizedPlatform = provider.PlatformId.Trim().ToLowerInvariant();
            if (!seen.Add(normalizedPlatform))
            {
                continue;
            }

            ResolvedOAuthClientConfig? resolved = await this._oauthClientConfigResolver
                .ResolveAsync(normalizedPlatform, workspaceId, actor, flow: "login", cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (resolved is not null && !string.IsNullOrWhiteSpace(resolved.ClientId))
            {
                options.Add(new PortalOAuthPlatformOption(
                    normalizedPlatform,
                    PortalPlatformFormatting.FormatDisplayName(normalizedPlatform)));
            }
        }

        return options;
    }
}
