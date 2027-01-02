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

using StreamActions.Core.Actions;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Http;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Permissions;
using StreamActions.Core.Quotes;
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace StreamActions.Core.Migration;

/// <summary>
/// Dispatches bot migration previews across registered <see cref="IBotMigrationImporter"/> implementations
/// and commits approved <see cref="BotMigrationPlan"/> items into StreamActions workspace stores.
/// </summary>
public sealed class BotMigrationService : IBotMigrationService
{
    /// <summary>
    /// Registered importers indexed by <see cref="LegacyBotSource"/>.
    /// </summary>
    private readonly FrozenDictionary<LegacyBotSource, IBotMigrationImporter> _importers;

    /// <summary>Optional custom command repository.</summary>
    private readonly ICommandRepository? _commandRepository;

    /// <summary>Optional permission store.</summary>
    private readonly IPermissionStore? _permissionStore;

    /// <summary>Optional timer repository.</summary>
    private readonly ITimerRepository? _timerRepository;

    /// <summary>Optional counter store.</summary>
    private readonly ICounterStore? _counterStore;

    /// <summary>Optional quote store.</summary>
    private readonly IQuoteStore? _quoteStore;

    /// <summary>Optional workspace secret vault.</summary>
    private readonly ISecretVault? _secretVault;

    /// <summary>Optional viewer loyalty profile store.</summary>
    private readonly IViewerProfileStore? _viewerProfileStore;

    /// <summary>Optional loyalty settings store.</summary>
    private readonly ILoyaltySettingsStore? _loyaltySettingsStore;

    /// <summary>Optional workspace key-value store.</summary>
    private readonly IWorkspaceKeyValueStore? _keyValueStore;

    /// <summary>Optional Action Block store.</summary>
    private readonly IActionBlockStore? _actionBlockStore;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotMigrationService"/> class.
    /// </summary>
    /// <param name="importers">Registered bot migration importers.</param>
    /// <param name="commandRepository">Optional custom command repository.</param>
    /// <param name="permissionStore">Optional permission store.</param>
    /// <param name="timerRepository">Optional timer repository.</param>
    /// <param name="counterStore">Optional counter store.</param>
    /// <param name="quoteStore">Optional quote store.</param>
    /// <param name="secretVault">Optional secret vault.</param>
    /// <param name="viewerProfileStore">Optional viewer profile store.</param>
    /// <param name="loyaltySettingsStore">Optional loyalty settings store.</param>
    /// <param name="keyValueStore">Optional workspace key-value store.</param>
    /// <param name="actionBlockStore">Optional Action Block store.</param>
    public BotMigrationService(
        IEnumerable<IBotMigrationImporter> importers,
        ICommandRepository? commandRepository = null,
        IPermissionStore? permissionStore = null,
        ITimerRepository? timerRepository = null,
        ICounterStore? counterStore = null,
        IQuoteStore? quoteStore = null,
        ISecretVault? secretVault = null,
        IViewerProfileStore? viewerProfileStore = null,
        ILoyaltySettingsStore? loyaltySettingsStore = null,
        IWorkspaceKeyValueStore? keyValueStore = null,
        IActionBlockStore? actionBlockStore = null)
    {
        ArgumentNullException.ThrowIfNull(importers);

        Dictionary<LegacyBotSource, IBotMigrationImporter> map = [];
        foreach (IBotMigrationImporter importer in importers)
        {
            map[importer.Source] = importer;
        }

        this._importers = map.ToFrozenDictionary();
        this._commandRepository = commandRepository;
        this._permissionStore = permissionStore;
        this._timerRepository = timerRepository;
        this._counterStore = counterStore;
        this._quoteStore = quoteStore;
        this._secretVault = secretVault;
        this._viewerProfileStore = viewerProfileStore;
        this._loyaltySettingsStore = loyaltySettingsStore;
        this._keyValueStore = keyValueStore;
        this._actionBlockStore = actionBlockStore;
    }

