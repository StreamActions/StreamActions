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

using StreamActions.Discord.Models;
using StreamActions.Discord.Rest;
using StreamActions.Discord.UI.Abstractions;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace StreamActions.Discord.UI.Services;

/// <summary>
/// Validates that Discord webhooks belong strictly to the workspace's bound guild and rejects
/// foreign guild webhooks or arbitrary external webhook URLs.
/// </summary>
public sealed partial class DiscordWebhookGuardService
{
    #region Private Methods

    /// <summary>
    /// Matches Discord incoming webhook paths of the form <c>/api/webhooks/{id}/{token}</c> or <c>/api/v10/webhooks/{id}/{token}</c>.
    /// </summary>
    /// <returns>The compiled <see cref="Regex"/>.</returns>
    [GeneratedRegex(@"^/api(?:/v\d+)?/webhooks/(?<id>\d+)/(?<token>[A-Za-z0-9._-]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DiscordWebhookPathRegex();

    #endregion Private Methods

    #region Public Methods

    /// <summary>
    /// Parses a Discord webhook URL and verifies it points to Discord's API host (or the configured REST base host)
    /// rather than an arbitrary external URL.
    /// </summary>
    /// <param name="webhookUrl">The webhook URL to inspect.</param>
    /// <param name="allowedBaseUri">The configured Discord REST API base URI.</param>
    /// <returns>The parsed <c>(WebhookId, WebhookToken)</c> pair when valid; otherwise, <see langword="null"/>.</returns>
    public static (string WebhookId, string WebhookToken)? ParseDiscordWebhookUrl(
        Uri? webhookUrl,
        Uri? allowedBaseUri = null)
    {
        if (webhookUrl is null || !webhookUrl.IsAbsoluteUri)
        {
            return null;
        }

        bool isDiscordHost =
            string.Equals(webhookUrl.Host, "discord.com", StringComparison.OrdinalIgnoreCase)
            || string.Equals(webhookUrl.Host, "discordapp.com", StringComparison.OrdinalIgnoreCase)
            || string.Equals(webhookUrl.Host, "canary.discord.com", StringComparison.OrdinalIgnoreCase)
            || string.Equals(webhookUrl.Host, "ptb.discord.com", StringComparison.OrdinalIgnoreCase)
            || (allowedBaseUri is not null && string.Equals(webhookUrl.Host, allowedBaseUri.Host, StringComparison.OrdinalIgnoreCase));

        if (!isDiscordHost)
        {
            return null;
        }

        if (!string.Equals(webhookUrl.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && !(allowedBaseUri is not null && string.Equals(webhookUrl.Host, allowedBaseUri.Host, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        Match match = DiscordWebhookPathRegex().Match(webhookUrl.AbsolutePath);
        if (!match.Success)
        {
            return null;
        }

        string id = match.Groups["id"].Value;
        string token = match.Groups["token"].Value;
        return DiscordSnowflake.IsValid(id) && !string.IsNullOrWhiteSpace(token)
            ? (id, token)
            : null;
    }

    /// <summary>
    /// Verifies via Discord's guild webhooks endpoint that <paramref name="webhookId"/> strictly belongs to
    /// <paramref name="lease"/>'s bound guild and returns the verified <see cref="DiscordWebhook"/>.
    /// </summary>
    /// <param name="lease">The workspace's Discord session lease.</param>
    /// <param name="webhookId">The webhook snowflake ID.</param>
    /// <param name="webhookToken">Optional webhook execution token to pair with the verified webhook.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The verified <see cref="DiscordWebhook"/> owned by <see cref="DiscordWorkspaceSessionLease.GuildId"/>.</returns>
    /// <exception cref="InvalidOperationException">The workspace has no bound guild or the webhook does not belong to the workspace's guild.</exception>
    public static async ValueTask<DiscordWebhook> ValidateGuildWebhookAsync(
        DiscordWorkspaceSessionLease lease,
        string webhookId,
        string? webhookToken = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lease);

        if (string.IsNullOrWhiteSpace(lease.GuildId) || !DiscordSnowflake.IsValid(lease.GuildId))
        {
            throw new InvalidOperationException($"Workspace {lease.WorkspaceId} does not have a valid bound Discord guild.");
        }

        if (string.IsNullOrWhiteSpace(webhookId) || !DiscordSnowflake.IsValid(webhookId.Trim()))
        {
            throw new ArgumentException("A valid Discord webhook snowflake ID is required.", nameof(webhookId));
        }

        string normalizedWebhookId = webhookId.Trim();
        IReadOnlyList<DiscordWebhook> guildWebhooks = await lease.RestClient
            .GetGuildWebhooksAsync(lease.GuildId, lease.WorkspaceRateLimitKey, cancellationToken)
            .ConfigureAwait(false);

        DiscordWebhook match = guildWebhooks.FirstOrDefault(w =>
            string.Equals(w.Id, normalizedWebhookId, StringComparison.Ordinal)
            && string.Equals(w.GuildId, lease.GuildId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException(
                $"Discord webhook '{normalizedWebhookId}' does not belong to workspace guild '{lease.GuildId}' and was rejected.");

        if (!string.IsNullOrWhiteSpace(webhookToken) && string.IsNullOrWhiteSpace(match.Token))
        {
            match = match with { Token = webhookToken.Trim() };
        }

        return match;
    }

    /// <summary>
    /// Validates a webhook URL or ID/token pair against the workspace's guild and executes the webhook payload.
    /// </summary>
    /// <param name="lease">The workspace's Discord session lease.</param>
    /// <param name="request">The webhook execution payload.</param>
    /// <param name="webhookId">Optional webhook snowflake ID.</param>
    /// <param name="webhookToken">Optional webhook execution token.</param>
    /// <param name="webhookUrl">Optional Discord webhook URL.</param>
    /// <param name="wait">Whether to wait for server confirmation and return the posted message.</param>
    /// <param name="threadId">Optional thread snowflake ID.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The created <see cref="DiscordMessage"/> when <paramref name="wait"/> is <see langword="true"/>; otherwise, <see langword="null"/>.</returns>
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Exposed as an injectable DI service method.")]
    public async ValueTask<DiscordMessage?> ExecuteGuildScopedWebhookAsync(
        DiscordWorkspaceSessionLease lease,
        DiscordExecuteWebhookRequest request,
        string? webhookId = null,
        string? webhookToken = null,
        Uri? webhookUrl = null,
        bool wait = false,
        string? threadId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(request);

        string resolvedId = webhookId?.Trim() ?? string.Empty;
        string resolvedToken = webhookToken?.Trim() ?? string.Empty;

        if (webhookUrl is not null)
        {
            (string WebhookId, string WebhookToken) = ParseDiscordWebhookUrl(webhookUrl, lease.RestClient.BaseUri)
                ?? throw new InvalidOperationException("Rejected arbitrary or non-Discord external webhook URL.");

            resolvedId = WebhookId;
            if (string.IsNullOrWhiteSpace(resolvedToken))
            {
                resolvedToken = WebhookToken;
            }
        }

        DiscordWebhook verified = await ValidateGuildWebhookAsync(lease, resolvedId, resolvedToken, cancellationToken)
            .ConfigureAwait(false);

        string effectiveToken = !string.IsNullOrWhiteSpace(verified.Token)
            ? verified.Token!
            : resolvedToken;

        return string.IsNullOrWhiteSpace(effectiveToken)
            ? throw new InvalidOperationException($"Discord webhook '{verified.Id}' does not have an execution token.")
            : await lease.RestClient
            .ExecuteWebhookAsync(
                verified.Id!,
                effectiveToken,
                request,
                wait,
                threadId,
                lease.WorkspaceRateLimitKey,
                cancellationToken)
            .ConfigureAwait(false);
    }

    #endregion Public Methods
}
