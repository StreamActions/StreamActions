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

using System.Text.Json;

namespace StreamActions.Core.Engagement;

/// <summary>
/// Defines the shared lifecycle states for multi-instance workspace engagement features.
/// </summary>
public enum EngagementInstanceStatus
{
    /// <summary>
    /// The engagement instance is saved as a draft and is not yet accepting entries.
    /// </summary>
    Draft = 0,

    /// <summary>
    /// The engagement instance is open and accepting viewer entries.
    /// </summary>
    Open = 1,

    /// <summary>
    /// The engagement instance is temporarily locked, pausing new entries and any auto-close countdown.
    /// </summary>
    Locked = 2,

    /// <summary>
    /// The engagement instance is permanently closed.
    /// </summary>
    Closed = 3,
}

/// <summary>
/// Identifies the workspace engagement feature type.
/// </summary>
public enum EngagementFeatureType
{
    /// <summary>
    /// A viewer queue instance.
    /// </summary>
    Queue = 0,

    /// <summary>
    /// A viewer poll instance.
    /// </summary>
    Poll = 1,

    /// <summary>
    /// A viewer raffle or giveaway instance.
    /// </summary>
    Raffle = 2,

    /// <summary>
    /// A multi-option betting pool instance.
    /// </summary>
    Betting = 3,

    /// <summary>
    /// A chat minigame instance such as a multiplayer adventure lobby.
    /// </summary>
    Minigames = 4,
}

/// <summary>
/// Configures shared audience, points, and simulcast platform eligibility rules for a queue, poll, or raffle instance.
/// </summary>
/// <param name="AllowEveryone">Whether all viewers on allowed platforms pass audience role/tier gates regardless of role flags.</param>
/// <param name="RequireFollower">Whether the viewer must hold the follower designation when <paramref name="AllowEveryone"/> is <see langword="false"/>.</param>
/// <param name="RequireVip">Whether the viewer must hold the VIP designation when <paramref name="AllowEveryone"/> is <see langword="false"/>.</param>
/// <param name="MinimumSubscriptionTier">Optional minimum subscription tier (<c>1</c>, <c>2</c>, or <c>3</c>) required when <paramref name="AllowEveryone"/> is <see langword="false"/>.</param>
/// <param name="AllowedDiscordRoleIds">Optional Discord role identifiers permitted to participate when <paramref name="AllowEveryone"/> is <see langword="false"/>.</param>
/// <param name="AllowedCustomGroupIds">Optional workspace custom permission group identifiers permitted to participate when <paramref name="AllowEveryone"/> is <see langword="false"/>.</param>
/// <param name="MinimumPointsBalance">Optional minimum canonical loyalty points balance required to participate.</param>
/// <param name="AllowedPlatformIds">Optional list of allowed platform identifiers; empty or <see langword="null"/> allows all workspace platforms.</param>
public sealed record EngagementEligibilityRules(
    bool AllowEveryone = true,
    bool RequireFollower = false,
    bool RequireVip = false,
    int? MinimumSubscriptionTier = null,
    IReadOnlyList<string>? AllowedDiscordRoleIds = null,
    IReadOnlyList<Guid>? AllowedCustomGroupIds = null,
    long? MinimumPointsBalance = null,
    IReadOnlyList<string>? AllowedPlatformIds = null)
{
    /// <summary>
    /// Cached JSON serializer options used when serializing and deserializing <see cref="EngagementEligibilityRules"/>.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
    };

    /// <summary>
    /// Serializes these eligibility rules to a compact JSON string.
    /// </summary>
    /// <returns>The serialized JSON string.</returns>
    public string ToJson() => JsonSerializer.Serialize(this, _jsonOptions);

    /// <summary>
    /// Deserializes an <see cref="EngagementEligibilityRules"/> instance from JSON, returning <see langword="null"/> when <paramref name="json"/> is blank.
    /// </summary>
    /// <param name="json">The serialized JSON string, or <see langword="null"/>.</param>
    /// <returns>The deserialized <see cref="EngagementEligibilityRules"/>, or <see langword="null"/> if <paramref name="json"/> is null or whitespace.</returns>
    public static EngagementEligibilityRules? FromJson(string? json) =>
        string.IsNullOrWhiteSpace(json)
            ? null
            : JsonSerializer.Deserialize<EngagementEligibilityRules>(json, _jsonOptions);

    /// <summary>
    /// Deserializes an <see cref="EngagementEligibilityRules"/> instance from JSON, falling back to default rules when blank or malformed.
    /// </summary>
    /// <param name="json">The serialized JSON string, or <see langword="null"/>.</param>
    /// <returns>The deserialized rules, or a default <see cref="EngagementEligibilityRules"/> instance if blank or invalid JSON.</returns>
    public static EngagementEligibilityRules FromJsonOrDefault(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new EngagementEligibilityRules();
        }

        try
        {
            return JsonSerializer.Deserialize<EngagementEligibilityRules>(json, _jsonOptions)
                ?? new EngagementEligibilityRules();
        }
        catch (JsonException)
        {
            return new EngagementEligibilityRules();
        }
    }
}

