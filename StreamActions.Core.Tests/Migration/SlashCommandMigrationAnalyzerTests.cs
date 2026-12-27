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

using FluentAssertions;
using StreamActions.Core.Migration;
using Xunit;

namespace StreamActions.Core.Tests.Migration;

/// <summary>
/// Unit tests for <see cref="SlashCommandMigrationAnalyzer"/> covering safe <c>/me</c>
/// and privileged Twitch, YouTube, and Discord slash commands.
/// </summary>
public sealed class SlashCommandMigrationAnalyzerTests
{
    #region Analyze

    /// <summary>
    /// Verifies that safe <c>/me</c> commands are preserved transparently without warnings on every platform.
    /// </summary>
    /// <param name="platformId">Platform identifier under test.</param>
    /// <param name="template">Sample <c>/me</c> template text.</param>
    [Theory]
    [Trait("Member", "Analyze")]
    [InlineData("twitch", "/me hugs {target}!")]
    [InlineData("youtube", "/ME waves to chat")]
    [InlineData("discord", "/me celebrates")]
    public void AnalyzeWhenSafeMeCommandProvidedReturnsSafeWithNoWarning(string platformId, string template)
    {
        SlashCommandMigrationAnalyzer analyzer = new();

        SlashCommandAnalysisResult result = analyzer.Analyze(template, platformId, "command:hug");

        _ = result.IsSlashCommand.Should().BeTrue();
        _ = result.IsSafeSlashCommand.Should().BeTrue();
        _ = result.IsPrivileged.Should().BeFalse();
        _ = result.SlashCommand.Should().Be("/me");
        _ = result.PlatformActionBlock.Should().BeNull();
        _ = result.Diagnostic.Should().BeNull();
    }

