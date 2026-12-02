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

using StreamActions.Common;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.Core.Moderation;

/// <summary>
/// Shared helper routines for built-in moderation command handlers.
/// </summary>
internal static class ModerationCommandResponseHelper
{
    /// <summary>
    /// Formats a localized response template from the <c>moderation</c> module and sends it via <see cref="BuiltInCommandContext.SendReplyAsync"/>.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <param name="localizer">Optional localizer instance.</param>
    /// <param name="responseKey">The response key within the <c>moderation</c> localization module.</param>
    /// <param name="fallbackTemplate">Fallback English template when localization is unavailable.</param>
    /// <param name="positionalArgs">Positional placeholder arguments.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous send operation.</returns>
    internal static async ValueTask SendModerationResponseAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        string responseKey,
        string fallbackTemplate,
        IReadOnlyList<string> positionalArgs,
        CancellationToken cancellationToken)
    {
        IStreamActionsLocalizer? effectiveLocalizer = localizer ?? context.Localizer;
        string? template = null;

        if (effectiveLocalizer is not null)
        {
            template = await effectiveLocalizer
                .GetResponseTemplateAsync(
                    context.Invocation.WorkspaceId,
                    "moderation",
                    responseKey,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        string formatted = CommandResponseFormatter.FormatTemplate(
            template ?? fallbackTemplate,
            context.Invocation.Sender.DisplayName,
            positionalArgs);

        await context.SendReplyAsync(formatted, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Attempts to parse an integer seconds value or duration string (such as <c>60s</c> or <c>5m</c>) into a positive <see cref="TimeSpan"/>.
    /// </summary>
    /// <param name="input">The raw duration token.</param>
    /// <param name="duration">When this method returns <see langword="true"/>, contains the parsed positive <see cref="TimeSpan"/>.</param>
    /// <returns><see langword="true"/> if valid and positive; otherwise, <see langword="false"/>.</returns>
    internal static bool TryParseDuration(string? input, out TimeSpan duration)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            duration = default;
            return false;
        }

        string trimmed = input.Trim();
        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds) && seconds > 0)
        {
            duration = TimeSpan.FromSeconds(seconds);
            return true;
        }

        try
        {
            TimeSpan parsed = Util.DurationStringToTimeSpan(trimmed);
            if (parsed > TimeSpan.Zero)
            {
                duration = parsed;
                return true;
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            // Fall through to invalid duration result.
        }

        duration = default;
        return false;
    }

    /// <summary>
    /// Parses a <see cref="ModerationFilterCategory"/> name without accepting raw numeric strings.
    /// </summary>
    /// <param name="input">The category token.</param>
    /// <param name="category">When this method returns <see langword="true"/>, contains the parsed category.</param>
    /// <returns><see langword="true"/> if parsed successfully; otherwise, <see langword="false"/>.</returns>
    internal static bool TryParseFilterCategory(string? input, out ModerationFilterCategory category)
    {
        if (string.IsNullOrWhiteSpace(input) || int.TryParse(input.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            category = default;
            return false;
        }

        return Enum.TryParse(input.Trim(), ignoreCase: true, out category);
    }

    /// <summary>
    /// Parses a <see cref="LockdownPolicy"/> name without accepting raw numeric strings.
    /// </summary>
    /// <param name="input">The policy token.</param>
    /// <param name="policy">When this method returns <see langword="true"/>, contains the parsed policy.</param>
    /// <returns><see langword="true"/> if parsed successfully; otherwise, <see langword="false"/>.</returns>
    internal static bool TryParseLockdownPolicy(string? input, out LockdownPolicy policy)
    {
        if (string.IsNullOrWhiteSpace(input) || int.TryParse(input.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            policy = default;
            return false;
        }

        return Enum.TryParse(input.Trim(), ignoreCase: true, out policy);
    }

    /// <summary>
    /// Parses a <see cref="LinkFilterMode"/> name without accepting raw numeric strings.
    /// </summary>
    /// <param name="input">The link filter mode token.</param>
    /// <param name="mode">When this method returns <see langword="true"/>, contains the parsed link filter mode.</param>
    /// <returns><see langword="true"/> if parsed successfully; otherwise, <see langword="false"/>.</returns>
    internal static bool TryParseLinkFilterMode(string? input, out LinkFilterMode mode)
    {
        if (string.IsNullOrWhiteSpace(input) || int.TryParse(input.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            mode = default;
            return false;
        }

        return Enum.TryParse(input.Trim(), ignoreCase: true, out mode);
    }
}

/// <summary>
/// Implements the built-in <c>!bot permit</c> / <c>!permit</c> command (<c>bot.permit</c>) granting temporary filter bypass permits.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="PermitCommandHandler"/> class.
/// </para>
/// </remarks>
/// <param name="permitService">The temporary permit service.</param>
/// <param name="localizer">Optional localizer.</param>
[Command(
    "permit",
    DefaultPermissionKey = BuiltInPermissionKeys.ModerationManageFilters,
    AllowCustomOverride = true,
    Description = "Temporarily permits a user to bypass link and spam filters.")]
public sealed class PermitCommandHandler(
    IPermitService permitService,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!permit</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["permit"];

    /// <summary>
    /// Default permit validity duration when omitted by the invoking moderator.
    /// </summary>
    private static readonly TimeSpan _defaultDuration = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Fallback English usage string when localization is unavailable.
    /// </summary>
    private const string _fallbackUsage = "{sender}, usage: !bot permit <user> [duration] [uses] [category]";

    /// <summary>
    /// Fallback English confirmation response when localization is unavailable.
    /// </summary>
    private const string _fallbackGranted = "{sender}, {1} has been temporarily permitted to post links.";

    /// <summary>
    /// Temporary permit manager.
    /// </summary>
    private readonly IPermitService _permitService = permitService ?? throw new ArgumentNullException(nameof(permitService));

    /// <summary>
    /// Optional localizer for bot responses.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <inheritdoc />
    public string CommandId => "bot.permit";

    /// <inheritdoc />
    public string DefaultSubCommandTrigger => "permit";

    /// <inheritdoc />
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc />
    public bool AllowCustomOverride => true;

    /// <inheritdoc />
    public string? RequiredPermissionKey => BuiltInPermissionKeys.ModerationManageFilters;

    /// <inheritdoc />
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Arguments.Count == 0)
        {
            await ModerationCommandResponseHelper.SendModerationResponseAsync(
                context,
                this._localizer,
                "usagePermit",
                _fallbackUsage,
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        string targetUser = context.Arguments[0].Trim().TrimStart('@');
        if (string.IsNullOrWhiteSpace(targetUser))
        {
            await ModerationCommandResponseHelper.SendModerationResponseAsync(
                context,
                this._localizer,
                "usagePermit",
                _fallbackUsage,
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        TimeSpan duration = _defaultDuration;
        int uses = 1;
        ModerationFilterCategory category = ModerationFilterCategory.Links;

        for (int i = 1; i < context.Arguments.Count; i++)
        {
            string token = context.Arguments[i].Trim();
            if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int numericValue) && numericValue > 0)
            {
                if (i == 1)
                {
                    duration = TimeSpan.FromSeconds(numericValue);
                }
                else
                {
                    uses = numericValue;
                }
            }
            else if (ModerationCommandResponseHelper.TryParseDuration(token, out TimeSpan parsedDuration))
            {
                duration = parsedDuration;
            }
            else if (ModerationCommandResponseHelper.TryParseFilterCategory(token, out ModerationFilterCategory parsedCategory))
            {
                category = parsedCategory;
            }
            else
            {
                await ModerationCommandResponseHelper.SendModerationResponseAsync(
                    context,
                    this._localizer,
                    "usagePermit",
                    _fallbackUsage,
                    [],
                    cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        _ = await this._permitService.GrantPermitAsync(
            context.Invocation.WorkspaceId,
            context.Invocation.PlatformId,
            targetUser,
            targetUser,
            category,
            duration,
            uses,
            context.Invocation.Sender.PlatformUserId,
            cancellationToken).ConfigureAwait(false);

        await ModerationCommandResponseHelper.SendModerationResponseAsync(
            context,
            this._localizer,
            "permitGranted",
            _fallbackGranted,
            [targetUser],
            cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Implements the built-in <c>!bot filter</c> / <c>!filter</c> command (<c>bot.filter</c>) supporting <c>test &lt;sample text&gt;</c> and <c>linkmode [basic|moderate|strict]</c>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="FilterCommandHandler"/> class.
/// </para>
/// </remarks>
/// <param name="moderationService">The moderation service used for dry-run filter testing and cache invalidation.</param>
/// <param name="localizer">Optional localizer.</param>
/// <param name="moderationStore">Optional moderation store used to inspect or update workspace link filter mode.</param>
[Command(
    "filter",
    Aliases = ["filters"],
    DefaultPermissionKey = BuiltInPermissionKeys.ModerationManageFilters,
    AllowCustomOverride = true,
    Description = "Configures and tests automated chat moderation filters.")]
public sealed class FilterCommandHandler(
    IModerationService moderationService,
    IStreamActionsLocalizer? localizer = null,
    IModerationStore? moderationStore = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!filter</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["filter"];

    /// <summary>
    /// Fallback English usage string when localization is unavailable.
    /// </summary>
    private const string _fallbackUsage = "{sender}, usage: !bot filter test <sample text> | !bot filter linkmode [basic|moderate|strict]";

    /// <summary>
    /// Fallback English response when a tested message passes all filters.
    /// </summary>
    private const string _fallbackAllowed = "{sender}, sample text passed all moderation filters: {1}";

    /// <summary>
    /// Fallback English response when a tested message matches a moderation filter.
    /// </summary>
    private const string _fallbackMatched = "{sender}, sample text matched {1} ({2}): {3}";

    /// <summary>
    /// Fallback English response reporting the workspace's current link filter mode.
    /// </summary>
    private const string _fallbackLinkModeStatus = "{sender}, link filter mode is currently {1}.";

    /// <summary>
    /// Fallback English response confirming an updated workspace link filter mode.
    /// </summary>
    private const string _fallbackLinkModeUpdated = "{sender}, link filter mode has been set to {1}.";

    /// <summary>
    /// Moderation service providing <see cref="IModerationService.SimulateAsync"/> and cache invalidation.
    /// </summary>
    private readonly IModerationService _moderationService = moderationService ?? throw new ArgumentNullException(nameof(moderationService));

    /// <summary>
    /// Optional localizer for bot responses.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <summary>
    /// Optional moderation store used to inspect and update link filter mode settings.
    /// </summary>
    private readonly IModerationStore? _moderationStore = moderationStore;

    /// <inheritdoc />
    public string CommandId => "bot.filter";

    /// <inheritdoc />
    public string DefaultSubCommandTrigger => "filter";

    /// <inheritdoc />
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc />
    public bool AllowCustomOverride => true;

    /// <inheritdoc />
    public string? RequiredPermissionKey => BuiltInPermissionKeys.ModerationManageFilters;

    /// <inheritdoc />
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Arguments.Count == 0)
        {
            await this.SendUsageAsync(context, cancellationToken).ConfigureAwait(false);
            return;
        }

        string subCommand = context.Arguments[0].Trim();

        if (string.Equals(subCommand, "linkmode", StringComparison.OrdinalIgnoreCase))
        {
            await this.HandleLinkModeAsync(context, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!string.Equals(subCommand, "test", StringComparison.OrdinalIgnoreCase) || context.Arguments.Count < 2)
        {
            await this.SendUsageAsync(context, cancellationToken).ConfigureAwait(false);
            return;
        }

        string sampleText = ExtractTestSampleText(context);
        if (string.IsNullOrWhiteSpace(sampleText))
        {
            await this.SendUsageAsync(context, cancellationToken).ConfigureAwait(false);
            return;
        }

        ModerationSimulationResult result = await this._moderationService
            .SimulateAsync(context.Invocation.WorkspaceId, sampleText, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (result.IsAllowed)
        {
            await ModerationCommandResponseHelper.SendModerationResponseAsync(
                context,
                this._localizer,
                "filterTestAllowed",
                _fallbackAllowed,
                [sampleText],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await ModerationCommandResponseHelper.SendModerationResponseAsync(
            context,
            this._localizer,
            "filterTestMatched",
            _fallbackMatched,
            [
                result.FilterCategory?.ToString() ?? "Unknown",
                result.WouldApplyAction.ToString(),
                result.MatchedText ?? result.Reason ?? string.Empty,
            ],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Inspects or updates the workspace's <see cref="WorkspaceModerationSettings.LinkFilterMode"/> setting.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    private async ValueTask HandleLinkModeAsync(BuiltInCommandContext context, CancellationToken cancellationToken)
    {
        if (this._moderationStore is null)
        {
            await this.SendUsageAsync(context, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (context.Arguments.Count == 1)
        {
            WorkspaceModerationSettings current = await this._moderationStore
                .GetOrCreateSettingsAsync(context.Invocation.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);

            await ModerationCommandResponseHelper.SendModerationResponseAsync(
                context,
                this._localizer,
                "linkFilterModeStatus",
                _fallbackLinkModeStatus,
                [current.LinkFilterMode.ToString()],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (context.Arguments.Count != 2
            || !ModerationCommandResponseHelper.TryParseLinkFilterMode(context.Arguments[1], out LinkFilterMode mode))
        {
            await this.SendUsageAsync(context, cancellationToken).ConfigureAwait(false);
            return;
        }

        WorkspaceModerationSettings settings = await this._moderationStore
            .GetOrCreateSettingsAsync(context.Invocation.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);
        settings.LinkFilterMode = mode;

        _ = await this._moderationStore
            .UpsertSettingsAsync(settings, cancellationToken)
            .ConfigureAwait(false);
        this._moderationService.InvalidateWorkspaceCache(context.Invocation.WorkspaceId);

        await ModerationCommandResponseHelper.SendModerationResponseAsync(
            context,
            this._localizer,
            "linkFilterModeUpdated",
            _fallbackLinkModeUpdated,
            [mode.ToString()],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends the localized usage instructions for <c>!bot filter</c>.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous send operation.</returns>
    private ValueTask SendUsageAsync(BuiltInCommandContext context, CancellationToken cancellationToken) =>
        ModerationCommandResponseHelper.SendModerationResponseAsync(
            context,
            this._localizer,
            "usageFilter",
            _fallbackUsage,
            [],
            cancellationToken);

    /// <summary>
    /// Extracts the unparsed sample text following the <c>test</c> subcommand keyword.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <returns>The sample text to simulate.</returns>
    private static string ExtractTestSampleText(BuiltInCommandContext context)
    {
        string trimmedRaw = context.RawArguments.TrimStart();
        return trimmedRaw.StartsWith("test", StringComparison.OrdinalIgnoreCase)
            && trimmedRaw.Length > 4
            && char.IsWhiteSpace(trimmedRaw[4])
            ? trimmedRaw[4..].TrimStart()
            : string.Join(' ', context.Arguments.Skip(1));
    }
}

/// <summary>
/// Implements the built-in <c>!bot forgive</c> / <c>!forgive</c> command (<c>bot.forgive</c>) resetting accumulated user strikes.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="ForgiveCommandHandler"/> class.
/// </para>
/// </remarks>
/// <param name="moderationService">The moderation service used to reset user strikes.</param>
/// <param name="moderationStore">Optional moderation store used to resolve usernames to stored platform user identifiers.</param>
/// <param name="localizer">Optional localizer.</param>
[Command(
    "forgive",
    DefaultPermissionKey = BuiltInPermissionKeys.ModerationUnban,
    AllowCustomOverride = true,
    Description = "Clears accumulated moderation strikes for a user.")]
public sealed class ForgiveCommandHandler(
    IModerationService moderationService,
    IModerationStore? moderationStore = null,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!forgive</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["forgive"];

    /// <summary>
    /// Fallback English usage string when localization is unavailable.
    /// </summary>
    private const string _fallbackUsage = "{sender}, usage: !bot forgive <user> [category]";

    /// <summary>
    /// Fallback English response when strikes are cleared.
    /// </summary>
    private const string _fallbackSuccess = "{sender}, cleared {2} moderation strike record(s) for {1}.";

    /// <summary>
    /// Fallback English response when no strike records match the user.
    /// </summary>
    private const string _fallbackNoneFound = "{sender}, no moderation strike records were found for {1}.";

    /// <summary>
    /// Moderation service executing strike forgiveness.
    /// </summary>
    private readonly IModerationService _moderationService = moderationService ?? throw new ArgumentNullException(nameof(moderationService));

    /// <summary>
    /// Optional moderation store for username-to-user-id lookup.
    /// </summary>
    private readonly IModerationStore? _moderationStore = moderationStore;

    /// <summary>
    /// Optional localizer for bot responses.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <inheritdoc />
    public string CommandId => "bot.forgive";

    /// <inheritdoc />
    public string DefaultSubCommandTrigger => "forgive";

    /// <inheritdoc />
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc />
    public bool AllowCustomOverride => true;

    /// <inheritdoc />
    public string? RequiredPermissionKey => BuiltInPermissionKeys.ModerationUnban;

    /// <inheritdoc />
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Arguments.Count == 0)
        {
            await ModerationCommandResponseHelper.SendModerationResponseAsync(
                context,
                this._localizer,
                "usageForgive",
                _fallbackUsage,
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        string targetUser = context.Arguments[0].Trim().TrimStart('@');
        if (string.IsNullOrWhiteSpace(targetUser))
        {
            await ModerationCommandResponseHelper.SendModerationResponseAsync(
                context,
                this._localizer,
                "usageForgive",
                _fallbackUsage,
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        ModerationFilterCategory? category = null;
        if (context.Arguments.Count >= 2)
        {
            if (!ModerationCommandResponseHelper.TryParseFilterCategory(context.Arguments[1], out ModerationFilterCategory parsedCategory))
            {
                await ModerationCommandResponseHelper.SendModerationResponseAsync(
                    context,
                    this._localizer,
                    "usageForgive",
                    _fallbackUsage,
                    [],
                    cancellationToken).ConfigureAwait(false);
                return;
            }

            category = parsedCategory;
        }

        int resetCount = await this._moderationService.ResetUserStrikesAsync(
            context.Invocation.WorkspaceId,
            context.Invocation.PlatformId,
            targetUser,
            category,
            context.Invocation.Sender.PlatformUserId,
            cancellationToken).ConfigureAwait(false);

        if (resetCount == 0 && this._moderationStore is not null)
        {
            IReadOnlyList<UserModerationRecord> records = await this._moderationStore
                .GetUserRecordsAsync(context.Invocation.WorkspaceId, context.Invocation.PlatformId, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            HashSet<string> matchedUserIds = new(StringComparer.OrdinalIgnoreCase);
            foreach (UserModerationRecord record in records)
            {
                if (record.StrikeCount > 0 && string.Equals(record.Username, targetUser, StringComparison.OrdinalIgnoreCase))
                {
                    _ = matchedUserIds.Add(record.PlatformUserId);
                }
            }

            foreach (string userId in matchedUserIds)
            {
                resetCount += await this._moderationService.ResetUserStrikesAsync(
                    context.Invocation.WorkspaceId,
                    context.Invocation.PlatformId,
                    userId,
                    category,
                    context.Invocation.Sender.PlatformUserId,
                    cancellationToken).ConfigureAwait(false);
            }
        }

        if (resetCount > 0)
        {
            await ModerationCommandResponseHelper.SendModerationResponseAsync(
                context,
                this._localizer,
                "forgiveSuccess",
                _fallbackSuccess,
                [targetUser, resetCount.ToString(CultureInfo.InvariantCulture)],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await ModerationCommandResponseHelper.SendModerationResponseAsync(
            context,
            this._localizer,
            "forgiveNoneFound",
            _fallbackNoneFound,
            [targetUser],
            cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Implements the built-in <c>!bot lockdown</c> / <c>!lockdown</c> command (<c>bot.lockdown</c>) supporting <c>&lt;on|off|status&gt; [policy] [duration]</c>.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="LockdownCommandHandler"/> class.
/// </para>
/// </remarks>
/// <param name="lockdownService">The emergency lockdown service.</param>
/// <param name="localizer">Optional localizer.</param>
[Command(
    "lockdown",
    DefaultPermissionKey = BuiltInPermissionKeys.ModerationManageFilters,
    AllowCustomOverride = true,
    Description = "Toggles emergency chat lockdown mode.")]
public sealed class LockdownCommandHandler(
    ILockdownService lockdownService,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Shared optional top-level trigger list exposing <c>!lockdown</c> by default.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = ["lockdown"];

    /// <summary>
    /// Fallback English usage string when localization is unavailable.
    /// </summary>
    private const string _fallbackUsage = "{sender}, usage: !bot lockdown <on|off|status> [policy] [duration]";

    /// <summary>
    /// Fallback English response when lockdown is enabled.
    /// </summary>
    private const string _fallbackEnabled = "{sender}, emergency chat lockdown is now enabled.";

    /// <summary>
    /// Fallback English response when lockdown is disabled.
    /// </summary>
    private const string _fallbackDisabled = "{sender}, emergency chat lockdown has been lifted.";

    /// <summary>
    /// Fallback English response when lockdown status is active.
    /// </summary>
    private const string _fallbackStatusActive = "{sender}, emergency chat lockdown is active (policy: {1}, expires: {2}).";

    /// <summary>
    /// Fallback English response when lockdown status is inactive.
    /// </summary>
    private const string _fallbackStatusInactive = "{sender}, emergency chat lockdown is currently inactive.";

    /// <summary>
    /// Emergency lockdown service.
    /// </summary>
    private readonly ILockdownService _lockdownService = lockdownService ?? throw new ArgumentNullException(nameof(lockdownService));

    /// <summary>
    /// Optional localizer for bot responses.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <inheritdoc />
    public string CommandId => "bot.lockdown";

    /// <inheritdoc />
    public string DefaultSubCommandTrigger => "lockdown";

    /// <inheritdoc />
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc />
    public bool AllowCustomOverride => true;

    /// <inheritdoc />
    public string? RequiredPermissionKey => BuiltInPermissionKeys.ModerationManageFilters;

    /// <inheritdoc />
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Subcommand mode verbs are matched using normalized lowercase tokens.")]
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Arguments.Count == 0)
        {
            await ModerationCommandResponseHelper.SendModerationResponseAsync(
                context,
                this._localizer,
                "usageLockdown",
                _fallbackUsage,
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        string mode = context.Arguments[0].Trim().ToLowerInvariant();
        string? channelId = (context.Invocation as IChatMessage)?.Channel.ChannelId;

        switch (mode)
        {
            case "status":
                {
                    LockdownStatus status = await this._lockdownService
                        .GetStatusAsync(context.Invocation.WorkspaceId, cancellationToken)
                        .ConfigureAwait(false);

                    if (status.IsActive)
                    {
                        string expiresDisplay = status.ExpiresAtUtc?.ToString("u", CultureInfo.InvariantCulture) ?? "indefinite";
                        await ModerationCommandResponseHelper.SendModerationResponseAsync(
                            context,
                            this._localizer,
                            "lockdownStatusActive",
                            _fallbackStatusActive,
                            [status.Policy.ToString(), expiresDisplay],
                            cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await ModerationCommandResponseHelper.SendModerationResponseAsync(
                            context,
                            this._localizer,
                            "lockdownStatusInactive",
                            _fallbackStatusInactive,
                            [],
                            cancellationToken).ConfigureAwait(false);
                    }

                    return;
                }

            case "off":
            case "disable":
                {
                    _ = await this._lockdownService
                        .DisableLockdownAsync(
                            context.Invocation.WorkspaceId,
                            context.Invocation.PlatformId,
                            channelId,
                            cancellationToken)
                        .ConfigureAwait(false);

                    await ModerationCommandResponseHelper.SendModerationResponseAsync(
                        context,
                        this._localizer,
                        "lockdownDisabled",
                        _fallbackDisabled,
                        [],
                        cancellationToken).ConfigureAwait(false);
                    return;
                }

            case "on":
            case "enable":
                {
                    LockdownStatus current = await this._lockdownService
                        .GetStatusAsync(context.Invocation.WorkspaceId, cancellationToken)
                        .ConfigureAwait(false);

                    LockdownPolicy policy = current.Policy;
                    TimeSpan? duration = null;

                    for (int i = 1; i < context.Arguments.Count; i++)
                    {
                        string token = context.Arguments[i].Trim();
                        if (ModerationCommandResponseHelper.TryParseLockdownPolicy(token, out LockdownPolicy parsedPolicy))
                        {
                            policy = parsedPolicy;
                        }
                        else if (ModerationCommandResponseHelper.TryParseDuration(token, out TimeSpan parsedDuration))
                        {
                            duration = parsedDuration;
                        }
                        else
                        {
                            await ModerationCommandResponseHelper.SendModerationResponseAsync(
                                context,
                                this._localizer,
                                "usageLockdown",
                                _fallbackUsage,
                                [],
                                cancellationToken).ConfigureAwait(false);
                            return;
                        }
                    }

                    _ = await this._lockdownService
                        .EnableLockdownAsync(
                            context.Invocation.WorkspaceId,
                            policy,
                            duration,
                            reason: $"Enabled by {context.Invocation.Sender.Username}",
                            timeoutSeconds: null,
                            platformId: context.Invocation.PlatformId,
                            channelId: channelId,
                            cancellationToken: cancellationToken)
                        .ConfigureAwait(false);

                    await ModerationCommandResponseHelper.SendModerationResponseAsync(
                        context,
                        this._localizer,
                        "lockdownEnabled",
                        _fallbackEnabled,
                        [policy.ToString()],
                        cancellationToken).ConfigureAwait(false);
                    return;
                }

            default:
                await ModerationCommandResponseHelper.SendModerationResponseAsync(
                    context,
                    this._localizer,
                    "usageLockdown",
                    _fallbackUsage,
                    [],
                    cancellationToken).ConfigureAwait(false);
                return;
        }
    }
}
