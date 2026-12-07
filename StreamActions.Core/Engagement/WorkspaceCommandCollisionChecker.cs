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
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Scripting;
using System.Text.Json;

namespace StreamActions.Core.Engagement;

/// <summary>
/// Represents an additional workspace-scoped command trigger registered by an engagement or feature module
/// for collision checking.
/// </summary>
/// <param name="EntityId">The owning entity identifier (used to exclude the item currently being edited).</param>
/// <param name="Trigger">The registered command trigger text.</param>
/// <param name="Source">The logical source label (for example, <c>Poll</c>).</param>
/// <param name="OwnerName">Optional human-readable title or identifier of the owning entity.</param>
public sealed record AdditionalCommandTriggerEntry(
    Guid EntityId,
    string Trigger,
    string Source = "Engagement",
    string? OwnerName = null);

/// <summary>
/// Supplies additional workspace-scoped command triggers (such as active poll vote commands)
/// to <see cref="IWorkspaceCommandCollisionChecker"/>.
/// </summary>
public interface IAdditionalCommandTriggerProvider
{
    /// <summary>
    /// Retrieves all command triggers currently owned by this provider within <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A read-only list of <see cref="AdditionalCommandTriggerEntry"/> items.</returns>
    ValueTask<IReadOnlyList<AdditionalCommandTriggerEntry>> GetTriggersAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Outcome of checking whether a candidate chat command trigger collides with an existing command in a workspace.
/// </summary>
/// <param name="HasCollision"><see langword="true"/> if the candidate trigger collides with an existing trigger or alias.</param>
/// <param name="NormalizedTrigger">The normalized candidate trigger (whitespace-trimmed, leading <c>!</c> stripped, lowercase).</param>
/// <param name="CollisionSource">The source category of the conflicting trigger (for example, <c>BuiltIn</c>, <c>CustomCommand</c>, <c>CustomCommandAlias</c>, <c>Script</c>, or provider source).</param>
/// <param name="ConflictingIdentifier">Optional identifier or name of the conflicting command, script, or entity.</param>
/// <param name="Message">Optional human-readable explanation of the collision.</param>
public sealed record CommandCollisionResult(
    bool HasCollision,
    string NormalizedTrigger,
    string? CollisionSource = null,
    string? ConflictingIdentifier = null,
    string? Message = null)
{
    /// <summary>
    /// Creates a non-colliding result for <paramref name="normalizedTrigger"/>.
    /// </summary>
    /// <param name="normalizedTrigger">The normalized candidate trigger.</param>
    /// <returns>A <see cref="CommandCollisionResult"/> with <see cref="HasCollision"/> set to <see langword="false"/>.</returns>
    public static CommandCollisionResult None(string normalizedTrigger) =>
        new(HasCollision: false, NormalizedTrigger: normalizedTrigger);

    /// <summary>
    /// Creates a collision result describing the conflicting source and identifier.
    /// </summary>
    /// <param name="normalizedTrigger">The normalized candidate trigger.</param>
    /// <param name="collisionSource">The source category of the conflicting trigger.</param>
    /// <param name="conflictingIdentifier">The conflicting command or entity identifier.</param>
    /// <param name="message">Optional custom explanation message.</param>
    /// <returns>A <see cref="CommandCollisionResult"/> with <see cref="HasCollision"/> set to <see langword="true"/>.</returns>
    public static CommandCollisionResult Collision(
        string normalizedTrigger,
        string collisionSource,
        string? conflictingIdentifier,
        string? message = null) =>
        new(
            HasCollision: true,
            NormalizedTrigger: normalizedTrigger,
            CollisionSource: collisionSource,
            ConflictingIdentifier: conflictingIdentifier,
            Message: message ?? $"Trigger '!{normalizedTrigger}' conflicts with {collisionSource} ({conflictingIdentifier}).");
}

/// <summary>
/// Validates candidate command triggers for uniqueness across built-in commands, custom commands,
/// ClearScript registered commands, and any registered <see cref="IAdditionalCommandTriggerProvider"/> instances.
/// </summary>
public interface IWorkspaceCommandCollisionChecker
{
    /// <summary>
    /// Checks whether <paramref name="candidateTrigger"/> collides with any existing command trigger or alias in <paramref name="workspaceId"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="candidateTrigger">The candidate command trigger (with or without leading <c>!</c>).</param>
    /// <param name="excludeEntityId">Optional entity identifier to exclude from collision checks (used when editing an existing entity).</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="CommandCollisionResult"/> describing any detected collision.</returns>
    ValueTask<CommandCollisionResult> CheckCollisionAsync(
        Guid workspaceId,
        string candidateTrigger,
        Guid? excludeEntityId = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Default implementation of <see cref="IWorkspaceCommandCollisionChecker"/> inspecting
/// <see cref="IBuiltInCommandRegistry"/>, <see cref="ICommandRepository"/>, <see cref="IWorkspaceScriptStore"/>,
/// and all registered <see cref="IAdditionalCommandTriggerProvider"/> instances.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="WorkspaceCommandCollisionChecker"/> class.
/// </para>
/// </remarks>
/// <param name="builtInRegistry">Optional built-in command registry.</param>
/// <param name="commandRepository">Optional custom command repository.</param>
/// <param name="scriptStore">Optional workspace script store.</param>
/// <param name="additionalProviders">Optional additional command trigger providers.</param>
[method: ActivatorUtilitiesConstructor]
public sealed class WorkspaceCommandCollisionChecker(
    IBuiltInCommandRegistry? builtInRegistry = null,
    ICommandRepository? commandRepository = null,
    IWorkspaceScriptStore? scriptStore = null,
    IEnumerable<IAdditionalCommandTriggerProvider>? additionalProviders = null) : IWorkspaceCommandCollisionChecker
{
    /// <summary>
    /// Root built-in bot command trigger reserved across all workspaces.
    /// </summary>
    private const string _rootBotTrigger = "bot";

    /// <summary>
    /// Optional deferred accessor used by DI to resolve <see cref="IBuiltInCommandRegistry"/> on first use
    /// without forming a constructor cycle through <see cref="IBuiltInCommandHandler"/> implementations.
    /// </summary>
    private readonly Func<IBuiltInCommandRegistry?>? _builtInRegistryAccessor;

    /// <summary>
    /// Optional built-in command registry, either supplied directly or cached from <see cref="_builtInRegistryAccessor"/>.
    /// </summary>
    private IBuiltInCommandRegistry? _builtInRegistry = builtInRegistry;

    /// <summary>
    /// Optional workspace custom command repository.
    /// </summary>
    private readonly ICommandRepository? _commandRepository = commandRepository;

    /// <summary>
    /// Optional workspace VFS ClearScript store.
    /// </summary>
    private readonly IWorkspaceScriptStore? _scriptStore = scriptStore;

    /// <summary>
    /// Additional registered command trigger providers.
    /// </summary>
    private readonly IReadOnlyList<IAdditionalCommandTriggerProvider> _additionalProviders = additionalProviders is null
            ? []
            : [.. additionalProviders.Where(static p => p is not null)];

    /// <summary>
    /// Initializes a new instance of the <see cref="WorkspaceCommandCollisionChecker"/> class with a deferred
    /// <see cref="IBuiltInCommandRegistry"/> accessor to prevent constructor cycles when built-in command handlers
    /// depend on services that validate command trigger collisions.
    /// </summary>
    /// <param name="builtInRegistryAccessor">Deferred accessor resolving the optional built-in command registry.</param>
    /// <param name="commandRepository">Optional custom command repository.</param>
    /// <param name="scriptStore">Optional workspace script store.</param>
    /// <param name="additionalProviders">Optional additional command trigger providers.</param>
    internal WorkspaceCommandCollisionChecker(
        Func<IBuiltInCommandRegistry?> builtInRegistryAccessor,
        ICommandRepository? commandRepository = null,
        IWorkspaceScriptStore? scriptStore = null,
        IEnumerable<IAdditionalCommandTriggerProvider>? additionalProviders = null)
        : this(builtInRegistry: null, commandRepository, scriptStore, additionalProviders)
    {
        ArgumentNullException.ThrowIfNull(builtInRegistryAccessor);
        this._builtInRegistryAccessor = builtInRegistryAccessor;
    }

    /// <inheritdoc/>
    public async ValueTask<CommandCollisionResult> CheckCollisionAsync(
        Guid workspaceId,
        string candidateTrigger,
        Guid? excludeEntityId = null,
        CancellationToken cancellationToken = default)
    {
        string normalized = BuiltInCommandRegistry.NormalizeTrigger(candidateTrigger);
        if (string.IsNullOrEmpty(normalized))
        {
            return CommandCollisionResult.None(string.Empty);
        }

        CommandCollisionResult? builtInCollision = this.CheckBuiltInCollision(normalized);
        if (builtInCollision is not null)
        {
            return builtInCollision;
        }

        if (this._commandRepository is not null)
        {
            IReadOnlyList<CustomCommand> commands = await this._commandRepository
                .GetCommandsAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);

            foreach (CustomCommand command in commands)
            {
                if (excludeEntityId.HasValue && command.Id == excludeEntityId.Value)
                {
                    continue;
                }

                string normalizedPrimary = BuiltInCommandRegistry.NormalizeTrigger(command.Trigger);
                if (string.Equals(normalizedPrimary, normalized, StringComparison.OrdinalIgnoreCase))
                {
                    return CommandCollisionResult.Collision(
                        normalized,
                        "CustomCommand",
                        command.Trigger);
                }

                foreach (string alias in ParseAliases(command.AliasesJson))
                {
                    if (string.Equals(BuiltInCommandRegistry.NormalizeTrigger(alias), normalized, StringComparison.OrdinalIgnoreCase))
                    {
                        return CommandCollisionResult.Collision(
                            normalized,
                            "CustomCommandAlias",
                            alias);
                    }
                }
            }
        }

        if (this._scriptStore is not null)
        {
            IReadOnlyList<WorkspaceScript> scripts = await this._scriptStore
                .GetScriptsAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);

            foreach (WorkspaceScript script in scripts)
            {
                if (excludeEntityId.HasValue && script.Id == excludeEntityId.Value)
                {
                    continue;
                }

                foreach (ScriptCommandRegistration registration in script.RegisteredCommands)
                {
                    if (string.Equals(BuiltInCommandRegistry.NormalizeTrigger(registration.Trigger), normalized, StringComparison.OrdinalIgnoreCase))
                    {
                        return CommandCollisionResult.Collision(
                            normalized,
                            "Script",
                            script.Path);
                    }
                }
            }
        }

        foreach (IAdditionalCommandTriggerProvider provider in this._additionalProviders)
        {
            IReadOnlyList<AdditionalCommandTriggerEntry> entries = await provider
                .GetTriggersAsync(workspaceId, cancellationToken)
                .ConfigureAwait(false);

            foreach (AdditionalCommandTriggerEntry entry in entries)
            {
                if (excludeEntityId.HasValue && entry.EntityId == excludeEntityId.Value)
                {
                    continue;
                }

                if (string.Equals(BuiltInCommandRegistry.NormalizeTrigger(entry.Trigger), normalized, StringComparison.OrdinalIgnoreCase))
                {
                    string source = string.IsNullOrWhiteSpace(entry.Source) ? "AdditionalProvider" : entry.Source.Trim();
                    string identifier = string.IsNullOrWhiteSpace(entry.OwnerName) ? entry.Trigger : entry.OwnerName.Trim();
                    return CommandCollisionResult.Collision(normalized, source, identifier);
                }
            }
        }

        return CommandCollisionResult.None(normalized);
    }

