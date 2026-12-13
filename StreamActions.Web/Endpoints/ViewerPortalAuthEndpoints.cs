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

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Portal;
using StreamActions.Web.Security;
using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StreamActions.Web.Endpoints;

/// <summary>
/// Maps OAuth 2.0 / OIDC login, identity-linking, and sign-out endpoints for the Public Viewer Portal under <c>/c/{slug}/auth/*</c>.
/// </summary>
internal static class ViewerPortalAuthEndpoints
{
    /// <summary>
    /// Maximum lifetime for a pending viewer OAuth PKCE authorization flow cookie.
    /// </summary>
    private static readonly TimeSpan _authFlowLifetime = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Maps <c>GET /c/{slug}/auth/{platform}/login</c>, <c>GET /c/{slug}/auth/{platform}/callback</c>,
    /// and <c>POST /c/{slug}/auth/logout</c>.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The configured <see cref="IEndpointRouteBuilder"/>.</returns>
    internal static IEndpointRouteBuilder MapViewerPortalAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        _ = endpoints.MapGet("/c/{slug}/auth/{platform}/login", HandleViewerAuthLoginAsync);
        _ = endpoints.MapGet("/c/{slug}/auth/{platform}/callback", HandleViewerAuthCallbackAsync);
        _ = endpoints.MapPost("/c/{slug}/auth/logout", HandleViewerLogoutAsync);

