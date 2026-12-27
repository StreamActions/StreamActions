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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StreamActions.Abstractions.Storage;
using StreamActions.Discord.Gateway.Events;
using StreamActions.Discord.Models;
using StreamActions.Discord.Rest;
using StreamActions.Discord.UI.Abstractions;
using StreamActions.Discord.UI.Plugins;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Discord.UI.Services;

/// <summary>
/// Routes Discord message edit/delete/bulk-delete, member, role, channel, moderation, and AutoMod events
/// to the workspace's configured moderator audit channel, correlating <c>MESSAGE_DELETE</c> events with
/// <c>GUILD_AUDIT_LOG_ENTRY_CREATE</c> to distinguish moderator deletions from user self-deletions.
/// </summary>
public sealed partial class DiscordAuditLogService
{
    #region Private Constants

    /// <summary>
    /// Discord audit log action type code for <c>MESSAGE_DELETE</c>.
    /// </summary>
    private const int _auditActionMessageDelete = 72;

    /// <summary>
    /// Discord audit log action type code for <c>MESSAGE_BULK_DELETE</c>.
    /// </summary>
    private const int _auditActionMessageBulkDelete = 73;

    /// <summary>
    /// Key-value table storing Discord settings.
    /// </summary>
    private const string _settingsTable = "discord_settings";

    /// <summary>
    /// Key-value section storing audit log settings.
    /// </summary>
    private const string _auditSection = "audit_log";

    /// <summary>
    /// Key-value variable storing serialized <see cref="DiscordAuditLogConfig"/>.
    /// </summary>
    private const string _configVariable = "config";

    /// <summary>
    /// Embed color for informational/update audit events (blurple).
    /// </summary>
    private const int _colorInfo = 0x5865F2;

    /// <summary>
    /// Embed color for deletion/removal audit events (red).
    /// </summary>
    private const int _colorDanger = 0xED4245;

    /// <summary>
    /// Embed color for addition/join audit events (green).
    /// </summary>
    private const int _colorSuccess = 0x57F287;

    /// <summary>
    /// Embed color for AutoMod and warning audit events (amber).
    /// </summary>
    private const int _colorWarning = 0xFEE75C;

    /// <summary>
    /// Maximum number of recent audit log entries buffered per guild for correlation.
    /// </summary>
    private const int _maxBufferedAuditEntriesPerGuild = 250;

    /// <summary>
    /// Cached JSON serializer options.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    #endregion Private Constants

    #region Private Records

    /// <summary>
    /// Buffered audit log entry awaiting correlation with a <c>MESSAGE_DELETE</c> event.
    /// </summary>
    /// <param name="ActionType">The Discord audit log action type code.</param>
    /// <param name="GuildId">The guild snowflake ID.</param>
    /// <param name="TargetId">The target user or channel snowflake ID.</param>
    /// <param name="ChannelId">The optional channel ID from audit log options.</param>
    /// <param name="ModeratorUserId">The moderator user snowflake ID.</param>
    /// <param name="Reason">Optional moderator reason.</param>
    /// <param name="RecordedAtUtc">UTC timestamp when this entry was recorded.</param>
    private sealed record BufferedAuditEntry(
        int ActionType,
        string GuildId,
        string? TargetId,
        string? ChannelId,
        string? ModeratorUserId,
        string? Reason,
        DateTimeOffset RecordedAtUtc);

    #endregion Private Records

    #region Private Fields

    /// <summary>
    /// Workspace key-value store persisting audit log configuration.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _kvStore;

    /// <summary>
    /// Bounded message cache used to enrich edit/delete audit embeds.
    /// </summary>
    private readonly DiscordMessageCacheService _messageCache;

    /// <summary>
    /// Optional service scope factory for resolving <see cref="IDiscordWorkspaceSessionProvider"/>.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct session provider override for unit testing.
    /// </summary>
    private readonly IDiscordWorkspaceSessionProvider? _sessionProvider;

    /// <summary>
    /// Plugin options supplying audit correlation window settings.
    /// </summary>
    private readonly DiscordPluginOptions _pluginOptions;

