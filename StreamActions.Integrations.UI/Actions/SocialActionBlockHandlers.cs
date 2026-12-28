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

using StreamActions.Abstractions.Actions;
using StreamActions.Integrations.Common;
using StreamActions.Integrations.Social;
using StreamActions.Integrations.UI.Services.Social;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace StreamActions.Integrations.UI.Actions;

/// <summary>
/// Shared base implementation for social media publishing Action Blocks supporting live dispatch and dry-run previews.
/// </summary>
public abstract class SocialPostActionHandlerBase : IPlatformActionHandler
{
    /// <summary>
    /// Shared web-default JSON serializer options for dry-run preview payloads.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Workspace social configuration store.
    /// </summary>
    private readonly ISocialWorkspaceConfigStore _configStore;

    /// <summary>
    /// Workspace social platform resolver.
    /// </summary>
    private readonly ISocialWorkspacePlatformResolver _platformResolver;

    /// <summary>
    /// Social poller service recording published post identifiers for self-announcement suppression.
    /// </summary>
    private readonly ISocialPollerService _pollerService;

    /// <summary>
    /// Initializes a new instance of the <see cref="SocialPostActionHandlerBase"/> class.
    /// </summary>
    /// <param name="configStore">The workspace social configuration store.</param>
    /// <param name="platformResolver">The workspace social platform resolver.</param>
    /// <param name="pollerService">The shared social poller service.</param>
    protected SocialPostActionHandlerBase(
        ISocialWorkspaceConfigStore configStore,
        ISocialWorkspacePlatformResolver platformResolver,
        ISocialPollerService pollerService)
    {
        ArgumentNullException.ThrowIfNull(configStore);
        ArgumentNullException.ThrowIfNull(platformResolver);
        ArgumentNullException.ThrowIfNull(pollerService);

        this._configStore = configStore;
        this._platformResolver = platformResolver;
        this._pollerService = pollerService;
    }

    /// <inheritdoc/>
    public abstract string ActionId { get; }

    /// <inheritdoc/>
    public abstract string PlatformId { get; }

    /// <inheritdoc/>
    public abstract IReadOnlyList<string> CategoryPath { get; }

    /// <inheritdoc/>
    public abstract string DisplayName { get; }

    /// <inheritdoc/>
    public string RequiredPermissionKey => SocialWorkspaceDefaults.PostActionPermissionKey;

    /// <inheritdoc/>
    public abstract IReadOnlyList<ActionParameterSchema> Parameters { get; }

    /// <inheritdoc/>
    public abstract string? DefaultOutputVariableName { get; }

    /// <inheritdoc/>
    public async ValueTask<string?> ExecuteAsync(
        IActionExecutionContext context,
        IReadOnlyDictionary<string, string> resolvedParameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolvedParameters);

        string text = GetOptionalString(resolvedParameters, "text") ?? string.Empty;
        SocialLinkCard? linkCard = this.BuildLinkCard(resolvedParameters);
        if (string.IsNullOrWhiteSpace(text) && linkCard?.Url is null)
        {
            throw new ArgumentException("Parameter 'text' or a valid link URI is required.", nameof(resolvedParameters));
        }

        SocialWorkspaceConfig config = await this._configStore.GetConfigAsync(context.WorkspaceId, cancellationToken).ConfigureAwait(false);
        SocialPlatformSettings settings = config.GetPlatform(this.PlatformId);
        SocialAutoPostPreviewItem preview = SocialPostTextFormatter.Evaluate(
            this.PlatformId,
            SocialPostTextFormatter.GetDisplayName(this.PlatformId),
            text,
            settings);

        if (context.DryRun)
        {
            Dictionary<string, object?> dryRunPayload = new(StringComparer.Ordinal)
            {
                ["dryRun"] = true,
                ["actionId"] = this.ActionId,
                ["platformId"] = this.PlatformId,
                ["text"] = preview.FinalText,
                ["wasTruncated"] = preview.WasTruncated,
                ["wasRejected"] = preview.WasRejected,
                ["rejectionReason"] = preview.RejectionReason,
                ["graphemes"] = preview.FinalGraphemeCount,
                ["characters"] = preview.FinalCharacterCount,
                ["utf8Bytes"] = preview.FinalUtf8ByteCount,
                ["linkUrl"] = linkCard?.Url?.ToString(),
                ["parameters"] = resolvedParameters,
            };

            return JsonSerializer.Serialize(dryRunPayload, _jsonOptions);
        }

        if (preview.WasRejected)
        {
            throw new InvalidOperationException(preview.RejectionReason ?? "Post text exceeds platform limits.");
        }

        ISocialPlatform? platform = await this._platformResolver
            .ResolvePlatformAsync(context.WorkspaceId, this.PlatformId, cancellationToken)
            .ConfigureAwait(false);
        if (platform is null || !platform.IsConfigured)
        {
            throw new InvalidOperationException($"{SocialPostTextFormatter.GetDisplayName(this.PlatformId)} is not configured for this workspace.");
        }

