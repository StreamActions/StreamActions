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

using Microsoft.Extensions.DependencyInjection;
using StreamActions.Abstractions.Platforms;
using StreamActions.Abstractions.Storage;
using StreamActions.Discord.Interactions;
using StreamActions.Discord.UI.Abstractions;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StreamActions.Discord.UI.Services;

/// <summary>
/// Synchronizes standalone typed Discord slash command definitions and custom commands exposed via
/// <see cref="IPlatformEngagementBridge"/> to guild Application Commands using <c>BulkOverwriteGuildCommandsAsync</c>.
/// </summary>
public sealed partial class DiscordSlashCommandSyncService : IDiscordSlashCommandSyncService
{
    #region Private Constants

    /// <summary>
    /// Key-value table storing Discord settings.
    /// </summary>
    private const string _settingsTable = "discord_settings";

    /// <summary>
    /// Key-value section storing slash command definitions.
    /// </summary>
    private const string _commandsSection = "slash_commands";

    /// <summary>
    /// Key-value variable storing serialized standalone slash command definitions.
    /// </summary>
    private const string _definitionsVariable = "definitions";

    /// <summary>
    /// Cached JSON serializer options.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    #endregion Private Constants

    #region Private Fields

    /// <summary>
    /// Workspace key-value store persisting standalone slash command definitions.
    /// </summary>
    private readonly IWorkspaceKeyValueStore _kvStore;

    /// <summary>
    /// Optional root service provider used to resolve <see cref="IPlatformEngagementBridge"/> lazily,
    /// breaking singleton DI cycles through <see cref="IChatPlatform"/>.
    /// </summary>
    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    /// Optional platform engagement bridge exposing custom commands marked for Discord slash commands.
    /// </summary>
    private readonly IPlatformEngagementBridge? _engagementBridge;

    /// <summary>
    /// Optional service scope factory for resolving <see cref="IDiscordWorkspaceSessionProvider"/>.
    /// </summary>
    private readonly IServiceScopeFactory? _scopeFactory;

    /// <summary>
    /// Optional direct session provider override for unit testing.
    /// </summary>
    private readonly IDiscordWorkspaceSessionProvider? _sessionProvider;

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordSlashCommandSyncService"/> class for dependency injection.
    /// </summary>
    /// <param name="serviceProvider">The root service provider used for lazy resolution of <see cref="IPlatformEngagementBridge"/>.</param>
    /// <param name="kvStore">The workspace key-value store.</param>
    /// <param name="scopeFactory">The DI scope factory used to resolve workspace sessions.</param>
    [ActivatorUtilitiesConstructor]
    public DiscordSlashCommandSyncService(
        IServiceProvider serviceProvider,
        IWorkspaceKeyValueStore kvStore,
        IServiceScopeFactory scopeFactory)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        ArgumentNullException.ThrowIfNull(kvStore);
        ArgumentNullException.ThrowIfNull(scopeFactory);

