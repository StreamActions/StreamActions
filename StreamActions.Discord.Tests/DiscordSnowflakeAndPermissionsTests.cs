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
        _ = DiscordSnowflake.ComputeShardId(guildId, numShards).Should().Be(expectedShard);
        _ = DiscordSnowflake.ComputeShardId(guildId.ToString(System.Globalization.CultureInfo.InvariantCulture), numShards).Should().Be(expectedShard);
    }

    [Theory]
    [Trait("Member", "ComputeShardId")]
    [InlineData(0)]
    [InlineData(-2)]
    public void ComputeShardId_WhenNumShardsIsNonPositive_ThrowsArgumentOutOfRangeException(int numShards)
    {
        Action act = () => DiscordSnowflake.ComputeShardId(123456789012345678UL, numShards);
        _ = act.Should().Throw<ArgumentOutOfRangeException>().WithParameterName(nameof(numShards));
    }

    #endregion ComputeShardId

    #region GetTimestamp

    [Fact]
    [Trait("Member", "GetTimestamp")]
    public void GetTimestamp_WhenValidSnowflakeProvided_ExtractsTimestampAndInternalFields()
    {
        const ulong snowflake = 175928847299117063UL;
        DateTimeOffset expected = DateTimeOffset.FromUnixTimeMilliseconds((long)(snowflake >> 22) + DiscordSnowflake.DiscordEpochMilliseconds);

        _ = DiscordSnowflake.GetTimestamp(snowflake).Should().Be(expected);
        _ = DiscordSnowflake.GetTimestamp("175928847299117063").Should().Be(expected);
        _ = DiscordSnowflake.GetInternalWorkerId(snowflake).Should().Be((byte)((snowflake & 0x3E0000L) >> 17));
        _ = DiscordSnowflake.GetInternalProcessId(snowflake).Should().Be((byte)((snowflake & 0x1F000L) >> 12));
        _ = DiscordSnowflake.GetIncrement(snowflake).Should().Be((ushort)(snowflake & 0xFFFL));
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
        _ = DiscordSnowflake.IsValid(input).Should().Be(expectedValid);
        _ = DiscordSnowflake.TryParse(input, out ulong parsed).Should().Be(expectedValid);
        if (expectedValid)
        {
            _ = parsed.Should().BePositive();
            _ = DiscordSnowflake.Validate(input!).Should().Be(parsed);
        }
        else
        {
            Action act = () => DiscordSnowflake.Validate(input!);
            _ = act.Should().Throw<ArgumentException>();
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
        _ = json.Should().Contain(((ulong)role.Permissions.Value).ToString(System.Globalization.CultureInfo.InvariantCulture));

        DiscordRole? deserialized = JsonSerializer.Deserialize<DiscordRole>(json, DiscordApiConstants.SerializerOptions);
        _ = deserialized.Should().NotBeNull();
        _ = deserialized!.Permissions.Should().Be(role.Permissions);

        DiscordRole? fromNumeric = JsonSerializer.Deserialize<DiscordRole>("{\"id\":\"1\",\"permissions\":8}", DiscordApiConstants.SerializerOptions);
        _ = fromNumeric!.Permissions.Should().Be(DiscordPermissions.Administrator);

        DiscordRole? fromEmpty = JsonSerializer.Deserialize<DiscordRole>("{\"id\":\"1\",\"permissions\":\"\"}", DiscordApiConstants.SerializerOptions);
        _ = fromEmpty!.Permissions.Should().Be(DiscordPermissions.None);

        DiscordRole? fromNull = JsonSerializer.Deserialize<DiscordRole>("{\"id\":\"1\",\"permissions\":null}", DiscordApiConstants.SerializerOptions);
        _ = fromNull!.Permissions.Should().BeNull();

        Action invalidString = () => JsonSerializer.Deserialize<DiscordRole>("{\"id\":\"1\",\"permissions\":\"abc\"}", DiscordApiConstants.SerializerOptions);
        _ = invalidString.Should().Throw<JsonException>();

        Action invalidToken = () => JsonSerializer.Deserialize<DiscordRole>("{\"id\":\"1\",\"permissions\":true}", DiscordApiConstants.SerializerOptions);
        _ = invalidToken.Should().Throw<JsonException>();

        string nullJson = JsonSerializer.Serialize<DiscordPermissions?>(null, DiscordApiConstants.SerializerOptions);
        _ = nullJson.Should().Be("null");

        string nonNullJson = JsonSerializer.Serialize<DiscordPermissions?>(DiscordPermissions.ManageGuild, DiscordApiConstants.SerializerOptions);
        _ = nonNullJson.Should().Be("\"32\"");

        DiscordPermissions? readBack = JsonSerializer.Deserialize<DiscordPermissions?>("32", DiscordApiConstants.SerializerOptions);
        _ = readBack.Should().Be(DiscordPermissions.ManageGuild);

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
        _ = reader.Read(); // StartObject
        _ = reader.Read(); // PropertyName "a"
        _ = reader.Read(); // Null
        _ = nullableConverter.Read(ref reader, typeof(DiscordPermissions?), DiscordApiConstants.SerializerOptions).Should().BeNull();
        _ = reader.Read(); // PropertyName "b"
        _ = reader.Read(); // String
        _ = nullableConverter.Read(ref reader, typeof(DiscordPermissions?), DiscordApiConstants.SerializerOptions).Should().Be(DiscordPermissions.ManageRoles);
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
        _ = DiscordRoleHierarchy.CanManageRole(actorPos, targetPos, isOwner, hasManageRoles).Should().Be(expected);

        DiscordRole actorRole = new() { Id = "1", Position = actorPos };
        DiscordRole targetRole = new() { Id = "2", Position = targetPos };
        _ = DiscordRoleHierarchy.CanManageRole(actorRole, targetRole, isOwner, hasManageRoles).Should().Be(expected);
    }

    [Fact]
    [Trait("Member", "CanModerateMember")]
    public void CanModerateMemberAndHasPermission_EvaluatesHierarchyAndAdminBypass()
    {
        _ = DiscordRoleHierarchy.CanModerateMember(10, 5).Should().BeTrue();
        _ = DiscordRoleHierarchy.CanModerateMember(5, 5).Should().BeFalse();
        _ = DiscordRoleHierarchy.CanModerateMember(100, 1, actorIsGuildOwner: true, targetIsGuildOwner: true).Should().BeFalse();
        _ = DiscordRoleHierarchy.CanModerateMember(1, 50, actorIsGuildOwner: true, targetIsGuildOwner: false).Should().BeTrue();

        List<DiscordRole> guildRoles =
        [
            new() { Id = "10", Position = 2 },
            new() { Id = "20", Position = 7 },
            new() { Id = "30", Position = 12 }
        ];
        _ = DiscordRoleHierarchy.GetHighestRolePosition(guildRoles, ["10", "20"]).Should().Be(7);

        _ = DiscordRoleHierarchy.HasPermission(DiscordPermissions.Administrator, DiscordPermissions.BanMembers | DiscordPermissions.ManageGuild).Should().BeTrue();
        _ = DiscordRoleHierarchy.HasPermission(DiscordPermissions.SendMessages, DiscordPermissions.SendMessages | DiscordPermissions.EmbedLinks).Should().BeFalse();
        _ = DiscordRoleHierarchy.HasPermission(DiscordPermissions.SendMessages | DiscordPermissions.EmbedLinks, DiscordPermissions.SendMessages).Should().BeTrue();

        Action nullRole = () => DiscordRoleHierarchy.CanManageRole(null!, new DiscordRole());
        _ = nullRole.Should().Throw<ArgumentNullException>();
        Action nullTargetRole = () => DiscordRoleHierarchy.CanManageRole(new DiscordRole(), null!);
        _ = nullTargetRole.Should().Throw<ArgumentNullException>();
        Action nullGuildRoles = () => DiscordRoleHierarchy.GetHighestRolePosition(null!, []);
        _ = nullGuildRoles.Should().Throw<ArgumentNullException>();
        Action nullMemberRoles = () => DiscordRoleHierarchy.GetHighestRolePosition(guildRoles, null!);
        _ = nullMemberRoles.Should().Throw<ArgumentNullException>();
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
        _ = tokenText.Should().NotContain("secret-access-token").And.NotContain("secret-refresh-token").And.Contain("[REDACTED]");

        DiscordOAuthTokenResponse oauthResponse = new()
        {
            AccessToken = "oauth-secret-access",
            RefreshToken = "oauth-secret-refresh",
            TokenType = "Bearer",
            ExpiresInSeconds = 604800,
            Scope = "identify"
        };
        string oauthText = oauthResponse.ToString();
        _ = oauthText.Should().NotContain("oauth-secret-access").And.NotContain("oauth-secret-refresh").And.Contain("[REDACTED]");

        DiscordWebhook webhook = new()
        {
            Id = "12345",
            Token = "webhook-secret-token",
            Url = new Uri("https://discord.com/api/webhooks/12345/webhook-secret-token")
        };
        string webhookText = webhook.ToString();
        _ = webhookText.Should().NotContain("webhook-secret-token").And.Contain("[REDACTED]");

        DiscordInteraction interaction = new()
        {
            Id = "123",
            ApplicationId = "456",
            Token = "interaction-secret-token"
        };
        _ = interaction.ToString().Should().NotContain("interaction-secret-token").And.Contain("[REDACTED]");

        DiscordRestClientOptions restOptions = new() { Token = "bot-secret" };
        _ = restOptions.ToString().Should().NotContain("bot-secret").And.Contain("[REDACTED]");

        DiscordGatewayShardOptions shardOptions = new() { Token = "gateway-bot-secret" };
        _ = shardOptions.ToString().Should().NotContain("gateway-bot-secret").And.Contain("[REDACTED]");

        DiscordGatewayIdentifyPayload identify = new() { Token = "identify-secret", Shard = [0, 2] };
        _ = identify.ToString().Should().NotContain("identify-secret").And.Contain("[REDACTED]");

        DiscordGatewayResumePayload resume = new() { Token = "resume-secret", SessionId = "sess", Sequence = 5 };
        _ = resume.ToString().Should().NotContain("resume-secret").And.Contain("[REDACTED]");

        // Empty/default token records render [EMPTY] cleanly without exposing nulls.
        _ = new DiscordToken().ToString().Should().Contain("[EMPTY]");
        _ = new DiscordOAuthTokenResponse().ToString().Should().Contain("[EMPTY]");
        _ = new DiscordWebhook().ToString().Should().Contain("[EMPTY]");
        _ = new DiscordInteraction().ToString().Should().Contain("[EMPTY]");
        _ = new DiscordRestClientOptions().ToString().Should().Contain("[EMPTY]");
        _ = new DiscordGatewayShardOptions().ToString().Should().Contain("[EMPTY]");
        _ = new DiscordGatewayIdentifyPayload().ToString().Should().Contain("[EMPTY]");
        _ = new DiscordGatewayResumePayload().ToString().Should().Contain("[EMPTY]");

        DiscordToken emptyOAuth = DiscordToken.FromOAuthResponse(new DiscordOAuthTokenResponse());
        _ = emptyOAuth.ExpiresAtUtc.Should().BeNull();
        _ = emptyOAuth.Scopes.Should().BeNull();
    }

    #endregion PrintMembers

    #region DocParserAttributes

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void Assembly_ContainsAll20RequiredDocParserAttributes()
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
            "https://docs.discord.com/developers/topics/permissions",
            "https://docs.discord.com/developers/topics/threads"
        ];

        _ = attributes.Should().HaveCount(20);
        _ = attributes.Select(a => a.Uri).Should().BeEquivalentTo(expectedUrls);
        _ = attributes.Should().OnlyHaveUniqueItems(a => a.Uri);
        _ = attributes.Should().OnlyHaveUniqueItems(a => a.FriendlyName);
        _ = attributes.Should().OnlyContain(a => a.Parser == "discord/DiscordParser");
        _ = attributes.Where(a => a.IssueId == 282).Should().HaveCount(12);
        _ = attributes.Where(a => a.IssueId == 283).Should().HaveCount(3);
        _ = attributes.Where(a => a.IssueId == 284).Should().HaveCount(3);
        _ = attributes.Where(a => a.IssueId == 285).Should().HaveCount(2);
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
        _ = apiDefault.Should().NotBeNull();
        _ = apiMsg.Message.Should().Be("msg");
        _ = apiInner.InnerException.Should().BeOfType<InvalidOperationException>();
        DiscordApiException apiDetail = new(System.Net.HttpStatusCode.Forbidden, 50013, "Missing Permissions", "{}");
        _ = apiDetail.StatusCode.Should().Be(System.Net.HttpStatusCode.Forbidden);
        _ = apiDetail.DiscordCode.Should().Be(50013);
        _ = apiDetail.RawResponse.Should().Be("{}");

        DiscordGatewayException gwDefault = new();
        DiscordGatewayException gwMsg = new("gw");
        DiscordGatewayException gwInner = new("gw", new InvalidOperationException());
        _ = gwDefault.Should().NotBeNull();
        _ = gwMsg.Message.Should().Be("gw");
        _ = gwInner.InnerException.Should().BeOfType<InvalidOperationException>();
        DiscordGatewayException gwCode = new(4014, "Disallowed intents");
        _ = gwCode.CloseCode.Should().Be(4014);

        DiscordRateLimitException rlDefault = new();
        DiscordRateLimitException rlMsg = new("rl");
        DiscordRateLimitException rlInner = new("rl", new InvalidOperationException());
        _ = rlDefault.Should().NotBeNull();
        _ = rlMsg.Message.Should().Be("rl");
        _ = rlInner.InnerException.Should().BeOfType<InvalidOperationException>();
        DiscordRateLimitException rlDetail = new("rl", TimeSpan.FromSeconds(2), true);
        _ = rlDetail.RetryAfter.Should().Be(TimeSpan.FromSeconds(2));
        _ = rlDetail.IsGlobal.Should().BeTrue();
    }

    #endregion Exceptions
}