        SocialPostResult result = await platform
            .CreatePostAsync(preview.FinalText, linkCard, cancellationToken)
            .ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(result.ErrorMessage ?? $"Failed to publish to {platform.DisplayName}.");
        }

        if (!string.IsNullOrWhiteSpace(result.PostId))
        {
            await this._pollerService
                .RegisterOwnPostAsync(context.WorkspaceId, this.PlatformId, result.PostId, cancellationToken)
                .ConfigureAwait(false);
        }

        return result.PostUrl?.ToString() ?? result.PostId;
    }

    /// <summary>
    /// Builds an optional <see cref="SocialLinkCard"/> from platform-specific resolved parameters.
    /// </summary>
    /// <param name="resolvedParameters">The resolved action parameters.</param>
    /// <returns>The constructed <see cref="SocialLinkCard"/>, or <see langword="null"/>.</returns>
    protected abstract SocialLinkCard? BuildLinkCard(IReadOnlyDictionary<string, string> resolvedParameters);

    /// <summary>
    /// Reads an optional trimmed non-empty parameter value case-insensitively.
    /// </summary>
    /// <param name="parameters">The resolved parameters dictionary.</param>
    /// <param name="key">The parameter key.</param>
    /// <returns>The trimmed string value, or <see langword="null"/>.</returns>
    protected static string? GetOptionalString(IReadOnlyDictionary<string, string> parameters, string key)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        if (parameters.TryGetValue(key, out string? exact) && !string.IsNullOrWhiteSpace(exact))
        {
            return exact.Trim();
        }

        foreach (KeyValuePair<string, string> pair in parameters)
        {
            if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(pair.Value))
            {
                return pair.Value.Trim();
            }
        }

        return null;
    }

    /// <summary>
    /// Parses an absolute HTTP or HTTPS URI from a parameter string.
    /// </summary>
    /// <param name="rawUrl">The optional raw URL string.</param>
    /// <returns>The parsed <see cref="Uri"/>, or <see langword="null"/>.</returns>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Action Block parameter inputs are raw strings that may be syntactically invalid prior to URI parsing.")]
    protected static Uri? TryParseHttpUri(string? rawUrl) =>
        Uri.TryCreate(rawUrl, UriKind.Absolute, out Uri? uri)
        && (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            ? uri
            : null;
}

/// <summary>
/// Action Block handler publishing a status to Mastodon (<c>mastodon.post_status</c>).
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="MastodonPostStatusActionHandler"/> class.
/// </para>
/// </remarks>
/// <param name="configStore">The workspace social configuration store.</param>
/// <param name="platformResolver">The workspace social platform resolver.</param>
/// <param name="pollerService">The shared social poller service.</param>
public sealed class MastodonPostStatusActionHandler(
    ISocialWorkspaceConfigStore configStore,
    ISocialWorkspacePlatformResolver platformResolver,
    ISocialPollerService pollerService)
    : SocialPostActionHandlerBase(configStore, platformResolver, pollerService)
{
    /// <summary>
    /// Hierarchical menu category path for Mastodon actions.
    /// </summary>
    private static readonly IReadOnlyList<string> _categoryPath = ["Integrations", "Social", "Mastodon"];

    /// <summary>
    /// Ordered parameter schemas exposed to the Action Block editor.
    /// </summary>
    private static readonly IReadOnlyList<ActionParameterSchema> _parameters =
    [
        new("text", "Status Text", ActionInputKind.TemplateString, IsRequired: true),
        new("visibility", "Visibility", ActionInputKind.SelectList, IsRequired: false, DefaultValue: "public", AllowedValues: ["public", "unlisted", "private", "direct"]),
        new("spoiler_text", "Content Warning", ActionInputKind.TemplateString, IsRequired: false),
        new("sensitive", "Sensitive Media", ActionInputKind.Boolean, IsRequired: false, DefaultValue: "false"),
        new("media_url", "Media URL", ActionInputKind.TemplateString, IsRequired: false),
        new("media_asset_id", "Media Asset ID", ActionInputKind.TemplateString, IsRequired: false),
        new("alt_text", "Media Alt Text", ActionInputKind.TemplateString, IsRequired: false),
    ];

    /// <inheritdoc/>
    public override string ActionId => "mastodon.post_status";

    /// <inheritdoc/>
    public override string PlatformId => IntegrationProviderIds.Mastodon;

    /// <inheritdoc/>
    public override IReadOnlyList<string> CategoryPath => _categoryPath;

    /// <inheritdoc/>
    public override string DisplayName => "Post Status";

    /// <inheritdoc/>
    public override IReadOnlyList<ActionParameterSchema> Parameters => _parameters;

    /// <inheritdoc/>
    public override string? DefaultOutputVariableName => "mastodonPostUrl";

    /// <inheritdoc/>
    protected override SocialLinkCard? BuildLinkCard(IReadOnlyDictionary<string, string> resolvedParameters) => null;
}