    /// <summary>
    /// Time provider driving audit correlation windows.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Logger for audit delivery failures.
    /// </summary>
    private readonly ILogger<DiscordAuditLogService> _logger;

    /// <summary>
    /// Recent <c>GUILD_AUDIT_LOG_ENTRY_CREATE</c> entries keyed by guild ID.
    /// </summary>
    private readonly ConcurrentDictionary<string, List<BufferedAuditEntry>> _auditBuffer = new(StringComparer.Ordinal);

    /// <summary>
    /// Synchronization lock protecting <see cref="_auditBuffer"/> lists.
    /// </summary>
    private readonly Lock _bufferLock = new();

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordAuditLogService"/> class for dependency injection.
    /// </summary>
    /// <param name="kvStore">The workspace key-value store.</param>
    /// <param name="messageCache">The bounded Discord message cache.</param>
    /// <param name="scopeFactory">The DI scope factory used to resolve workspace sessions.</param>
    /// <param name="pluginOptions">Optional plugin configuration.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    [ActivatorUtilitiesConstructor]
    public DiscordAuditLogService(
        IWorkspaceKeyValueStore kvStore,
        DiscordMessageCacheService messageCache,
        IServiceScopeFactory scopeFactory,
        IOptions<DiscordPluginOptions>? pluginOptions = null,
        TimeProvider? timeProvider = null,
        ILogger<DiscordAuditLogService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(kvStore);
        ArgumentNullException.ThrowIfNull(messageCache);
        ArgumentNullException.ThrowIfNull(scopeFactory);

        this._kvStore = kvStore;
        this._messageCache = messageCache;
        this._scopeFactory = scopeFactory;
        this._pluginOptions = pluginOptions?.Value ?? new DiscordPluginOptions();
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<DiscordAuditLogService>.Instance;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordAuditLogService"/> class with explicit test doubles.
    /// </summary>
    /// <param name="kvStore">The workspace key-value store.</param>
    /// <param name="messageCache">The bounded Discord message cache.</param>
    /// <param name="sessionProvider">The Discord workspace session provider.</param>
    /// <param name="pluginOptions">Optional plugin configuration.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional logger.</param>
    internal DiscordAuditLogService(
        IWorkspaceKeyValueStore kvStore,
        DiscordMessageCacheService messageCache,
        IDiscordWorkspaceSessionProvider sessionProvider,
        DiscordPluginOptions? pluginOptions = null,
        TimeProvider? timeProvider = null,
        ILogger<DiscordAuditLogService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(kvStore);
        ArgumentNullException.ThrowIfNull(messageCache);
        ArgumentNullException.ThrowIfNull(sessionProvider);

        this._kvStore = kvStore;
        this._messageCache = messageCache;
        this._sessionProvider = sessionProvider;
        this._pluginOptions = pluginOptions ?? new DiscordPluginOptions();
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger ?? NullLogger<DiscordAuditLogService>.Instance;
    }

    #endregion Internal Constructors

    #region Public Methods

    /// <summary>
    /// Loads the <see cref="DiscordAuditLogConfig"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The persisted <see cref="DiscordAuditLogConfig"/>, or a disabled default.</returns>
    public async ValueTask<DiscordAuditLogConfig> GetConfigAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        string? json = await this._kvStore
            .GetStringAsync(workspaceId, _settingsTable, _auditSection, _configVariable, ct: cancellationToken)
            .ConfigureAwait(false);

        return string.IsNullOrWhiteSpace(json)
            ? new DiscordAuditLogConfig()
            : JsonSerializer.Deserialize<DiscordAuditLogConfig>(json, _jsonOptions) ?? new DiscordAuditLogConfig();
    }