    /// <inheritdoc/>
    public ValueTask<BotMigrationPlan> PreviewAsync(
        BotMigrationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return !this._importers.TryGetValue(request.Source, out IBotMigrationImporter? importer)
            ? throw new NotSupportedException($"No migration importer is registered for source '{request.Source}'.")
            : importer.PreviewAsync(request, cancellationToken);
    }

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Secret names, platform identifiers, and viewer logins are canonically lowercase.")]
    [SuppressMessage("Maintainability", "CA1505:Avoid unmaintainable code", Justification = "Linear multi-category commit orchestrator across nine independent persistence stores.")]
    public async ValueTask<BotMigrationCommitResult> CommitAsync(
        Guid workspaceId,
        BotMigrationPlan plan,
        BotMigrationCommitOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(options);

        List<BotMigrationDiagnostic> diagnostics = [];
        IReadOnlySet<string> excluded = options.ExcludedItemKeys ?? FrozenSet<string>.Empty;
        bool overwrite = options.ConflictResolution == BotMigrationConflictResolution.OverwriteExisting;

        int commandsImported = 0;
        int commandsSkipped = 0;
        int timersImported = 0;
        int timersSkipped = 0;
        int countersImported = 0;
        int countersSkipped = 0;
        int quotesImported = 0;
        int quotesSkipped = 0;
        int secretsImported = 0;
        int secretsSkipped = 0;
        int viewersImported = 0;
        int viewersSkipped = 0;
        int ranksImported = 0;
        int ranksSkipped = 0;
        int keyValuesImported = 0;
        int keyValuesSkipped = 0;
        int actionBlocksImported = 0;
        int actionBlocksSkipped = 0;

        Dictionary<string, Guid>? groupIdsByDesignation = null;
        if ((options.ImportCommands && plan.Commands.Count > 0) || (options.ImportActionBlocks && plan.ActionBlocks.Count > 0))
        {
            if (this._permissionStore is not null)
            {
                await this._permissionStore.SeedBuiltInWorkspaceGroupsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
                IReadOnlyList<PermissionGroup> groups = await this._permissionStore.GetGroupsAsync(workspaceId, cancellationToken).ConfigureAwait(false);
                groupIdsByDesignation = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
                foreach (PermissionGroup grp in groups)
                {
                    if (!string.IsNullOrWhiteSpace(grp.MappedPlatformDesignation))
                    {
                        groupIdsByDesignation[grp.MappedPlatformDesignation] = grp.Id;
                    }
                }
            }
        }

        if (options.ImportCommands && plan.Commands.Count > 0)
        {
            if (this._commandRepository is null)
            {
                commandsSkipped += plan.Commands.Count;
                diagnostics.Add(new BotMigrationDiagnostic(
                    MigrationDiagnosticSeverity.Warning,
                    BotMigrationDiagnosticCode.StoreUnavailable,
                    "ICommandRepository is not registered; skipped command imports."));
            }
            else
            {
                foreach (ImportedCommandPlan cmd in plan.Commands)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (excluded.Contains(cmd.ItemKey))
                    {
                        commandsSkipped++;
                        continue;
                    }

                    string trigger = BuiltInCommandRegistry.NormalizeTrigger(cmd.Trigger);
                    if (string.IsNullOrWhiteSpace(trigger))
                    {
                        commandsSkipped++;
                        continue;
                    }

                    bool requestedPromotion = cmd.PromoteToActionBlock
                        && options.PromotePrivilegedCommandsToActionBlocks;
                    if (options.CommandPromotionOverrides is not null
                        && options.CommandPromotionOverrides.TryGetValue(cmd.ItemKey, out bool promotionOverride))
                    {
                        requestedPromotion = promotionOverride;
                    }

                    bool promote = requestedPromotion && this._actionBlockStore is not null
                        && (cmd.PromotedActionBlocks is { Count: > 0 }
                            || (options.CommandPromotionOverrides is not null && options.CommandPromotionOverrides.TryGetValue(cmd.ItemKey, out bool explicitPromote) && explicitPromote));

                    CustomCommand? existing = await this._commandRepository.GetByTriggerAsync(workspaceId, trigger, cancellationToken).ConfigureAwait(false);

                    if (promote)
                    {
                        IReadOnlyList<ActionBlock> promotedBlocks = cmd.PromotedActionBlocks is { Count: > 0 }
                            ? cmd.PromotedActionBlocks
                            : [new SendMessageActionBlock(cmd.ResponseTemplate)];
                        string taskName = $"Command: !{trigger}";
                        string profileName = $"On !{trigger}";
                        WorkspaceActionBlockProfile? existingProfile = await this._actionBlockStore!.GetProfileByNameAsync(workspaceId, profileName, cancellationToken).ConfigureAwait(false);
                        if (existingProfile is not null && !overwrite)
                        {
                            commandsSkipped++;
                            actionBlocksSkipped++;
                            diagnostics.Add(new BotMigrationDiagnostic(
                                MigrationDiagnosticSeverity.Info,
                                BotMigrationDiagnosticCode.ConflictSkipped,
                                $"Skipped promoted Action Block for '!{trigger}' because profile '{profileName}' already exists.",
                                SourceKey: cmd.ItemKey));
                            continue;
                        }

                        WorkspaceActionBlockTask? existingTask = await this._actionBlockStore.GetTaskByNameAsync(workspaceId, taskName, cancellationToken).ConfigureAwait(false);
                        WorkspaceActionBlockTask task = new()
                        {
                            Id = existingTask?.Id ?? Guid.CreateVersion7(),
                            WorkspaceId = workspaceId,
                            Name = taskName,
                            IsEnabled = cmd.IsEnabled,
                            Blocks = [.. promotedBlocks],
                        };
                        WorkspaceActionBlockTask savedTask = await this._actionBlockStore.UpsertTaskAsync(task, cancellationToken).ConfigureAwait(false);

                        WorkspaceActionBlockProfile profile = new()
                        {
                            Id = existingProfile?.Id ?? Guid.CreateVersion7(),
                            WorkspaceId = workspaceId,
                            Name = profileName,
                            IsEnabled = cmd.IsEnabled,
                            Trigger = new ProfileTriggerDefinition
                            {
                                TriggerId = BuiltInTriggerIds.ChatCommand,
                                CommandTrigger = trigger,
                            },
                            AttachedTaskId = savedTask.Id,
                        };
                        _ = await this._actionBlockStore.UpsertProfileAsync(profile, cancellationToken).ConfigureAwait(false);

                        if (existing is not null && overwrite && existing.IsEnabled)
                        {
                            existing.IsEnabled = false;
                            await this._commandRepository.UpsertAsync(existing, cancellationToken).ConfigureAwait(false);
                        }

                        if (this._permissionStore is not null && groupIdsByDesignation is not null)
                        {
                            PlatformUserDesignations designations = cmd.BroadcasterOnly
                                ? PlatformUserDesignations.Broadcaster
                                : cmd.RequiredDesignations;
                            await ApplyCommandPermissionGrantsAsync(
                                this._permissionStore,
                                groupIdsByDesignation,
                                trigger,
                                designations,
                                cmd.RequiredActionPermissionKey,
                                cmd.BroadcasterOnly,
                                cancellationToken).ConfigureAwait(false);
                        }

                        actionBlocksImported++;
                        commandsImported++;
                        continue;
                    }

                    if (existing is not null && !overwrite)
                    {
                        commandsSkipped++;
                        diagnostics.Add(new BotMigrationDiagnostic(
                            MigrationDiagnosticSeverity.Info,
                            BotMigrationDiagnosticCode.ConflictSkipped,
                            $"Skipped command '!{trigger}' because it already exists.",
                            SourceKey: cmd.ItemKey));
                        continue;
                    }

                    if (existing is not null)
                    {
                        diagnostics.Add(new BotMigrationDiagnostic(
                            MigrationDiagnosticSeverity.Info,
                            BotMigrationDiagnosticCode.ConflictOverwritten,
                            $"Overwrote existing command '!{trigger}'.",
                            SourceKey: cmd.ItemKey));
                    }

                    CommandMetadata metadata = BuildCommandMetadata(cmd);
                    CustomCommand entity = new()
                    {
                        Id = existing?.Id ?? Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        Trigger = trigger,
                        AliasesJson = JsonSerializer.Serialize(cmd.Aliases),
                        GlobalCooldownSeconds = Math.Max(0, cmd.GlobalCooldownSeconds),
                        UserCooldownSeconds = Math.Max(0, cmd.UserCooldownSeconds),
                        CostPoints = Math.Max(0L, cmd.CostPoints),
                        RewardPoints = Math.Max(0L, cmd.RewardPoints),
                        BoundCounterName = cmd.BoundCounterName,
                        BoundCounterScopeMode = cmd.BoundCounterScopeMode,
                        CounterUsageBehavior = cmd.CounterUsageBehavior,
                        DeliveryMode = cmd.DeliveryMode,
                        StreamStatusRequirement = cmd.StreamStatusRequirement,
                        RoutineJson = CommandRoutine.FromPlainText(cmd.ResponseTemplate).ToJson(),
                        IsEnabled = cmd.IsEnabled,
                        Metadata = metadata,
                    };

                    await this._commandRepository.UpsertAsync(entity, cancellationToken).ConfigureAwait(false);

                    if (this._permissionStore is not null && groupIdsByDesignation is not null)
                    {
                        await ApplyCommandPermissionGrantsAsync(
                            this._permissionStore,
                            groupIdsByDesignation,
                            trigger,
                            cmd.BroadcasterOnly ? PlatformUserDesignations.Broadcaster : cmd.RequiredDesignations,
                            requiredActionPermissionKey: null,
                            cmd.BroadcasterOnly,
                            cancellationToken).ConfigureAwait(false);
                    }

                    commandsImported++;
                }
            }
        }

