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

using Microsoft.Extensions.Time.Testing;
using StreamActions.Common.Attributes;
using StreamActions.Discord.Exceptions;
using System.Reflection;
using System.Text.Json;

namespace StreamActions.Discord.Tests;

/// <summary>
/// Unit tests covering <see cref="DiscordSnowflake"/>, <see cref="DiscordPermissions"/>, <see cref="DiscordRoleHierarchy"/>, exception types, secret redaction, and <see cref="DocParserAttribute"/> coverage.
/// </summary>
public sealed class DiscordSnowflakeAndPermissionsTests
{
    #region ComputeShardId

    [Theory]
    [Trait("Member", "ComputeShardId")]
    [InlineData(175928847299117063UL, 4, 0)]
    [InlineData(80351110224678912UL, 8, 1)]
    [InlineData(12582912UL, 4, 3)]
    [InlineData(175928847299117063UL, 1, 0)]
    public void ComputeShardId_WithUlongAndStringGuildIds_ReturnsExpectedShard(ulong guildId, int numShards, int expectedShard)
    {
        DiscordSnowflake.ComputeShardId(guildId, numShards).Should().Be(expectedShard);
        DiscordSnowflake.ComputeShardId(guildId.ToString(System.Globalization.CultureInfo.InvariantCulture), numShards).Should().Be(expectedShard);
    }

    [Theory]
    [Trait("Member", "ComputeShardId")]
    [InlineData(0)]
    [InlineData(-2)]
    public void ComputeShardId_WhenNumShardsIsNonPositive_ThrowsArgumentOutOfRangeException(int numShards)
    {
        Action act = () => DiscordSnowflake.ComputeShardId(123456789012345678UL, numShards);
        act.Should().Throw<ArgumentOutOfRangeException>().WithParameterName(nameof(numShards));
    }

    #endregion ComputeShardId

    #region GetTimestamp

    [Fact]
    [Trait("Member", "GetTimestamp")]
    public void GetTimestamp_WhenValidSnowflakeProvided_ExtractsTimestampAndInternalFields()
    {
        const ulong snowflake = 175928847299117063UL;
        DateTimeOffset expected = DateTimeOffset.FromUnixTimeMilliseconds((long)(snowflake >> 22) + DiscordSnowflake.DiscordEpochMilliseconds);

        DiscordSnowflake.GetTimestamp(snowflake).Should().Be(expected);
        DiscordSnowflake.GetTimestamp("175928847299117063").Should().Be(expected);
        DiscordSnowflake.GetInternalWorkerId(snowflake).Should().Be((byte)((snowflake & 0x3E0000L) >> 17));
        DiscordSnowflake.GetInternalProcessId(snowflake).Should().Be((byte)((snowflake & 0x1F000L) >> 12));
        DiscordSnowflake.GetIncrement(snowflake).Should().Be((ushort)(snowflake & 0xFFFL));
    }

    #endregion GetTimestamp

    #region Validate

