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

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using System.Text.RegularExpressions;

namespace StreamActions.Web.Endpoints;

/// <summary>
/// Maps inbound plugin webhook HTTP endpoint groups under <c>/webhooks/{pluginId}</c>
/// with rate limiting, antiforgery disabled, anonymous access, and a strict 256 KB request body limit.
/// </summary>
public static partial class PluginWebhookEndpointExtensions
{
    /// <summary>
    /// Rate limiter policy name applied to all mapped plugin webhook route groups.
    /// </summary>
    public const string WebhookRateLimitPolicyName = "webhooks";

    /// <summary>
    /// Maximum allowed request body size in bytes for inbound plugin webhook deliveries (256 KiB).
    /// </summary>
    public const int MaxWebhookRequestBodyBytes = 256 * 1024;

    /// <summary>
    /// Validates and mounts every registered <see cref="IPluginWebhookEndpointMapper"/> under <c>/webhooks/{pluginId}</c>.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The configured <see cref="IEndpointRouteBuilder"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="endpoints"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when a mapper declares an invalid <see cref="IPluginWebhookEndpointMapper.PluginId"/> or when two mappers share the same identifier case-insensitively.
    /// </exception>
    public static IEndpointRouteBuilder MapPluginWebhookEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        IEnumerable<IPluginWebhookEndpointMapper> mappers = endpoints.ServiceProvider.GetServices<IPluginWebhookEndpointMapper>();
        HashSet<string> seenPluginIds = new(StringComparer.OrdinalIgnoreCase);

        foreach (IPluginWebhookEndpointMapper mapper in mappers)
        {
            string? pluginId = mapper?.PluginId;
            if (string.IsNullOrWhiteSpace(pluginId) || !ValidPluginIdRegex().IsMatch(pluginId))
            {
                throw new InvalidOperationException(
                    $"Invalid webhook plugin identifier '{pluginId}'. Plugin identifiers must match ^[a-z0-9][a-z0-9-]{{0,62}}$.");
            }

            if (!seenPluginIds.Add(pluginId))
            {
                throw new InvalidOperationException(
                    $"Duplicate webhook plugin identifier '{pluginId}' registered by multiple {nameof(IPluginWebhookEndpointMapper)} instances.");
            }

            RouteGroupBuilder group = endpoints.MapGroup($"/webhooks/{pluginId}")
                .AllowAnonymous()
                .DisableAntiforgery()
                .RequireRateLimiting(WebhookRateLimitPolicyName)
                .AddEndpointFilter(EnforceMaxRequestBodySizeAsync);

            mapper!.MapWebhookEndpoints(group);
        }

        return endpoints;
    }

    /// <summary>
    /// Endpoint filter enforcing the 256 KiB maximum inbound webhook request body size.
    /// </summary>
    /// <param name="context">The endpoint filter invocation context.</param>
    /// <param name="next">The next filter or endpoint delegate in the pipeline.</param>
    /// <returns>A <c>413 Payload Too Large</c> result when oversized; otherwise, the result of <paramref name="next"/>.</returns>
    private static ValueTask<object?> EnforceMaxRequestBodySizeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        IHttpMaxRequestBodySizeFeature? maxBodyFeature = context.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (maxBodyFeature is not null
            && !maxBodyFeature.IsReadOnly
            && (maxBodyFeature.MaxRequestBodySize is null || maxBodyFeature.MaxRequestBodySize > MaxWebhookRequestBodyBytes))
        {
            maxBodyFeature.MaxRequestBodySize = MaxWebhookRequestBodyBytes;
        }

        return context.HttpContext.Request.ContentLength is long contentLength && contentLength > MaxWebhookRequestBodyBytes
            ? ValueTask.FromResult<object?>(Results.StatusCode(StatusCodes.Status413PayloadTooLarge))
            : next(context);
    }

    /// <summary>
    /// Matches valid lowercase alphanumeric webhook plugin route segments (1 to 63 characters, hyphen-safe).
    /// </summary>
    /// <returns>The compiled source-generated <see cref="Regex"/>.</returns>
    [GeneratedRegex(@"\A[a-z0-9][a-z0-9-]{0,62}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ValidPluginIdRegex();
}