/// <summary>
/// Input context evaluated by <see cref="IEngagementEligibilityEvaluator"/> for a viewer participation attempt.
/// </summary>
/// <param name="WorkspaceId">The workspace identifier.</param>
/// <param name="PlatformId">The originating platform identifier (for example, <c>twitch</c>, <c>kick</c>, <c>discord</c>, or <c>portal</c>).</param>
/// <param name="PlatformUserId">The originating platform-specific user identifier, if available.</param>
/// <param name="Rules">The engagement instance eligibility rules to enforce.</param>
/// <param name="IsNonChatChannel"><see langword="true"/> when the entry originates from a non-chat channel such as the Public Viewer Portal or Discord; <see langword="false"/> for chat commands/messages.</param>
/// <param name="ViewerProfileId">Optional pre-resolved canonical <see cref="Entities.Features.WorkspaceViewerProfile"/> identifier.</param>
/// <param name="EntryCostPoints">Optional entry point cost required from the viewer's canonical loyalty points balance.</param>
/// <param name="Designations">Runtime platform designations observed for the viewer on the originating platform.</param>
/// <param name="SubscriptionTier">Optional runtime subscription tier (<c>1</c>, <c>2</c>, or <c>3</c>) observed for the viewer on the originating platform.</param>
/// <param name="DiscordRoleIds">Optional runtime Discord role identifiers held by the viewer.</param>
public sealed record EngagementEligibilityRequest(
    Guid WorkspaceId,
    string PlatformId,
    string PlatformUserId,
    EngagementEligibilityRules Rules,
    bool IsNonChatChannel = false,
    Guid? ViewerProfileId = null,
    long? EntryCostPoints = null,
    PlatformUserDesignations Designations = PlatformUserDesignations.None,
    int? SubscriptionTier = null,
    IReadOnlyCollection<string>? DiscordRoleIds = null);

/// <summary>
/// Outcome of evaluating a viewer's eligibility for an engagement instance.
/// </summary>
/// <param name="IsEligible"><see langword="true"/> if the viewer satisfies all eligibility criteria; otherwise, <see langword="false"/>.</param>
/// <param name="FailureReason">Normalized machine-readable failure code when <paramref name="IsEligible"/> is <see langword="false"/>.</param>
/// <param name="CanonicalProfileId">The resolved canonical viewer profile identifier, if found.</param>
/// <param name="CurrentPoints">The viewer's current canonical loyalty points balance, if resolved.</param>
public sealed record EngagementEligibilityResult(
    bool IsEligible,
    string? FailureReason = null,
    Guid? CanonicalProfileId = null,
    long CurrentPoints = 0);
