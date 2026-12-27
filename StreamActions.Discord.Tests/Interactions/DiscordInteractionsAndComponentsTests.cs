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
using StreamActions.Discord.Tests.Infrastructure;
using System.Text.Json;

namespace StreamActions.Discord.Tests.Interactions;

/// <summary>
/// Offline integration and serialization tests for <see cref="DiscordInteractionsClient"/>, <see cref="DiscordInteractionLifecycle"/>, embeds, and polymorphic <see cref="DiscordMessageComponent"/> types.
/// </summary>
public sealed class DiscordInteractionsAndComponentsTests : IClassFixture<DiscordKestrelServerFixture>
{
    #region Private Fields

    /// <summary>
    /// Shared Kestrel loopback server fixture.
    /// </summary>
    private readonly DiscordKestrelServerFixture _server;

    /// <summary>
    /// Sample application snowflake ID.
    /// </summary>
    private const string ApplicationId = "100000000000000010";

    /// <summary>
    /// Sample guild snowflake ID.
    /// </summary>
    private const string GuildId = "200000000000000020";

    /// <summary>
    /// Sample command snowflake ID.
    /// </summary>
    private const string CommandId = "300000000000000030";

    /// <summary>
    /// Sample interaction snowflake ID.
    /// </summary>
    private const string InteractionId = "400000000000000040";

    /// <summary>
    /// Sample follow-up message snowflake ID.
    /// </summary>
    private const string MessageId = "500000000000000050";

    #endregion Private Fields

    #region Public Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordInteractionsAndComponentsTests"/> class.
    /// </summary>
    /// <param name="server">The Kestrel loopback server fixture.</param>
    public DiscordInteractionsAndComponentsTests(DiscordKestrelServerFixture server)
    {
        this._server = server;
        this._server.Reset();
    }

    #endregion Public Constructors

    #region GuildApplicationCommands