    /// <summary>
    /// Saves <paramref name="config"/> for <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="config">The audit log configuration to save.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public ValueTask SaveConfigAsync(
        Guid workspaceId,
        DiscordAuditLogConfig config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        string json = JsonSerializer.Serialize(config, _jsonOptions);
        return this._kvStore.SetAsync(workspaceId, _settingsTable, _auditSection, _configVariable, json, cancellationToken);
    }

    /// <summary>
    /// Records an incoming <c>GUILD_AUDIT_LOG_ENTRY_CREATE</c> event for correlation with message deletion events.
    /// </summary>
    /// <param name="auditEvent">The Gateway audit log entry event.</param>
    public void RecordAuditLogEntry(DiscordGuildAuditLogEntryCreateEvent auditEvent)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);

        if (string.IsNullOrWhiteSpace(auditEvent.GuildId) || !auditEvent.ActionType.HasValue)
        {
            return;
        }

        string? channelId = null;
        if (auditEvent.Options is not null
            && auditEvent.Options.TryGetValue("channel_id", out string? rawChannelId)
            && !string.IsNullOrWhiteSpace(rawChannelId))
        {
            channelId = rawChannelId.Trim();
        }

        BufferedAuditEntry entry = new(
            ActionType: auditEvent.ActionType.Value,
            GuildId: auditEvent.GuildId.Trim(),
            TargetId: auditEvent.TargetId?.Trim(),
            ChannelId: channelId,
            ModeratorUserId: auditEvent.UserId?.Trim(),
            Reason: auditEvent.Reason,
            RecordedAtUtc: this._timeProvider.GetUtcNow());

        List<BufferedAuditEntry> list = this._auditBuffer.GetOrAdd(entry.GuildId, static _ => []);
        lock (this._bufferLock)
        {
            PruneOldEntriesUnsafe(list, entry.RecordedAtUtc - this._pluginOptions.AuditLogCorrelationWindow);
            list.Add(entry);
            while (list.Count > _maxBufferedAuditEntriesPerGuild)
            {
                list.RemoveAt(0);
            }
        }
    }

    /// <summary>
    /// Logs a message edit event to the workspace audit channel if enabled.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="updatedMessage">The updated Discord message.</param>
    /// <param name="previousMessage">The previous cached snapshot, if available.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public async ValueTask LogMessageEditedAsync(
        Guid workspaceId,
        DiscordMessage updatedMessage,
        CachedDiscordMessage? previousMessage,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(updatedMessage);

        DiscordAuditLogConfig config = await this.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!config.Enabled || !config.LogMessageEdits || string.IsNullOrWhiteSpace(config.AuditChannelId))
        {
            return;
        }

        if (config.ExcludedCacheChannelIds is not null
            && !string.IsNullOrWhiteSpace(updatedMessage.ChannelId)
            && config.ExcludedCacheChannelIds.Contains(updatedMessage.ChannelId, StringComparer.Ordinal))
        {
            return;
        }

        DiscordEmbed embed = new()
        {
            Title = "Message Edited",
            Color = _colorInfo,
            Timestamp = this._timeProvider.GetUtcNow(),
            Fields =
            [
                new() { Name = "Channel", Value = $"<#{updatedMessage.ChannelId}> (`{updatedMessage.ChannelId}`)", Inline = true },
                new() { Name = "Author", Value = FormatUserMention(updatedMessage.Author?.Id ?? previousMessage?.AuthorId, updatedMessage.Author?.Username ?? previousMessage?.AuthorName), Inline = true },
                new() { Name = "Before", Value = TruncateField(previousMessage?.Content ?? "(not cached)") },
                new() { Name = "After", Value = TruncateField(updatedMessage.Content ?? string.Empty) },
            ],
            Footer = new DiscordEmbedFooter { Text = $"Message ID: {updatedMessage.Id}" },
        };

        await this.SendAuditEmbedAsync(workspaceId, config.AuditChannelId, embed, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Logs a message deletion event, correlating against recent <c>GUILD_AUDIT_LOG_ENTRY_CREATE</c> entries
    /// to distinguish moderator deletions from user self-deletions.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="deleteEvent">The <c>MESSAGE_DELETE</c> payload.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public async ValueTask LogMessageDeletedAsync(
        Guid workspaceId,
        DiscordMessageDeleteEvent deleteEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(deleteEvent);

        DiscordAuditLogConfig config = await this.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!config.Enabled || !config.LogMessageDeletes || string.IsNullOrWhiteSpace(config.AuditChannelId))
        {
            return;
        }

        CachedDiscordMessage? cached = !string.IsNullOrWhiteSpace(deleteEvent.Id)
            ? this._messageCache.TryTakeMessage(workspaceId, deleteEvent.Id)
            : null;

        if (config.ExcludedCacheChannelIds is not null
            && !string.IsNullOrWhiteSpace(deleteEvent.ChannelId)
            && config.ExcludedCacheChannelIds.Contains(deleteEvent.ChannelId, StringComparer.Ordinal))
        {
            return;
        }

        BufferedAuditEntry? correlatedModeratorEntry = this.TryMatchAuditEntry(
            deleteEvent.GuildId ?? cached?.GuildId,
            _auditActionMessageDelete,
            deleteEvent.ChannelId,
            cached?.AuthorId);

        string deletionSource = correlatedModeratorEntry is not null
            ? $"Moderator Deletion by <@{correlatedModeratorEntry.ModeratorUserId}>"
            : "User Self-Deletion (or unlogged)";

        List<DiscordEmbedField> fields =
        [
            new() { Name = "Channel", Value = $"<#{deleteEvent.ChannelId}> (`{deleteEvent.ChannelId}`)", Inline = true },
            new() { Name = "Author", Value = FormatUserMention(cached?.AuthorId, cached?.AuthorName), Inline = true },
            new() { Name = "Classification", Value = deletionSource, Inline = false },
            new() { Name = "Content", Value = TruncateField(cached?.Content ?? "(not cached)") },
        ];

        if (!string.IsNullOrWhiteSpace(correlatedModeratorEntry?.Reason))
        {
            fields.Add(new() { Name = "Audit Reason", Value = TruncateField(correlatedModeratorEntry.Reason) });
        }

        DiscordEmbed embed = new()
        {
            Title = "Message Deleted",
            Color = _colorDanger,
            Timestamp = this._timeProvider.GetUtcNow(),
            Fields = fields,
            Footer = new DiscordEmbedFooter { Text = $"Message ID: {deleteEvent.Id}" },
        };

        await this.SendAuditEmbedAsync(workspaceId, config.AuditChannelId, embed, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Logs a bulk message deletion event to the workspace audit channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="bulkEvent">The <c>MESSAGE_DELETE_BULK</c> payload.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public async ValueTask LogBulkMessageDeletedAsync(
        Guid workspaceId,
        DiscordMessageDeleteBulkEvent bulkEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bulkEvent);

        DiscordAuditLogConfig config = await this.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!config.Enabled || !config.LogMessageDeletes || string.IsNullOrWhiteSpace(config.AuditChannelId))
        {
            return;
        }

        int count = bulkEvent.Ids?.Count ?? 0;
        if (bulkEvent.Ids is not null)
        {
            foreach (string id in bulkEvent.Ids)
            {
                _ = this._messageCache.TryTakeMessage(workspaceId, id);
            }
        }

        BufferedAuditEntry? correlatedModeratorEntry = this.TryMatchAuditEntry(
            bulkEvent.GuildId,
            _auditActionMessageBulkDelete,
            bulkEvent.ChannelId,
            targetId: null);

        string actorText = correlatedModeratorEntry is not null
            ? $"<@{correlatedModeratorEntry.ModeratorUserId}>"
            : "Moderator / System";

        DiscordEmbed embed = new()
        {
            Title = "Bulk Messages Deleted",
            Color = _colorDanger,
            Timestamp = this._timeProvider.GetUtcNow(),
            Fields =
            [
                new() { Name = "Channel", Value = $"<#{bulkEvent.ChannelId}> (`{bulkEvent.ChannelId}`)", Inline = true },
                new() { Name = "Deleted Count", Value = count.ToString(CultureInfo.InvariantCulture), Inline = true },
                new() { Name = "Actor", Value = actorText, Inline = true },
            ],
        };

        await this.SendAuditEmbedAsync(workspaceId, config.AuditChannelId, embed, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Logs a guild member join, leave, or role update event to the workspace audit channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="title">The embed title.</param>
    /// <param name="userId">The affected user's snowflake ID.</param>
    /// <param name="username">The affected user's username.</param>
    /// <param name="detail">Additional event detail.</param>
    /// <param name="isRemoval">Whether this represents a removal/departure event.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public async ValueTask LogMemberEventAsync(
        Guid workspaceId,
        string title,
        string? userId,
        string? username,
        string detail,
        bool isRemoval = false,
        CancellationToken cancellationToken = default)
    {
        DiscordAuditLogConfig config = await this.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!config.Enabled || !config.LogMemberEvents || string.IsNullOrWhiteSpace(config.AuditChannelId))
        {
            return;
        }

        DiscordEmbed embed = new()
        {
            Title = title,
            Color = isRemoval ? _colorDanger : _colorSuccess,
            Timestamp = this._timeProvider.GetUtcNow(),
            Fields =
            [
                new() { Name = "Member", Value = FormatUserMention(userId, username), Inline = true },
                new() { Name = "Detail", Value = TruncateField(detail), Inline = false },
            ],
        };

        await this.SendAuditEmbedAsync(workspaceId, config.AuditChannelId, embed, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Logs a native Discord AutoMod execution or standalone moderation enforcement action to the workspace audit channel.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="title">The audit entry title.</param>
    /// <param name="channelId">The channel snowflake ID.</param>
    /// <param name="userId">The offending user snowflake ID.</param>
    /// <param name="reason">The matched rule or moderation reason.</param>
    /// <param name="matchedContent">Optional offending message text.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public async ValueTask LogModerationOrAutoModAsync(
        Guid workspaceId,
        string title,
        string? channelId,
        string? userId,
        string reason,
        string? matchedContent = null,
        CancellationToken cancellationToken = default)
    {
        DiscordAuditLogConfig config = await this.GetConfigAsync(workspaceId, cancellationToken).ConfigureAwait(false);
        if (!config.Enabled || !config.LogAutoModEvents || string.IsNullOrWhiteSpace(config.AuditChannelId))
        {
            return;
        }

        List<DiscordEmbedField> fields =
        [
            new() { Name = "User", Value = FormatUserMention(userId, null), Inline = true },
            new() { Name = "Channel", Value = string.IsNullOrWhiteSpace(channelId) ? "—" : $"<#{channelId}>", Inline = true },
            new() { Name = "Reason", Value = TruncateField(reason), Inline = false },
        ];

        if (!string.IsNullOrWhiteSpace(matchedContent))
        {
            fields.Add(new() { Name = "Content", Value = TruncateField(matchedContent), Inline = false });
        }

        DiscordEmbed embed = new()
        {
            Title = title,
            Color = _colorWarning,
            Timestamp = this._timeProvider.GetUtcNow(),
            Fields = fields,
        };

        await this.SendAuditEmbedAsync(workspaceId, config.AuditChannelId, embed, cancellationToken).ConfigureAwait(false);
    }

    #endregion Public Methods

    #region Private Methods

    /// <summary>
    /// Attempts to consume a matching buffered <c>GUILD_AUDIT_LOG_ENTRY_CREATE</c> entry within the correlation window.
    /// </summary>
    /// <param name="guildId">The guild snowflake ID.</param>
    /// <param name="actionType">The Discord audit log action type code.</param>
    /// <param name="channelId">The channel snowflake ID.</param>
    /// <param name="targetId">The target user snowflake ID, if known.</param>
    /// <returns>The correlated <see cref="BufferedAuditEntry"/>, or <see langword="null"/> if none matched.</returns>
    private BufferedAuditEntry? TryMatchAuditEntry(
        string? guildId,
        int actionType,
        string? channelId,
        string? targetId)
    {
        if (string.IsNullOrWhiteSpace(guildId) || !this._auditBuffer.TryGetValue(guildId.Trim(), out List<BufferedAuditEntry>? list))
        {
            return null;
        }

        DateTimeOffset now = this._timeProvider.GetUtcNow();
        DateTimeOffset cutoff = now - this._pluginOptions.AuditLogCorrelationWindow;

        lock (this._bufferLock)
        {
            PruneOldEntriesUnsafe(list, cutoff);

            for (int index = list.Count - 1; index >= 0; index--)
            {
                BufferedAuditEntry candidate = list[index];
                if (candidate.ActionType != actionType)
                {
                    continue;
                }

                bool channelMatches = string.IsNullOrWhiteSpace(candidate.ChannelId)
                    || string.IsNullOrWhiteSpace(channelId)
                    || string.Equals(candidate.ChannelId, channelId.Trim(), StringComparison.Ordinal);

                bool targetMatches = string.IsNullOrWhiteSpace(targetId)
                    || string.IsNullOrWhiteSpace(candidate.TargetId)
                    || string.Equals(candidate.TargetId, targetId.Trim(), StringComparison.Ordinal);

                if (channelMatches && targetMatches)
                {
                    list.RemoveAt(index);
                    return candidate;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Removes expired correlation entries while holding <see cref="_bufferLock"/>.
    /// </summary>
    /// <param name="list">The buffered entry list.</param>
    /// <param name="cutoff">The minimum retained UTC timestamp.</param>
    private static void PruneOldEntriesUnsafe(List<BufferedAuditEntry> list, DateTimeOffset cutoff) =>
        list.RemoveAll(e => e.RecordedAtUtc < cutoff);

    /// <summary>
    /// Sends an audit embed to <paramref name="auditChannelId"/> using the workspace's bot session.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="auditChannelId">The destination audit channel snowflake ID.</param>
    /// <param name="embed">The audit embed payload.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Audit log delivery failures must not disrupt message or Gateway processing.")]
    private async ValueTask SendAuditEmbedAsync(
        Guid workspaceId,
        string auditChannelId,
        DiscordEmbed embed,
        CancellationToken cancellationToken)
    {
        if (!DiscordSnowflake.IsValid(auditChannelId))
        {
            return;
        }

        AsyncServiceScope? scope = this._scopeFactory?.CreateAsyncScope();
        try
        {
            IDiscordWorkspaceSessionProvider? provider = this._sessionProvider
                ?? scope?.ServiceProvider.GetService<IDiscordWorkspaceSessionProvider>();
            if (provider is null)
            {
                return;
            }

            DiscordWorkspaceSessionLease? lease = await provider.GetSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            if (lease is null)
            {
                return;
            }

            await using (lease.ConfigureAwait(false))
            {
                _ = await lease.RestClient
                    .SendMessageAsync(
                        auditChannelId.Trim(),
                        new DiscordCreateMessageRequest { Embeds = [embed] },
                        lease.WorkspaceRateLimitKey,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogAuditSendFailed(this._logger, workspaceId, auditChannelId, ex);
        }
        finally
        {
            if (scope.HasValue)
            {
                await scope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Formats a Discord user mention and identifier for audit embed fields.
    /// </summary>
    /// <param name="userId">The user snowflake ID.</param>
    /// <param name="username">Optional username.</param>
    /// <returns>Formatted display text.</returns>
    private static string FormatUserMention(string? userId, string? username) => !string.IsNullOrWhiteSpace(userId) && !string.IsNullOrWhiteSpace(username)
            ? $"<@{userId}> ({username} / `{userId}`)"
            : !string.IsNullOrWhiteSpace(userId) ? $"<@{userId}> (`{userId}`)" : !string.IsNullOrWhiteSpace(username) ? username : "Unknown";

    /// <summary>
    /// Truncates an audit field value to Discord's 1024-character embed field limit.
    /// </summary>
    /// <param name="value">The raw value.</param>
    /// <returns>A non-empty bounded string.</returns>
    private static string TruncateField(string value) => string.IsNullOrWhiteSpace(value) ? "(empty)" : value.Length <= 1024 ? value : string.Concat(value.AsSpan(0, 1021), "...");

    #endregion Private Methods

    #region Logging

    /// <summary>
    /// Logs a warning when posting an audit embed fails.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="channelId">The target audit channel ID.</param>
    /// <param name="exception">The exception raised.</param>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed delivering Discord audit log embed for workspace {WorkspaceId} to channel {ChannelId}.")]
    private static partial void LogAuditSendFailed(ILogger logger, Guid workspaceId, string channelId, Exception exception);

    #endregion Logging
}
