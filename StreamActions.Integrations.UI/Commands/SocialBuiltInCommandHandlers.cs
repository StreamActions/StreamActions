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

using StreamActions.Abstractions.Commands;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.UI.Services;
using StreamActions.Integrations.UI.Services.Social;

namespace StreamActions.Integrations.UI.Commands;

/// <summary>
/// Shared base implementation for built-in <c>!social</c>, <c>!mastodon</c>, <c>!bluesky</c>, and <c>!threads</c> commands
/// supporting <c>lastpost</c>, <c>lastmention</c>, <c>lastrepost</c>, <c>register &lt;handle&gt;</c>, and <c>unregister</c>.
/// </summary>
public abstract class SocialBuiltInCommandHandlerBase : IBuiltInCommandHandler
{
    /// <summary>
    /// Workspace integration ledger service providing latest social activity snapshots.
    /// </summary>
    private readonly IWorkspaceIntegrationLedgerService _ledgerService;

    /// <summary>
    /// Social repost reward service managing viewer handle registrations.
    /// </summary>
    private readonly ISocialRepostRewardService _repostRewardService;

    /// <summary>
    /// Initializes a new instance of the <see cref="SocialBuiltInCommandHandlerBase"/> class.
    /// </summary>
    /// <param name="ledgerService">The workspace integration ledger service.</param>
    /// <param name="repostRewardService">The social repost reward service.</param>
    protected SocialBuiltInCommandHandlerBase(
        IWorkspaceIntegrationLedgerService ledgerService,
        ISocialRepostRewardService repostRewardService)
    {
        ArgumentNullException.ThrowIfNull(ledgerService);
        ArgumentNullException.ThrowIfNull(repostRewardService);

        this._ledgerService = ledgerService;
        this._repostRewardService = repostRewardService;
    }

    /// <inheritdoc/>
    public abstract string CommandId { get; }

    /// <inheritdoc/>
    public abstract string DefaultSubCommandTrigger { get; }

    /// <inheritdoc/>
    public abstract IReadOnlyList<string> OptionalTopLevelTriggers { get; }

    /// <inheritdoc/>
    public bool AllowCustomOverride => true;

    /// <summary>
    /// Gets the fixed social platform identifier scoped to this command, or <see langword="null"/> for the aggregate <c>!social</c> command.
    /// </summary>
    protected abstract string? FixedPlatformId { get; }

