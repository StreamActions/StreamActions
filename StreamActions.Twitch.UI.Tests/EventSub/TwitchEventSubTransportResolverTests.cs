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

using FluentAssertions;
using StreamActions.Twitch.UI.EventSub;
using Xunit;

namespace StreamActions.Twitch.UI.Tests.EventSub;

public sealed class TwitchEventSubTransportResolverTests
{
    #region Resolve

    [Theory]
    [InlineData(2, ShardAssignmentMode.Static, 1, 2, false, "https://panel.example.com", TwitchEventSubTransportMode.ConduitWebhook)]
    [InlineData(2, ShardAssignmentMode.Static, 1, 2, false, null, TwitchEventSubTransportMode.ConduitWebSocket)]
    [InlineData(2, ShardAssignmentMode.Static, 1, 2, false, "http://panel.example.com", TwitchEventSubTransportMode.ConduitWebSocket)]
    [InlineData(2, ShardAssignmentMode.Static, 1, 2, false, "https://panel.example.com:8443", TwitchEventSubTransportMode.ConduitWebSocket)]
    [InlineData(1, ShardAssignmentMode.Static, 2, 2, false, "https://panel.example.com", TwitchEventSubTransportMode.ConduitWebhook)]
    [InlineData(1, ShardAssignmentMode.DynamicLease, 1, 2, false, null, TwitchEventSubTransportMode.ConduitWebSocket)]
    [InlineData(2, ShardAssignmentMode.Static, 1, 1, true, "https://panel.example.com", TwitchEventSubTransportMode.ConduitWebhook)]
    [InlineData(2, ShardAssignmentMode.Static, 1, 1, true, null, TwitchEventSubTransportMode.ConduitWebSocket)]
    [InlineData(1, ShardAssignmentMode.Static, 1, 5, false, "https://panel.example.com", TwitchEventSubTransportMode.WebSocket)]
    [InlineData(2, ShardAssignmentMode.Static, 1, 1, false, "https://panel.example.com", TwitchEventSubTransportMode.WebSocket)]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Test verifies raw string URL validation including malformed/non-HTTPS values.")]
    [Trait("Member", "Resolve")]
    public void ResolveWhenAutoModeEvaluatesThresholdShardingHysteresisAndHttpsPort443(
        int activeSourceNodes,
        ShardAssignmentMode shardingMode,
        int totalShards,
        int workspacesForClientId,
        bool hasExistingConduit,
        string? publicWebhookBaseUrl,
        TwitchEventSubTransportMode expectedMode)
    {
        TwitchEventSubTransportResolver resolver = new();
        TwitchEventSubTransportResolution resolution = resolver.Resolve(new TwitchEventSubTransportContext(
            ClientId: "root-client",
            WorkspaceId: Guid.NewGuid(),
            IsInstanceApp: true,
            WorkspacesForClientId: workspacesForClientId,
            ActiveSourceNodes: activeSourceNodes,
            ShardingMode: shardingMode,
            TotalShards: totalShards,
            RootOverride: "Auto",
            WorkspaceOverride: null,
            HasAppAccessToken: true,
            PublicWebhookBaseUrl: publicWebhookBaseUrl,
            HasExistingConduit: hasExistingConduit,
            WorkspaceThreshold: 2));

        _ = resolution.Mode.Should().Be(expectedMode);
        _ = resolution.FellBackToWebSocket.Should().BeFalse();
        _ = resolution.UsesConduit.Should().Be(expectedMode is TwitchEventSubTransportMode.ConduitWebSocket or TwitchEventSubTransportMode.ConduitWebhook);
        _ = resolution.UsesWebhook.Should().Be(expectedMode is TwitchEventSubTransportMode.Webhook or TwitchEventSubTransportMode.ConduitWebhook);
    }