    [Fact]
    [Trait("Member", "BulkOverwriteGuildCommandsAsync")]
    public async Task GuildCommandCrud_SupportsAllTypedOptionsAndSubcommands()
    {
        this._server.MapJson("PUT", $"/api/v10/applications/{ApplicationId}/guilds/{GuildId}/commands", 200, new[]
        {
            new { id = CommandId, application_id = ApplicationId, guild_id = GuildId, name = "clip", type = 1, description = "Manage stream clips" }
        });
        this._server.MapJson("POST", $"/api/v10/applications/{ApplicationId}/guilds/{GuildId}/commands", 201, new
        {
            id = CommandId,
            application_id = ApplicationId,
            guild_id = GuildId,
            name = "timeout",
            type = 1,
            description = "Timeout user"
        });
        this._server.MapJson("GET", $"/api/v10/applications/{ApplicationId}/guilds/{GuildId}/commands", 200, new[]
        {
            new { id = CommandId, application_id = ApplicationId, guild_id = GuildId, name = "timeout", type = 1, description = "Timeout user" }
        });
        this._server.MapJson("DELETE", $"/api/v10/applications/{ApplicationId}/guilds/{GuildId}/commands/{CommandId}", 204);

        using DiscordRestClient rest = this._server.CreateRestClient();
        DiscordInteractionsClient client = new(rest);

        DiscordCreateApplicationCommandRequest complexCommand = new()
        {
            Name = "clip",
            Description = "Manage stream clips",
            Type = DiscordApplicationCommand.DiscordApplicationCommandTypes.ChatInput,
            DefaultMemberPermissions = DiscordPermissions.ManageMessages,
            Options =
            [
                new DiscordApplicationCommandOption
                {
                    Type = DiscordApplicationCommandOption.DiscordApplicationCommandOptionTypes.SubCommandGroup,
                    Name = "admin",
                    Description = "Admin subcommands",
                    Options =
                    [
                        new DiscordApplicationCommandOption
                        {
                            Type = DiscordApplicationCommandOption.DiscordApplicationCommandOptionTypes.SubCommand,
                            Name = "create",
                            Description = "Create clip",
                            Options =
                            [
                                new DiscordApplicationCommandOption
                                {
                                    Type = DiscordApplicationCommandOption.DiscordApplicationCommandOptionTypes.String,
                                    Name = "title",
                                    Description = "Clip title",
                                    Autocomplete = true,
                                    Required = true,
                                    MinLength = 1,
                                    MaxLength = 100
                                },
                                new DiscordApplicationCommandOption
                                {
                                    Type = DiscordApplicationCommandOption.DiscordApplicationCommandOptionTypes.Integer,
                                    Name = "duration",
                                    Description = "Seconds",
                                    MinValue = 5,
                                    MaxValue = 60
                                },
                                new DiscordApplicationCommandOption { Type = DiscordApplicationCommandOption.DiscordApplicationCommandOptionTypes.Boolean, Name = "public", Description = "Public" },
                                new DiscordApplicationCommandOption { Type = DiscordApplicationCommandOption.DiscordApplicationCommandOptionTypes.User, Name = "creator", Description = "Creator" },
                                new DiscordApplicationCommandOption
                                {
                                    Type = DiscordApplicationCommandOption.DiscordApplicationCommandOptionTypes.Channel,
                                    Name = "target_channel",
                                    Description = "Channel",
                                    ChannelTypes = [DiscordChannel.DiscordChannelTypes.GuildText]
                                },
                                new DiscordApplicationCommandOption { Type = DiscordApplicationCommandOption.DiscordApplicationCommandOptionTypes.Role, Name = "ping_role", Description = "Role" },
                                new DiscordApplicationCommandOption { Type = DiscordApplicationCommandOption.DiscordApplicationCommandOptionTypes.Attachment, Name = "thumbnail", Description = "Image" }
                            ]
                        }
                    ]
                }
            ]
        };

        IReadOnlyList<DiscordApplicationCommand> overwritten = await client.BulkOverwriteGuildCommandsAsync(ApplicationId, GuildId, [complexCommand]);
        overwritten.Should().ContainSingle().Which.Id.Should().Be(CommandId);
        this._server.LastRequest!.Body.Should().Contain("\"autocomplete\":true");

        DiscordApplicationCommand created = await client.CreateGuildCommandAsync(ApplicationId, GuildId, new DiscordCreateApplicationCommandRequest
        {
            Name = "timeout",
            Description = "Timeout user",
            Type = DiscordApplicationCommand.DiscordApplicationCommandTypes.ChatInput
        });
        created.Name.Should().Be("timeout");

        IReadOnlyList<DiscordApplicationCommand> listed = await client.GetGuildCommandsAsync(ApplicationId, GuildId, withLocalizations: true);
        listed.Should().ContainSingle();
        this._server.LastRequest!.Query["with_localizations"].ToString().Should().Be("true");

        _ = await client.GetGuildCommandsAsync(ApplicationId, GuildId, withLocalizations: false);

        await client.DeleteGuildCommandAsync(ApplicationId, GuildId, CommandId);
    }

    #endregion GuildApplicationCommands

    #region InteractionLifecycle