    /// <summary>
    /// Checks <paramref name="normalizedTrigger"/> against the reserved <c>bot</c> trigger and all
    /// sub-command, optional top-level, and candidate top-level triggers in <see cref="_builtInRegistry"/>.
    /// </summary>
    /// <param name="normalizedTrigger">The normalized candidate trigger.</param>
    /// <returns>A collision result if matched; otherwise, <see langword="null"/>.</returns>
    private CommandCollisionResult? CheckBuiltInCollision(string normalizedTrigger)
    {
        if (string.Equals(normalizedTrigger, _rootBotTrigger, StringComparison.OrdinalIgnoreCase))
        {
            return CommandCollisionResult.Collision(normalizedTrigger, "BuiltIn", _rootBotTrigger);
        }

        IBuiltInCommandRegistry? builtInRegistry = this.ResolveBuiltInRegistry();
        if (builtInRegistry is null)
        {
            return null;
        }

        foreach (BuiltInCommandRegistration registration in builtInRegistry.GetAll())
        {
            if (string.Equals(BuiltInCommandRegistry.NormalizeTrigger(registration.DefaultSubCommandTrigger), normalizedTrigger, StringComparison.OrdinalIgnoreCase)
                || ContainsNormalizedTrigger(registration.SubCommandTriggers, normalizedTrigger)
                || ContainsNormalizedTrigger(registration.OptionalTopLevelTriggers, normalizedTrigger)
                || ContainsNormalizedTrigger(registration.AllTopLevelCandidateTriggers, normalizedTrigger))
            {
                return CommandCollisionResult.Collision(normalizedTrigger, "BuiltIn", registration.CommandId);
            }
        }

        return null;
    }