    [Theory]
    [InlineData("WebSocket", true, "https://panel.example.com", TwitchEventSubTransportMode.WebSocket, false)]
    [InlineData("Webhook", true, "https://panel.example.com", TwitchEventSubTransportMode.Webhook, false)]
    [InlineData("Webhook", true, "https://panel.example.com:8443", TwitchEventSubTransportMode.WebSocket, true)]
    [InlineData("Webhook", false, "https://panel.example.com", TwitchEventSubTransportMode.WebSocket, true)]
    [InlineData("ConduitWebSocket", true, null, TwitchEventSubTransportMode.ConduitWebSocket, false)]
    [InlineData("ConduitWebSocket", false, null, TwitchEventSubTransportMode.WebSocket, true)]
    [InlineData("ConduitWebhook", true, "https://panel.example.com:443", TwitchEventSubTransportMode.ConduitWebhook, false)]
    [InlineData("ConduitWebhook", true, null, TwitchEventSubTransportMode.WebSocket, true)]
    [InlineData("ConduitWebhook", false, "https://panel.example.com", TwitchEventSubTransportMode.WebSocket, true)]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Test verifies raw string URL validation including malformed/non-HTTPS values.")]
    [Trait("Member", "Resolve")]
    public void ResolveWhenRootOverrideProvidedEnforcesOrFallsBackCleanlyToWebSocket(
        string rootOverride,
        bool hasAppAccessToken,
        string? publicWebhookBaseUrl,
        TwitchEventSubTransportMode expectedMode,
        bool expectedFallback)
    {
        TwitchEventSubTransportResolver resolver = new();
        TwitchEventSubTransportResolution resolution = resolver.Resolve(new TwitchEventSubTransportContext(
            ClientId: "root-client",
            WorkspaceId: Guid.NewGuid(),
            IsInstanceApp: true,
            WorkspacesForClientId: 5,
            ActiveSourceNodes: 3,
            ShardingMode: ShardAssignmentMode.DynamicLease,
            TotalShards: 3,
            RootOverride: rootOverride,
            WorkspaceOverride: null,
            HasAppAccessToken: hasAppAccessToken,
            PublicWebhookBaseUrl: publicWebhookBaseUrl,
            HasExistingConduit: false,
            WorkspaceThreshold: 2));

        _ = resolution.Mode.Should().Be(expectedMode);
        _ = resolution.FellBackToWebSocket.Should().Be(expectedFallback);
        if (expectedFallback)
        {
            _ = resolution.FallbackReason.Should().NotBeNullOrWhiteSpace();
        }
    }

    [Theory]
    [InlineData("Auto", true, "https://panel.example.com", TwitchEventSubTransportMode.WebSocket, false)]
    [InlineData("WebSocket", true, "https://panel.example.com", TwitchEventSubTransportMode.WebSocket, false)]
    [InlineData("Webhook", true, "https://panel.example.com", TwitchEventSubTransportMode.Webhook, false)]
    [InlineData("Webhook", false, "https://panel.example.com", TwitchEventSubTransportMode.WebSocket, true)]
    [InlineData("Webhook", true, "http://panel.example.com", TwitchEventSubTransportMode.WebSocket, true)]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "Test verifies raw string URL validation including malformed/non-HTTPS values.")]
    [Trait("Member", "Resolve")]
    public void ResolveWhenSingleWorkspaceCustomOAuthAppIgnoresRootOverrideAndHonorsWorkspaceOverride(
        string workspaceOverride,
        bool hasAppAccessToken,
        string? publicWebhookBaseUrl,
        TwitchEventSubTransportMode expectedMode,
        bool expectedFallback)
    {
        TwitchEventSubTransportResolver resolver = new();
        TwitchEventSubTransportResolution resolution = resolver.Resolve(new TwitchEventSubTransportContext(
            ClientId: "custom-client",
            WorkspaceId: Guid.NewGuid(),
            IsInstanceApp: false,
            WorkspacesForClientId: 1,
            ActiveSourceNodes: 3,
            ShardingMode: ShardAssignmentMode.DynamicLease,
            TotalShards: 3,
            RootOverride: "ConduitWebhook",
            WorkspaceOverride: workspaceOverride,
            HasAppAccessToken: hasAppAccessToken,
            PublicWebhookBaseUrl: publicWebhookBaseUrl,
            HasExistingConduit: false,
            WorkspaceThreshold: 2));

        _ = resolution.Mode.Should().Be(expectedMode);
        _ = resolution.FellBackToWebSocket.Should().Be(expectedFallback);
        _ = resolution.UsesConduit.Should().BeFalse();
    }

    #endregion Resolve

    #region CallbackUrls

    [Fact]
    [Trait("Member", "BuildDirectWebhookCallbackUrl")]
    public void BuildWebhookCallbackUrlsValidateHttpsPort443AndComposeCanonicalPaths()
    {
        Guid workspaceId = Guid.NewGuid();
        Guid conduitId = Guid.NewGuid();

        _ = TwitchEventSubTransportResolver.BuildDirectWebhookCallbackUrl("https://bot.example.com/", workspaceId)
            .Should().Be($"https://bot.example.com/webhooks/twitch/eventsub/{workspaceId:D}");
        _ = TwitchEventSubTransportResolver.BuildConduitWebhookCallbackUrl("https://bot.example.com/sub/", conduitId.ToString("D"), "2")
            .Should().Be($"https://bot.example.com/sub/webhooks/twitch/conduit/{conduitId:D}/2");

        _ = TwitchEventSubTransportResolver.BuildDirectWebhookCallbackUrl("https://bot.example.com:8443", workspaceId).Should().BeNull();
        _ = TwitchEventSubTransportResolver.BuildDirectWebhookCallbackUrl("http://bot.example.com", workspaceId).Should().BeNull();
        _ = TwitchEventSubTransportResolver.BuildDirectWebhookCallbackUrl("https://bot.example.com?foo=bar", workspaceId).Should().BeNull();
    }

    #endregion CallbackUrls
}
