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

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using StreamActions.Core.Auth;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Http;
using StreamActions.Core.Plugins;
using StreamActions.Core.Workspaces;
using StreamActions.Web.Cluster;
using StreamActions.Web.Components;
using StreamActions.Web.Endpoints;
using StreamActions.Web.Health;
using StreamActions.Web.Hubs;
using StreamActions.Web.Localization;
using StreamActions.Web.Overlays;
using StreamActions.Web.Portal;
using StreamActions.Web.Search;
using StreamActions.Web.Security;
using StreamActions.Web.Services;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;

namespace StreamActions.Web;

/// <summary>
/// Extension methods for registering and mapping StreamActions web services and endpoints.
/// </summary>
public static class WebServiceCollectionExtensions
{
    /// <summary>
    /// Registers Blazor Server, SignalR hubs, rate limiting, and health check services for StreamActions.
    /// </summary>
    /// <param name="services">The service collection to configure.</param>
    /// <param name="pluginAssemblies">Optional plugin assemblies containing additional Razor components.</param>
    /// <returns>The configured <see cref="IServiceCollection"/>.</returns>
    public static IServiceCollection AddStreamActionsWeb(
        this IServiceCollection services,
        IReadOnlyCollection<Assembly>? pluginAssemblies = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        _ = services.AddSingleton(new WebAssemblyRegistry(pluginAssemblies ?? []));
        _ = services.Replace(ServiceDescriptor.Singleton<IHostBoundPortsProvider, KestrelBoundPortsProvider>());
        _ = services.AddHttpClient();
        services.TryAddSingleton<IExternalOidcClient>(
            static sp => new ExternalOidcClient(sp.GetRequiredService<IHttpClientFactory>()));
        _ = services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(static options =>
            {
                options.Cookie.Name = AuthClaims.AuthCookieName;
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.Path = "/";
                options.LoginPath = "/login";
                options.AccessDeniedPath = "/access-denied";
                options.SlidingExpiration = true;
                options.ExpireTimeSpan = TimeSpan.FromDays(7);
                options.Events = new CookieAuthenticationEvents
                {
                    OnValidatePrincipal = static async context =>
                    {
                        if (AuthClaims.GetSessionId(context.Principal) is Guid sessionId
                            && context.HttpContext.RequestServices.GetService<IPanelSessionService>() is IPanelSessionService sessionService)
                        {
                            bool valid = await sessionService
                                .IsSessionValidAsync(
                                    sessionId,
                                    AuthClaims.GetPanelUserId(context.Principal),
                                    context.HttpContext.RequestAborted)
                                .ConfigureAwait(false);
                            if (!valid)
                            {
                                context.RejectPrincipal();
                                await context.HttpContext
                                    .SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme)
                                    .ConfigureAwait(false);
                            }
                        }
                    },
                    OnRedirectToLogin = static context =>
                    {
                        if (context.Request.Path.StartsWithSegments("/hubs", StringComparison.OrdinalIgnoreCase))
                        {
                            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                            return Task.CompletedTask;
                        }

                        context.Response.Redirect(context.RedirectUri);
                        return Task.CompletedTask;
                    },
                    OnRedirectToAccessDenied = static context =>
                    {
                        if (context.Request.Path.StartsWithSegments("/hubs", StringComparison.OrdinalIgnoreCase))
                        {
                            context.Response.StatusCode = StatusCodes.Status403Forbidden;
                            return Task.CompletedTask;
                        }

                        context.Response.Redirect(context.RedirectUri);
                        return Task.CompletedTask;
                    },
                };
            });
        _ = services.AddIdentityCore<PanelUser>()
            .AddUserStore<PanelUserIdentityStore>();
        services.TryAddScoped<IPasskeyHandler<PanelUser>, PasskeyHandler<PanelUser>>();
        _ = services.AddAuthorization(static options =>
        {
            options.AddPolicy(AuthClaims.MfaPendingPolicy, static policy =>
                _ = policy.RequireAuthenticatedUser());

            options.AddPolicy(AuthClaims.PanelAuthenticatedPolicy, static policy =>
            {
                _ = policy.RequireAuthenticatedUser();
                _ = policy.RequireAssertion(static context =>
                    !AuthClaims.HasTrueClaim(context.User, AuthClaims.MfaPendingClaimType));
            });

            options.AddPolicy(AuthClaims.RootOrGlobalAdminPolicy, static policy =>
            {
                _ = policy.RequireAuthenticatedUser();
                _ = policy.RequireAssertion(static context =>
                    !AuthClaims.HasTrueClaim(context.User, AuthClaims.MfaPendingClaimType)
                    && (AuthClaims.HasTrueClaim(context.User, AuthClaims.IsRootClaimType)
                        || AuthClaims.HasTrueClaim(context.User, AuthClaims.IsGlobalAdminClaimType)));
            });

            options.AddPolicy(AuthClaims.RootOnlyPolicy, static policy =>
            {
                _ = policy.RequireAuthenticatedUser();
                _ = policy.RequireAssertion(static context =>
                    !AuthClaims.HasTrueClaim(context.User, AuthClaims.MfaPendingClaimType)
                    && AuthClaims.HasTrueClaim(context.User, AuthClaims.IsRootClaimType));
            });
        });
        _ = services.AddCascadingAuthenticationState();
        _ = services.AddHttpContextAccessor();
        services.TryAddScoped<IWorkspaceSessionContext, WorkspaceSessionContext>();
        _ = services.AddScoped<IPanelWorkspaceContext, PanelWorkspaceContext>();
        services.TryAddSingleton<IViewerPortalRateLimiter, ViewerPortalRateLimiter>();
        services.TryAddSingleton<ViewerSessionCookieHelper>();
        services.TryAddSingleton<OverlayCspBuilder>();
        services.TryAddSingleton<OverlaySessionCookieService>();
        services.TryAddSingleton<IOverlayPresenceTracker, OverlayPresenceTracker>();
        _ = services.Replace(ServiceDescriptor.Singleton<IOverlayAlertDispatcher, OverlayAlertDispatcher>());
        services.TryAddSingleton<IDpapiBackupBannerDismissalStore, InMemoryDpapiBackupBannerDismissalStore>();
        services.TryAddSingleton<OfflineDocsCatalogProvider>();
        services.TryAddScoped<IViewerPortalService, ViewerPortalService>();
        _ = services.AddRazorComponents()
            .AddInteractiveServerComponents(static options =>
            {
                options.DisconnectedCircuitMaxRetained = 100;
                options.DisconnectedCircuitRetentionPeriod = TimeSpan.FromMinutes(3);
            });
        _ = services.AddScoped<RevalidatingPanelAuthenticationStateProvider>();
        _ = services.Replace(ServiceDescriptor.Scoped<AuthenticationStateProvider, RevalidatingPanelAuthenticationStateProvider>(
            static sp => sp.GetRequiredService<RevalidatingPanelAuthenticationStateProvider>()));
        services.TryAddEnumerable(ServiceDescriptor.Scoped<CircuitHandler, PermissionRevocationCircuitHandler>());
        services.TryAddSingleton<INodeTopology, DefaultNodeTopology>();
        services.TryAddSingleton<IWorkspaceShardRouter, DefaultWorkspaceShardRouter>();
        services.TryAddSingleton<ClusterAuthenticationValidator>();
        services.TryAddSingleton<ClusterNodeRegistry>();
        services.TryAddSingleton<SignalRClusterHubMeshBackplane>();
        services.TryAddSingleton<IClusterHubBackplane>(static sp => sp.GetRequiredService<SignalRClusterHubMeshBackplane>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, SignalRClusterHubMeshBackplane>(static sp => sp.GetRequiredService<SignalRClusterHubMeshBackplane>()));
        services.TryAddSingleton<SignalREventBus>();
        _ = services.Replace(ServiceDescriptor.Singleton<IEventBus>(static sp => sp.GetRequiredService<SignalREventBus>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, OverlayClusterBridgeHostedService>());
        _ = services.AddSignalR(static options =>
        {
            options.MaximumReceiveMessageSize = 32 * 1024;
            options.MaximumParallelInvocationsPerClient = 4;
            options.HandshakeTimeout = TimeSpan.FromSeconds(15);
        });
        _ = services.Configure<HubOptions<ClusterEventBusHub>>(static options => options.MaximumReceiveMessageSize = 256 * 1024);
        services.TryAddScoped<IGlobalSearchService, GlobalSearchService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IWorkspaceSearchProvider, NavigationSearchProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IWorkspaceSearchProvider, SettingsSearchProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IWorkspaceSearchProvider, CommandsSearchProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IWorkspaceSearchProvider, ViewersAndPermissionsSearchProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IWorkspaceSearchProvider, DataStoreSearchProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IWorkspaceSearchProvider, OverlaysSearchProvider>());
        _ = services.AddHostedService<PermissionHubEventBridge>();
        _ = services.AddHostedService<CommandHubEventBridge>();
        _ = services.AddHostedService<ModerationHubEventBridge>();
        _ = services.AddHostedService<EngagementHubEventBridge>();
        _ = services.AddHostedService<OverlayHubEventBridge>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, SignalREventBus>(static sp => sp.GetRequiredService<SignalREventBus>()));
        _ = services.AddRateLimiter(static options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = static (context, cancellationToken) =>
            {
                _ = cancellationToken;
                int retryAfterSeconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter)
                    ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                    : 10;
                context.HttpContext.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);

                return ValueTask.CompletedTask;
            };

            PartitionedRateLimiter<HttpContext> setupPerIpLimiter = PartitionedRateLimiter.Create<HttpContext, string>(static httpContext =>
                IsSetupRateLimitedPath(httpContext.Request.Path)
                    ? CreateSlidingWindowPartition(ResolveClientIp(httpContext), permitLimit: 5)
                    : RateLimitPartition.GetNoLimiter("not-setup"));
            PartitionedRateLimiter<HttpContext> setupGlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(static httpContext =>
                IsSetupRateLimitedPath(httpContext.Request.Path)
                    ? CreateSlidingWindowPartition("setup-verify-global", permitLimit: 30)
                    : RateLimitPartition.GetNoLimiter("not-setup"));
            options.GlobalLimiter = PartitionedRateLimiter.CreateChained(setupPerIpLimiter, setupGlobalLimiter);

            _ = options.AddPolicy(RateLimitPolicyNames.SetupVerify, static httpContext =>
                CreateSlidingWindowPartition(ResolveClientIp(httpContext), permitLimit: 5));

            _ = options.AddPolicy(RateLimitPolicyNames.AuthLogin, static httpContext =>
                CreateSlidingWindowPartition(ResolveClientIp(httpContext), permitLimit: 30));

            _ = options.AddPolicy(RateLimitPolicyNames.AuthMfa, static httpContext =>
            {
                string userKey = AuthClaims.GetPanelUserId(httpContext.User)?.ToString("D") ?? "anon";
                string clientIp = ResolveClientIp(httpContext);
                return CreateSlidingWindowPartition($"{userKey}|{clientIp}", permitLimit: 10);
            });

            _ = options.AddPolicy(RateLimitPolicyNames.ApiVerifier, static httpContext =>
            {
                string workspaceKey = ResolveWorkspaceOrConduitKey(httpContext);
                string clientIp = ResolveClientIp(httpContext);
                return CreateSlidingWindowPartition($"{workspaceKey}|{clientIp}", permitLimit: 60);
            });

            _ = options.AddPolicy(RateLimitPolicyNames.WebhookIngress, static httpContext =>
                CreateWebhookIngressPartition(httpContext));

            _ = options.AddPolicy(PluginWebhookEndpointExtensions.WebhookRateLimitPolicyName, static httpContext =>
                CreateWebhookIngressPartition(httpContext));

            _ = options.AddPolicy(RateLimitPolicyNames.PublicOverlay, static httpContext =>
                CreateSlidingWindowPartition(ResolveClientIp(httpContext), permitLimit: 120));

            _ = options.AddPolicy(RateLimitPolicyNames.PublicPortalRead, static httpContext =>
                CreateSlidingWindowPartition(ResolveClientIp(httpContext), permitLimit: 120));

            _ = options.AddPolicy(RateLimitPolicyNames.WorkspaceExport, static httpContext =>
            {
                string userKey = AuthClaims.GetPanelUserId(httpContext.User)?.ToString("D") ?? ResolveClientIp(httpContext);
                string workspaceKey = ResolveWorkspaceQueryOrCookieKey(httpContext);
                return CreateSlidingWindowPartition($"{userKey}|{workspaceKey}", permitLimit: 10);
            });

            _ = options.AddPolicy(RateLimitPolicyNames.ApiRootBackupsRead, static httpContext =>
            {
                string authKey = ResolveAuthPartitionKey(httpContext);
                string clientIp = ResolveClientIp(httpContext);
                return CreateSlidingWindowPartition($"{authKey}|{clientIp}", permitLimit: 60);
            });

            _ = options.AddPolicy(RateLimitPolicyNames.ApiRootBackupsWrite, static httpContext =>
            {
                string authKey = ResolveAuthPartitionKey(httpContext);
                string clientIp = ResolveClientIp(httpContext);
                return CreateSlidingWindowPartition($"{authKey}|{clientIp}", permitLimit: 10);
            });
        });
        _ = services.AddEndpointsApiExplorer();
        _ = services.AddOpenApi();
        _ = services.AddHealthChecks()
            .AddCheck<PluginReadinessHealthCheck>("plugins", tags: ["ready"]);

        return services;
    }

    /// <summary>
    /// Maps health check probes, SignalR hubs, setup endpoints, static assets, and Blazor Server components.
    /// </summary>
    /// <param name="app">The web application to configure.</param>
    /// <returns>The configured <see cref="WebApplication"/>.</returns>
    public static WebApplication MapStreamActionsWeb(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        _ = app.UseMiddleware<SecurityHeadersMiddleware>();
        _ = app.UseClusterEventBusAuthentication();
        _ = app.UseAuthentication();
        _ = app.UseRateLimiter();
        _ = app.UseMiddleware<UiCultureResolutionMiddleware>();
        _ = app.UseAuthorization();
        _ = app.UseAntiforgery();
        _ = app.MapStaticAssets();

        BootstrapOptions? bootstrapOptions = app.Services.GetService<IOptions<BootstrapOptions>>()?.Value;
        IExternalPluginRuntimeRegistry? runtimeRegistry = app.Services.GetService<IExternalPluginRuntimeRegistry>();
        IReadOnlyDictionary<string, string>? assetRoots = runtimeRegistry?.GetWwwrootAssetRoots();
        if (bootstrapOptions?.Security.DisableExternalPlugins != true
            && (!string.IsNullOrWhiteSpace(bootstrapOptions?.Paths.PluginsDir) || assetRoots is { Count: > 0 }))
        {
            _ = app.MapPluginStaticAssets(bootstrapOptions?.Paths.PluginsDir, assetRoots);
        }

        _ = app.MapHealthChecks("/healthz", new HealthCheckOptions
        {
            Predicate = static _ => false
        });
        _ = app.MapHealthChecks("/readyz", new HealthCheckOptions
        {
            Predicate = static r => r.Tags.Contains("ready")
        });

        _ = app.MapSetupEndpoints();
        _ = app.MapAuthEndpoints();
        _ = app.MapViewerPortalAuthEndpoints();
        _ = app.MapMfaEndpoints();
        _ = app.MapUiPreferenceEndpoints();
        _ = app.MapWorkspaceExportEndpoints();
        _ = app.MapRootBackupApiEndpoints();
        _ = app.MapMediaVfsEndpoints();
        _ = app.MapOverlayEndpoints();
        _ = app.MapOverlayCupEndpoints();
        _ = app.MapAdminRootKeyEndpoints();
        _ = app.MapAdminPluginEndpoints();
        _ = app.MapExternalTimerTriggerEndpoints();
        _ = app.MapExternalTriggerEndpoints();
        _ = app.MapHub<BotStatusHub>("/hubs/bot-status");
        _ = app.MapHub<ModerationHub>("/hubs/moderation");
        _ = app.MapHub<CommandHub>("/hubs/commands");
        _ = app.MapHub<PermissionHub>("/hubs/permissions");
        _ = app.MapHub<EngagementHub>("/hubs/engagement");
        _ = app.MapHub<OverlayHub>("/hubs/overlay");

        INodeTopology? nodeTopology = app.Services.GetService<INodeTopology>();
        if (nodeTopology?.HostsClusterHub == true)
        {
            _ = app.MapClusterEventBusHub();
        }

        if (bootstrapOptions?.Node.ExposeMetrics ?? true)
        {
            _ = app.MapClusterMetrics();
        }

        foreach (IPluginEndpointMapper endpointMapper in app.Services.GetServices<IPluginEndpointMapper>())
        {
            endpointMapper.MapEndpoints(app);
        }

        if (nodeTopology?.RunsPlatformSources == true)
        {
            _ = app.MapPluginWebhookEndpoints();
        }
        else
        {
            _ = app.Map("/webhooks/{**rest}", static (string? rest) =>
            {
                _ = rest;
                return Results.NotFound();
            })
                .AllowAnonymous()
                .DisableAntiforgery();
        }

        foreach (IPlatformUiModule uiModule in app.Services.GetServices<IPlatformUiModule>())
        {
            uiModule.MapEndpoints(app);
        }

        RazorComponentsEndpointConventionBuilder razorComponents = app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode();

        WebAssemblyRegistry assemblyRegistry = app.Services.GetRequiredService<WebAssemblyRegistry>();
        Assembly[] additionalAssemblies =
        [
            .. assemblyRegistry.PluginAssemblies
                .Concat(app.Services.GetServices<IPlatformUiModule>().Select(static m => m.ComponentAssembly))
                .Distinct(),
        ];
        if (additionalAssemblies.Length > 0)
        {
            _ = razorComponents.AddAdditionalAssemblies(additionalAssemblies);
        }

        return app;
    }

    /// <summary>
    /// Creates a 1-minute sliding-window rate-limit partition with 6 segments and zero queueing.
    /// </summary>
    /// <param name="partitionKey">The normalized partition key.</param>
    /// <param name="permitLimit">The maximum requests permitted per 1-minute window.</param>
    /// <returns>The configured <see cref="RateLimitPartition{TKey}"/>.</returns>
    private static RateLimitPartition<string> CreateSlidingWindowPartition(string partitionKey, int permitLimit) =>
        RateLimitPartition.GetSlidingWindowLimiter(partitionKey, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = TimeSpan.FromMinutes(1),
            SegmentsPerWindow = 6,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = 0,
        });

    /// <summary>
    /// Creates the shared webhook ingress partition keyed by <c>(WorkspaceId, IP)</c> (120/min).
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <returns>The configured <see cref="RateLimitPartition{TKey}"/>.</returns>
    private static RateLimitPartition<string> CreateWebhookIngressPartition(HttpContext httpContext)
    {
        string workspaceKey = ResolveWorkspaceOrConduitKey(httpContext);
        string clientIp = ResolveClientIp(httpContext);
        return CreateSlidingWindowPartition($"{workspaceKey}|{clientIp}", permitLimit: 120);
    }

    /// <summary>
    /// Determines whether the request path targets the setup verification or bootstrap-token request endpoints.
    /// </summary>
    /// <param name="path">The incoming request path.</param>
    /// <returns><see langword="true"/> when the path is <c>/setup/verify</c> or <c>/setup/request-token</c>; otherwise, <see langword="false"/>.</returns>
    private static bool IsSetupRateLimitedPath(PathString path) =>
        path.Equals("/setup/verify", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/setup/request-token", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Resolves a normalized remote client IP string, unwrapping IPv4-mapped IPv6 addresses and falling back to <c>unknown</c>.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <returns>The normalized client IP partition key.</returns>
    private static string ResolveClientIp(HttpContext httpContext)
    {
        IPAddress? remoteIp = httpContext.Connection.RemoteIpAddress;
        if (remoteIp is null)
        {
            return "unknown";
        }

        if (remoteIp.IsIPv4MappedToIPv6)
        {
            remoteIp = remoteIp.MapToIPv4();
        }

        return remoteIp.ToString();
    }

    /// <summary>
    /// Resolves the lowercase workspace or conduit route partition key for API verifier and webhook endpoints.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <returns>The workspace or conduit identifier key, or <c>global</c> if absent.</returns>
    private static string ResolveWorkspaceOrConduitKey(HttpContext httpContext)
    {
        if (httpContext.Request.RouteValues.TryGetValue("workspaceId", out object? rawWorkspaceId)
            && rawWorkspaceId is not null)
        {
            string? value = rawWorkspaceId.ToString()?.Trim();
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.ToUpperInvariant();
            }
        }

        if (httpContext.Request.RouteValues.TryGetValue("conduitId", out object? rawConduitId)
            && rawConduitId is not null)
        {
            string? value = rawConduitId.ToString()?.Trim();
            if (!string.IsNullOrWhiteSpace(value))
            {
                return $"CONDUIT:{value.ToUpperInvariant()}";
            }
        }

        return "global";
    }

    /// <summary>
    /// Resolves the workspace partition key from query string, route values, or workspace selection cookie.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <returns>The normalized workspace identifier key, or <c>default</c> when unavailable.</returns>
    private static string ResolveWorkspaceQueryOrCookieKey(HttpContext httpContext)
    {
        string? rawWorkspaceId = httpContext.Request.Query["workspaceId"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(rawWorkspaceId)
            && httpContext.Request.RouteValues.TryGetValue("workspaceId", out object? routeWorkspaceId))
        {
            rawWorkspaceId = routeWorkspaceId?.ToString();
        }

        if (string.IsNullOrWhiteSpace(rawWorkspaceId))
        {
            _ = httpContext.Request.Cookies.TryGetValue(AuthClaims.WorkspaceCookieName, out rawWorkspaceId);
        }

        return string.IsNullOrWhiteSpace(rawWorkspaceId) ? "default" : rawWorkspaceId.Trim().ToUpperInvariant();
    }

    /// <summary>
    /// Resolves a non-secret rate-limit partition key representing the authenticated user or hashed authorization header.
    /// </summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <returns>A safe partition key that never stores raw credentials.</returns>
    private static string ResolveAuthPartitionKey(HttpContext httpContext)
    {
        Guid? userId = AuthClaims.GetPanelUserId(httpContext.User);
        if (userId.HasValue)
        {
            return $"user:{userId.Value:D}";
        }

        string? authHeader = httpContext.Request.Headers.Authorization.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(authHeader))
        {
            byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(authHeader));
            return $"auth:{Convert.ToHexString(digest.AsSpan(0, 8))}";
        }

        return "anon";
    }
}
