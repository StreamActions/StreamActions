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
using StreamActions.Core.Workspaces;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace StreamActions.Core.Loyalty;

/// <summary>
/// Implements the built-in <c>!bot user &lt;merge|erase&gt;</c> command (<c>bot.user</c>)
/// for merging cross-platform viewer profiles and erasing viewer data.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="UserManagementCommandHandler"/> class.
/// </remarks>
/// <param name="viewerProfileService">Optional viewer profile service.</param>
/// <param name="profileStore">Optional viewer profile store.</param>
/// <param name="localizer">Optional localizer.</param>
[Command(
    "user",
    DefaultPermissionKey = BuiltInPermissionKeys.UiLoyaltyManage,
    AllowCustomOverride = false,
    Description = "Merge cross-platform viewer profiles or erase viewer data.")]
[method: ActivatorUtilitiesConstructor]
public sealed class UserManagementCommandHandler(
    IViewerProfileService? viewerProfileService = null,
    IViewerProfileStore? profileStore = null,
    IStreamActionsLocalizer? localizer = null) : IBuiltInCommandHandler
{
    /// <summary>
    /// Empty top-level trigger list ensuring <c>bot.user</c> is invoked only via <c>!bot user</c>.
    /// </summary>
    private static readonly IReadOnlyList<string> _topLevelTriggers = [];

    /// <summary>
    /// Fallback English usage notice.
    /// </summary>
    private const string _fallbackUsage = "{sender}, usage: !bot user <merge <sourceUser> <targetUser> | erase <user>>";

    /// <summary>
    /// Fallback English message when the viewer profile service is unavailable.
    /// </summary>
    private const string _fallbackUnavailable = "{sender}, viewer profile management is currently unavailable.";

    /// <summary>
    /// Fallback English message when merge source and target refer to the same identity.
    /// </summary>
    private const string _fallbackSameTarget = "{sender}, source and target viewer identities must differ.";

    /// <summary>
    /// Fallback English summary when two viewer profiles are merged.
    /// </summary>
    private const string _fallbackMergeSuccess = "{sender}, merged {1} into {2} (sourceExisted: {3}, transferredGroups: {4}).";

    /// <summary>
    /// Fallback English summary when viewer data is erased.
    /// </summary>
    private const string _fallbackEraseSuccess = "{sender}, erased {1} record(s) for {2} (profilesDeleted: {3}).";

    /// <summary>
    /// Optional viewer profile service.
    /// </summary>
    private readonly IViewerProfileService? _viewerProfileService = viewerProfileService;

    /// <summary>
    /// Optional viewer profile store for login-handle lookups.
    /// </summary>
    private readonly IViewerProfileStore? _profileStore = profileStore;

    /// <summary>
    /// Optional localizer for bot responses.
    /// </summary>
    private readonly IStreamActionsLocalizer? _localizer = localizer;

    /// <inheritdoc/>
    public string CommandId => "bot.user";

    /// <inheritdoc/>
    public string DefaultSubCommandTrigger => "user";

    /// <inheritdoc/>
    public IReadOnlyList<string> OptionalTopLevelTriggers => _topLevelTriggers;

    /// <inheritdoc/>
    public bool AllowCustomOverride => false;

    /// <inheritdoc/>
    public string? RequiredPermissionKey => BuiltInPermissionKeys.UiLoyaltyManage;

    /// <inheritdoc/>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Subcommand verbs and platform identifiers are normalized to lowercase invariant.")]
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        IStreamActionsLocalizer? effectiveLocalizer = this._localizer ?? context.Localizer;
        IViewerProfileService? profileService = this._viewerProfileService
            ?? (context.Services?.GetService(typeof(IViewerProfileService)) as IViewerProfileService);

        if (profileService is null)
        {
            await SendFormattedReplyAsync(
                context,
                effectiveLocalizer,
                "userManageUnavailable",
                _fallbackUnavailable,
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (context.Arguments.Count == 0 || string.IsNullOrWhiteSpace(context.Arguments[0]))
        {
            await SendUsageAsync(context, effectiveLocalizer, cancellationToken).ConfigureAwait(false);
            return;
        }

        IViewerProfileStore? profileStore = this._profileStore
            ?? (context.Services?.GetService(typeof(IViewerProfileStore)) as IViewerProfileStore);

        string subCommand = context.Arguments[0].Trim().ToLowerInvariant();
        switch (subCommand)
        {
            case "merge":
                await HandleMergeAsync(context, profileService, profileStore, effectiveLocalizer, cancellationToken).ConfigureAwait(false);
                return;

            case "erase":
                await HandleEraseAsync(context, profileService, profileStore, effectiveLocalizer, cancellationToken).ConfigureAwait(false);
                return;

            default:
                await SendUsageAsync(context, effectiveLocalizer, cancellationToken).ConfigureAwait(false);
                return;
        }
    }

    /// <summary>
    /// Handles <c>!bot user merge &lt;sourceUser&gt; &lt;targetUser&gt;</c>.
    /// </summary>
    private static async ValueTask HandleMergeAsync(
        BuiltInCommandContext context,
        IViewerProfileService profileService,
        IViewerProfileStore? profileStore,
        IStreamActionsLocalizer? localizer,
        CancellationToken cancellationToken)
    {
        if (context.Arguments.Count < 3
            || !TryParsePlatformAndUser(context.Arguments[1], context.Invocation.PlatformId, out string sourcePlatform, out string sourceToken)
            || !TryParsePlatformAndUser(context.Arguments[2], context.Invocation.PlatformId, out string targetPlatform, out string targetToken))
        {
            await SendUsageAsync(context, localizer, cancellationToken).ConfigureAwait(false);
            return;
        }

        Guid workspaceId = context.Invocation.WorkspaceId;
        string sourceUserId = await ResolvePlatformUserIdAsync(profileStore, workspaceId, sourcePlatform, sourceToken, cancellationToken).ConfigureAwait(false);
        string targetUserId = await ResolvePlatformUserIdAsync(profileStore, workspaceId, targetPlatform, targetToken, cancellationToken).ConfigureAwait(false);

        if (string.Equals(sourcePlatform, targetPlatform, StringComparison.OrdinalIgnoreCase)
            && string.Equals(sourceUserId, targetUserId, StringComparison.OrdinalIgnoreCase))
        {
            await SendFormattedReplyAsync(
                context,
                localizer,
                "userMergeSameTarget",
                _fallbackSameTarget,
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (profileStore is not null)
        {
            Guid? sourceProfileId = await profileStore
                .ResolveProfileIdAsync(workspaceId, sourcePlatform, sourceUserId, cancellationToken)
                .ConfigureAwait(false);
            Guid? targetProfileId = await profileStore
                .ResolveProfileIdAsync(workspaceId, targetPlatform, targetUserId, cancellationToken)
                .ConfigureAwait(false);

            if (sourceProfileId.HasValue && targetProfileId.HasValue && sourceProfileId.Value == targetProfileId.Value)
            {
                await SendFormattedReplyAsync(
                    context,
                    localizer,
                    "userMergeSameTarget",
                    _fallbackSameTarget,
                    [],
                    cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        ViewerProfileMergeResult result;
        try
        {
            result = await profileService
                .MergeViewerProfilesAsync(
                    workspaceId,
                    sourcePlatform,
                    sourceUserId,
                    targetPlatform,
                    targetUserId,
                    AuditSource.ChatCommand,
                    actorUserId: null,
                    actorDisplayName: context.Invocation.Sender.DisplayName,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            await SendFormattedReplyAsync(
                context,
                localizer,
                "userMergeSameTarget",
                _fallbackSameTarget,
                [],
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await SendFormattedReplyAsync(
            context,
            localizer,
            "userMergeSuccess",
            _fallbackMergeSuccess,
            [
                $"{sourcePlatform}:{sourceUserId}",
                $"{targetPlatform}:{targetUserId}",
                result.SourceExisted.ToString(),
                result.TransferredGroupCount.ToString(CultureInfo.InvariantCulture),
            ],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles <c>!bot user erase &lt;user&gt;</c>.
    /// </summary>
    private static async ValueTask HandleEraseAsync(
        BuiltInCommandContext context,
        IViewerProfileService profileService,
        IViewerProfileStore? profileStore,
        IStreamActionsLocalizer? localizer,
        CancellationToken cancellationToken)
    {
        if (context.Arguments.Count < 2
            || !TryParsePlatformAndUser(context.Arguments[1], context.Invocation.PlatformId, out string platformId, out string userToken))
        {
            await SendUsageAsync(context, localizer, cancellationToken).ConfigureAwait(false);
            return;
        }

        Guid workspaceId = context.Invocation.WorkspaceId;
        string userId = await ResolvePlatformUserIdAsync(profileStore, workspaceId, platformId, userToken, cancellationToken).ConfigureAwait(false);

        ViewerDataErasureResult result = await profileService
            .DeleteViewerDataAsync(workspaceId, platformId, userId, cancellationToken)
            .ConfigureAwait(false);

        await SendFormattedReplyAsync(
            context,
            localizer,
            "userEraseSuccess",
            _fallbackEraseSuccess,
            [
                result.TotalRecordsDeleted.ToString(CultureInfo.InvariantCulture),
                $"{platformId}:{userId}",
                result.ProfilesDeleted.ToString(CultureInfo.InvariantCulture),
            ],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Parses an optional <c>&lt;platform&gt;:&lt;userOrId&gt;</c> token, defaulting to <paramref name="defaultPlatformId"/>.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "StreamActions normalizes platform identifiers to lowercase invariant.")]
    private static bool TryParsePlatformAndUser(
        string? rawToken,
        string defaultPlatformId,
        out string platformId,
        out string userOrId)
    {
        platformId = defaultPlatformId.Trim().ToLowerInvariant();
        userOrId = string.Empty;

        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return false;
        }

        string trimmed = rawToken.Trim();
        int colonIndex = trimmed.IndexOf(':', StringComparison.Ordinal);
        if (colonIndex > 0 && colonIndex < trimmed.Length - 1)
        {
            string parsedPlatform = trimmed[..colonIndex].Trim().ToLowerInvariant();
            string parsedUser = trimmed[(colonIndex + 1)..].Trim().TrimStart('@');
            if (string.IsNullOrWhiteSpace(parsedPlatform) || string.IsNullOrWhiteSpace(parsedUser))
            {
                return false;
            }

            platformId = parsedPlatform;
            userOrId = parsedUser;
            return true;
        }

        userOrId = trimmed.TrimStart('@');
        return !string.IsNullOrWhiteSpace(userOrId);
    }

    /// <summary>
    /// Resolves a user token by login handle via <see cref="IViewerLoyaltyStore.GetProfileByLoginAsync"/>, falling back to literal user ID.
    /// </summary>
    private static async ValueTask<string> ResolvePlatformUserIdAsync(
        IViewerProfileStore? profileStore,
        Guid workspaceId,
        string platformId,
        string userToken,
        CancellationToken cancellationToken)
    {
        if (profileStore is null)
        {
            return userToken;
        }

        ViewerLoyaltyProfile? byLogin = await profileStore
            .GetProfileByLoginAsync(workspaceId, platformId, userToken, cancellationToken)
            .ConfigureAwait(false);

        return byLogin is not null ? byLogin.PlatformUserId : userToken;
    }

    /// <summary>
    /// Sends the localized usage reply for <c>!bot user</c>.
    /// </summary>
    private static ValueTask SendUsageAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        CancellationToken cancellationToken) =>
        SendFormattedReplyAsync(
            context,
            localizer,
            "userManageUsage",
            _fallbackUsage,
            [],
            cancellationToken);

    /// <summary>
    /// Formats and sends a localized core response message through <paramref name="context"/>.
    /// </summary>
    private static async ValueTask SendFormattedReplyAsync(
        BuiltInCommandContext context,
        IStreamActionsLocalizer? localizer,
        string responseKey,
        string fallbackTemplate,
        IReadOnlyList<string> positionalArgs,
        CancellationToken cancellationToken)
    {
        string formatted = await CommandResponseFormatter.FormatCoreResponseAsync(
            localizer,
            context.Invocation.WorkspaceId,
            responseKey,
            fallbackTemplate,
            context.Invocation.Sender.DisplayName,
            positionalArgs,
            cancellationToken).ConfigureAwait(false);

        await context.SendReplyAsync(formatted, cancellationToken).ConfigureAwait(false);
    }
}