/// <summary>
/// Action Block handler publishing a post to Bluesky (<c>bluesky.post</c>).
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="BlueskyPostActionHandler"/> class.
/// </para>
/// </remarks>
/// <param name="configStore">The workspace social configuration store.</param>
/// <param name="platformResolver">The workspace social platform resolver.</param>
/// <param name="pollerService">The shared social poller service.</param>
public sealed class BlueskyPostActionHandler(
    ISocialWorkspaceConfigStore configStore,
    ISocialWorkspacePlatformResolver platformResolver,
    ISocialPollerService pollerService)
    : SocialPostActionHandlerBase(configStore, platformResolver, pollerService)
{
    /// <summary>
    /// Hierarchical menu category path for Bluesky actions.
    /// </summary>
    private static readonly IReadOnlyList<string> _categoryPath = ["Integrations", "Social", "Bluesky"];

    /// <summary>
    /// Ordered parameter schemas exposed to the Action Block editor.
    /// </summary>
    private static readonly IReadOnlyList<ActionParameterSchema> _parameters =
    [
        new("text", "Post Text", ActionInputKind.TemplateString, IsRequired: true),
        new("link_uri", "Link Card URL", ActionInputKind.TemplateString, IsRequired: false),
        new("link_title", "Link Card Title", ActionInputKind.TemplateString, IsRequired: false),
        new("link_description", "Link Card Description", ActionInputKind.TemplateString, IsRequired: false),
        new("media_url", "Media URL", ActionInputKind.TemplateString, IsRequired: false),
        new("alt_text", "Media Alt Text", ActionInputKind.TemplateString, IsRequired: false),
        new("langs", "Language Tags (comma-separated)", ActionInputKind.TemplateString, IsRequired: false),
    ];

    /// <inheritdoc/>
    public override string ActionId => "bluesky.post";

    /// <inheritdoc/>
    public override string PlatformId => IntegrationProviderIds.Bluesky;

    /// <inheritdoc/>
    public override IReadOnlyList<string> CategoryPath => _categoryPath;

    /// <inheritdoc/>
    public override string DisplayName => "Create Post";

    /// <inheritdoc/>
    public override IReadOnlyList<ActionParameterSchema> Parameters => _parameters;

    /// <inheritdoc/>
    public override string? DefaultOutputVariableName => "blueskyPostUrl";

    /// <inheritdoc/>
    protected override SocialLinkCard? BuildLinkCard(IReadOnlyDictionary<string, string> resolvedParameters)
    {
        Uri? linkUri = TryParseHttpUri(GetOptionalString(resolvedParameters, "link_uri"));
        return linkUri is null
            ? null
            : new SocialLinkCard
            {
                Url = linkUri,
                Title = GetOptionalString(resolvedParameters, "link_title"),
                Description = GetOptionalString(resolvedParameters, "link_description"),
            };
    }
}

/// <summary>
/// Action Block handler publishing a post to Threads (<c>threads.post</c>).
/// </summary>
/// <remarks>
/// <para>
/// Initializes a new instance of the <see cref="ThreadsPostActionHandler"/> class.
/// </para>
/// </remarks>
/// <param name="configStore">The workspace social configuration store.</param>
/// <param name="platformResolver">The workspace social platform resolver.</param>
/// <param name="pollerService">The shared social poller service.</param>
public sealed class ThreadsPostActionHandler(
    ISocialWorkspaceConfigStore configStore,
    ISocialWorkspacePlatformResolver platformResolver,
    ISocialPollerService pollerService)
    : SocialPostActionHandlerBase(configStore, platformResolver, pollerService)
{
    /// <summary>
    /// Hierarchical menu category path for Threads actions.
    /// </summary>
    private static readonly IReadOnlyList<string> _categoryPath = ["Integrations", "Social", "Threads"];

    /// <summary>
    /// Ordered parameter schemas exposed to the Action Block editor.
    /// </summary>
    private static readonly IReadOnlyList<ActionParameterSchema> _parameters =
    [
        new("text", "Post Text", ActionInputKind.TemplateString, IsRequired: true),
        new("link_attachment", "Link Attachment URL", ActionInputKind.TemplateString, IsRequired: false),
        new("topic_tag", "Topic Tag", ActionInputKind.TemplateString, IsRequired: false),
        new("media_url", "Media URL", ActionInputKind.TemplateString, IsRequired: false),
    ];

    /// <inheritdoc/>
    public override string ActionId => "threads.post";

    /// <inheritdoc/>
    public override string PlatformId => IntegrationProviderIds.Threads;

    /// <inheritdoc/>
    public override IReadOnlyList<string> CategoryPath => _categoryPath;

    /// <inheritdoc/>
    public override string DisplayName => "Create Post";

    /// <inheritdoc/>
    public override IReadOnlyList<ActionParameterSchema> Parameters => _parameters;

    /// <inheritdoc/>
    public override string? DefaultOutputVariableName => "threadsPostUrl";

    /// <inheritdoc/>
    protected override SocialLinkCard? BuildLinkCard(IReadOnlyDictionary<string, string> resolvedParameters)
    {
        Uri? linkUri = TryParseHttpUri(GetOptionalString(resolvedParameters, "link_attachment"));
        return linkUri is null
            ? null
            : new SocialLinkCard
            {
                Url = linkUri,
            };
    }
}