        if (options.ImportActionBlocks && plan.ActionBlocks.Count > 0)
        {
            if (this._actionBlockStore is null)
            {
                actionBlocksSkipped += plan.ActionBlocks.Count;
                diagnostics.Add(new BotMigrationDiagnostic(
                    MigrationDiagnosticSeverity.Warning,
                    BotMigrationDiagnosticCode.StoreUnavailable,
                    "IActionBlockStore is not registered; skipped Action Block imports."));
            }
            else
            {
                foreach (ImportedActionBlockPlan ab in plan.ActionBlocks)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (excluded.Contains(ab.ItemKey))
                    {
                        actionBlocksSkipped++;
                        continue;
                    }

                    WorkspaceActionBlockProfile? existingProfile = await this._actionBlockStore.GetProfileByNameAsync(workspaceId, ab.ProfileName, cancellationToken).ConfigureAwait(false);
                    if (existingProfile is not null && !overwrite)
                    {
                        actionBlocksSkipped++;
                        diagnostics.Add(new BotMigrationDiagnostic(
                            MigrationDiagnosticSeverity.Info,
                            BotMigrationDiagnosticCode.ConflictSkipped,
                            $"Skipped Action Block profile '{ab.ProfileName}' because it already exists.",
                            SourceKey: ab.ItemKey));
                        continue;
                    }

                    WorkspaceActionBlockTask? existingTask = await this._actionBlockStore.GetTaskByNameAsync(workspaceId, ab.TaskName, cancellationToken).ConfigureAwait(false);
                    WorkspaceActionBlockTask task = new()
                    {
                        Id = existingTask?.Id ?? Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        Name = ab.TaskName,
                        IsEnabled = ab.IsEnabled,
                        Blocks = [.. ab.Blocks],
                    };
                    WorkspaceActionBlockTask savedTask = await this._actionBlockStore.UpsertTaskAsync(task, cancellationToken).ConfigureAwait(false);

                    WorkspaceActionBlockProfile profile = new()
                    {
                        Id = existingProfile?.Id ?? Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        Name = ab.ProfileName,
                        IsEnabled = ab.IsEnabled,
                        Trigger = ab.Trigger,
                        Predicates = ab.Predicates,
                        AttachedTaskId = savedTask.Id,
                    };
                    _ = await this._actionBlockStore.UpsertProfileAsync(profile, cancellationToken).ConfigureAwait(false);

                    if (!string.IsNullOrWhiteSpace(ab.RequiredPermissionKey)
                        && this._permissionStore is not null
                        && groupIdsByDesignation is not null)
                    {
                        await ApplyActionPermissionGrantsAsync(
                            this._permissionStore,
                            groupIdsByDesignation,
                            ab.RequiredPermissionKey,
                            ab.BroadcasterOnly,
                            cancellationToken).ConfigureAwait(false);
                    }

                    actionBlocksImported++;
                }
            }
        }

        if (options.ImportTimers && plan.Timers.Count > 0)
        {
            if (this._timerRepository is null)
            {
                timersSkipped += plan.Timers.Count;
                diagnostics.Add(new BotMigrationDiagnostic(
                    MigrationDiagnosticSeverity.Warning,
                    BotMigrationDiagnosticCode.StoreUnavailable,
                    "ITimerRepository is not registered; skipped timer imports."));
            }
            else
            {
                IReadOnlyList<WorkspaceTimer> existingTimers = await this._timerRepository.GetTimersAsync(workspaceId, cancellationToken).ConfigureAwait(false);
                foreach (ImportedTimerPlan timer in plan.Timers)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (excluded.Contains(timer.ItemKey))
                    {
                        timersSkipped++;
                        continue;
                    }

                    string routineJson = CommandRoutine.FromPlainText(timer.MessageTemplate).ToJson();
                    WorkspaceTimer? existing = existingTimers.FirstOrDefault(t =>
                        (!string.IsNullOrWhiteSpace(timer.CommandTrigger)
                            && string.Equals(t.CommandTrigger, timer.CommandTrigger, StringComparison.OrdinalIgnoreCase))
                        || (string.Equals(t.PoolName, timer.PoolName, StringComparison.OrdinalIgnoreCase)
                            && string.Equals(t.RoutineJson, routineJson, StringComparison.Ordinal)));

                    if (existing is not null && !overwrite)
                    {
                        timersSkipped++;
                        diagnostics.Add(new BotMigrationDiagnostic(
                            MigrationDiagnosticSeverity.Info,
                            BotMigrationDiagnosticCode.ConflictSkipped,
                            $"Skipped timer in pool '{timer.PoolName}' because a matching timer already exists.",
                            SourceKey: timer.ItemKey));
                        continue;
                    }

                    WorkspaceTimer entity = new()
                    {
                        Id = existing?.Id ?? Guid.CreateVersion7(),
                        WorkspaceId = workspaceId,
                        PoolName = timer.PoolName,
                        SelectionMode = timer.SelectionMode,
                        IntervalSeconds = Math.Max(10, timer.IntervalSeconds),
                        MinChatLinesThreshold = Math.Max(0, timer.MinChatLinesThreshold),
                        StreamStatusRequirement = timer.StreamStatusRequirement,
                        GameRestriction = timer.GameRestriction,
                        RoutineJson = routineJson,
                        IsEnabled = timer.IsEnabled,
                        CommandTrigger = string.IsNullOrWhiteSpace(timer.CommandTrigger)
                            ? null
                            : BuiltInCommandRegistry.NormalizeTrigger(timer.CommandTrigger),
                    };

                    _ = await this._timerRepository.UpsertAsync(entity, cancellationToken).ConfigureAwait(false);
                    timersImported++;
                }
            }
        }

        if (options.ImportCounters && plan.Counters.Count > 0)
        {
            if (this._counterStore is null)
            {
                countersSkipped += plan.Counters.Count;
                diagnostics.Add(new BotMigrationDiagnostic(
                    MigrationDiagnosticSeverity.Warning,
                    BotMigrationDiagnosticCode.StoreUnavailable,
                    "ICounterStore is not registered; skipped counter imports."));
            }
            else
            {
                foreach (ImportedCounterPlan counter in plan.Counters)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (excluded.Contains(counter.ItemKey))
                    {
                        countersSkipped++;
                        continue;
                    }

                    WorkspaceCounterInfo? existing = await this._counterStore.GetAsync(
                        workspaceId,
                        counter.CounterName,
                        counter.ScopeMode,
                        counter.GameCategory,
                        cancellationToken).ConfigureAwait(false);

                    if (existing is not null && !overwrite)
                    {
                        countersSkipped++;
                        diagnostics.Add(new BotMigrationDiagnostic(
                            MigrationDiagnosticSeverity.Info,
                            BotMigrationDiagnosticCode.ConflictSkipped,
                            $"Skipped counter '{counter.CounterName}' ({counter.ScopeMode}:{counter.GameCategory}) because it already exists.",
                            SourceKey: counter.ItemKey));
                        continue;
                    }

                    _ = await this._counterStore.SetAsync(
                        workspaceId,
                        counter.CounterName,
                        counter.Value,
                        counter.ScopeMode,
                        counter.GameCategory,
                        cancellationToken).ConfigureAwait(false);
                    countersImported++;
                }
            }
        }

        if (options.ImportQuotes && plan.Quotes.Count > 0)
        {
            if (this._quoteStore is null)
            {
                quotesSkipped += plan.Quotes.Count;
                diagnostics.Add(new BotMigrationDiagnostic(
                    MigrationDiagnosticSeverity.Warning,
                    BotMigrationDiagnosticCode.StoreUnavailable,
                    "IQuoteStore is not registered; skipped quote imports."));
            }
            else
            {
                IReadOnlyList<WorkspaceQuote> existingQuotes = await this._quoteStore.ListAsync(workspaceId, cancellationToken).ConfigureAwait(false);
                foreach (ImportedQuotePlan quote in plan.Quotes)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (excluded.Contains(quote.ItemKey))
                    {
                        quotesSkipped++;
                        continue;
                    }

                    WorkspaceQuote? existing = existingQuotes.FirstOrDefault(q =>
                        string.Equals(q.Text, quote.Text, StringComparison.Ordinal)
                        && string.Equals(q.AuthorDisplayName, quote.AuthorDisplayName, StringComparison.OrdinalIgnoreCase));

                    if (existing is not null && !overwrite)
                    {
                        quotesSkipped++;
                        continue;
                    }

                    if (existing is not null && overwrite)
                    {
                        _ = await this._quoteStore.EditQuoteAsync(workspaceId, existing.QuoteNumber, quote.Text, cancellationToken).ConfigureAwait(false);
                        quotesImported++;
                        continue;
                    }

                    _ = await this._quoteStore.AddQuoteAsync(
                        workspaceId,
                        quote.Text,
                        quote.AuthorDisplayName,
                        quote.GameCategory,
                        quote.CreatedAtUtc ?? DateTimeOffset.UtcNow,
                        cancellationToken).ConfigureAwait(false);
                    quotesImported++;
                }
            }
        }

        if (options.ImportSecrets && plan.Secrets.Count > 0)
        {
            if (this._secretVault is null)
            {
                secretsSkipped += plan.Secrets.Count;
                diagnostics.Add(new BotMigrationDiagnostic(
                    MigrationDiagnosticSeverity.Warning,
                    BotMigrationDiagnosticCode.StoreUnavailable,
                    "ISecretVault is not registered; skipped secret imports."));
            }
            else
            {
                IReadOnlyList<WorkspaceSecretMetadata> existingSecrets = await this._secretVault.GetSecretsMetadataAsync(workspaceId, cancellationToken).ConfigureAwait(false);
                HashSet<string> existingSecretNames = existingSecrets
                    .Select(static s => s.SecretName)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                foreach (ImportedSecretPlan secret in plan.Secrets)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (excluded.Contains(secret.ItemKey))
                    {
                        secretsSkipped++;
                        continue;
                    }

                    string secretName = secret.SecretName.Trim().ToLowerInvariant();
                    if (existingSecretNames.Contains(secretName) && !overwrite)
                    {
                        secretsSkipped++;
                        diagnostics.Add(new BotMigrationDiagnostic(
                            MigrationDiagnosticSeverity.Info,
                            BotMigrationDiagnosticCode.ConflictSkipped,
                            $"Skipped secret '$secret.{secretName}' because it already exists.",
                            SourceKey: secret.ItemKey));
                        continue;
                    }

                    IReadOnlyList<string> rawPatterns = ResolveSecretHostPatterns(secret, secretName, options.SecretHostPatternOverrides);
                    List<string> validPatterns = ValidateHostPatterns(rawPatterns);
                    if (validPatterns.Count == 0)
                    {
                        secretsSkipped++;
                        diagnostics.Add(new BotMigrationDiagnostic(
                            MigrationDiagnosticSeverity.Warning,
                            BotMigrationDiagnosticCode.SecretHostAllowlistPending,
                            $"Skipped secret '$secret.{secretName}' because no valid allowed host patterns were configured.",
                            SourceKey: secret.ItemKey));
                        continue;
                    }

                    await this._secretVault.SetSecretAsync(
                        workspaceId,
                        secretName,
                        secret.PlaintextValue,
                        validPatterns,
                        secret.ExpiresAtUtc,
                        cancellationToken).ConfigureAwait(false);
                    _ = existingSecretNames.Add(secretName);
                    secretsImported++;
                }
            }
        }

        if (options.ImportViewers && plan.Viewers.Count > 0)
        {
            if (this._viewerProfileStore is null)
            {
                viewersSkipped += plan.Viewers.Count;
                diagnostics.Add(new BotMigrationDiagnostic(
                    MigrationDiagnosticSeverity.Warning,
                    BotMigrationDiagnosticCode.StoreUnavailable,
                    "IViewerProfileStore is not registered; skipped viewer imports."));
            }
            else
            {
                foreach (ImportedViewerProfilePlan viewer in plan.Viewers)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (excluded.Contains(viewer.ItemKey))
                    {
                        viewersSkipped++;
                        continue;
                    }

                    string platformId = viewer.PlatformId.Trim().ToLowerInvariant();
                    string login = viewer.Login.Trim().ToLowerInvariant();
                    string platformUserId = string.IsNullOrWhiteSpace(viewer.PlatformUserId) ? login : viewer.PlatformUserId.Trim();

                    ViewerLoyaltyProfile? existing = await this._viewerProfileStore.GetProfileByLoginAsync(workspaceId, platformId, login, cancellationToken).ConfigureAwait(false);
                    if (existing is not null && !overwrite)
                    {
                        viewersSkipped++;
                        continue;
                    }

                    ViewerLoyaltyProfile profile = existing ?? await this._viewerProfileStore.GetOrCreateProfileAsync(
                        workspaceId,
                        platformId,
                        platformUserId,
                        login,
                        viewer.DisplayName,
                        cancellationToken).ConfigureAwait(false);

                    if (viewer.Points.HasValue)
                    {
                        _ = await this._viewerProfileStore.SetPointsAsync(
                            workspaceId,
                            platformId,
                            profile.PlatformUserId,
                            viewer.Points.Value,
                            cancellationToken).ConfigureAwait(false);
                    }

                    long watchDelta = viewer.WatchTimeSeconds.HasValue
                        ? Math.Max(0L, viewer.WatchTimeSeconds.Value - profile.WatchTimeSeconds)
                        : 0L;
                    long xpDelta = viewer.Xp.HasValue
                        ? Math.Max(0L, viewer.Xp.Value - profile.ChatXp)
                        : 0L;

                    if (watchDelta > 0L || xpDelta > 0L)
                    {
                        await this._viewerProfileStore.AddWatchTimeAndXpAsync(
                            workspaceId,
                            platformId,
                            profile.PlatformUserId,
                            watchDelta,
                            xpDelta,
                            cancellationToken).ConfigureAwait(false);
                    }

                    viewersImported++;
                }
            }
        }

        if (options.ImportRanks && plan.Ranks.Count > 0)
        {
            if (this._loyaltySettingsStore is null)
            {
                ranksSkipped += plan.Ranks.Count;
                diagnostics.Add(new BotMigrationDiagnostic(
                    MigrationDiagnosticSeverity.Warning,
                    BotMigrationDiagnosticCode.StoreUnavailable,
                    "ILoyaltySettingsStore is not registered; skipped rank tier imports."));
            }
            else
            {
                WorkspaceLoyaltySettings settings = await this._loyaltySettingsStore.GetOrDefaultAsync(workspaceId, cancellationToken).ConfigureAwait(false);
                List<LoyaltyRankTier> existingTiers = DeserializeRankTiers(settings.RankTiersJson);
                Dictionary<int, LoyaltyRankTier> merged = existingTiers.ToDictionary(static t => t.MinLevel);
                bool changed = false;

                foreach (ImportedRankTierPlan rank in plan.Ranks)
                {
                    if (excluded.Contains(rank.ItemKey))
                    {
                        ranksSkipped++;
                        continue;
                    }

                    if (merged.ContainsKey(rank.MinLevel) && !overwrite)
                    {
                        ranksSkipped++;
                        continue;
                    }

                    merged[rank.MinLevel] = new LoyaltyRankTier(rank.MinLevel, rank.Title, rank.GrantedGroupId);
                    ranksImported++;
                    changed = true;
                }

                if (changed)
                {
                    settings.WorkspaceId = workspaceId;
                    settings.RankTiersJson = JsonSerializer.Serialize(merged.Values.OrderBy(static t => t.MinLevel).ToList());
                    _ = await this._loyaltySettingsStore.UpsertAsync(settings, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        if (options.ImportKeyValues && plan.KeyValues.Count > 0)
        {
            if (this._keyValueStore is null)
            {
                keyValuesSkipped += plan.KeyValues.Count;
                diagnostics.Add(new BotMigrationDiagnostic(
                    MigrationDiagnosticSeverity.Warning,
                    BotMigrationDiagnosticCode.StoreUnavailable,
                    "IWorkspaceKeyValueStore is not registered; skipped key-value imports."));
            }
            else
            {
                foreach (ImportedKeyValuePlan kv in plan.KeyValues)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (excluded.Contains(kv.ItemKey))
                    {
                        keyValuesSkipped++;
                        continue;
                    }

                    string? existing = await this._keyValueStore.GetStringAsync(
                        workspaceId,
                        kv.TableName,
                        kv.Section,
                        kv.Variable,
                        defaultValue: null,
                        cancellationToken).ConfigureAwait(false);

                    if (existing is not null && !overwrite)
                    {
                        keyValuesSkipped++;
                        continue;
                    }

                    await this._keyValueStore.SetAsync(
                        workspaceId,
                        kv.TableName,
                        kv.Section,
                        kv.Variable,
                        kv.Value,
                        cancellationToken).ConfigureAwait(false);
                    keyValuesImported++;
                }
            }
        }

        return new BotMigrationCommitResult(
            CommandsImported: commandsImported,
            CommandsSkipped: commandsSkipped,
            TimersImported: timersImported,
            TimersSkipped: timersSkipped,
            CountersImported: countersImported,
            CountersSkipped: countersSkipped,
            QuotesImported: quotesImported,
            QuotesSkipped: quotesSkipped,
            SecretsImported: secretsImported,
            SecretsSkipped: secretsSkipped,
            ViewersImported: viewersImported,
            ViewersSkipped: viewersSkipped,
            RanksImported: ranksImported,
            RanksSkipped: ranksSkipped,
            KeyValuesImported: keyValuesImported,
            KeyValuesSkipped: keyValuesSkipped,
            ActionBlocksImported: actionBlocksImported,
            ActionBlocksSkipped: actionBlocksSkipped,
            Diagnostics: diagnostics.AsReadOnly());
    }

    /// <summary>
    /// Builds a <see cref="CommandMetadata"/> object preserving extracted migration guards and routing settings.
    /// </summary>
    /// <param name="cmd">The imported command plan.</param>
    /// <returns>Populated <see cref="CommandMetadata"/> instance.</returns>
    private static CommandMetadata BuildCommandMetadata(ImportedCommandPlan cmd)
    {
        CommandMetadata metadata = new()
        {
            PlatformChannelOverride = cmd.PlatformChannelOverride,
            AllowedPlatforms = cmd.AllowedPlatforms is { Count: > 0 } ? [.. cmd.AllowedPlatforms] : null,
            TargetScope = cmd.TargetScope,
        };

        if (cmd.Metadata is not null)
        {
            foreach ((string key, string value) in cmd.Metadata)
            {
                metadata.ExtraSettings[key] = value;
            }
        }

        if (cmd.LockModeratorEdits)
        {
            metadata.ExtraSettings["migration.lock_moderator_edits"] = "true";
        }

        if (cmd.AllowedUsers is { Count: > 0 })
        {
            metadata.ExtraSettings["migration.allowed_users"] = string.Join(',', cmd.AllowedUsers);
        }

        if (cmd.AllowedGames is { Count: > 0 })
        {
            metadata.ExtraSettings["migration.allowed_games"] = string.Join(',', cmd.AllowedGames);
        }

        if (cmd.MinRequiredArgs.HasValue)
        {
            metadata.ExtraSettings["migration.min_required_args"] = cmd.MinRequiredArgs.Value.ToString(CultureInfo.InvariantCulture);
        }

        return metadata;
    }

    /// <summary>
    /// Grants <c>command.&lt;trigger&gt;</c> (and optional privileged action permission key) to matching built-in permission groups.
    /// </summary>
    /// <param name="permissionStore">Permission persistence store.</param>
    /// <param name="groupIdsByDesignation">Seeded built-in group lookup keyed by mapped platform designation.</param>
    /// <param name="trigger">Normalized command trigger.</param>
    /// <param name="designations">Permitted designations.</param>
    /// <param name="requiredActionPermissionKey">Optional action permission key for promoted slash commands.</param>
    /// <param name="broadcasterOnly">Whether the action permission is restricted strictly to the broadcaster.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private static async ValueTask ApplyCommandPermissionGrantsAsync(
        IPermissionStore permissionStore,
        Dictionary<string, Guid> groupIdsByDesignation,
        string trigger,
        PlatformUserDesignations designations,
        string? requiredActionPermissionKey,
        bool broadcasterOnly,
        CancellationToken cancellationToken)
    {
        string permissionKey = $"command.{trigger}";
        foreach ((PlatformUserDesignations flag, string designation) in _designationMap)
        {
            if (designations.HasFlag(flag) && groupIdsByDesignation.TryGetValue(designation, out Guid groupId))
            {
                await permissionStore.SetGrantAsync(groupId, permissionKey, PermissionState.Allow, cancellationToken).ConfigureAwait(false);
            }
        }

        if (!string.IsNullOrWhiteSpace(requiredActionPermissionKey))
        {
            await ApplyActionPermissionGrantsAsync(
                permissionStore,
                groupIdsByDesignation,
                requiredActionPermissionKey,
                broadcasterOnly,
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Grants a privileged action permission key to the broadcaster group (and moderator group when not broadcaster-only).
    /// </summary>
    /// <param name="permissionStore">Permission persistence store.</param>
    /// <param name="groupIdsByDesignation">Seeded built-in group lookup keyed by mapped platform designation.</param>
    /// <param name="permissionKey">Action permission key.</param>
    /// <param name="broadcasterOnly">Whether only the broadcaster group should receive the grant.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private static async ValueTask ApplyActionPermissionGrantsAsync(
        IPermissionStore permissionStore,
        Dictionary<string, Guid> groupIdsByDesignation,
        string permissionKey,
        bool broadcasterOnly,
        CancellationToken cancellationToken)
    {
        if (groupIdsByDesignation.TryGetValue("broadcaster", out Guid broadcasterId))
        {
            await permissionStore.SetGrantAsync(broadcasterId, permissionKey, PermissionState.Allow, cancellationToken).ConfigureAwait(false);
        }

        if (!broadcasterOnly && groupIdsByDesignation.TryGetValue("moderator", out Guid moderatorId))
        {
            await permissionStore.SetGrantAsync(moderatorId, permissionKey, PermissionState.Allow, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Resolves host patterns for a secret, giving priority to operator overrides keyed by secret name or item key.
    /// </summary>
    /// <param name="secret">Planned secret item.</param>
    /// <param name="normalizedName">Lowercase secret name.</param>
    /// <param name="overrides">Optional operator overrides.</param>
    /// <returns>Candidate host patterns.</returns>
    private static IReadOnlyList<string> ResolveSecretHostPatterns(
        ImportedSecretPlan secret,
        string normalizedName,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? overrides)
    {
        if (overrides is not null)
        {
            if (overrides.TryGetValue(secret.ItemKey, out IReadOnlyList<string>? byKey))
            {
                return byKey;
            }

            if (overrides.TryGetValue(normalizedName, out IReadOnlyList<string>? byName))
            {
                return byName;
            }

            if (overrides.TryGetValue(secret.SecretName, out IReadOnlyList<string>? byOriginal))
            {
                return byOriginal;
            }
        }

        return secret.AllowedHostPatterns;
    }

    /// <summary>
    /// Normalizes, validates, and deduplicates secret host patterns via <see cref="HostPatternMatcher"/>.
    /// </summary>
    /// <param name="patterns">Candidate host patterns.</param>
    /// <returns>Validated unique host patterns.</returns>
    private static List<string> ValidateHostPatterns(IReadOnlyList<string> patterns)
    {
        List<string> valid = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string pattern in patterns)
        {
            try
            {
                string normalized = HostPatternMatcher.NormalizeAndValidatePattern(pattern);
                if (seen.Add(normalized))
                {
                    valid.Add(normalized);
                }
            }
            catch (ArgumentException)
            {
                // Skip invalid host patterns.
            }
        }

        return valid;
    }

    /// <summary>
    /// Deserializes existing <see cref="LoyaltyRankTier"/> definitions from <see cref="WorkspaceLoyaltySettings.RankTiersJson"/>.
    /// </summary>
    /// <param name="json">Stored JSON string.</param>
    /// <returns>Deserialized rank tiers, or an empty list if blank or invalid.</returns>
    private static List<LoyaltyRankTier> DeserializeRankTiers(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<LoyaltyRankTier>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// Mapping from <see cref="PlatformUserDesignations"/> flags to built-in permission group designations.
    /// </summary>
    private static readonly (PlatformUserDesignations Flag, string Designation)[] _designationMap =
    [
        (PlatformUserDesignations.Broadcaster, "broadcaster"),
        (PlatformUserDesignations.Moderator, "moderator"),
        (PlatformUserDesignations.Vip, "vip"),
        (PlatformUserDesignations.Subscriber, "subscriber"),
        (PlatformUserDesignations.Regular, "regular"),
        (PlatformUserDesignations.Follower, "follower"),
        (PlatformUserDesignations.Everyone, "everyone"),
    ];
}