        return endpoints;
    }

    /// <summary>
    /// Initiates a PKCE <c>S256</c> OAuth 2.0 / OIDC flow (<c>flow=login</c> or <c>flow=link</c>) for a Public Viewer Portal workspace.
    /// </summary>
    /// <param name="slug">The workspace URL slug.</param>
    /// <param name="platform">The platform identifier.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="workspaceStore">The workspace persistence store.</param>
    /// <param name="permissionService">The two-tier permission evaluation service.</param>
    /// <param name="providers">Registered platform OAuth providers.</param>
    /// <param name="oauthClientConfigResolver">The OAuth client configuration resolver.</param>
    /// <param name="cookieHelper">The isolated viewer session cookie helper.</param>
    /// <param name="rateLimiter">The viewer portal sliding-window rate limiter.</param>
    /// <param name="dataProtectionProvider">The Data Protection provider.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A redirect to the platform authorization URI, or an error response.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers and flow names are normalized to lowercase invariant.")]
    private static async Task<IResult> HandleViewerAuthLoginAsync(
        string slug,
        string platform,
        HttpContext httpContext,
        IWorkspaceStore workspaceStore,
        IPermissionService permissionService,
        IEnumerable<IPlatformOAuthProvider> providers,
        IOAuthClientConfigResolver oauthClientConfigResolver,
        ViewerSessionCookieHelper cookieHelper,
        IViewerPortalRateLimiter rateLimiter,
        IDataProtectionProvider dataProtectionProvider,
        CancellationToken cancellationToken)
    {
        Workspace? workspace = string.IsNullOrWhiteSpace(slug)
            ? null
            : await workspaceStore.GetBySlugAsync(slug.Trim(), cancellationToken).ConfigureAwait(false);
        ViewerSessionCookiePayload? currentViewer = workspace is not null
            ? cookieHelper.ReadCookie(httpContext, workspace.Id)
            : null;

        if (TryRejectRateLimited(httpContext, rateLimiter, workspace?.Id ?? Guid.Empty, currentViewer?.ViewerProfileId) is IResult rateLimited)
        {
            return rateLimited;
        }

        if (workspace is null)
        {
            return Results.NotFound();
        }

        IPlatformOAuthProvider? provider = ResolvePlatformProvider(providers, platform);
        if (provider is null)
        {
            return Results.NotFound();
        }

        string normalizedPlatform = provider.PlatformId.Trim().ToLowerInvariant();
        string? rawFlow = httpContext.Request.Query["flow"].FirstOrDefault();
        string normalizedFlow = string.IsNullOrWhiteSpace(rawFlow)
            ? "login"
            : rawFlow.Trim().ToLowerInvariant();

        if (normalizedFlow is not ("login" or "link"))
        {
            return Results.BadRequest("Unsupported viewer authentication flow.");
        }

        string? returnUrl = httpContext.Request.Query["returnUrl"].FirstOrDefault();
        string defaultReturnUrl = BuildPortalHomeUrl(workspace.Slug);
        string safeReturnUrl = AuthClaims.SafeReturnUrlOrDefault(returnUrl, defaultReturnUrl);

        PlatformUserIdentity featureActor = BuildFeatureActor(workspace);
        PlatformUserIdentity actor = currentViewer is not null
            ? BuildViewerActor(currentViewer)
            : BuildAnonymousActor(workspace);

        bool viewerLoginEnabled = workspace.AllowViewerLogin
            && await permissionService
                .IsAllowedAsync(workspace.Id, featureActor, BuiltInPermissionKeys.FeaturePublicViewerLogin, cancellationToken)
                .ConfigureAwait(false);

        if (!viewerLoginEnabled)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (string.Equals(normalizedFlow, "link", StringComparison.Ordinal))
        {
            if (currentViewer is null)
            {
                return Results.Unauthorized();
            }

            bool actionsAllowed = await permissionService
                .IsAllowedAsync(workspace.Id, featureActor, BuiltInPermissionKeys.FeaturePublicViewerActions, cancellationToken)
                .ConfigureAwait(false);
            bool linkAllowed = await permissionService
                .IsAllowedAsync(workspace.Id, actor, BuiltInPermissionKeys.UiPublicProfileLink, cancellationToken)
                .ConfigureAwait(false);

            if (!actionsAllowed || !linkAllowed)
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }
        }

        ResolvedOAuthClientConfig? resolved = await oauthClientConfigResolver
            .ResolveAsync(normalizedPlatform, workspace.Id, actor, flow: normalizedFlow, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (resolved is null || string.IsNullOrWhiteSpace(resolved.ClientId))
        {
            string fallbackUrl = string.Equals(normalizedFlow, "link", StringComparison.Ordinal)
                ? $"{BuildPortalProfileUrl(workspace.Slug)}?linkError=oauth_not_configured"
                : $"{defaultReturnUrl}?authError=oauth_not_configured";
            return Results.Redirect(fallbackUrl);
        }

        string state = GenerateRandomToken();
        string nonce = GenerateRandomToken();
        string codeVerifier = GeneratePkceCodeVerifier();
        string codeChallenge = ComputePkceS256Challenge(codeVerifier);
        IReadOnlyList<string> scopes = provider.DefaultLoginScopes;

        Uri redirectUri = resolved.RedirectUri ?? BuildViewerCallbackUri(httpContext.Request, workspace.Slug, normalizedPlatform);
        Uri authorizationUri = provider.BuildAuthorizationUri(
            resolved.ClientId,
            redirectUri,
            scopes,
            state,
            forceVerify: false,
            nonce: nonce,
            codeChallenge: codeChallenge,
            codeChallengeMethod: "S256");

        ViewerAuthFlowCookiePayload flowPayload = new()
        {
            State = state,
            Nonce = nonce,
            Flow = normalizedFlow,
            PlatformId = normalizedPlatform,
            WorkspaceId = workspace.Id,
            WorkspaceSlug = workspace.Slug,
            ViewerProfileId = string.Equals(normalizedFlow, "link", StringComparison.Ordinal)
                ? currentViewer?.ViewerProfileId
                : null,
            ReturnUrl = AuthClaims.IsSafeLocalRedirect(safeReturnUrl) ? safeReturnUrl : defaultReturnUrl,
            CodeVerifier = codeVerifier,
            ExpiresAtUtc = GetTimeProvider(httpContext).GetUtcNow() + _authFlowLifetime,
        };

        WriteAuthFlowCookie(httpContext, dataProtectionProvider, flowPayload);
        return Results.Redirect(authorizationUri.ToString());
    }

    /// <summary>
    /// Completes a Public Viewer Portal OAuth 2.0 / OIDC callback for <c>flow=login</c> or <c>flow=link</c>.
    /// </summary>
    /// <param name="slug">The workspace URL slug.</param>
    /// <param name="platform">The platform identifier.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="workspaceStore">The workspace persistence store.</param>
    /// <param name="permissionService">The two-tier permission evaluation service.</param>
    /// <param name="providers">Registered platform OAuth providers.</param>
    /// <param name="oauthClientConfigResolver">The OAuth client configuration resolver.</param>
    /// <param name="viewerProfileStore">The viewer profile persistence store.</param>
    /// <param name="viewerIdentityService">The canonical viewer identity linking service.</param>
    /// <param name="cookieHelper">The isolated viewer session cookie helper.</param>
    /// <param name="rateLimiter">The viewer portal sliding-window rate limiter.</param>
    /// <param name="dataProtectionProvider">The Data Protection provider.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A redirect to the local return URL or profile page, or an error response.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers and flow names are normalized to lowercase invariant.")]
    private static async Task<IResult> HandleViewerAuthCallbackAsync(
        string slug,
        string platform,
        HttpContext httpContext,
        IWorkspaceStore workspaceStore,
        IPermissionService permissionService,
        IEnumerable<IPlatformOAuthProvider> providers,
        IOAuthClientConfigResolver oauthClientConfigResolver,
        IViewerProfileStore viewerProfileStore,
        IViewerIdentityService viewerIdentityService,
        ViewerSessionCookieHelper cookieHelper,
        IViewerPortalRateLimiter rateLimiter,
        IDataProtectionProvider dataProtectionProvider,
        CancellationToken cancellationToken)
    {
        ViewerAuthFlowCookiePayload? flowPayload = ReadAndDeleteAuthFlowCookie(httpContext, dataProtectionProvider);

        Workspace? workspace = string.IsNullOrWhiteSpace(slug)
            ? null
            : await workspaceStore.GetBySlugAsync(slug.Trim(), cancellationToken).ConfigureAwait(false);
        ViewerSessionCookiePayload? activeSession = workspace is not null
            ? cookieHelper.ReadCookie(httpContext, workspace.Id)
            : null;

        if (TryRejectRateLimited(httpContext, rateLimiter, workspace?.Id ?? Guid.Empty, activeSession?.ViewerProfileId) is IResult rateLimited)
        {
            return rateLimited;
        }

        if (workspace is null)
        {
            return Results.NotFound();
        }

        IPlatformOAuthProvider? provider = ResolvePlatformProvider(providers, platform);
        if (provider is null)
        {
            return Results.NotFound();
        }

        string normalizedPlatform = provider.PlatformId.Trim().ToLowerInvariant();
        string? error = httpContext.Request.Query["error"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(error))
        {
            bool isLinkError = string.Equals(flowPayload?.Flow, "link", StringComparison.OrdinalIgnoreCase);
            string errorUrl = isLinkError
                ? $"{BuildPortalProfileUrl(workspace.Slug)}?linkError={Uri.EscapeDataString(error.Trim())}"
                : $"{BuildPortalHomeUrl(workspace.Slug)}?authError={Uri.EscapeDataString(error.Trim())}";
            return Results.Redirect(errorUrl);
        }

        string? code = httpContext.Request.Query["code"].FirstOrDefault();
        string? state = httpContext.Request.Query["state"].FirstOrDefault();

        if (flowPayload is null
            || flowPayload.WorkspaceId != workspace.Id
            || string.IsNullOrWhiteSpace(code)
            || string.IsNullOrWhiteSpace(flowPayload.CodeVerifier)
            || !string.Equals(flowPayload.PlatformId, normalizedPlatform, StringComparison.OrdinalIgnoreCase)
            || !ValidateFixedTimeState(flowPayload.State, state))
        {
            return Results.BadRequest("Invalid or expired viewer authentication state.");
        }

        string normalizedFlow = string.IsNullOrWhiteSpace(flowPayload.Flow)
            ? "login"
            : flowPayload.Flow.Trim().ToLowerInvariant();

        if (normalizedFlow is not ("login" or "link"))
        {
            return Results.BadRequest("Unsupported viewer authentication flow.");
        }

        PlatformUserIdentity featureActor = BuildFeatureActor(workspace);
        PlatformUserIdentity gateActor = activeSession is not null
            ? BuildViewerActor(activeSession)
            : BuildAnonymousActor(workspace);

        bool viewerLoginEnabled = workspace.AllowViewerLogin
            && await permissionService
                .IsAllowedAsync(workspace.Id, featureActor, BuiltInPermissionKeys.FeaturePublicViewerLogin, cancellationToken)
                .ConfigureAwait(false);

        if (!viewerLoginEnabled)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (string.Equals(normalizedFlow, "link", StringComparison.Ordinal))
        {
            if (activeSession is null
                || !flowPayload.ViewerProfileId.HasValue
                || activeSession.ViewerProfileId != flowPayload.ViewerProfileId.Value)
            {
                return Results.Unauthorized();
            }

            bool actionsAllowed = await permissionService
                .IsAllowedAsync(workspace.Id, featureActor, BuiltInPermissionKeys.FeaturePublicViewerActions, cancellationToken)
                .ConfigureAwait(false);
            bool linkAllowed = await permissionService
                .IsAllowedAsync(workspace.Id, gateActor, BuiltInPermissionKeys.UiPublicProfileLink, cancellationToken)
                .ConfigureAwait(false);

            if (!actionsAllowed || !linkAllowed)
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }
        }

        ResolvedOAuthClientConfig? resolved = await oauthClientConfigResolver
            .ResolveAsync(normalizedPlatform, workspace.Id, gateActor, flow: normalizedFlow, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (resolved is null || string.IsNullOrWhiteSpace(resolved.ClientId))
        {
            string notConfiguredUrl = string.Equals(normalizedFlow, "link", StringComparison.Ordinal)
                ? $"{BuildPortalProfileUrl(workspace.Slug)}?linkError=oauth_not_configured"
                : $"{BuildPortalHomeUrl(workspace.Slug)}?authError=oauth_not_configured";
            return Results.Redirect(notConfiguredUrl);
        }

        Uri redirectUri = resolved.RedirectUri ?? BuildViewerCallbackUri(httpContext.Request, workspace.Slug, normalizedPlatform);
        PlatformOAuthTokenResult tokenResult = await provider
            .ExchangeCodeAsync(
                resolved.ClientId,
                string.IsNullOrWhiteSpace(resolved.ClientSecret) ? null : resolved.ClientSecret,
                code,
                redirectUri,
                flowPayload.Nonce,
                flowPayload.CodeVerifier,
                cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(tokenResult.PlatformUserId))
        {
            string missingUrl = string.Equals(normalizedFlow, "link", StringComparison.Ordinal)
                ? $"{BuildPortalProfileUrl(workspace.Slug)}?linkError=identity_missing"
                : $"{BuildPortalHomeUrl(workspace.Slug)}?authError=identity_missing";
            return Results.Redirect(missingUrl);
        }

        string platformUserId = tokenResult.PlatformUserId.Trim();
        string platformUsername = string.IsNullOrWhiteSpace(tokenResult.PlatformUsername)
            ? platformUserId
            : tokenResult.PlatformUsername.Trim();
        string displayName = string.IsNullOrWhiteSpace(tokenResult.DisplayName)
            ? platformUsername
            : tokenResult.DisplayName.Trim();

        if (string.Equals(normalizedFlow, "link", StringComparison.Ordinal))
        {
            ViewerIdentityLinkResult linkResult = await viewerIdentityService
                .ConnectIdentityAsync(
                    workspace.Id,
                    activeSession!.ViewerProfileId,
                    normalizedPlatform,
                    platformUserId,
                    platformUsername,
                    displayName,
                    actorUserId: null,
                    actorDisplayName: activeSession.DisplayName,
                    auditSource: AuditSource.WebUI,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            string profileUrl = BuildPortalProfileUrl(workspace.Slug);
            return linkResult.Succeeded
                ? Results.Redirect($"{profileUrl}?linkStatus=linked")
                : Results.Redirect($"{profileUrl}?linkError={Uri.EscapeDataString(string.IsNullOrWhiteSpace(linkResult.FailureReason) ? "link_failed" : linkResult.FailureReason)}");
        }

        ViewerLoyaltyProfile profile = await viewerProfileStore
            .GetOrCreateProfileAsync(
                workspace.Id,
                normalizedPlatform,
                platformUserId,
                platformUsername,
                displayName,
                cancellationToken)
            .ConfigureAwait(false);

        DateTimeOffset now = GetTimeProvider(httpContext).GetUtcNow();
        ViewerSessionCookiePayload sessionPayload = new(
            WorkspaceId: workspace.Id,
            ViewerProfileId: profile.Id,
            PlatformId: normalizedPlatform,
            PlatformUserId: platformUserId,
            Login: platformUsername,
            DisplayName: displayName,
            Designations: PlatformUserDesignations.Everyone,
            IssuedAtUtc: now,
            ExpiresAtUtc: now + ViewerSessionCookieHelper.DefaultSessionLifetime);

        cookieHelper.WriteCookie(httpContext, sessionPayload);

        string safeReturnUrl = AuthClaims.SafeReturnUrlOrDefault(flowPayload.ReturnUrl, BuildPortalHomeUrl(workspace.Slug));
        return Results.Redirect(safeReturnUrl);
    }

    /// <summary>
    /// Clears the isolated <c>StreamActions.Viewer</c> cookie without disturbing any panel session cookie,
    /// and redirects to a validated local <c>returnUrl</c>.
    /// </summary>
    /// <param name="slug">The workspace URL slug.</param>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="antiforgery">The antiforgery validation service.</param>
    /// <param name="workspaceStore">The workspace persistence store.</param>
    /// <param name="cookieHelper">The isolated viewer session cookie helper.</param>
    /// <param name="rateLimiter">The viewer portal sliding-window rate limiter.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A redirect to the local return URL, or a validation/rate-limit error response.</returns>
    private static async Task<IResult> HandleViewerLogoutAsync(
        string slug,
        HttpContext httpContext,
        IAntiforgery antiforgery,
        IWorkspaceStore workspaceStore,
        ViewerSessionCookieHelper cookieHelper,
        IViewerPortalRateLimiter rateLimiter,
        CancellationToken cancellationToken)
    {
        Workspace? workspace = string.IsNullOrWhiteSpace(slug)
            ? null
            : await workspaceStore.GetBySlugAsync(slug.Trim(), cancellationToken).ConfigureAwait(false);
        ViewerSessionCookiePayload? currentViewer = workspace is not null
            ? cookieHelper.ReadCookie(httpContext, workspace.Id)
            : null;

        if (TryRejectRateLimited(httpContext, rateLimiter, workspace?.Id ?? Guid.Empty, currentViewer?.ViewerProfileId) is IResult rateLimited)
        {
            return rateLimited;
        }

        try
        {
            await antiforgery.ValidateRequestAsync(httpContext).ConfigureAwait(false);
        }
        catch (AntiforgeryValidationException)
        {
            return Results.BadRequest();
        }

        string? returnUrl = httpContext.Request.Query["returnUrl"].FirstOrDefault();
        if (httpContext.Request.HasFormContentType)
        {
            IFormCollection form = await httpContext.Request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
            returnUrl = form["returnUrl"].FirstOrDefault() ?? returnUrl;
        }

        ViewerSessionCookieHelper.DeleteCookie(httpContext);

        string effectiveSlug = workspace?.Slug ?? (string.IsNullOrWhiteSpace(slug) ? string.Empty : slug.Trim());
        string defaultReturnUrl = string.IsNullOrWhiteSpace(effectiveSlug) ? "/" : BuildPortalHomeUrl(effectiveSlug);
        string safeReturnUrl = AuthClaims.SafeReturnUrlOrDefault(returnUrl, defaultReturnUrl);
        return Results.Redirect(safeReturnUrl);
    }

    /// <summary>
    /// Consumes a rate-limiter permit and returns <c>429 Too Many Requests</c> with a <c>Retry-After</c> header when exceeded.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="rateLimiter">The viewer portal rate limiter.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="viewerProfileId">The optional active viewer profile identifier.</param>
    /// <returns>A <c>429</c> result when rejected; otherwise, <see langword="null"/>.</returns>
    private static IResult? TryRejectRateLimited(
        HttpContext httpContext,
        IViewerPortalRateLimiter rateLimiter,
        Guid workspaceId,
        Guid? viewerProfileId)
    {
        string? clientIp = httpContext.Connection.RemoteIpAddress?.ToString();
        ViewerPortalRateLimitResult rateResult = rateLimiter.TryConsume(workspaceId, viewerProfileId, clientIp);
        if (rateResult.IsAllowed)
        {
            return null;
        }

        if (rateResult.RetryAfter.HasValue)
        {
            long retrySeconds = Math.Max(1L, (long)Math.Ceiling(rateResult.RetryAfter.Value.TotalSeconds));
            httpContext.Response.Headers.RetryAfter = retrySeconds.ToString(CultureInfo.InvariantCulture);
        }

        return Results.StatusCode(StatusCodes.Status429TooManyRequests);
    }

    /// <summary>
    /// Resolves the registered <see cref="IPlatformOAuthProvider"/> matching <paramref name="platform"/>.
    /// </summary>
    /// <param name="providers">All registered platform OAuth providers.</param>
    /// <param name="platform">The candidate platform identifier.</param>
    /// <returns>The matching provider, or <see langword="null"/>.</returns>
    private static IPlatformOAuthProvider? ResolvePlatformProvider(
        IEnumerable<IPlatformOAuthProvider> providers,
        string? platform)
    {
        if (string.IsNullOrWhiteSpace(platform))
        {
            return null;
        }

        string trimmed = platform.Trim();
        return providers.FirstOrDefault(p => string.Equals(p.PlatformId, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Builds a workspace-scoped <see cref="PlatformUserIdentity"/> used to evaluate Tier-1 globally gated feature flags.
    /// </summary>
    /// <param name="workspace">The target workspace.</param>
    /// <returns>The workspace-level <see cref="PlatformUserIdentity"/> actor.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
    private static PlatformUserIdentity BuildFeatureActor(Workspace workspace)
    {
        string platformId = string.IsNullOrWhiteSpace(workspace.PrimaryPlatformId)
            ? "portal"
            : workspace.PrimaryPlatformId.Trim().ToLowerInvariant();
        return new PlatformUserIdentity(platformId, "__workspace__", "workspace", PlatformUserDesignations.Broadcaster);
    }

    /// <summary>
    /// Builds an anonymous <see cref="PlatformUserIdentity"/> scoped to <see cref="PlatformUserDesignations.Everyone"/>.
    /// </summary>
    /// <param name="workspace">The target workspace.</param>
    /// <returns>The anonymous <see cref="PlatformUserIdentity"/> actor.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
    private static PlatformUserIdentity BuildAnonymousActor(Workspace workspace)
    {
        string platformId = string.IsNullOrWhiteSpace(workspace.PrimaryPlatformId)
            ? "portal"
            : workspace.PrimaryPlatformId.Trim().ToLowerInvariant();
        return new PlatformUserIdentity(platformId, "__anonymous__", "anonymous", PlatformUserDesignations.Everyone);
    }

    /// <summary>
    /// Builds a <see cref="PlatformUserIdentity"/> from an active viewer session payload.
    /// </summary>
    /// <param name="viewer">The active viewer session.</param>
    /// <returns>The viewer <see cref="PlatformUserIdentity"/> actor.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Platform identifiers are normalized to lowercase invariant.")]
    private static PlatformUserIdentity BuildViewerActor(ViewerSessionCookiePayload viewer)
    {
        string username = string.IsNullOrWhiteSpace(viewer.Login) ? viewer.DisplayName : viewer.Login;
        return new PlatformUserIdentity(
            viewer.PlatformId.Trim().ToLowerInvariant(),
            viewer.PlatformUserId.Trim(),
            string.IsNullOrWhiteSpace(username) ? viewer.PlatformUserId : username.Trim(),
            viewer.Designations | PlatformUserDesignations.Everyone);
    }

    /// <summary>
    /// Builds the relative Public Viewer Portal home route for <paramref name="workspaceSlug"/>.
    /// </summary>
    /// <param name="workspaceSlug">The workspace slug.</param>
    /// <returns>The relative portal home URL.</returns>
    private static string BuildPortalHomeUrl(string workspaceSlug) =>
        $"/c/{Uri.EscapeDataString(workspaceSlug.Trim())}";

    /// <summary>
    /// Builds the relative Public Viewer Portal profile route for <paramref name="workspaceSlug"/>.
    /// </summary>
    /// <param name="workspaceSlug">The workspace slug.</param>
    /// <returns>The relative portal profile URL.</returns>
    private static string BuildPortalProfileUrl(string workspaceSlug) =>
        $"/c/{Uri.EscapeDataString(workspaceSlug.Trim())}/profile";

    /// <summary>
    /// Builds an absolute callback <see cref="Uri"/> for <c>/c/{slug}/auth/{platform}/callback</c>.
    /// </summary>
    /// <param name="request">The incoming HTTP request.</param>
    /// <param name="workspaceSlug">The workspace slug.</param>
    /// <param name="normalizedPlatform">The normalized lowercase platform identifier.</param>
    /// <returns>The absolute callback <see cref="Uri"/>.</returns>
    private static Uri BuildViewerCallbackUri(HttpRequest request, string workspaceSlug, string normalizedPlatform)
    {
        string origin = $"{request.Scheme}://{request.Host}{request.PathBase}";
        string callbackPath = $"/c/{Uri.EscapeDataString(workspaceSlug.Trim())}/auth/{Uri.EscapeDataString(normalizedPlatform)}/callback";
        return new Uri($"{origin}{callbackPath}", UriKind.Absolute);
    }

    /// <summary>
    /// Generates a cryptographically random 256-bit hex state or nonce token.
    /// </summary>
    /// <returns>A lowercase hexadecimal random token.</returns>
    private static string GenerateRandomToken() => RandomNumberGenerator.GetHexString(32, lowercase: true);

    /// <summary>
    /// Generates an RFC 7636 PKCE code verifier using 32 cryptographically random bytes encoded as unpadded base64url.
    /// </summary>
    /// <returns>A base64url-encoded PKCE code verifier.</returns>
    private static string GeneratePkceCodeVerifier() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    /// <summary>
    /// Computes an RFC 7636 PKCE <c>S256</c> code challenge from <paramref name="codeVerifier"/>.
    /// </summary>
    /// <param name="codeVerifier">The RFC 7636 PKCE code verifier.</param>
    /// <returns>The unpadded base64url-encoded SHA-256 hash.</returns>
    private static string ComputePkceS256Challenge(string codeVerifier) =>
        Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));

    /// <summary>
    /// Encrypts and writes the <c>StreamActions.ViewerAuthFlow</c> time-limited <see langword="HttpOnly"/> cookie.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="dataProtectionProvider">The Data Protection provider.</param>
    /// <param name="payload">The viewer OAuth flow payload to protect.</param>
    private static void WriteAuthFlowCookie(
        HttpContext httpContext,
        IDataProtectionProvider dataProtectionProvider,
        ViewerAuthFlowCookiePayload payload)
    {
        string json = JsonSerializer.Serialize(payload);
        ITimeLimitedDataProtector protector = dataProtectionProvider
            .CreateProtector(ViewerSessionCookieHelper.AuthFlowProtectorPurpose)
            .ToTimeLimitedDataProtector();
        string protectedValue = protector.Protect(json, _authFlowLifetime);

        httpContext.Response.Cookies.Append(
            ViewerSessionCookieHelper.AuthFlowCookieName,
            protectedValue,
            new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = httpContext.Request.IsHttps,
                IsEssential = true,
                MaxAge = _authFlowLifetime,
                Path = "/",
            });
    }

    /// <summary>
    /// Reads and immediately deletes the <c>StreamActions.ViewerAuthFlow</c> cookie, returning <see langword="null"/> if absent, expired, or invalid.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="dataProtectionProvider">The Data Protection provider.</param>
    /// <returns>The unprotected <see cref="ViewerAuthFlowCookiePayload"/>, or <see langword="null"/>.</returns>
    private static ViewerAuthFlowCookiePayload? ReadAndDeleteAuthFlowCookie(
        HttpContext httpContext,
        IDataProtectionProvider dataProtectionProvider)
    {
        bool hasCookie = httpContext.Request.Cookies.TryGetValue(ViewerSessionCookieHelper.AuthFlowCookieName, out string? protectedValue);
        httpContext.Response.Cookies.Delete(
            ViewerSessionCookieHelper.AuthFlowCookieName,
            new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = httpContext.Request.IsHttps,
                IsEssential = true,
                Path = "/",
            });

        if (!hasCookie || string.IsNullOrWhiteSpace(protectedValue))
        {
            return null;
        }

        try
        {
            ITimeLimitedDataProtector protector = dataProtectionProvider
                .CreateProtector(ViewerSessionCookieHelper.AuthFlowProtectorPurpose)
                .ToTimeLimitedDataProtector();
            string json = protector.Unprotect(protectedValue);
            ViewerAuthFlowCookiePayload? payload = JsonSerializer.Deserialize<ViewerAuthFlowCookiePayload>(json);
            if (payload is null
                || string.IsNullOrWhiteSpace(payload.State)
                || payload.WorkspaceId is null
                || payload.WorkspaceId == Guid.Empty)
            {
                return null;
            }

            TimeProvider timeProvider = GetTimeProvider(httpContext);
            return payload.ExpiresAtUtc is DateTimeOffset expiresAtUtc && timeProvider.GetUtcNow() >= expiresAtUtc
                ? null
                : payload;
        }
        catch (CryptographicException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Resolves <see cref="TimeProvider"/> from request services, falling back to <see cref="TimeProvider.System"/>.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <returns>The resolved <see cref="TimeProvider"/>.</returns>
    private static TimeProvider GetTimeProvider(HttpContext httpContext) =>
        httpContext.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;

    /// <summary>
    /// Compares expected and received anti-CSRF state tokens in constant time.
    /// </summary>
    /// <param name="expectedState">The expected state from the protected flow cookie.</param>
    /// <param name="actualState">The received state from the callback query string.</param>
    /// <returns><see langword="true"/> if both strings are non-empty and identical; otherwise, <see langword="false"/>.</returns>
    private static bool ValidateFixedTimeState(string? expectedState, string? actualState)
    {
        if (string.IsNullOrEmpty(expectedState) || string.IsNullOrEmpty(actualState))
        {
            return false;
        }

        byte[] expectedBytes = Encoding.UTF8.GetBytes(expectedState);
        byte[] actualBytes = Encoding.UTF8.GetBytes(actualState);
        return CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }
}

/// <summary>
/// Represents the DataProtection-protected payload stored in the <c>StreamActions.ViewerAuthFlow</c> cookie.
/// </summary>
internal sealed record ViewerAuthFlowCookiePayload
{
    /// <summary>
    /// Gets the anti-CSRF OAuth state token.
    /// </summary>
    public string? State { get; init; }

    /// <summary>
    /// Gets the OIDC replay-protection nonce.
    /// </summary>
    public string? Nonce { get; init; }

    /// <summary>
    /// Gets the viewer OAuth flow (<c>login</c> or <c>link</c>).
    /// </summary>
    public string? Flow { get; init; }

    /// <summary>
    /// Gets the normalized lowercase platform identifier.
    /// </summary>
    public string? PlatformId { get; init; }

    /// <summary>
    /// Gets the workspace identifier scoping this authentication flow.
    /// </summary>
    public Guid? WorkspaceId { get; init; }

    /// <summary>
    /// Gets the workspace URL slug scoping this authentication flow.
    /// </summary>
    public string? WorkspaceSlug { get; init; }

    /// <summary>
    /// Gets the active canonical viewer profile identifier when <see cref="Flow"/> is <c>link</c>.
    /// </summary>
    public Guid? ViewerProfileId { get; init; }

    /// <summary>
    /// Gets the validated local return URL after authentication completes.
    /// </summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Relative local return URL serialized inside DataProtection cookie.")]
    public string? ReturnUrl { get; init; }

    /// <summary>
    /// Gets the RFC 7636 PKCE code verifier.
    /// </summary>
    public string? CodeVerifier { get; init; }

    /// <summary>
    /// Gets the UTC expiration timestamp for this flow cookie payload.
    /// </summary>
    public DateTimeOffset? ExpiresAtUtc { get; init; }
}
