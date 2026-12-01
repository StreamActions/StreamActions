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
using StreamActions.Common.Net;
using StreamActions.Twitch.Api.Channels;
using StreamActions.Twitch.Api.Channels.Objects;
using StreamActions.Twitch.Api.Clips;
using StreamActions.Twitch.Api.Common;
using StreamActions.Twitch.Api.Streams;
using System.Globalization;

namespace StreamActions.Twitch.UI.Actions;

/// <summary>
/// Factory producing Twitch-specific <see cref="IPlatformActionHandler"/> definitions for the Action Block catalog.
/// </summary>
public static class TwitchActionBlockCatalogFactory
{
    #region Public Methods

    /// <summary>
    /// Creates all built-in Twitch <see cref="IPlatformActionHandler"/> instances.
    /// </summary>
    /// <returns>Twitch platform action handlers.</returns>
    public static IReadOnlyList<IPlatformActionHandler> CreateDefaultActions() =>
    [
        new CreateClipActionHandler(),
        new CreateStreamMarkerActionHandler(),
        new ModifyChannelInfoActionHandler(),
        .. TwitchChannelPointsActions.CreateHandlers(),
        .. TwitchChatAndModerationActions.CreateHandlers(),
        .. TwitchPollsPredictionsAdsRaidsActions.CreateHandlers(),
        .. TwitchPrivilegedAndGuestStarActions.CreateHandlers(),
    ];

    #endregion Public Methods

    #region Nested Handlers

    /// <summary>
    /// Twitch action creating a clip on the broadcaster's live stream (<c>Twitch &gt; Api &gt; Clips &gt; Create Clip</c>).
    /// </summary>
    private sealed class CreateClipActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.clips.create";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => ["Twitch", "Api", "Clips"];