    /// <summary>
    /// Returns the configured <see cref="IBuiltInCommandRegistry"/>, resolving it lazily via
    /// <see cref="_builtInRegistryAccessor"/> on first access when constructed through DI.
    /// </summary>
    /// <returns>The resolved <see cref="IBuiltInCommandRegistry"/>, or <see langword="null"/> if none is registered.</returns>
    private IBuiltInCommandRegistry? ResolveBuiltInRegistry()
    {
        IBuiltInCommandRegistry? registry = Volatile.Read(ref this._builtInRegistry);
        if (registry is not null || this._builtInRegistryAccessor is null)
        {
            return registry;
        }

        IBuiltInCommandRegistry? resolved = this._builtInRegistryAccessor();
        if (resolved is not null)
        {
            _ = Interlocked.CompareExchange(ref this._builtInRegistry, resolved, null);
        }

        return Volatile.Read(ref this._builtInRegistry);
    }

    /// <summary>
    /// Determines whether any trigger in <paramref name="triggers"/> matches <paramref name="normalizedTrigger"/> after normalization.
    /// </summary>
    /// <param name="triggers">The trigger collection to inspect.</param>
    /// <param name="normalizedTrigger">The normalized target trigger.</param>
    /// <returns><see langword="true"/> if a match is found; otherwise, <see langword="false"/>.</returns>
    private static bool ContainsNormalizedTrigger(IReadOnlyList<string>? triggers, string normalizedTrigger)
    {
        if (triggers is null)
        {
            return false;
        }

        foreach (string trigger in triggers)
        {
            if (string.Equals(BuiltInCommandRegistry.NormalizeTrigger(trigger), normalizedTrigger, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Parses a serialized JSON alias array safely, returning an empty array if blank or malformed.
    /// </summary>
    /// <param name="aliasesJson">The serialized aliases JSON string.</param>
    /// <returns>The parsed alias strings.</returns>
    private static string[] ParseAliases(string? aliasesJson) =>
        string.IsNullOrWhiteSpace(aliasesJson)
            ? []
            : TryDeserializeAliases(aliasesJson);

    /// <summary>
    /// Deserializes a JSON string array of aliases, returning an empty array on malformed JSON.
    /// </summary>
    /// <param name="aliasesJson">The non-blank serialized aliases JSON string.</param>
    /// <returns>The deserialized alias strings.</returns>
    private static string[] TryDeserializeAliases(string aliasesJson)
    {
        try
        {
            return JsonSerializer.Deserialize<string[]>(aliasesJson) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