        this._serviceProvider = serviceProvider;
        this._kvStore = kvStore;
        this._scopeFactory = scopeFactory;
    }

    #endregion Public Constructors

    #region Internal Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordSlashCommandSyncService"/> class with explicit test doubles.
    /// </summary>
    /// <param name="kvStore">The workspace key-value store.</param>
    /// <param name="sessionProvider">The Discord workspace session provider.</param>
    /// <param name="engagementBridge">Optional engagement bridge providing exposed custom commands.</param>
    internal DiscordSlashCommandSyncService(
        IWorkspaceKeyValueStore kvStore,
        IDiscordWorkspaceSessionProvider sessionProvider,
        IPlatformEngagementBridge? engagementBridge = null)
    {
        ArgumentNullException.ThrowIfNull(kvStore);
        ArgumentNullException.ThrowIfNull(sessionProvider);

        this._kvStore = kvStore;
        this._sessionProvider = sessionProvider;
        this._engagementBridge = engagementBridge;
    }

    #endregion Internal Constructors

    #region Public Methods

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<DiscordSlashCommandDefinition>> GetStandaloneCommandsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        string? json = await this._kvStore
            .GetStringAsync(workspaceId, _settingsTable, _commandsSection, _definitionsVariable, ct: cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        List<DiscordSlashCommandDefinition>? parsed = JsonSerializer.Deserialize<List<DiscordSlashCommandDefinition>>(json, _jsonOptions);
        return parsed ?? [];
    }

    /// <inheritdoc/>
    public ValueTask SaveStandaloneCommandsAsync(
        Guid workspaceId,
        IReadOnlyList<DiscordSlashCommandDefinition> commands,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(commands);

        string json = JsonSerializer.Serialize(commands, _jsonOptions);
        return this._kvStore.SetAsync(workspaceId, _settingsTable, _commandsSection, _definitionsVariable, json, cancellationToken);
    }

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<DiscordApplicationCommand>> SyncGuildCommandsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        if (workspaceId == Guid.Empty)
        {
            return [];
        }

        IReadOnlyList<DiscordSlashCommandDefinition> standaloneCommands = await this
            .GetStandaloneCommandsAsync(workspaceId, cancellationToken)
            .ConfigureAwait(false);

        IPlatformEngagementBridge? engagementBridge = this._engagementBridge
            ?? this._serviceProvider?.GetService<IPlatformEngagementBridge>();
        IReadOnlyList<PlatformSlashCommandDescriptor> bridgeCommands = engagementBridge is not null
            ? await engagementBridge.GetDiscordSlashCommandsAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            : [];

        Dictionary<string, DiscordCreateApplicationCommandRequest> merged = new(StringComparer.Ordinal);

        foreach (PlatformSlashCommandDescriptor custom in bridgeCommands)
        {
            if (!custom.IsEnabled)
            {
                continue;
            }

            if (custom.AllowedPlatforms is { Count: > 0 }
                && !custom.AllowedPlatforms.Any(static p => string.Equals(p, "discord", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            string normalizedName = NormalizeSlashCommandName(custom.Trigger);
            if (string.IsNullOrWhiteSpace(normalizedName))
            {
                continue;
            }

            merged[normalizedName] = new DiscordCreateApplicationCommandRequest
            {
                Name = normalizedName,
                Description = $"Run workspace command !{custom.Trigger.TrimStart('!')}",
                Type = DiscordApplicationCommand.DiscordApplicationCommandTypes.ChatInput,
                Options =
                [
                    new DiscordApplicationCommandOption
                    {
                        Name = "args",
                        Description = "Optional command arguments",
                        Type = DiscordApplicationCommandOption.DiscordApplicationCommandOptionTypes.String,
                        Required = false,
                    },
                ],
            };
        }

        foreach (DiscordSlashCommandDefinition definition in standaloneCommands)
        {
            if (!definition.IsEnabled)
            {
                continue;
            }

            string normalizedName = NormalizeSlashCommandName(definition.Name);
            if (string.IsNullOrWhiteSpace(normalizedName))
            {
                continue;
            }

            merged[normalizedName] = new DiscordCreateApplicationCommandRequest
            {
                Name = normalizedName,
                Description = string.IsNullOrWhiteSpace(definition.Description)
                    ? $"Execute /{normalizedName}"
                    : Truncate(definition.Description.Trim(), 100),
                Type = DiscordApplicationCommand.DiscordApplicationCommandTypes.ChatInput,
                DefaultMemberPermissions = definition.DefaultMemberPermissions,
                Options = definition.Options is { Count: > 0 }
                    ? [.. definition.Options.Select(MapOption)]
                    : null,
            };
        }

        AsyncServiceScope? scope = this._scopeFactory?.CreateAsyncScope();
        try
        {
            IDiscordWorkspaceSessionProvider? provider = this._sessionProvider
                ?? scope?.ServiceProvider.GetService<IDiscordWorkspaceSessionProvider>();
            if (provider is null)
            {
                return [];
            }

            DiscordWorkspaceSessionLease? lease = await provider.GetSessionAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            if (lease is null || string.IsNullOrWhiteSpace(lease.ApplicationId) || string.IsNullOrWhiteSpace(lease.GuildId))
            {
                if (lease is not null)
                {
                    await lease.DisposeAsync().ConfigureAwait(false);
                }

                return [];
            }

            await using (lease.ConfigureAwait(false))
            {
                List<DiscordCreateApplicationCommandRequest> payload = [.. merged.Values.Take(100)];
                return await lease.InteractionsClient
                    .BulkOverwriteGuildCommandsAsync(
                        lease.ApplicationId,
                        lease.GuildId,
                        payload,
                        lease.WorkspaceRateLimitKey,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            if (scope.HasValue)
            {
                await scope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    #endregion Public Methods

    #region Internal Helpers

    /// <summary>
    /// Normalizes a command trigger or name to a valid lowercase Discord slash-command identifier (1 to 32 chars).
    /// </summary>
    /// <param name="rawName">The raw command trigger or name.</param>
    /// <returns>The normalized lowercase command name, or empty string if invalid.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Discord requires slash command names to be lowercase.")]
    internal static string NormalizeSlashCommandName(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return string.Empty;
        }

        string trimmed = rawName.Trim().TrimStart('!', '/').ToLower(CultureInfo.InvariantCulture);
        string sanitized = InvalidCommandCharsRegex().Replace(trimmed, "-").Trim('-');
        return sanitized.Length == 0 ? string.Empty : sanitized.Length <= 32 ? sanitized : sanitized[..32];
    }

    #endregion Internal Helpers

    #region Private Methods

    /// <summary>
    /// Matches any characters disallowed in Discord slash command or option names.
    /// </summary>
    /// <returns>The compiled <see cref="Regex"/>.</returns>
    [GeneratedRegex(@"[^a-z0-9_-]+", RegexOptions.CultureInvariant)]
    private static partial Regex InvalidCommandCharsRegex();

    /// <summary>
    /// Recursively converts a <see cref="DiscordSlashCommandOptionDefinition"/> to a <see cref="DiscordApplicationCommandOption"/>.
    /// </summary>
    /// <param name="option">The option definition.</param>
    /// <returns>The Discord API option schema.</returns>
    private static DiscordApplicationCommandOption MapOption(DiscordSlashCommandOptionDefinition option)
    {
        string normalizedName = NormalizeSlashCommandName(option.Name);
        if (string.IsNullOrWhiteSpace(normalizedName))
        {
            normalizedName = "option";
        }

        bool isContainer = option.OptionType is DiscordApplicationCommandOption.DiscordApplicationCommandOptionTypes.SubCommand
            or DiscordApplicationCommandOption.DiscordApplicationCommandOptionTypes.SubCommandGroup;

        return new DiscordApplicationCommandOption
        {
            Name = normalizedName,
            Description = string.IsNullOrWhiteSpace(option.Description) ? normalizedName : Truncate(option.Description.Trim(), 100),
            Type = option.OptionType,
            Required = isContainer ? null : option.IsRequired,
            Autocomplete = !isContainer && option.EnableAutocomplete ? true : null,
            Choices = !isContainer && option.Choices is { Count: > 0 } ? option.Choices : null,
            Options = option.NestedOptions is { Count: > 0 }
                ? [.. option.NestedOptions.Select(MapOption)]
                : null,
        };
    }

    /// <summary>
    /// Truncates <paramref name="value"/> to <paramref name="maxLength"/> characters.
    /// </summary>
    /// <param name="value">The string to truncate.</param>
    /// <param name="maxLength">Maximum length.</param>
    /// <returns>The truncated string.</returns>
    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    #endregion Private Methods
}