    /// <inheritdoc/>
    public async ValueTask ExecuteAsync(BuiltInCommandContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        string subCommand = context.Arguments.Count > 0
            ? context.Arguments[0].Trim().ToUpperInvariant()
            : "LASTPOST";

        switch (subCommand)
        {
            case "LASTPOST":
                await this.HandleLastPostAsync(context, cancellationToken).ConfigureAwait(false);
                break;

            case "LASTMENTION":
                await this.HandleLastMentionAsync(context, cancellationToken).ConfigureAwait(false);
                break;

            case "LASTREPOST":
                await this.HandleLastRepostAsync(context, cancellationToken).ConfigureAwait(false);
                break;

            case "REGISTER":
                await this.HandleRegisterAsync(context, cancellationToken).ConfigureAwait(false);
                break;

            case "UNREGISTER":
                await this.HandleUnregisterAsync(context, cancellationToken).ConfigureAwait(false);
                break;

            default:
                await SendSanitizedReplyAsync(context, this.BuildUsageMessage(), cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    /// <summary>
    /// Replies with the most recent social post for the workspace or scoped platform.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous reply.</returns>
    private async ValueTask HandleLastPostAsync(BuiltInCommandContext context, CancellationToken cancellationToken)
    {
        SocialLedgerEntry? entry = this.FixedPlatformId is null
            ? await this._ledgerService.GetLatestSocialByActivityAsync(context.Invocation.WorkspaceId, "post", cancellationToken).ConfigureAwait(false)
            : await this._ledgerService.GetLatestSocialByPlatformAsync(context.Invocation.WorkspaceId, this.FixedPlatformId, cancellationToken).ConfigureAwait(false);

        string label = this.FixedPlatformId is null ? "social" : SocialPostTextFormatter.GetDisplayName(this.FixedPlatformId);
        if (entry is null)
        {
            await SendSanitizedReplyAsync(context, $"No recent {label} post recorded yet.", cancellationToken).ConfigureAwait(false);
            return;
        }

        await SendSanitizedReplyAsync(context, FormatLedgerEntry($"Latest {label} post", entry), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Replies with the most recent social mention for the workspace or scoped platform.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous reply.</returns>
    private async ValueTask HandleLastMentionAsync(BuiltInCommandContext context, CancellationToken cancellationToken)
    {
        SocialLedgerEntry? entry = await this._ledgerService
            .GetLatestSocialByActivityAsync(context.Invocation.WorkspaceId, "mention", cancellationToken)
            .ConfigureAwait(false);

        if (this.FixedPlatformId is not null
            && entry is not null
            && !string.Equals(entry.PlatformId, this.FixedPlatformId, StringComparison.OrdinalIgnoreCase))
        {
            entry = null;
        }

        string label = this.FixedPlatformId is null ? "social" : SocialPostTextFormatter.GetDisplayName(this.FixedPlatformId);
        if (entry is null)
        {
            await SendSanitizedReplyAsync(context, $"No recent {label} mention recorded yet.", cancellationToken).ConfigureAwait(false);
            return;
        }

        await SendSanitizedReplyAsync(context, FormatLedgerEntry($"Latest {label} mention", entry), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Replies with the most recent social repost for the workspace or scoped platform.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous reply.</returns>
    private async ValueTask HandleLastRepostAsync(BuiltInCommandContext context, CancellationToken cancellationToken)
    {
        if (string.Equals(this.FixedPlatformId, IntegrationProviderIds.Threads, StringComparison.OrdinalIgnoreCase))
        {
            await SendSanitizedReplyAsync(context, "Threads does not support repost tracking or repost rewards.", cancellationToken).ConfigureAwait(false);
            return;
        }

        SocialLedgerEntry? entry = await this._ledgerService
            .GetLatestSocialByActivityAsync(context.Invocation.WorkspaceId, "repost", cancellationToken)
            .ConfigureAwait(false);

        if (this.FixedPlatformId is not null
            && entry is not null
            && !string.Equals(entry.PlatformId, this.FixedPlatformId, StringComparison.OrdinalIgnoreCase))
        {
            entry = null;
        }

        string label = this.FixedPlatformId is null ? "social" : SocialPostTextFormatter.GetDisplayName(this.FixedPlatformId);
        if (entry is null)
        {
            await SendSanitizedReplyAsync(context, $"No recent {label} repost recorded yet.", cancellationToken).ConfigureAwait(false);
            return;
        }

        await SendSanitizedReplyAsync(context, FormatLedgerEntry($"Latest {label} repost", entry), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Registers the invoking viewer's social account handle for repost loyalty rewards.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous registration.</returns>
    private async ValueTask HandleRegisterAsync(BuiltInCommandContext context, CancellationToken cancellationToken)
    {
        string? platformId = this.FixedPlatformId;
        string? handle;

        if (platformId is null)
        {
            if (context.Arguments.Count < 3)
            {
                await SendSanitizedReplyAsync(context, "Usage: !social register <mastodon|bluesky|threads> <handle>", cancellationToken).ConfigureAwait(false);
                return;
            }

            platformId = SocialPlatformSettings.NormalizePlatformId(context.Arguments[1]);
            handle = context.Arguments[2];
        }
        else
        {
            if (context.Arguments.Count < 2)
            {
                await SendSanitizedReplyAsync(context, $"Usage: !{this.DefaultSubCommandTrigger} register <handle>", cancellationToken).ConfigureAwait(false);
                return;
            }

            handle = context.Arguments[1];
        }

        SocialHandleRegistrationResult result = await this._repostRewardService
            .RegisterViewerHandleAsync(
                context.Invocation.WorkspaceId,
                platformId,
                context.ActorIdentity.PlatformUserId,
                context.Invocation.Sender.DisplayName ?? context.ActorIdentity.Username,
                handle,
                context.Invocation.PlatformId,
                cancellationToken)
            .ConfigureAwait(false);

        string message = result.Succeeded
            ? $"Linked your {SocialPostTextFormatter.GetDisplayName(platformId)} account ({result.Registration?.Handle})."
            : result.ErrorMessage ?? "Could not register your social handle.";

        await SendSanitizedReplyAsync(context, message, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Unregisters the invoking viewer's social account handle.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous removal.</returns>
    private async ValueTask HandleUnregisterAsync(BuiltInCommandContext context, CancellationToken cancellationToken)
    {
        string? platformId = this.FixedPlatformId;
        if (platformId is null)
        {
            if (context.Arguments.Count < 2)
            {
                await SendSanitizedReplyAsync(context, "Usage: !social unregister <mastodon|bluesky|threads>", cancellationToken).ConfigureAwait(false);
                return;
            }

            platformId = SocialPlatformSettings.NormalizePlatformId(context.Arguments[1]);
        }

        bool removed = await this._repostRewardService
            .UnregisterViewerHandleAsync(
                context.Invocation.WorkspaceId,
                platformId,
                context.ActorIdentity.PlatformUserId,
                cancellationToken)
            .ConfigureAwait(false);

        string displayName = SocialPostTextFormatter.GetDisplayName(platformId);
        string message = removed
            ? $"Unlinked your {displayName} account."
            : $"No {displayName} account was linked for you.";

        await SendSanitizedReplyAsync(context, message, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Builds the concise usage help string for this command.
    /// </summary>
    /// <returns>The usage hint string.</returns>
    private string BuildUsageMessage() =>
        this.FixedPlatformId is null
            ? "Usage: !social <lastpost|lastmention|lastrepost|register <platform> <handle>|unregister <platform>>"
            : $"Usage: !{this.DefaultSubCommandTrigger} <lastpost|lastmention|lastrepost|register <handle>|unregister>";

    /// <summary>
    /// Formats a <see cref="SocialLedgerEntry"/> into a concise summary line.
    /// </summary>
    /// <param name="prefix">The summary prefix label.</param>
    /// <param name="entry">The ledger entry to format.</param>
    /// <returns>The formatted summary string.</returns>
    private static string FormatLedgerEntry(string prefix, SocialLedgerEntry entry)
    {
        string text = SocialTextSanitizer.SanitizeForChat(entry.Text);
        string url = entry.Url?.ToString() ?? string.Empty;
        string body = !string.IsNullOrWhiteSpace(text) && !string.IsNullOrWhiteSpace(url)
            ? $"{text} — {url}"
            : !string.IsNullOrWhiteSpace(text) ? text : url;

        return string.IsNullOrWhiteSpace(body) ? $"{prefix}." : $"{prefix}: {body}";
    }

    /// <summary>
    /// Sanitizes <paramref name="message"/> for chat safety and sends it via <see cref="BuiltInCommandContext.SendReplyAsync"/>.
    /// </summary>
    /// <param name="context">The command execution context.</param>
    /// <param name="message">The raw reply text.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous reply enqueue operation.</returns>
    private static ValueTask SendSanitizedReplyAsync(BuiltInCommandContext context, string message, CancellationToken cancellationToken) =>
        context.SendReplyAsync(SocialTextSanitizer.SanitizeForChat(message), cancellationToken);
}

/// <summary>
/// Built-in <c>!social</c> command handler spanning all social platforms.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="SocialBuiltInCommandHandler"/> class.
/// </para>
/// </remarks>
/// <param name="ledgerService">The workspace integration ledger service.</param>
/// <param name="repostRewardService">The social repost reward service.</param>
[Command(
    "social",
    AllowCustomOverride = true,
    Description = "Displays latest social posts, mentions, or reposts and manages viewer repost-reward handle links.")]
public sealed class SocialBuiltInCommandHandler(
    IWorkspaceIntegrationLedgerService ledgerService,
    ISocialRepostRewardService repostRewardService)
    : SocialBuiltInCommandHandlerBase(ledgerService, repostRewardService)
{
    /// <summary>
    /// Exposed top-level trigger list.
    /// </summary>
    private static readonly IReadOnlyList<string> _triggers = ["social"];

    /// <inheritdoc/>
    public override string CommandId => "integrations.social";

    /// <inheritdoc/>
    public override string DefaultSubCommandTrigger => "social";

    /// <inheritdoc/>
    public override IReadOnlyList<string> OptionalTopLevelTriggers => _triggers;

    /// <inheritdoc/>
    protected override string? FixedPlatformId => null;
}

/// <summary>
/// Built-in <c>!mastodon</c> command handler.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="MastodonBuiltInCommandHandler"/> class.
/// </para>
/// </remarks>
/// <param name="ledgerService">The workspace integration ledger service.</param>
/// <param name="repostRewardService">The social repost reward service.</param>
[Command(
    "mastodon",
    AllowCustomOverride = true,
    Description = "Displays latest Mastodon activity and manages Mastodon handle links for repost rewards.")]
public sealed class MastodonBuiltInCommandHandler(
    IWorkspaceIntegrationLedgerService ledgerService,
    ISocialRepostRewardService repostRewardService)
    : SocialBuiltInCommandHandlerBase(ledgerService, repostRewardService)
{
    /// <summary>
    /// Exposed top-level trigger list.
    /// </summary>
    private static readonly IReadOnlyList<string> _triggers = ["mastodon"];

    /// <inheritdoc/>
    public override string CommandId => "integrations.mastodon";

    /// <inheritdoc/>
    public override string DefaultSubCommandTrigger => "mastodon";

    /// <inheritdoc/>
    public override IReadOnlyList<string> OptionalTopLevelTriggers => _triggers;

    /// <inheritdoc/>
    protected override string? FixedPlatformId => IntegrationProviderIds.Mastodon;
}

/// <summary>
/// Built-in <c>!bluesky</c> command handler.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="BlueskyBuiltInCommandHandler"/> class.
/// </para>
/// </remarks>
/// <param name="ledgerService">The workspace integration ledger service.</param>
/// <param name="repostRewardService">The social repost reward service.</param>
[Command(
    "bluesky",
    AllowCustomOverride = true,
    Description = "Displays latest Bluesky activity and manages Bluesky handle links for repost rewards.")]
public sealed class BlueskyBuiltInCommandHandler(
    IWorkspaceIntegrationLedgerService ledgerService,
    ISocialRepostRewardService repostRewardService)
    : SocialBuiltInCommandHandlerBase(ledgerService, repostRewardService)
{
    /// <summary>
    /// Exposed top-level trigger list.
    /// </summary>
    private static readonly IReadOnlyList<string> _triggers = ["bluesky"];

    /// <inheritdoc/>
    public override string CommandId => "integrations.bluesky";

    /// <inheritdoc/>
    public override string DefaultSubCommandTrigger => "bluesky";

    /// <inheritdoc/>
    public override IReadOnlyList<string> OptionalTopLevelTriggers => _triggers;

    /// <inheritdoc/>
    protected override string? FixedPlatformId => IntegrationProviderIds.Bluesky;
}

/// <summary>
/// Built-in <c>!threads</c> command handler.
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="ThreadsBuiltInCommandHandler"/> class.
/// </para>
/// </remarks>
/// <param name="ledgerService">The workspace integration ledger service.</param>
/// <param name="repostRewardService">The social repost reward service.</param>
[Command(
    "threads",
    AllowCustomOverride = true,
    Description = "Displays latest Threads activity.")]
public sealed class ThreadsBuiltInCommandHandler(
    IWorkspaceIntegrationLedgerService ledgerService,
    ISocialRepostRewardService repostRewardService)
    : SocialBuiltInCommandHandlerBase(ledgerService, repostRewardService)
{
    /// <summary>
    /// Exposed top-level trigger list.
    /// </summary>
    private static readonly IReadOnlyList<string> _triggers = ["threads"];

    /// <inheritdoc/>
    public override string CommandId => "integrations.threads";

    /// <inheritdoc/>
    public override string DefaultSubCommandTrigger => "threads";

    /// <inheritdoc/>
    public override IReadOnlyList<string> OptionalTopLevelTriggers => _triggers;

    /// <inheritdoc/>
    protected override string? FixedPlatformId => IntegrationProviderIds.Threads;
}
