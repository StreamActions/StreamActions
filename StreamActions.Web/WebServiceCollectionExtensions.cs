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

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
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
using System.Reflection;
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
        _ = services.AddSignalR(static options => options.MaximumReceiveMessageSize = 32 * 1024);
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
            _ = options.AddFixedWindowLimiter(SetupEndpoints.RateLimitPolicyName, static limiterOptions =>
            {
                limiterOptions.PermitLimit = 5;
                limiterOptions.Window = TimeSpan.FromMinutes(1);
                limiterOptions.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
                limiterOptions.QueueLimit = 0;
            });
            _ = options.AddFixedWindowLimiter(AuthEndpoints.LoginRateLimitPolicyName, static limiterOptions =>
            {
                limiterOptions.PermitLimit = 30;
                limiterOptions.Window = TimeSpan.FromMinutes(1);
                limiterOptions.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
                limiterOptions.QueueLimit = 0;
            });
            _ = options.AddPolicy(PluginWebhookEndpointExtensions.WebhookRateLimitPolicyName, static httpContext =>
            {
                string remoteIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                string routePattern = (httpContext.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "/webhooks";
                string partitionKey = $"{remoteIp}|{routePattern}";
                return RateLimitPartition.GetFixedWindowLimiter(partitionKey, static _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 600,
                    Window = TimeSpan.FromMinutes(1),
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                    QueueLimit = 0,
                });
            });
        });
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
        _ = app.UseRateLimiter();
        _ = app.UseAuthentication();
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
}