    /// <summary>
    /// Verifies that all Twitch privileged slash commands map to the expected Action Block IDs, permission keys, and broadcaster-only flags.
    /// </summary>
    /// <param name="template">Command template text.</param>
    /// <param name="expectedActionId">Expected mapped Action Block action ID.</param>
    /// <param name="expectedPermissionKey">Expected required permission key.</param>
    /// <param name="expectedBroadcasterOnly">Expected broadcaster-only flag.</param>
    [Theory]
    [Trait("Member", "Analyze")]
    [InlineData("/ban {1} spam", "twitch.api.moderation.ban_user", "action.twitch.moderation.ban_user", false)]
    [InlineData("/timeout {1} 600 chill", "twitch.api.moderation.ban_user", "action.twitch.moderation.ban_user", false)]
    [InlineData("/unban {1}", "twitch.api.moderation.unban_user", "action.twitch.moderation.unban_user", false)]
    [InlineData("/untimeout {1}", "twitch.api.moderation.unban_user", "action.twitch.moderation.unban_user", false)]
    [InlineData("/warn {1} language", "twitch.api.moderation.warn_user", "action.twitch.moderation.warn_user", false)]
    [InlineData("/clear", "twitch.api.moderation.delete_messages", "action.twitch.moderation.delete_messages", false)]
    [InlineData("/delete msg123", "twitch.api.moderation.delete_messages", "action.twitch.moderation.delete_messages", false)]
    [InlineData("/announce Welcome!", "twitch.api.chat.announce", "action.twitch.chat.announce", false)]
    [InlineData("/announceblue Info!", "twitch.api.chat.announce", "action.twitch.chat.announce", false)]
    [InlineData("/announcegreen Go!", "twitch.api.chat.announce", "action.twitch.chat.announce", false)]
    [InlineData("/announceorange Alert!", "twitch.api.chat.announce", "action.twitch.chat.announce", false)]
    [InlineData("/announcepurple Hype!", "twitch.api.chat.announce", "action.twitch.chat.announce", false)]
    [InlineData("/shoutout {1}", "twitch.api.chat.send_shoutout", "action.twitch.chat.send_shoutout", false)]
    [InlineData("/slow 15", "twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false)]
    [InlineData("/slowoff", "twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false)]
    [InlineData("/followers 10", "twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false)]
    [InlineData("/followersoff", "twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false)]
    [InlineData("/subscribers", "twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false)]
    [InlineData("/subscribersoff", "twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false)]
    [InlineData("/emoteonly", "twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false)]
    [InlineData("/emoteonlyoff", "twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false)]
    [InlineData("/uniquechat", "twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false)]
    [InlineData("/uniquechatoff", "twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false)]
    [InlineData("/r9kbeta", "twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false)]
    [InlineData("/r9kbetaoff", "twitch.api.chat.update_settings", "action.twitch.chat.update_settings", false)]
    [InlineData("/shield", "twitch.api.moderation.update_shield_mode", "action.twitch.moderation.update_shield_mode", false)]
    [InlineData("/shieldoff", "twitch.api.moderation.update_shield_mode", "action.twitch.moderation.update_shield_mode", false)]
    [InlineData("/marker Boss defeated", "twitch.api.streams.create_marker", "action.twitch.streams.create_marker", false)]
    [InlineData("/raid {1}", "twitch.api.raids.start", "action.twitch.raids.start", true)]
    [InlineData("/unraid", "twitch.api.raids.cancel", "action.twitch.raids.cancel", true)]
    [InlineData("/commercial 60", "twitch.api.ads.start_commercial", "action.twitch.ads.start_commercial", true)]
    [InlineData("/vip {1}", "twitch.api.channels.add_vip", "action.twitch.channels.add_vip", true)]
    [InlineData("/unvip {1}", "twitch.api.channels.remove_vip", "action.twitch.channels.remove_vip", true)]
    [InlineData("/mod {1}", "twitch.api.moderation.add_moderator", "action.twitch.moderation.add_moderator", true)]
    [InlineData("/unmod {1}", "twitch.api.moderation.remove_moderator", "action.twitch.moderation.remove_moderator", true)]
    public void AnalyzeWhenTwitchPrivilegedSlashCommandProvidedReturnsTypedMappingAndDiagnostic(
        string template,
        string expectedActionId,
        string expectedPermissionKey,
        bool expectedBroadcasterOnly)
    {
        SlashCommandMigrationAnalyzer analyzer = new();

        SlashCommandAnalysisResult result = analyzer.Analyze(template, "twitch", "command:test");

        _ = result.IsPrivileged.Should().BeTrue();
        _ = result.ActionId.Should().Be(expectedActionId);
        _ = result.RequiredPermissionKey.Should().Be(expectedPermissionKey);
        _ = result.BroadcasterOnly.Should().Be(expectedBroadcasterOnly);
        _ = result.PlatformActionBlock.Should().NotBeNull();
        _ = result.PlatformActionBlock.ActionId.Should().Be(expectedActionId);
        _ = result.ScopedSendMessageBlock.Should().NotBeNull();
        _ = result.ScopedSendMessageBlock.TargetScope.Should().Be(OutboundTargetScope.SpecificPlatform);
        _ = result.ScopedSendMessageBlock.PlatformId.Should().Be("twitch");
        _ = result.Diagnostic.Should().NotBeNull();
        _ = result.Diagnostic.Code.Should().Be(BotMigrationDiagnosticCode.PrivilegedSlashCommand);
        _ = result.Diagnostic.Severity.Should().Be(MigrationDiagnosticSeverity.Warning);
    }

    /// <summary>
    /// Verifies YouTube privileged slash command detection and permission mappings.
    /// </summary>
    /// <param name="template">Template text.</param>
    /// <param name="expectedActionId">Expected Action Block action ID.</param>
    /// <param name="expectedPermissionKey">Expected required permission key.</param>
    [Theory]
    [Trait("Member", "Analyze")]
    [InlineData("/timeout {1} 300", "youtube.api.moderation.timeout_user", "action.youtube.moderation.timeout")]
    [InlineData("/ban {1} spam", "youtube.api.moderation.ban_user", "action.youtube.moderation.ban")]
    [InlineData("/unban {1}", "youtube.api.moderation.unban_user", "action.youtube.moderation.unban")]
    [InlineData("/delete msg1", "youtube.api.chat.delete_message", "action.youtube.chat.delete")]
    public void AnalyzeWhenYouTubePrivilegedSlashCommandProvidedReturnsExpectedMapping(
        string template,
        string expectedActionId,
        string expectedPermissionKey)
    {
        SlashCommandMigrationAnalyzer analyzer = new();

        SlashCommandAnalysisResult result = analyzer.Analyze(template, "youtube");

        _ = result.IsPrivileged.Should().BeTrue();
        _ = result.ActionId.Should().Be(expectedActionId);
        _ = result.RequiredPermissionKey.Should().Be(expectedPermissionKey);
        _ = result.BroadcasterOnly.Should().BeFalse();
        _ = result.ScopedSendMessageBlock!.PlatformId.Should().Be("youtube");
        _ = result.Diagnostic!.Code.Should().Be(BotMigrationDiagnosticCode.PrivilegedSlashCommand);
    }

    /// <summary>
    /// Verifies Discord privileged slash command detection including <c>/role</c> add and remove variants.
    /// </summary>
    /// <param name="template">Template text.</param>
    /// <param name="expectedActionId">Expected Action Block action ID.</param>
    /// <param name="expectedPermissionKey">Expected required permission key.</param>
    [Theory]
    [Trait("Member", "Analyze")]
    [InlineData("/timeout @alice 600", "discord.timeout_member", "action.discord.timeout")]
    [InlineData("/ban @alice bye", "discord.ban_member", "action.discord.ban")]
    [InlineData("/unban @alice", "discord.unban_member", "action.discord.unban")]
    [InlineData("/kick @alice rule", "discord.kick_member", "action.discord.kick")]
    [InlineData("/purge 20", "discord.purge_messages", "action.discord.purge")]
    [InlineData("/slowmode 10", "discord.set_slowmode", "action.discord.slowmode")]
    [InlineData("/role add @alice 12345", "discord.add_role", "action.discord.add_role")]
    [InlineData("/role remove @alice 12345", "discord.remove_role", "action.discord.remove_role")]
    public void AnalyzeWhenDiscordPrivilegedSlashCommandProvidedReturnsExpectedMapping(
        string template,
        string expectedActionId,
        string expectedPermissionKey)
    {
        SlashCommandMigrationAnalyzer analyzer = new();

        SlashCommandAnalysisResult result = analyzer.Analyze(template, "discord");

        _ = result.IsPrivileged.Should().BeTrue();
        _ = result.ActionId.Should().Be(expectedActionId);
        _ = result.RequiredPermissionKey.Should().Be(expectedPermissionKey);
        _ = result.ScopedSendMessageBlock!.PlatformId.Should().Be("discord");
        _ = result.Diagnostic!.Code.Should().Be(BotMigrationDiagnosticCode.PrivilegedSlashCommand);
    }

    /// <summary>
    /// Verifies that ordinary text without a leading slash is neither a slash command nor privileged.
    /// </summary>
    [Fact]
    [Trait("Member", "Analyze")]
    public void AnalyzeWhenPlainTextProvidedReturnsNotSlashCommand()
    {
        SlashCommandMigrationAnalyzer analyzer = new();

        SlashCommandAnalysisResult result = analyzer.Analyze("Hello {sender}!", "twitch");

        _ = result.IsSlashCommand.Should().BeFalse();
        _ = result.IsSafeSlashCommand.Should().BeFalse();
        _ = result.IsPrivileged.Should().BeFalse();
        _ = result.Diagnostic.Should().BeNull();
    }

    #endregion Analyze
}