        /// <inheritdoc/>
        public string DisplayName => "Create Clip";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ClipsCreate;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "clipUrl";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("title", "Clip Title (optional)", ActionInputKind.TemplateString, IsRequired: false),
            new("duration", "Duration Seconds (5-60)", ActionInputKind.Decimal, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string? title = TwitchActionHelpers.GetOptionalString(resolvedParameters, "title");
                float? duration = null;
                string? rawDur = TwitchActionHelpers.GetOptionalString(resolvedParameters, "duration");
                if (rawDur is not null)
                {
                    if (!float.TryParse(rawDur, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedDuration))
                    {
                        throw new ArgumentException("Parameter 'duration' must be a valid decimal number.", nameof(resolvedParameters));
                    }

                    if (parsedDuration is < 5.0f or > 60.0f)
                    {
                        throw new ArgumentOutOfRangeException(nameof(resolvedParameters), parsedDuration, "Parameter 'duration' must be between 5 and 60 seconds.");
                    }

                    duration = parsedDuration;
                }

                ResponseData<CreatedClip>? rawResponse = await CreatedClip
                    .CreateClip(lease.TwitchSession, lease.BroadcasterId, title, duration)
                    .ConfigureAwait(false);

                ResponseData<CreatedClip> response = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                CreatedClip? created = response.Data is { Count: > 0 } data ? data[0] : null;
                return created?.EditUrl?.ToString() ?? created?.Id;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action creating a stream marker (<c>Twitch &gt; Api &gt; Streams &gt; Create Stream Marker</c>).
    /// </summary>
    private sealed class CreateStreamMarkerActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.streams.create_marker";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => ["Twitch", "Api", "Streams"];

        /// <inheritdoc/>
        public string DisplayName => "Create Stream Marker";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.StreamsCreateMarker;

        /// <inheritdoc/>
        public string DefaultOutputVariableName => "markerId";

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("description", "Marker Description (max 140 chars)", ActionInputKind.TemplateString, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string? description = TwitchActionHelpers.GetOptionalString(resolvedParameters, "description");
                if (description is not null)
                {
                    TwitchActionHelpers.ValidateMaxLength(description, 140, "description");
                }

                ResponseData<StreamMarker>? rawResponse = await StreamMarker.CreateStreamMarker(
                    lease.TwitchSession,
                    new CreateStreamMarkerParameters
                    {
                        UserId = lease.BroadcasterId,
                        Description = description,
                    }).ConfigureAwait(false);

                ResponseData<StreamMarker> response = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return response.Data is { Count: > 0 } data ? data[0].Id : null;
            }, cancellationToken);
    }

    /// <summary>
    /// Twitch action updating channel information (<c>Twitch &gt; Api &gt; Channels &gt; Modify Channel Information</c>).
    /// </summary>
    private sealed class ModifyChannelInfoActionHandler : IPlatformActionHandler
    {
        /// <inheritdoc/>
        public string ActionId => "twitch.api.channels.modify";

        /// <inheritdoc/>
        public string PlatformId => TwitchActionHelpers._twitchPlatformId;

        /// <inheritdoc/>
        public IReadOnlyList<string> CategoryPath => ["Twitch", "Api", "Channels"];

        /// <inheritdoc/>
        public string DisplayName => "Modify Channel Information";

        /// <inheritdoc/>
        public string RequiredPermissionKey => TwitchActionPermissions.ChannelsModify;

        /// <inheritdoc/>
        public IReadOnlyList<ActionParameterSchema> Parameters =>
        [
            new("title", "Stream Title (optional)", ActionInputKind.TemplateString, IsRequired: false),
            new("gameId", "Game ID (optional)", ActionInputKind.TemplateString, IsRequired: false),
            new("broadcasterLanguage", "Broadcaster Language (ISO 639-1, optional)", ActionInputKind.TemplateString, IsRequired: false),
            new("delay", "Broadcast Delay Seconds (0-900, optional)", ActionInputKind.Integer, IsRequired: false),
            new("tags", "Channel Tags (comma/semicolon list, max 10 tags, each <=25 chars)", ActionInputKind.TemplateString, IsRequired: false),
            new("contentClassificationLabels", "Content Classification Labels (comma/semicolon LabelId or LabelId=true|false)", ActionInputKind.TemplateString, IsRequired: false),
            new("isBrandedContent", "Is Branded Content (optional)", ActionInputKind.Boolean, IsRequired: false),
        ];

        /// <inheritdoc/>
        public ValueTask<string?> ExecuteAsync(
            IActionExecutionContext context,
            IReadOnlyDictionary<string, string> resolvedParameters,
            CancellationToken cancellationToken) =>
            TwitchActionHelpers.ExecuteWithLeaseAsync(context, async lease =>
            {
                string? title = TwitchActionHelpers.GetOptionalString(resolvedParameters, "title");
                string? gameId = TwitchActionHelpers.GetOptionalString(resolvedParameters, "gameId");
                string? broadcasterLanguage = TwitchActionHelpers.GetOptionalString(resolvedParameters, "broadcasterLanguage");
                int? delay = TwitchActionHelpers.GetOptionalInt(resolvedParameters, "delay", min: 0, max: 900);
                IReadOnlyList<string>? tags = ParseTags(TwitchActionHelpers.GetOptionalString(resolvedParameters, "tags"));
                List<ContentClassificationLabel>? ccls = ParseContentClassificationLabels(
                    TwitchActionHelpers.GetOptionalString(resolvedParameters, "contentClassificationLabels"));
                bool? isBrandedContent = TwitchActionHelpers.GetOptionalBool(resolvedParameters, "isBrandedContent");

                if (title is null
                    && gameId is null
                    && broadcasterLanguage is null
                    && !delay.HasValue
                    && tags is null
                    && ccls is null
                    && !isBrandedContent.HasValue)
                {
                    throw new ArgumentException("At least one channel field must be provided.", nameof(resolvedParameters));
                }

                JsonApiResponse? rawResponse = await Channel.ModifyChannelInformation(
                    lease.TwitchSession,
                    lease.BroadcasterId,
                    new ModifyChannelParameters
                    {
                        Title = title,
                        GameId = gameId,
                        BroadcasterLanguage = broadcasterLanguage,
                        Delay = delay,
                        Tags = tags,
                        ContentClassificationLabels = ccls,
                        IsBrandedContent = isBrandedContent,
                    }).ConfigureAwait(false);

                _ = TwitchActionHelpers.EnsureSuccess(rawResponse, this.ActionId);
                return title
                    ?? gameId
                    ?? broadcasterLanguage
                    ?? delay?.ToString(CultureInfo.InvariantCulture)
                    ?? (tags is not null ? string.Join(',', tags) : null)
                    ?? (ccls is not null ? "updated" : null)
                    ?? (isBrandedContent.HasValue ? (isBrandedContent.Value ? "true" : "false") : null);
            }, cancellationToken);

        /// <summary>
        /// Parses and validates optional comma/semicolon-separated channel tags.
        /// </summary>
        /// <param name="rawTags">The raw tags parameter string.</param>
        /// <returns>The validated list of tags, or <see langword="null"/> if omitted.</returns>
        private static IReadOnlyList<string>? ParseTags(string? rawTags)
        {
            if (rawTags is null)
            {
                return null;
            }

            IReadOnlyList<string> tags = TwitchActionHelpers.ParseList(rawTags);
            if (tags.Count == 0)
            {
                throw new ArgumentException("Parameter 'tags' must contain at least one tag when specified.", nameof(rawTags));
            }

            if (tags.Count > 10)
            {
                throw new ArgumentOutOfRangeException(nameof(rawTags), tags.Count, "At most 10 channel tags may be specified.");
            }

            foreach (string tag in tags)
            {
                TwitchActionHelpers.ValidateMaxLength(tag, 25, "tags");
            }

            return tags;
        }

        /// <summary>
        /// Parses optional comma/semicolon-separated Content Classification Labels (<c>LabelId</c> or <c>LabelId=true|false</c>).
        /// </summary>
        /// <param name="rawLabels">The raw content classification labels string.</param>
        /// <returns>The parsed list of <see cref="ContentClassificationLabel"/> instances, or <see langword="null"/> if omitted.</returns>
        private static List<ContentClassificationLabel>? ParseContentClassificationLabels(string? rawLabels)
        {
            if (rawLabels is null)
            {
                return null;
            }

            IReadOnlyList<string> entries = TwitchActionHelpers.ParseList(rawLabels);
            if (entries.Count == 0)
            {
                throw new ArgumentException("Parameter 'contentClassificationLabels' must contain at least one label when specified.", nameof(rawLabels));
            }

            List<ContentClassificationLabel> labels = new(entries.Count);
            foreach (string entry in entries)
            {
                string labelToken = entry;
                bool isEnabled = true;

                int equalsIndex = entry.IndexOf('=', StringComparison.Ordinal);
                if (equalsIndex >= 0)
                {
                    labelToken = entry[..equalsIndex].Trim();
                    string enabledToken = entry[(equalsIndex + 1)..].Trim();
                    if (!bool.TryParse(enabledToken, out isEnabled))
                    {
                        throw new ArgumentException(
                            $"Invalid Content Classification Label state '{enabledToken}' in '{entry}'. Expected 'true' or 'false'.",
                            nameof(rawLabels));
                    }
                }

                if (string.IsNullOrWhiteSpace(labelToken)
                    || char.IsAsciiDigit(labelToken[0])
                    || !Enum.TryParse(labelToken, ignoreCase: true, out ContentClassificationLabel.LabelId labelId)
                    || !Enum.IsDefined(labelId))
                {
                    throw new ArgumentException(
                        $"Unknown Content Classification Label '{labelToken}'.",
                        nameof(rawLabels));
                }

                labels.Add(new ContentClassificationLabel
                {
                    Id = labelId,
                    IsEnabled = isEnabled,
                });
            }

            return labels;
        }
    }

    #endregion Nested Handlers
}