    [Theory]
    [Trait("Member", "Validate")]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("0", false)]
    [InlineData("not-a-snowflake", false)]
    [InlineData("-1", false)]
    [InlineData("123456789012345678", true)]
    public void IsValidAndTryParse_WithVariousInputs_ReturnsExpectedValidity(string? input, bool expectedValid)
    {
        DiscordSnowflake.IsValid(input).Should().Be(expectedValid);
        DiscordSnowflake.TryParse(input, out ulong parsed).Should().Be(expectedValid);
        if (expectedValid)
        {
            parsed.Should().BePositive();
            DiscordSnowflake.Validate(input!).Should().Be(parsed);
        }
        else
        {
            Action act = () => DiscordSnowflake.Validate(input!);
            act.Should().Throw<ArgumentException>();
        }
    }

    #endregion Validate

    #region DiscordPermissions

    [Fact]
    [Trait("Member", "DiscordPermissionsJsonConverter")]
    public void DiscordPermissionsSerialization_RoundTripsStringNumericEmptyAndNull()
    {
        DiscordRole role = new()
        {
            Id = "100",
            Permissions = DiscordPermissions.ManageGuild | DiscordPermissions.ModerateMembers | DiscordPermissions.ManageWebhooks
        };

        string json = JsonSerializer.Serialize(role, DiscordApiConstants.SerializerOptions);
        json.Should().Contain(((ulong)role.Permissions.Value).ToString(System.Globalization.CultureInfo.InvariantCulture));

        DiscordRole? deserialized = JsonSerializer.Deserialize<DiscordRole>(json, DiscordApiConstants.SerializerOptions);
        deserialized.Should().NotBeNull();
        deserialized!.Permissions.Should().Be(role.Permissions);

        DiscordRole? fromNumeric = JsonSerializer.Deserialize<DiscordRole>("{\"id\":\"1\",\"permissions\":8}", DiscordApiConstants.SerializerOptions);
        fromNumeric!.Permissions.Should().Be(DiscordPermissions.Administrator);

        DiscordRole? fromEmpty = JsonSerializer.Deserialize<DiscordRole>("{\"id\":\"1\",\"permissions\":\"\"}", DiscordApiConstants.SerializerOptions);
        fromEmpty!.Permissions.Should().Be(DiscordPermissions.None);

        DiscordRole? fromNull = JsonSerializer.Deserialize<DiscordRole>("{\"id\":\"1\",\"permissions\":null}", DiscordApiConstants.SerializerOptions);
        fromNull!.Permissions.Should().BeNull();

        Action invalidString = () => JsonSerializer.Deserialize<DiscordRole>("{\"id\":\"1\",\"permissions\":\"abc\"}", DiscordApiConstants.SerializerOptions);
        invalidString.Should().Throw<JsonException>();

        Action invalidToken = () => JsonSerializer.Deserialize<DiscordRole>("{\"id\":\"1\",\"permissions\":true}", DiscordApiConstants.SerializerOptions);
        invalidToken.Should().Throw<JsonException>();

        string nullJson = JsonSerializer.Serialize<DiscordPermissions?>(null, DiscordApiConstants.SerializerOptions);
        nullJson.Should().Be("null");

        string nonNullJson = JsonSerializer.Serialize<DiscordPermissions?>(DiscordPermissions.ManageGuild, DiscordApiConstants.SerializerOptions);
        nonNullJson.Should().Be("\"32\"");

        DiscordPermissions? readBack = JsonSerializer.Deserialize<DiscordPermissions?>("32", DiscordApiConstants.SerializerOptions);
        readBack.Should().Be(DiscordPermissions.ManageGuild);

        // Directly exercise nullable converter Read/Write for both null and non-null values.
        DiscordNullablePermissionsJsonConverter nullableConverter = new();
        using MemoryStream ms = new();
        using (Utf8JsonWriter writer = new(ms))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("a");
            nullableConverter.Write(writer, null, DiscordApiConstants.SerializerOptions);
            writer.WritePropertyName("b");
            nullableConverter.Write(writer, DiscordPermissions.ManageRoles, DiscordApiConstants.SerializerOptions);
            writer.WriteEndObject();
        }

        Utf8JsonReader reader = new(ms.ToArray());
        reader.Read(); // StartObject
        reader.Read(); // PropertyName "a"
        reader.Read(); // Null
        nullableConverter.Read(ref reader, typeof(DiscordPermissions?), DiscordApiConstants.SerializerOptions).Should().BeNull();
        reader.Read(); // PropertyName "b"
        reader.Read(); // String
        nullableConverter.Read(ref reader, typeof(DiscordPermissions?), DiscordApiConstants.SerializerOptions).Should().Be(DiscordPermissions.ManageRoles);
    }

    #endregion DiscordPermissions

    #region CanManageRole

    [Theory]
    [Trait("Member", "CanManageRole")]
    [InlineData(10, 5, false, true, true)]
    [InlineData(5, 5, false, true, false)]
    [InlineData(4, 5, false, true, false)]
    [InlineData(1, 99, true, false, true)]
    [InlineData(10, 5, false, false, false)]
    public void CanManageRole_WithPositionsAndOwnership_ReturnsExpectedResult(
        int actorPos,
        int targetPos,
        bool isOwner,
        bool hasManageRoles,
        bool expected)
    {
        DiscordRoleHierarchy.CanManageRole(actorPos, targetPos, isOwner, hasManageRoles).Should().Be(expected);

        DiscordRole actorRole = new() { Id = "1", Position = actorPos };
        DiscordRole targetRole = new() { Id = "2", Position = targetPos };
        DiscordRoleHierarchy.CanManageRole(actorRole, targetRole, isOwner, hasManageRoles).Should().Be(expected);
    }

    [Fact]
    [Trait("Member", "CanModerateMember")]
    public void CanModerateMemberAndHasPermission_EvaluatesHierarchyAndAdminBypass()
    {
        DiscordRoleHierarchy.CanModerateMember(10, 5).Should().BeTrue();
        DiscordRoleHierarchy.CanModerateMember(5, 5).Should().BeFalse();
        DiscordRoleHierarchy.CanModerateMember(100, 1, actorIsGuildOwner: true, targetIsGuildOwner: true).Should().BeFalse();
        DiscordRoleHierarchy.CanModerateMember(1, 50, actorIsGuildOwner: true, targetIsGuildOwner: false).Should().BeTrue();

        List<DiscordRole> guildRoles =
        [
            new() { Id = "10", Position = 2 },
            new() { Id = "20", Position = 7 },
            new() { Id = "30", Position = 12 }
        ];
        DiscordRoleHierarchy.GetHighestRolePosition(guildRoles, ["10", "20"]).Should().Be(7);

        DiscordRoleHierarchy.HasPermission(DiscordPermissions.Administrator, DiscordPermissions.BanMembers | DiscordPermissions.ManageGuild).Should().BeTrue();
        DiscordRoleHierarchy.HasPermission(DiscordPermissions.SendMessages, DiscordPermissions.SendMessages | DiscordPermissions.EmbedLinks).Should().BeFalse();
        DiscordRoleHierarchy.HasPermission(DiscordPermissions.SendMessages | DiscordPermissions.EmbedLinks, DiscordPermissions.SendMessages).Should().BeTrue();

        Action nullRole = () => DiscordRoleHierarchy.CanManageRole(null!, new DiscordRole());
        nullRole.Should().Throw<ArgumentNullException>();
        Action nullTargetRole = () => DiscordRoleHierarchy.CanManageRole(new DiscordRole(), null!);
        nullTargetRole.Should().Throw<ArgumentNullException>();
        Action nullGuildRoles = () => DiscordRoleHierarchy.GetHighestRolePosition(null!, []);
        nullGuildRoles.Should().Throw<ArgumentNullException>();
        Action nullMemberRoles = () => DiscordRoleHierarchy.GetHighestRolePosition(guildRoles, null!);
        nullMemberRoles.Should().Throw<ArgumentNullException>();
    }

    #endregion CanManageRole

    #region PrintMembers

    [Fact]
    [Trait("Member", "PrintMembers")]
    public void TokenAndCredentialRecords_ToString_RedactsSensitiveValues()
    {
        DiscordToken token = new()
        {
            AccessToken = "secret-access-token",
            RefreshToken = "secret-refresh-token",
            TokenType = "Bearer",
            AuthType = DiscordAuthTypes.Bearer,
            Scopes = ["identify", "bot"]
        };
        string tokenText = token.ToString();
        tokenText.Should().NotContain("secret-access-token").And.NotContain("secret-refresh-token").And.Contain("[REDACTED]");

        DiscordOAuthTokenResponse oauthResponse = new()
        {
            AccessToken = "oauth-secret-access",
            RefreshToken = "oauth-secret-refresh",
            TokenType = "Bearer",
            ExpiresInSeconds = 604800,
            Scope = "identify"
        };
        string oauthText = oauthResponse.ToString();
        oauthText.Should().NotContain("oauth-secret-access").And.NotContain("oauth-secret-refresh").And.Contain("[REDACTED]");

        DiscordWebhook webhook = new()
        {
            Id = "12345",
            Token = "webhook-secret-token",
            Url = new Uri("https://discord.com/api/webhooks/12345/webhook-secret-token")
        };
        string webhookText = webhook.ToString();
        webhookText.Should().NotContain("webhook-secret-token").And.Contain("[REDACTED]");

        DiscordInteraction interaction = new()
        {
            Id = "123",
            ApplicationId = "456",
            Token = "interaction-secret-token"
        };
        interaction.ToString().Should().NotContain("interaction-secret-token").And.Contain("[REDACTED]");

        DiscordRestClientOptions restOptions = new() { Token = "bot-secret" };
        restOptions.ToString().Should().NotContain("bot-secret").And.Contain("[REDACTED]");

        DiscordGatewayShardOptions shardOptions = new() { Token = "gateway-bot-secret" };
        shardOptions.ToString().Should().NotContain("gateway-bot-secret").And.Contain("[REDACTED]");

        DiscordGatewayIdentifyPayload identify = new() { Token = "identify-secret", Shard = [0, 2] };
        identify.ToString().Should().NotContain("identify-secret").And.Contain("[REDACTED]");

        DiscordGatewayResumePayload resume = new() { Token = "resume-secret", SessionId = "sess", Sequence = 5 };
        resume.ToString().Should().NotContain("resume-secret").And.Contain("[REDACTED]");

        // Empty/default token records render [EMPTY] cleanly without exposing nulls.
        new DiscordToken().ToString().Should().Contain("[EMPTY]");
        new DiscordOAuthTokenResponse().ToString().Should().Contain("[EMPTY]");
        new DiscordWebhook().ToString().Should().Contain("[EMPTY]");
        new DiscordInteraction().ToString().Should().Contain("[EMPTY]");
        new DiscordRestClientOptions().ToString().Should().Contain("[EMPTY]");
        new DiscordGatewayShardOptions().ToString().Should().Contain("[EMPTY]");
        new DiscordGatewayIdentifyPayload().ToString().Should().Contain("[EMPTY]");
        new DiscordGatewayResumePayload().ToString().Should().Contain("[EMPTY]");

        DiscordToken emptyOAuth = DiscordToken.FromOAuthResponse(new DiscordOAuthTokenResponse());
        emptyOAuth.ExpiresAtUtc.Should().BeNull();
        emptyOAuth.Scopes.Should().BeNull();
    }

    #endregion PrintMembers

    #region DocParserAttributes

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void Assembly_ContainsAll19RequiredDocParserAttributes()
    {
        Assembly discordAssembly = typeof(DiscordApiConstants).Assembly;
        List<DocParserAttribute> attributes = [.. discordAssembly
            .GetTypes()
            .Where(t => t.IsClass)
            .SelectMany(t => t.GetCustomAttributes<DocParserAttribute>(inherit: false))];

        string[] expectedUrls =
        [
            "https://docs.discord.com/developers/reference",
            "https://docs.discord.com/developers/topics/rate-limits",
            "https://docs.discord.com/developers/resources/channel",
            "https://docs.discord.com/developers/resources/message",
            "https://docs.discord.com/developers/resources/guild",
            "https://docs.discord.com/developers/resources/auto-moderation",
            "https://docs.discord.com/developers/resources/audit-log",
            "https://docs.discord.com/developers/resources/webhook",
            "https://docs.discord.com/developers/resources/user",
            "https://docs.discord.com/developers/resources/voice",
            "https://docs.discord.com/developers/resources/emoji",
            "https://docs.discord.com/developers/events/gateway",
            "https://docs.discord.com/developers/events/gateway-events",
            "https://docs.discord.com/developers/topics/opcodes-and-status-codes",
            "https://docs.discord.com/developers/interactions/application-commands",
            "https://docs.discord.com/developers/interactions/receiving-and-responding",
            "https://docs.discord.com/developers/components/reference",
            "https://docs.discord.com/developers/topics/oauth2",
            "https://docs.discord.com/developers/topics/permissions"
        ];

        attributes.Should().HaveCount(19);
        attributes.Select(a => a.Uri).Should().BeEquivalentTo(expectedUrls);
        attributes.Should().OnlyContain(a => a.Parser == "discord/DiscordParser");
        attributes.Where(a => a.IssueId == 282).Should().HaveCount(11);
        attributes.Where(a => a.IssueId == 283).Should().HaveCount(3);
        attributes.Where(a => a.IssueId == 284).Should().HaveCount(3);
        attributes.Where(a => a.IssueId == 285).Should().HaveCount(2);
    }

    #endregion DocParserAttributes

    #region Exceptions

    [Fact]
    [Trait("Member", "Exceptions")]
    public void Exceptions_StandardAndCustomConstructors_PreserveMetadata()
    {
        DiscordApiException apiDefault = new();
        DiscordApiException apiMsg = new("msg");
        DiscordApiException apiInner = new("msg", new InvalidOperationException());
        apiDefault.Should().NotBeNull();
        apiMsg.Message.Should().Be("msg");
        apiInner.InnerException.Should().BeOfType<InvalidOperationException>();
        DiscordApiException apiDetail = new(System.Net.HttpStatusCode.Forbidden, 50013, "Missing Permissions", "{}");
        apiDetail.StatusCode.Should().Be(System.Net.HttpStatusCode.Forbidden);
        apiDetail.DiscordCode.Should().Be(50013);
        apiDetail.RawResponse.Should().Be("{}");

        DiscordGatewayException gwDefault = new();
        DiscordGatewayException gwMsg = new("gw");
        DiscordGatewayException gwInner = new("gw", new InvalidOperationException());
        gwDefault.Should().NotBeNull();
        gwMsg.Message.Should().Be("gw");
        gwInner.InnerException.Should().BeOfType<InvalidOperationException>();
        DiscordGatewayException gwCode = new(4014, "Disallowed intents");
        gwCode.CloseCode.Should().Be(4014);

        DiscordRateLimitException rlDefault = new();
        DiscordRateLimitException rlMsg = new("rl");
        DiscordRateLimitException rlInner = new("rl", new InvalidOperationException());
        rlDefault.Should().NotBeNull();
        rlMsg.Message.Should().Be("rl");
        rlInner.InnerException.Should().BeOfType<InvalidOperationException>();
        DiscordRateLimitException rlDetail = new("rl", TimeSpan.FromSeconds(2), true);
        rlDetail.RetryAfter.Should().Be(TimeSpan.FromSeconds(2));
        rlDetail.IsGlobal.Should().BeTrue();
    }

    #endregion Exceptions
}