    [Fact]
    [Trait("Member", "ExecuteWithDeferredAckAsync")]
    public async Task InteractionLifecycle_DeferredAckEditOriginalAndFollowup_ExecuteFullFlow()
    {
        const string interactionToken = "interaction-tok-1";
        this._server.MapJson("POST", $"/api/v10/interactions/{InteractionId}/{interactionToken}/callback", 204);
        this._server.MapJson("PATCH", $"/api/v10/webhooks/{ApplicationId}/{interactionToken}/messages/@original", 200, new
        {
            id = MessageId,
            content = "Completed async work!",
            flags = (int)DiscordMessageFlags.Ephemeral
        });
        this._server.MapJson("POST", $"/api/v10/webhooks/{ApplicationId}/{interactionToken}", 200, new
        {
            id = "500000000000000051",
            content = "Follow-up message"
        });
        this._server.MapJson("PATCH", $"/api/v10/webhooks/{ApplicationId}/{interactionToken}/messages/500000000000000051", 200, new
        {
            id = "500000000000000051",
            content = "Edited follow-up"
        });
        this._server.MapJson("DELETE", $"/api/v10/webhooks/{ApplicationId}/{interactionToken}/messages/500000000000000051", 204);
        this._server.MapJson("DELETE", $"/api/v10/webhooks/{ApplicationId}/{interactionToken}/messages/@original", 204);

        using DiscordRestClient rest = this._server.CreateRestClient();
        DiscordInteractionsClient client = new(rest);
        FakeTimeProvider clock = new();

        DiscordInteraction interaction = new()
        {
            Id = InteractionId,
            ApplicationId = ApplicationId,
            Token = interactionToken,
            Type = DiscordInteraction.DiscordInteractionTypes.ApplicationCommand
        };

        DiscordInteractionLifecycle lifecycle = new(client, interaction, timeProvider: clock);

        DiscordMessage finalOriginal = await lifecycle.ExecuteWithDeferredAckAsync(
            _ => Task.FromResult(new DiscordEditWebhookMessageRequest
            {
                Content = "Completed async work!",
                Embeds = [new DiscordEmbed { Title = "Done", Color = 0x57F287 }]
            }),
            ephemeral: true);

        lifecycle.HasAcknowledged.Should().BeTrue();
        lifecycle.IsDeferred.Should().BeTrue();
        finalOriginal.Content.Should().Be("Completed async work!");

        // First callback must have been type 5 (DeferredChannelMessageWithSource) with Ephemeral flag (1 << 6 = 64).
        RecordedDiscordHttpRequest callbackReq = this._server.RecordedRequests.First(r => r.Path.EndsWith("/callback", StringComparison.Ordinal));
        callbackReq.Body.Should().Contain("\"type\":5").And.Contain("\"flags\":64");

        DiscordMessage followup = await lifecycle.SendFollowupAsync(new DiscordExecuteWebhookRequest
        {
            Content = "Follow-up message",
            Flags = DiscordMessageFlags.Ephemeral
        });
        followup.Id.Should().Be("500000000000000051");

        DiscordMessage editedFollowup = await lifecycle.EditFollowupAsync(followup.Id!, new DiscordEditWebhookMessageRequest { Content = "Edited follow-up" });
        editedFollowup.Content.Should().Be("Edited follow-up");

        await lifecycle.DeleteFollowupAsync(followup.Id!);
        await lifecycle.DeleteOriginalAsync();

        // Double acknowledgement must throw.
        Func<Task> doubleAck = () => lifecycle.DeferAsync();
        await doubleAck.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    [Trait("Member", "RespondImmediateAsync")]
    public async Task InteractionLifecycle_ImmediateUpdateAutocompleteAndDeadlineExpiry_WorkAsExpected()
    {
        const string token = "tok-2";
        this._server.MapJson("POST", $"/api/v10/interactions/{InteractionId}/{token}/callback", 204);

        using DiscordRestClient rest = this._server.CreateRestClient();
        DiscordInteractionsClient client = new(rest);
        FakeTimeProvider clock = new();

        DiscordInteraction interaction = new() { Id = InteractionId, ApplicationId = ApplicationId, Token = token };

        // Immediate type 4
        DiscordInteractionLifecycle immediate = new(client, interaction, timeProvider: clock);
        await immediate.RespondImmediateAsync(new DiscordInteractionCallbackData { Content = "Pong!", Flags = DiscordMessageFlags.Ephemeral });
        this._server.LastRequest!.Body.Should().Contain("\"type\":4");

        // Component DeferUpdate type 6
        DiscordInteractionLifecycle deferUpdate = new(client, interaction, timeProvider: clock);
        await deferUpdate.DeferUpdateAsync();
        this._server.LastRequest!.Body.Should().Contain("\"type\":6");

        // Component UpdateMessage type 7
        DiscordInteractionLifecycle updateMsg = new(client, interaction, timeProvider: clock);
        await updateMsg.UpdateMessageAsync(new DiscordInteractionCallbackData { Content = "Updated!" });
        this._server.LastRequest!.Body.Should().Contain("\"type\":7");

        // Autocomplete type 8
        DiscordInteractionLifecycle autocomplete = new(client, interaction, timeProvider: clock);
        await autocomplete.RespondAutocompleteAsync([new DiscordApplicationCommandOptionChoice { Name = "Choice A", Value = "a" }]);
        this._server.LastRequest!.Body.Should().Contain("\"type\":8").And.Contain("Choice A");

        // Expired 3-second deadline
        DiscordInteractionLifecycle expired = new(client, interaction, timeProvider: clock);
        clock.Advance(TimeSpan.FromSeconds(3.5));
        expired.IsAckDeadlineExceeded.Should().BeTrue();
        Func<Task> lateAck = () => expired.DeferAsync();
        await lateAck.Should().ThrowAsync<InvalidOperationException>().WithMessage("*3-second*");

        // DeferAsync(ephemeral: false) and SendFollowupAsync before ack guard
        DiscordInteractionLifecycle nonEphemeral = new(client, interaction, timeProvider: clock);
        Func<Task> prematureFollowup = () => nonEphemeral.SendFollowupAsync(new DiscordExecuteWebhookRequest { Content = "hi" });
        await prematureFollowup.Should().ThrowAsync<InvalidOperationException>();
        await nonEphemeral.DeferAsync(ephemeral: false);
        nonEphemeral.IsAckDeadlineExceeded.Should().BeFalse();

        // Lifecycle constructor guards & blank interactionToken guards
        Action missingApp = () => _ = new DiscordInteractionLifecycle(client, new DiscordInteraction { Id = InteractionId, Token = token });
        missingApp.Should().Throw<ArgumentNullException>();
        Action missingId = () => _ = new DiscordInteractionLifecycle(client, new DiscordInteraction { ApplicationId = ApplicationId, Token = token });
        missingId.Should().Throw<ArgumentNullException>();
        Action missingToken = () => _ = new DiscordInteractionLifecycle(client, new DiscordInteraction { ApplicationId = ApplicationId, Id = InteractionId });
        missingToken.Should().Throw<ArgumentNullException>();

        Func<Task> blankCb = () => client.CreateInteractionResponseAsync(InteractionId, " ", new DiscordInteractionResponse());
        await blankCb.Should().ThrowAsync<ArgumentNullException>();
        Func<Task> blankEditOrig = () => client.EditOriginalInteractionResponseAsync(ApplicationId, " ", new DiscordEditWebhookMessageRequest());
        await blankEditOrig.Should().ThrowAsync<ArgumentNullException>();
        Func<Task> blankDelOrig = () => client.DeleteOriginalInteractionResponseAsync(ApplicationId, " ");
        await blankDelOrig.Should().ThrowAsync<ArgumentNullException>();
        Func<Task> blankFollowup = () => client.CreateFollowupMessageAsync(ApplicationId, " ", new DiscordExecuteWebhookRequest());
        await blankFollowup.Should().ThrowAsync<ArgumentNullException>();
        Func<Task> blankEditFollowup = () => client.EditFollowupMessageAsync(ApplicationId, " ", MessageId, new DiscordEditWebhookMessageRequest());
        await blankEditFollowup.Should().ThrowAsync<ArgumentNullException>();
        Func<Task> blankDelFollowup = () => client.DeleteFollowupMessageAsync(ApplicationId, " ", MessageId);
        await blankDelFollowup.Should().ThrowAsync<ArgumentNullException>();
    }

    #endregion InteractionLifecycle

    #region ComponentsAndEmbeds

    [Fact]
    [Trait("Member", "DiscordMessageComponentJsonConverter")]
    public void MessageComponentsAndEmbeds_RoundTripPolymorphicActionRowsButtonsSelectsAndUnknown()
    {
        DiscordCreateMessageRequest payload = new()
        {
            Content = "Choose an action:",
            Embeds =
            [
                new DiscordEmbed
                {
                    Title = "Stream Control",
                    Description = "Manage stream state",
                    Color = 0x5865F2,
                    Author = new DiscordEmbedAuthor { Name = "Moderator", IconUrl = new Uri("https://cdn.discordapp.com/embed/avatars/0.png") },
                    Footer = new DiscordEmbedFooter { Text = "StreamActions" },
                    Image = new DiscordEmbedMedia { Url = new Uri("https://cdn.discordapp.com/attachments/1/2/img.png") },
                    Thumbnail = new DiscordEmbedMedia { Url = new Uri("https://cdn.discordapp.com/attachments/1/2/thumb.png") },
                    Fields = [new DiscordEmbedField { Name = "Status", Value = "Live", Inline = true }]
                }
            ],
            Components =
            [
                new DiscordActionRowComponent
                {
                    Components =
                    [
                        new DiscordButtonComponent
                        {
                            Style = DiscordButtonComponent.DiscordButtonStyles.Primary,
                            Label = "Approve",
                            CustomId = "approve_btn"
                        },
                        new DiscordButtonComponent
                        {
                            Style = DiscordButtonComponent.DiscordButtonStyles.Link,
                            Label = "Docs",
                            Url = new Uri("https://docs.discord.com/developers/components/reference")
                        }
                    ]
                },
                new DiscordActionRowComponent
                {
                    Components =
                    [
                        new DiscordStringSelectComponent
                        {
                            CustomId = "mode_select",
                            Placeholder = "Select mode",
                            MinValues = 1,
                            MaxValues = 2,
                            Options =
                            [
                                new DiscordSelectOption { Label = "Slowmode", Value = "slow", Default = true },
                                new DiscordSelectOption { Label = "Followers Only", Value = "followers", Description = "Restrict chat" }
                            ]
                        }
                    ]
                }
            ]
        };

        string json = JsonSerializer.Serialize(payload, DiscordApiConstants.SerializerOptions);
        DiscordCreateMessageRequest? roundTripped = JsonSerializer.Deserialize<DiscordCreateMessageRequest>(json, DiscordApiConstants.SerializerOptions);

        roundTripped.Should().NotBeNull();
        roundTripped!.Embeds.Should().ContainSingle().Which.Fields.Should().ContainSingle();
        roundTripped.Components.Should().HaveCount(2);

        DiscordActionRowComponent row1 = roundTripped.Components![0].Should().BeOfType<DiscordActionRowComponent>().Subject;
        row1.Components![0].Should().BeOfType<DiscordButtonComponent>().Which.CustomId.Should().Be("approve_btn");
        row1.Components[1].Should().BeOfType<DiscordButtonComponent>().Which.Url.Should().Be(new Uri("https://docs.discord.com/developers/components/reference"));

        DiscordActionRowComponent row2 = roundTripped.Components[1].Should().BeOfType<DiscordActionRowComponent>().Subject;
        DiscordStringSelectComponent select = row2.Components![0].Should().BeOfType<DiscordStringSelectComponent>().Subject;
        select.Options.Should().HaveCount(2);

        // Unknown future component type preserves forward compatibility.
        DiscordMessageComponent? unknown = JsonSerializer.Deserialize<DiscordMessageComponent>("{\"type\":99,\"future\":\"val\"}", DiscordApiConstants.SerializerOptions);
        unknown.Should().BeOfType<DiscordUnknownComponent>().Which.Type.Should().Be((DiscordComponentTypes)99);
        JsonSerializer.Serialize(unknown, DiscordApiConstants.SerializerOptions).Should().Contain("\"type\":99");

        // Null & error cases for polymorphic component converter
        JsonSerializer.Deserialize<DiscordMessageComponent>("null", DiscordApiConstants.SerializerOptions).Should().BeNull();
        JsonSerializer.Serialize<DiscordMessageComponent?>(null, DiscordApiConstants.SerializerOptions).Should().Be("null");
        Action nonObject = () => JsonSerializer.Deserialize<DiscordMessageComponent>("[1,2]", DiscordApiConstants.SerializerOptions);
        nonObject.Should().Throw<JsonException>();
        Action missingType = () => JsonSerializer.Deserialize<DiscordMessageComponent>("{\"label\":\"no-type\"}", DiscordApiConstants.SerializerOptions);
        missingType.Should().Throw<JsonException>();

        // Exercise converter Read(null) and Write(null/unknown-without-raw) directly.
        DiscordMessageComponentJsonConverter compConverter = new();
        using MemoryStream compMs = new();
        using (Utf8JsonWriter compWriter = new(compMs))
        {
            compWriter.WriteStartArray();
            compConverter.Write(compWriter, null!, DiscordApiConstants.SerializerOptions);
            compConverter.Write(compWriter, new DiscordUnknownComponent { RawType = (DiscordComponentTypes)77 }, DiscordApiConstants.SerializerOptions);
            compWriter.WriteEndArray();
        }

        Utf8JsonReader compReader = new(compMs.ToArray());
        compReader.Read(); // StartArray
        compReader.Read(); // Null
        compConverter.Read(ref compReader, typeof(DiscordMessageComponent), DiscordApiConstants.SerializerOptions).Should().BeNull();
    }

    #endregion ComponentsAndEmbeds
}
