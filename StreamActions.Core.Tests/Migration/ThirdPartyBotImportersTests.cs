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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Actions;
using StreamActions.Core.Commands;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Migration;
using StreamActions.Core.Migration.Importers;
using System.IO.Compression;
using System.Text;
using Xunit;

namespace StreamActions.Core.Tests.Migration;

/// <summary>
/// Fixture tests covering all six third-party bot migration importers, safe vs privileged slash command analysis,
/// original vs converted template diffs, bounded Streamer.bot <c>SBAE</c> decompression, C# sub-action review warnings,
/// PhantomBot diff population, DI registration across all seven <see cref="LegacyBotSource"/> values,
/// and <see cref="BotMigrationCommitOptions.CommandPromotionOverrides"/>.
/// </summary>
public sealed class ThirdPartyBotImportersTests
{
    /// <summary>
    /// Shared legacy tag converter used across importer tests.
    /// </summary>
    private static readonly LegacyTagMigrationConverter _tagConverter = new();

    /// <summary>
    /// Shared slash command analyzer used across importer tests.
    /// </summary>
    private static readonly SlashCommandMigrationAnalyzer _slashAnalyzer = new();

    #region StreamlabsChatbotImporter

    /// <summary>
    /// Verifies that <see cref="StreamlabsChatbotImporter.PreviewAsync"/> parses a <c>.acomg</c> object bundle including
    /// permissions, cooldowns in minutes and seconds, costs, aliases, tags, safe <c>/me</c>, privileged slash commands,
    /// timers, quotes, counters, currency balances/hours, and ranks.
    /// </summary>
    [Fact]
    [Trait("Member", "StreamlabsChatbotImporter.PreviewAsync")]
    public async Task StreamlabsChatbotImporterPreviewAsyncWithAcomgBundleMapsAllCategoriesAndTemplates()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string json = """
        {
          "Commands": [
            {
              "command": "!hello",
              "response": "Hi $user from $mychannel! API: $readapi(https://api.example.com/status?u=$targetid) $msg $arg1",
              "permission": "Everyone",
              "cooldown": 2,
              "cooldownUnit": "minutes",
              "userCooldownSeconds": 15,
              "cost": 50,
              "aliases": ["!hi", "hey"]
            },
            {
              "command": "!reg",
              "response": "/me waves at $user",
              "permission": "Regular"
            },
            {
              "command": "!subonly",
              "response": "Subscriber perk",
              "permission": "Subscriber"
            },
            {
              "command": "!viponly",
              "response": "VIP perk",
              "permission": "VIP"
            },
            {
              "command": "!modban",
              "response": "/ban $arg1 rule break",
              "permission": "Moderator"
            },
            {
              "command": "!editorcmd",
              "response": "Editor action",
              "permission": "Editor"
            },
            {
              "command": "!castercmd",
              "response": "Caster action",
              "permission": "Caster"
            }
          ],
          "Timers": [
            {
              "name": "Discord",
              "response": "Join Discord, $user!",
              "interval": 15,
              "lines": 10,
              "enabled": true
            }
          ],
          "Quotes": [
            { "id": 7, "quote": "Ship it!", "author": "Alice", "game": "Coding", "timestamp": 1700000000 }
          ],
          "Counters": { "deaths": 42 },
          "Currency": [
            { "username": "Alice", "points": 1250, "hours": 3.5 }
          ],
          "Ranks": [
            { "name": "Bronze", "hours": 10, "minLevel": 1 }
          ]
        }
        """;

        StreamlabsChatbotImporter importer = new(_tagConverter, _slashAnalyzer);
        BotMigrationPlan plan = await importer.PreviewAsync(
            new BotMigrationRequest(
                LegacyBotSource.Streamlabs,
                BotMigrationInputFormat.StreamlabsAcomg,
                RawTextPayload: json),
            ct);

        _ = plan.Source.Should().Be(LegacyBotSource.Streamlabs);
        _ = plan.Commands.Should().HaveCount(7);

        ImportedCommandPlan hello = plan.Commands.Single(static c => c.Trigger == "hello");
        _ = hello.OriginalTemplate.Should().Contain("$readapi(");
        _ = hello.ResponseTemplate.Should().NotBe(hello.OriginalTemplate);
        _ = hello.ResponseTemplate.Should().Contain("{sender}");
        _ = hello.GlobalCooldownSeconds.Should().Be(120);
        _ = hello.UserCooldownSeconds.Should().Be(15);
        _ = hello.CostPoints.Should().Be(50);
        _ = hello.Aliases.Should().Equal("hi", "hey");
        _ = hello.RequiredDesignations.Should().Be(PlatformUserDesignations.Everyone);
        _ = hello.PromoteToActionBlock.Should().BeFalse();

        ImportedCommandPlan reg = plan.Commands.Single(static c => c.Trigger == "reg");
        _ = reg.RequiredDesignations.Should().Be(PlatformUserDesignations.Regular);
        _ = reg.ResponseTemplate.Should().StartWith("/me ");
        _ = reg.PromoteToActionBlock.Should().BeFalse();
        _ = reg.Diagnostics.Should().BeNull();

        _ = plan.Commands.Single(static c => c.Trigger == "subonly").RequiredDesignations.Should().Be(PlatformUserDesignations.Subscriber);
        _ = plan.Commands.Single(static c => c.Trigger == "viponly").RequiredDesignations.Should().Be(PlatformUserDesignations.Vip);
        _ = plan.Commands.Single(static c => c.Trigger == "editorcmd").RequiredDesignations.Should().Be(PlatformUserDesignations.Broadcaster | PlatformUserDesignations.Moderator);
        _ = plan.Commands.Single(static c => c.Trigger == "castercmd").RequiredDesignations.Should().Be(PlatformUserDesignations.Broadcaster);

        ImportedCommandPlan modBan = plan.Commands.Single(static c => c.Trigger == "modban");
        _ = modBan.PromoteToActionBlock.Should().BeTrue();
        _ = modBan.RequiredActionPermissionKey.Should().NotBeNullOrWhiteSpace();
        _ = modBan.PromotedActionBlocks.Should().ContainSingle().Which.Should().BeOfType<PlatformActionBlock>();
        _ = plan.Diagnostics.Should().Contain(static d => d.Code == BotMigrationDiagnosticCode.PrivilegedSlashCommand && d.SourceKey == "command:modban");

        ImportedTimerPlan timer = plan.Timers.Should().ContainSingle().Which;
        _ = timer.IntervalSeconds.Should().Be(900);
        _ = timer.MinChatLinesThreshold.Should().Be(10);
        _ = timer.OriginalTemplate.Should().Be("Join Discord, $user!");
        _ = timer.MessageTemplate.Should().Contain("{sender}");

        _ = plan.Quotes.Should().ContainSingle().Which.OriginalQuoteNumber.Should().Be(7);
        _ = plan.Counters.Should().ContainSingle(static c => c.CounterName == "deaths" && c.Value == 42);
        ImportedViewerProfilePlan viewer = plan.Viewers.Should().ContainSingle().Which;
        _ = viewer.Login.Should().Be("alice");
        _ = viewer.Points.Should().Be(1250);
        _ = viewer.WatchTimeSeconds.Should().Be(12600);
        _ = plan.Ranks.Should().ContainSingle(static r => r.Title == "Bronze" && r.RequiredWatchTimeSeconds == 36000);
    }

    /// <summary>
    /// Verifies that <see cref="StreamlabsChatbotImporter.PreviewAsync"/> supports flat JSON command arrays.
    /// </summary>
    [Fact]
    [Trait("Member", "StreamlabsChatbotImporter.PreviewAsync")]
    public async Task StreamlabsChatbotImporterPreviewAsyncWithFlatCommandArrayParsesCommands()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string json = """
        [
          { "command": "shout", "response": "Go follow $arg1!", "permission": "VIP", "cooldownMinutes": 1 }
        ]
        """;

        StreamlabsChatbotImporter importer = new(_tagConverter, _slashAnalyzer);
        BotMigrationPlan plan = await importer.PreviewAsync(
            new BotMigrationRequest(LegacyBotSource.Streamlabs, RawTextPayload: json),
            ct);

        ImportedCommandPlan cmd = plan.Commands.Should().ContainSingle().Which;
        _ = cmd.Trigger.Should().Be("shout");
        _ = cmd.GlobalCooldownSeconds.Should().Be(60);
        _ = cmd.RequiredDesignations.Should().Be(PlatformUserDesignations.Vip);
        _ = cmd.OriginalTemplate.Should().Be("Go follow $arg1!");
    }

    #endregion StreamlabsChatbotImporter

    #region StreamElementsImporter

    /// <summary>
    /// Verifies that <see cref="StreamElementsImporter.PreviewAsync"/> maps all accessLevel tiers, cooldowns, aliases,
    /// templates, safe <c>/me</c>, privileged slash commands, online/offline timers, quotes, counters, and points.
    /// </summary>
    [Fact]
    [Trait("Member", "StreamElementsImporter.PreviewAsync")]
    public async Task StreamElementsImporterPreviewAsyncWithCombinedExportMapsAccessLevelsAndEntities()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string json = """
        {
          "commands": [
            {
              "command": "so",
              "reply": "Check out ${touser} requested by ${user} (${1}) ${customapi.https://example.org/info} ${count so}",
              "accessLevel": 100,
              "cooldown": { "global": 10, "user": 30 },
              "aliases": ["shoutout"],
              "cost": 25,
              "enabled": true
            },
            { "command": "subvip", "reply": "/me cheers ${user}", "accessLevel": 250 },
            { "command": "regularcmd", "reply": "Regular only", "accessLevel": 300 },
            { "command": "vipcmd", "reply": "VIP only", "accessLevel": 400 },
            { "command": "modcmd", "reply": "/timeout ${1} 600 chill", "accessLevel": 500 },
            { "command": "ownercmd", "reply": "Owner only", "accessLevel": 1000 }
          ],
          "timers": [
            {
              "name": "Socials",
              "message": "Follow us, ${user}!",
              "online": { "enabled": true, "interval": 12 },
              "offline": { "enabled": false, "interval": 30 },
              "chatLines": 15,
              "enabled": true
            }
          ],
          "quotes": [
            { "number": 3, "text": "Stay hydrated", "author": "ModBot" }
          ],
          "counters": [
            { "name": "wins", "value": 9 }
          ],
          "points": [
            { "username": "Bob", "points": 400, "watchtime": 90 }
          ]
        }
        """;

        StreamElementsImporter importer = new(_tagConverter, _slashAnalyzer);
        BotMigrationPlan plan = await importer.PreviewAsync(
            new BotMigrationRequest(LegacyBotSource.StreamElements, RawTextPayload: json),
            ct);

        _ = plan.Commands.Should().HaveCount(6);
        ImportedCommandPlan so = plan.Commands.Single(static c => c.Trigger == "so");
        _ = so.OriginalTemplate.Should().Contain("${touser}");
        _ = so.ResponseTemplate.Should().NotBe(so.OriginalTemplate);
        _ = so.GlobalCooldownSeconds.Should().Be(10);
        _ = so.UserCooldownSeconds.Should().Be(30);
        _ = so.Aliases.Should().Equal("shoutout");
        _ = so.CostPoints.Should().Be(25);
        _ = so.RequiredDesignations.Should().Be(PlatformUserDesignations.Everyone);

        ImportedCommandPlan subVip = plan.Commands.Single(static c => c.Trigger == "subvip");
        _ = subVip.RequiredDesignations.Should().Be(PlatformUserDesignations.Subscriber | PlatformUserDesignations.Vip);
        _ = subVip.PromoteToActionBlock.Should().BeFalse();
        _ = subVip.Diagnostics.Should().BeNull();

        _ = plan.Commands.Single(static c => c.Trigger == "regularcmd").RequiredDesignations.Should().Be(PlatformUserDesignations.Regular);
        _ = plan.Commands.Single(static c => c.Trigger == "vipcmd").RequiredDesignations.Should().Be(PlatformUserDesignations.Vip);
        _ = plan.Commands.Single(static c => c.Trigger == "ownercmd").RequiredDesignations.Should().Be(PlatformUserDesignations.Broadcaster);

        ImportedCommandPlan modCmd = plan.Commands.Single(static c => c.Trigger == "modcmd");
        _ = modCmd.RequiredDesignations.Should().Be(PlatformUserDesignations.Moderator);
        _ = modCmd.PromoteToActionBlock.Should().BeTrue();
        _ = modCmd.PromotedActionBlocks.Should().ContainSingle().Which.Should().BeOfType<PlatformActionBlock>();

        ImportedTimerPlan timer = plan.Timers.Should().ContainSingle().Which;
        _ = timer.IntervalSeconds.Should().Be(720);
        _ = timer.MinChatLinesThreshold.Should().Be(15);
        _ = timer.StreamStatusRequirement.Should().Be(StreamStatusRequirement.OnlineOnly);
        _ = timer.OriginalTemplate.Should().Be("Follow us, ${user}!");

        _ = plan.Quotes.Should().ContainSingle().Which.Text.Should().Be("Stay hydrated");
        _ = plan.Counters.Should().ContainSingle(static c => c.CounterName == "wins" && c.Value == 9);
        _ = plan.Viewers.Should().ContainSingle(static v => v.Login == "bob" && v.Points == 400 && v.WatchTimeSeconds == 5400);
    }

    #endregion StreamElementsImporter

    #region NightbotImporter

    /// <summary>
    /// Verifies that <see cref="NightbotImporter.PreviewAsync"/> maps user levels, cooldowns, counter creation,
    /// timer aliases, tags, safe <c>/me</c>, and privileged slash commands.
    /// </summary>
    [Fact]
    [Trait("Member", "NightbotImporter.PreviewAsync")]
    public async Task NightbotImporterPreviewAsyncWithCombinedExportMapsCommandsCountersAndTimers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string json = """
        {
          "commands": [
            {
              "name": "!bonk",
              "message": "$(user) bonked $(touser) $(count) times! $(querystring) $(urlfetch https://api.example.com/bonk)",
              "userLevel": "everyone",
              "coolDown": 15,
              "count": 12
            },
            {
              "name": "!wave",
              "message": "/me waves at $(user)",
              "userLevel": "subscriber",
              "coolDown": 5
            },
            {
              "name": "!purge",
              "message": "/clear",
              "userLevel": "moderator",
              "coolDown": 30
            },
            {
              "name": "!owneronly",
              "message": "Secret panel",
              "userLevel": "owner",
              "coolDown": 60
            }
          ],
          "timers": [
            {
              "name": "Hydrate",
              "message": "Drink water, $(user)!",
              "interval": 20,
              "chatLines": 8,
              "enabled": true,
              "alias": "!hydrate"
            }
          ]
        }
        """;

        NightbotImporter importer = new(_tagConverter, _slashAnalyzer);
        BotMigrationPlan plan = await importer.PreviewAsync(
            new BotMigrationRequest(LegacyBotSource.Nightbot, RawTextPayload: json),
            ct);

        _ = plan.Commands.Should().HaveCount(4);
        ImportedCommandPlan bonk = plan.Commands.Single(static c => c.Trigger == "bonk");
        _ = bonk.OriginalTemplate.Should().Contain("$(urlfetch ");
        _ = bonk.ResponseTemplate.Should().NotBe(bonk.OriginalTemplate);
        _ = bonk.GlobalCooldownSeconds.Should().Be(15);
        _ = bonk.BoundCounterName.Should().Be("bonk");
        _ = bonk.CounterUsageBehavior.Should().Be(CounterUsageBehavior.IncrementOnUse);
        _ = plan.Counters.Should().ContainSingle(static c => c.CounterName == "bonk" && c.Value == 12);

        ImportedCommandPlan wave = plan.Commands.Single(static c => c.Trigger == "wave");
        _ = wave.RequiredDesignations.Should().Be(PlatformUserDesignations.Subscriber);
        _ = wave.ResponseTemplate.Should().StartWith("/me ");
        _ = wave.PromoteToActionBlock.Should().BeFalse();
        _ = wave.Diagnostics.Should().BeNull();

        ImportedCommandPlan purge = plan.Commands.Single(static c => c.Trigger == "purge");
        _ = purge.PromoteToActionBlock.Should().BeTrue();
        _ = purge.PromotedActionBlocks.Should().ContainSingle().Which.Should().BeOfType<PlatformActionBlock>();
        _ = plan.Commands.Single(static c => c.Trigger == "owneronly").RequiredDesignations.Should().Be(PlatformUserDesignations.Broadcaster);

        ImportedTimerPlan timer = plan.Timers.Should().ContainSingle().Which;
        _ = timer.IntervalSeconds.Should().Be(1200);
        _ = timer.MinChatLinesThreshold.Should().Be(8);
        _ = timer.CommandTrigger.Should().Be("hydrate");
        _ = timer.OriginalTemplate.Should().Be("Drink water, $(user)!");
    }

    #endregion NightbotImporter

    #region FirebotImporter

    /// <summary>
    /// Verifies that <see cref="FirebotImporter.PreviewAsync"/> keeps simple chat commands plain, promotes multi-step
    /// and privileged slash command effect trees, and maps counters, timers, quotes, currency, viewers, and ranks.
    /// </summary>
    [Fact]
    [Trait("Member", "FirebotImporter.PreviewAsync")]
    public async Task FirebotImporterPreviewAsyncWithV5BundleMapsEffectTreesAndEntities()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string json = """
        {
          "commands": {
            "customCommands": [
              {
                "trigger": "!greet",
                "active": true,
                "cooldown": { "global": 5, "user": 10 },
                "effects": {
                  "list": [
                    { "type": "firebot:chat", "message": "/me greets $user ($arg[1]) $target $counter[hugs] $readApi[https://api.example.com/hi]" }
                  ]
                }
              },
              {
                "trigger": "!combo",
                "restrictionData": {
                  "restrictions": [
                    { "type": "firebot:permissions", "roleIds": ["mod"] }
                  ]
                },
                "effects": {
                  "list": [
                    { "type": "firebot:chat", "message": "Starting combo for $user!" },
                    { "type": "firebot:delay", "delay": 2.5 },
                    {
                      "type": "firebot:conditional-effects",
                      "if": {
                        "conditions": [
                          { "leftSideValue": "$arg[1]", "comparisonType": "==", "rightSideValue": "boss" }
                        ]
                      },
                      "thenEffects": [
                        { "type": "ebiggz:obs-change-scene", "sceneName": "BossFight" }
                      ],
                      "elseEffects": [
                        { "type": "obs:change-scene", "sceneName": "Main" }
                      ]
                    },
                    { "type": "firebot:http-request", "url": "https://api.example.com/hook", "method": "POST", "body": "{\"u\":\"$user\"}" },
                    { "type": "firebot:play-sound", "filepath": "alerts/airhorn.mp3", "volume": 0.8 },
                    { "type": "firebot:update-counter", "counterName": "combos", "value": 2 }
                  ]
                }
              },
              {
                "trigger": "!slashtest",
                "effects": {
                  "list": [
                    { "type": "firebot:chat", "message": "/ban $arg[1] spam" }
                  ]
                }
              }
            ]
          },
          "counters": [
            { "name": "combos", "value": 5 }
          ],
          "timers": [
            {
              "name": "Promo",
              "interval": 300,
              "requiredChatLines": 5,
              "active": true,
              "effects": {
                "list": [
                  { "type": "firebot:chat", "message": "Follow $user!" }
                ]
              }
            }
          ],
          "quotes": [
            { "_id": 12, "text": "Great stream", "originator": "ViewerOne" }
          ],
          "viewers": [
            { "username": "Charlie", "currency": { "coins": 777 }, "minutesInChannel": 120 }
          ],
          "ranks": [
            { "name": "Veteran", "hours": 50 }
          ]
        }
        """;

        FirebotImporter importer = new(_tagConverter, _slashAnalyzer);
        BotMigrationPlan plan = await importer.PreviewAsync(
            new BotMigrationRequest(LegacyBotSource.Firebot, RawTextPayload: json),
            ct);

        _ = plan.Commands.Should().HaveCount(3);
        ImportedCommandPlan greet = plan.Commands.Single(static c => c.Trigger == "greet");
        _ = greet.PromoteToActionBlock.Should().BeFalse();
        _ = greet.OriginalTemplate.Should().Contain("$arg[1]");
        _ = greet.ResponseTemplate.Should().StartWith("/me ");

        ImportedCommandPlan combo = plan.Commands.Single(static c => c.Trigger == "combo");
        _ = combo.PromoteToActionBlock.Should().BeTrue();
        _ = combo.RequiredDesignations.Should().Be(PlatformUserDesignations.Moderator);
        _ = combo.PromotedActionBlocks.Should().HaveCount(6);
        _ = combo.PromotedActionBlocks[0].Should().BeOfType<SendMessageActionBlock>();
        _ = combo.PromotedActionBlocks[1].Should().BeOfType<DelayActionBlock>().Which.DurationMs.Should().Be(2500);
        IfActionBlock ifBlock = combo.PromotedActionBlocks[2].Should().BeOfType<IfActionBlock>().Which;
        _ = ifBlock.ThenBlocks.Should().ContainSingle().Which.Should().BeOfType<PlatformActionBlock>()
            .Which.ActionId.Should().Be("obs.switch_scene");
        _ = ifBlock.ElseBlocks.Should().ContainSingle().Which.Should().BeOfType<PlatformActionBlock>()
            .Which.Parameters["sceneName"].Should().Be("Main");
        _ = combo.PromotedActionBlocks[3].Should().BeOfType<PlatformActionBlock>().Which.ActionId.Should().Be("core.http.request");
        _ = combo.PromotedActionBlocks[4].Should().BeOfType<PlatformActionBlock>().Which.Parameters["media_file"].Should().Be("alerts/airhorn.mp3");
        _ = combo.PromotedActionBlocks[5].Should().BeOfType<PlatformActionBlock>().Which.ActionId.Should().Be("core.counter.increment");

        ImportedCommandPlan slash = plan.Commands.Single(static c => c.Trigger == "slashtest");
        _ = slash.PromoteToActionBlock.Should().BeTrue();
        _ = slash.PromotedActionBlocks.Should().ContainSingle().Which.Should().BeOfType<PlatformActionBlock>();

        _ = plan.Counters.Should().ContainSingle(static c => c.CounterName == "combos" && c.Value == 5);
        _ = plan.Timers.Should().ContainSingle(static t => t.IntervalSeconds == 300 && t.MinChatLinesThreshold == 5);
        _ = plan.Quotes.Should().ContainSingle(static q => q.OriginalQuoteNumber == 12 && q.AuthorDisplayName == "ViewerOne");
        _ = plan.Viewers.Should().ContainSingle(static v => v.Login == "charlie" && v.Points == 777 && v.WatchTimeSeconds == 7200);
        _ = plan.Ranks.Should().ContainSingle(static r => r.Title == "Veteran" && r.RequiredWatchTimeSeconds == 180000);
    }

    #endregion FirebotImporter

    #region StreamerBotImporter

    /// <summary>
    /// Verifies that <see cref="StreamerBotImporter.PreviewAsync"/> decodes a real gzipped Base64 <c>SBAE...</c> export string,
    /// maps all supported sub-actions, preserves safe <c>/me</c>, analyzes privileged slash commands,
    /// and flags <c>Execute C# Code</c> for broadcaster review without executing it.
    /// </summary>
    [Fact]
    [Trait("Member", "StreamerBotImporter.PreviewAsync")]
    public async Task StreamerBotImporterPreviewAsyncWithSbaePayloadDecodesMapsSubActionsAndFlagsCSharp()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string json = """
        {
          "data": {
            "actions": [
              {
                "id": "act-1",
                "name": "Hype Action",
                "enabled": true,
                "subActions": [
                  { "$type": "Send Message to Channel", "message": "Hello %user% %rawInput%!" },
                  { "$type": "Delay", "value": 1500 },
                  {
                    "$type": "Logic If/Else",
                    "variableName": "%user%",
                    "operation": "==",
                    "value": "alice",
                    "thenSubActions": [
                      { "$type": "OBS Set Scene", "sceneName": "Celebration" }
                    ]
                  },
                  { "$type": "Fetch URL", "url": "https://api.example.com/ping", "method": "GET" },
                  { "$type": "Play Sound", "soundFile": "sounds/hype.wav", "volume": 0.6 },
                  { "$type": "Execute C# Code", "name": "Custom C# Step", "byteCode": "CPH.SendMessage(\"hi\");" }
                ]
              },
              {
                "id": "act-2",
                "name": "Safe Me",
                "subActions": [
                  { "$type": "Twitch.SendMessageToChannel", "message": "/me dances with %user%" }
                ]
              },
              {
                "id": "act-3",
                "name": "Mod Action",
                "subActions": [
                  { "$type": "Twitch.SendMessageToChannel", "message": "/ban %targetUser% bad" }
                ]
              }
            ],
            "commands": [
              { "command": "!hype", "actionId": "act-1", "globalCooldown": 10 },
              { "command": "!dance", "actionId": "act-2" },
              { "command": "!smite", "actionId": "act-3", "permission": "Moderator" }
            ],
            "timers": [
              { "name": "Reminder", "message": "Hi %user%!", "interval": 600, "lines": 5 }
            ]
          }
        }
        """;

        string sbae = EncodeStreamerBotExport(json);
        StreamerBotImporter importer = new(_tagConverter, _slashAnalyzer);
        BotMigrationPlan plan = await importer.PreviewAsync(
            new BotMigrationRequest(
                LegacyBotSource.StreamerBot,
                BotMigrationInputFormat.StreamerBotExportString,
                RawTextPayload: sbae),
            ct);

        _ = plan.SourceLabel.Should().Contain("SBAE");
        _ = plan.ActionBlocks.Should().HaveCount(3);

        ImportedActionBlockPlan hypeAction = plan.ActionBlocks.Single(static a => a.TaskName == "Hype Action");
        _ = hypeAction.RequiresBroadcasterReview.Should().BeTrue();
        _ = hypeAction.ReviewNotes.Should().Contain("Execute C# Code");
        _ = hypeAction.IsEnabled.Should().BeFalse();
        _ = hypeAction.Blocks.Should().HaveCount(5);
        _ = hypeAction.Blocks.Should().NotContain(static b => b is RunJsActionBlock);
        _ = hypeAction.Blocks[0].Should().BeOfType<SendMessageActionBlock>();
        _ = hypeAction.Blocks[1].Should().BeOfType<DelayActionBlock>().Which.DurationMs.Should().Be(1500);
        _ = hypeAction.Blocks[2].Should().BeOfType<IfActionBlock>();
        _ = hypeAction.Blocks[3].Should().BeOfType<PlatformActionBlock>().Which.ActionId.Should().Be("core.http.request");
        _ = hypeAction.Blocks[4].Should().BeOfType<PlatformActionBlock>().Which.Parameters["media_file"].Should().Be("sounds/hype.wav");

        _ = plan.Diagnostics.Should().Contain(static d =>
            d.Code == BotMigrationDiagnosticCode.StreamerBotCSharpReview
            && d.Severity == MigrationDiagnosticSeverity.Warning);

        ImportedCommandPlan dance = plan.Commands.Single(static c => c.Trigger == "dance");
        _ = dance.PromoteToActionBlock.Should().BeFalse();
        _ = dance.OriginalTemplate.Should().Be("/me dances with %user%");
        _ = dance.ResponseTemplate.Should().StartWith("/me ");
        _ = dance.Diagnostics.Should().BeNull();

        ImportedCommandPlan smite = plan.Commands.Single(static c => c.Trigger == "smite");
        _ = smite.PromoteToActionBlock.Should().BeTrue();
        _ = smite.PromotedActionBlocks.Should().ContainSingle().Which.Should().BeOfType<PlatformActionBlock>();

        _ = plan.Timers.Should().ContainSingle(static t => t.IntervalSeconds == 600 && t.OriginalTemplate == "Hi %user%!");
    }

    /// <summary>
    /// Verifies that <see cref="StreamerBotImporter.PreviewAsync"/> also parses uncompressed JSON from a stream.
    /// </summary>
    [Fact]
    [Trait("Member", "StreamerBotImporter.PreviewAsync")]
    public async Task StreamerBotImporterPreviewAsyncWithUncompressedJsonStreamParsesCommands()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string json = """
        {
          "commands": [
            { "command": "!greet", "message": "Yo %user%!" }
          ]
        }
        """;

        using MemoryStream stream = new(Encoding.UTF8.GetBytes(json));
        StreamerBotImporter importer = new(_tagConverter, _slashAnalyzer);
        BotMigrationPlan plan = await importer.PreviewAsync(
            new BotMigrationRequest(LegacyBotSource.StreamerBot, PrimaryStream: stream, PrimaryFileName: "export.json"),
            ct);

        _ = plan.SourceLabel.Should().Contain("JSON");
        ImportedCommandPlan cmd = plan.Commands.Should().ContainSingle().Which;
        _ = cmd.Trigger.Should().Be("greet");
        _ = cmd.OriginalTemplate.Should().Be("Yo %user%!");
    }

    /// <summary>
    /// Verifies that <see cref="StreamerBotImporter.PreviewAsync"/> throws <see cref="InvalidDataException"/>
    /// when a gzipped Base64 <c>SBAE...</c> payload expands past <see cref="BotMigrationRequest.MaxDecompressedBytes"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "StreamerBotImporter.PreviewAsync")]
    public async Task StreamerBotImporterPreviewAsyncWhenSbaeExceedsDecompressionCapThrowsInvalidDataException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string oversizedJson = "{\"data\":{\"actions\":[{\"name\":\"" + new string('A', 20_000) + "\"}]}}";
        string sbae = EncodeStreamerBotExport(oversizedJson);

        StreamerBotImporter importer = new(_tagConverter, _slashAnalyzer);
        Func<Task> act = async () => _ = await importer.PreviewAsync(
            new BotMigrationRequest(
                LegacyBotSource.StreamerBot,
                BotMigrationInputFormat.StreamerBotExportString,
                MaxDecompressedBytes: 2048,
                RawTextPayload: sbae),
            ct).ConfigureAwait(false);

        _ = await act.Should().ThrowAsync<InvalidDataException>();
    }

    #endregion StreamerBotImporter

    #region MixItUpImporter

    /// <summary>
    /// Verifies that <see cref="MixItUpImporter.PreviewAsync"/> maps <c>$type</c> action arrays, tags, slash commands,
    /// timers, quotes, counters, currency balances, and ranks.
    /// </summary>
    [Fact]
    [Trait("Member", "MixItUpImporter.PreviewAsync")]
    public async Task MixItUpImporterPreviewAsyncWithMiuBackupMapsActionsAndEntities()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string json = """
        {
          "Commands": [
            {
              "Triggers": ["!mixhello", "!mh"],
              "Permission": "Regular",
              "Actions": [
                { "$type": "MixItUp.Base.Model.Actions.ChatActionModel, MixItUp.Base", "ChatMessage": "/me hi $username $arg1text $targetusername $allargs $webrequest" }
              ]
            },
            {
              "Triggers": ["!mixmulti"],
              "Permission": "Moderator",
              "Actions": [
                { "$type": "MixItUp.Base.Model.Actions.ChatActionModel", "ChatMessage": "Go!" },
                { "$type": "MixItUp.Base.Model.Actions.WaitActionModel", "Amount": 2 },
                {
                  "$type": "MixItUp.Base.Model.Actions.ConditionalActionModel",
                  "Clauses": [
                    { "Value1": "$username", "ComparisonType": "==", "Value2": "admin" }
                  ],
                  "ThenActions": [
                    { "$type": "MixItUp.Base.Model.Actions.StreamingSoftwareActionModel", "SceneName": "Intro" }
                  ]
                },
                { "$type": "MixItUp.Base.Model.Actions.WebRequestActionModel", "URL": "https://api.example.com/mix", "HttpMethod": "POST", "Body": "{}" },
                { "$type": "MixItUp.Base.Model.Actions.SoundActionModel", "FilePath": "sfx/ding.mp3", "Volume": 0.5 },
                { "$type": "MixItUp.Base.Model.Actions.CounterActionModel", "CounterName": "hype", "Amount": 3 }
              ]
            },
            {
              "Triggers": ["!mixban"],
              "Permission": "Moderator",
              "Actions": [
                { "$type": "ChatAction", "ChatMessage": "/ban $targetusername griefing" }
              ]
            }
          ],
          "Timers": [
            { "Name": "Follow", "IntervalMinutes": 10, "MinimumMessages": 4, "IsEnabled": true, "Message": "Thanks $username!" }
          ],
          "Quotes": [
            { "Id": 5, "Text": "Nice play", "Author": "Dana" }
          ],
          "Counters": { "hype": 21 },
          "Currency": [
            { "Username": "Dana", "Amount": 500, "ViewingMinutes": 30 }
          ],
          "Ranks": [
            { "Name": "VIP Jr", "MinimumPoints": 100 }
          ]
        }
        """;

        MixItUpImporter importer = new(_tagConverter, _slashAnalyzer);
        BotMigrationPlan plan = await importer.PreviewAsync(
            new BotMigrationRequest(
                LegacyBotSource.MixItUp,
                BotMigrationInputFormat.MixItUpBackup,
                RawTextPayload: json),
            ct);

        _ = plan.Commands.Should().HaveCount(3);
        ImportedCommandPlan simple = plan.Commands.Single(static c => c.Trigger == "mixhello");
        _ = simple.Aliases.Should().Equal("mh");
        _ = simple.PromoteToActionBlock.Should().BeFalse();
        _ = simple.OriginalTemplate.Should().Contain("$username");
        _ = simple.ResponseTemplate.Should().StartWith("/me ");
        _ = simple.Diagnostics.Should().BeNull();

        ImportedCommandPlan multi = plan.Commands.Single(static c => c.Trigger == "mixmulti");
        _ = multi.PromoteToActionBlock.Should().BeTrue();
        _ = multi.PromotedActionBlocks.Should().HaveCount(6);
        _ = multi.PromotedActionBlocks[0].Should().BeOfType<SendMessageActionBlock>();
        _ = multi.PromotedActionBlocks[1].Should().BeOfType<DelayActionBlock>().Which.DurationMs.Should().Be(2000);
        _ = multi.PromotedActionBlocks[2].Should().BeOfType<IfActionBlock>().Which.ThenBlocks
            .Should().ContainSingle().Which.Should().BeOfType<PlatformActionBlock>()
            .Which.ActionId.Should().Be("obs.switch_scene");
        _ = multi.PromotedActionBlocks[3].Should().BeOfType<PlatformActionBlock>().Which.ActionId.Should().Be("core.http.request");
        _ = multi.PromotedActionBlocks[4].Should().BeOfType<PlatformActionBlock>().Which.Parameters["media_file"].Should().Be("sfx/ding.mp3");
        _ = multi.PromotedActionBlocks[5].Should().BeOfType<PlatformActionBlock>().Which.ActionId.Should().Be("core.counter.increment");

        ImportedCommandPlan ban = plan.Commands.Single(static c => c.Trigger == "mixban");
        _ = ban.PromoteToActionBlock.Should().BeTrue();
        _ = ban.PromotedActionBlocks.Should().ContainSingle().Which.Should().BeOfType<PlatformActionBlock>();

        _ = plan.Timers.Should().ContainSingle(static t => t.IntervalSeconds == 600 && t.MinChatLinesThreshold == 4 && t.OriginalTemplate == "Thanks $username!");
        _ = plan.Quotes.Should().ContainSingle(static q => q.OriginalQuoteNumber == 5);
        _ = plan.Counters.Should().ContainSingle(static c => c.CounterName == "hype" && c.Value == 21);
        _ = plan.Viewers.Should().ContainSingle(static v => v.Login == "dana" && v.Points == 500 && v.WatchTimeSeconds == 1800);
        _ = plan.Ranks.Should().ContainSingle(static r => r.Title == "VIP Jr" && r.MinLevel == 100);
    }

    #endregion MixItUpImporter

    #region PhantomBotDatastoreImporter

    /// <summary>
    /// Verifies that <see cref="PhantomBotDatastoreImporter.PreviewAsync"/> populates <see cref="ImportedCommandPlan.OriginalTemplate"/>
    /// and <see cref="ImportedTimerPlan.OriginalTemplate"/> for side-by-side diff previews.
    /// </summary>
    [Fact]
    [Trait("Member", "PhantomBotDatastoreImporter.PreviewAsync")]
    public async Task PhantomBotDatastoreImporterPreviewAsyncPopulatesOriginalTemplateOnCommandsAndTimers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string sql = """
        INSERT INTO phantombot_command (section, variable, value) VALUES ('', 'hi', 'Hello (sender)!');
        INSERT INTO phantombot_notices (section, variable, value) VALUES ('', 'message_0', 'Welcome (sender)!');
        """;

        using MemoryStream stream = new(Encoding.UTF8.GetBytes(sql));
        PhantomBotDatastoreImporter importer = new(_tagConverter, _slashAnalyzer);
        BotMigrationPlan plan = await importer.PreviewAsync(
            new BotMigrationRequest(LegacyBotSource.PhantomBot, BotMigrationInputFormat.MySqlDump, PrimaryStream: stream),
            ct);

        ImportedCommandPlan cmd = plan.Commands.Should().ContainSingle().Which;
        _ = cmd.OriginalTemplate.Should().Be("Hello (sender)!");
        _ = cmd.ResponseTemplate.Should().Contain("{sender}");

        ImportedTimerPlan timer = plan.Timers.Should().ContainSingle().Which;
        _ = timer.OriginalTemplate.Should().Be("Welcome (sender)!");
        _ = timer.MessageTemplate.Should().Contain("{sender}");
    }

    #endregion PhantomBotDatastoreImporter

    #region BotMigrationService

    /// <summary>
    /// Verifies that <see cref="ServiceCollectionExtensions.AddStreamActionsCore"/> registers importers for all seven
    /// <see cref="LegacyBotSource"/> values and <see cref="BotMigrationService.PreviewAsync"/> dispatches to each.
    /// </summary>
    [Fact]
    [Trait("Member", "PreviewAsync")]
    public async Task BotMigrationServicePreviewAsyncViaDiDispatchesAllSevenBotSources()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ServiceCollection services = new();
        IConfiguration configuration = new ConfigurationBuilder().Build();
        _ = services.AddStreamActionsCore(configuration);

        using ServiceProvider provider = services.BuildServiceProvider();
        IBotMigrationService migrationService = provider.GetRequiredService<IBotMigrationService>();
        IReadOnlyList<IBotMigrationImporter> importers = [.. provider.GetServices<IBotMigrationImporter>()];
        _ = importers.Select(static i => i.Source).Should().BeEquivalentTo(Enum.GetValues<LegacyBotSource>());

        using MemoryStream phantomStream = new(Encoding.UTF8.GetBytes("command,response\n!hi,Hello (sender)!"));
        BotMigrationPlan phantomPlan = await migrationService.PreviewAsync(
            new BotMigrationRequest(LegacyBotSource.PhantomBot, BotMigrationInputFormat.CsvExport, PrimaryStream: phantomStream),
            ct);
        _ = phantomPlan.Source.Should().Be(LegacyBotSource.PhantomBot);

        (LegacyBotSource Source, string Payload)[] thirdPartyCases =
        [
            (LegacyBotSource.Streamlabs, """{ "commands": [{ "command": "hi", "response": "Hi $user" }] }"""),
            (LegacyBotSource.StreamElements, """{ "commands": [{ "command": "hi", "reply": "Hi ${user}" }] }"""),
            (LegacyBotSource.Nightbot, """{ "commands": [{ "name": "hi", "message": "Hi $(user)" }] }"""),
            (LegacyBotSource.Firebot, """{ "commands": [{ "trigger": "hi", "effects": { "list": [{ "type": "firebot:chat", "message": "Hi $user" }] } }] }"""),
            (LegacyBotSource.StreamerBot, EncodeStreamerBotExport("""{ "commands": [{ "command": "hi", "message": "Hi %user%" }] }""")),
            (LegacyBotSource.MixItUp, """{ "Commands": [{ "Triggers": ["hi"], "Actions": [{ "$type": "ChatAction", "ChatMessage": "Hi $username" }] }] }"""),
        ];

        foreach ((LegacyBotSource source, string payload) in thirdPartyCases)
        {
            BotMigrationPlan plan = await migrationService.PreviewAsync(
                new BotMigrationRequest(source, RawTextPayload: payload),
                ct);
            _ = plan.Source.Should().Be(source);
            _ = plan.Commands.Should().ContainSingle(static c => c.Trigger == "hi");
        }
    }

    /// <summary>
    /// Verifies that <see cref="BotMigrationService.CommitAsync"/> honors
    /// <see cref="BotMigrationCommitOptions.CommandPromotionOverrides"/> for both forcing demotion and forcing promotion.
    /// </summary>
    [Fact]
    [Trait("Member", "CommitAsync")]
    public async Task BotMigrationServiceCommitAsyncHonorsCommandPromotionOverrides()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid workspaceId = Guid.CreateVersion7();
        MinimalCommitStores stores = new();
        BotMigrationService service = new([], commandRepository: stores, actionBlockStore: stores);

        BotMigrationPlan plan = new(
            Source: LegacyBotSource.Nightbot,
            SourceLabel: "Nightbot (JSON)",
            Commands:
            [
                new ImportedCommandPlan(
                    ItemKey: "command:demote",
                    Trigger: "demote",
                    ResponseTemplate: "/ban {arg1}",
                    Aliases: [],
                    PromoteToActionBlock: true,
                    RequiredActionPermissionKey: "action.twitch.ban",
                    PromotedActionBlocks: [new PlatformActionBlock("twitch.ban_user", new Dictionary<string, string>(StringComparer.Ordinal))]),
                new ImportedCommandPlan(
                    ItemKey: "command:promote",
                    Trigger: "promote",
                    ResponseTemplate: "Hello {sender}!",
                    Aliases: [],
                    PromoteToActionBlock: false),
            ],
            Timers: [],
            Counters: [],
            Quotes: [],
            Secrets: [],
            Viewers: [],
            Ranks: [],
            KeyValues: [],
            ActionBlocks: [],
            Diagnostics: [],
            SkippedTables: []);

        BotMigrationCommitOptions options = new(
            PromotePrivilegedCommandsToActionBlocks: true,
            CommandPromotionOverrides: new Dictionary<string, bool>(StringComparer.Ordinal)
            {
                ["command:demote"] = false,
                ["command:promote"] = true,
            });

        BotMigrationCommitResult result = await service.CommitAsync(workspaceId, plan, options, ct);

        _ = result.CommandsImported.Should().Be(2);
        _ = result.ActionBlocksImported.Should().Be(1);
        _ = stores.Commands.Should().ContainSingle(static c => c.Trigger == "demote");
        _ = stores.Profiles.Should().ContainSingle(static p => p.Name == "On !promote");
        _ = stores.Tasks.Should().ContainSingle(static t => t.Name == "Command: !promote")
            .Which.Blocks.Should().ContainSingle().Which.Should().BeOfType<SendMessageActionBlock>();
    }

    #endregion BotMigrationService

    #region Helpers

    /// <summary>
    /// Compresses JSON text with GZip and prefixes the Base64 output with <c>SBAE</c>.
    /// </summary>
    /// <param name="json">Raw JSON payload.</param>
    /// <returns>Encoded Streamer.bot export string.</returns>
    private static string EncodeStreamerBotExport(string json)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(json);
        using MemoryStream ms = new();
        using (GZipStream gzip = new(ms, CompressionLevel.Fastest, leaveOpen: true))
        {
            gzip.Write(utf8, 0, utf8.Length);
        }

        return string.Concat("SBAE", Convert.ToBase64String(ms.ToArray()));
    }

    /// <summary>
    /// Minimal in-memory implementation of <see cref="ICommandRepository"/> and <see cref="IActionBlockStore"/> for promotion override tests.
    /// </summary>
    private sealed class MinimalCommitStores : ICommandRepository, IActionBlockStore
    {
        /// <summary>Stored custom commands.</summary>
        public List<CustomCommand> Commands { get; } = [];

        /// <summary>Stored Action Block tasks.</summary>
        public List<WorkspaceActionBlockTask> Tasks { get; } = [];

        /// <summary>Stored Action Block profiles.</summary>
        public List<WorkspaceActionBlockProfile> Profiles { get; } = [];

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<CustomCommand>> GetCommandsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<CustomCommand>>(this.Commands);

        /// <inheritdoc/>
        public ValueTask<CustomCommand?> GetByTriggerAsync(Guid workspaceId, string trigger, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Commands.FirstOrDefault(c => string.Equals(c.Trigger, trigger, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask UpsertAsync(CustomCommand command, CancellationToken cancellationToken = default)
        {
            _ = this.Commands.RemoveAll(c => c.Id == command.Id);
            this.Commands.Add(command);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        ValueTask ICommandRepository.DeleteAsync(Guid workspaceId, Guid commandId, CancellationToken cancellationToken)
        {
            _ = this.Commands.RemoveAll(c => c.Id == commandId);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockTask>> GetTasksAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockTask>>(this.Tasks);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByIdAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Tasks.FirstOrDefault(t => t.Id == taskId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask?> GetTaskByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Tasks.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockTask> UpsertTaskAsync(WorkspaceActionBlockTask task, CancellationToken cancellationToken = default)
        {
            _ = this.Tasks.RemoveAll(t => t.Id == task.Id);
            this.Tasks.Add(task);
            return ValueTask.FromResult(task);
        }

        /// <inheritdoc/>
        public ValueTask<bool> DeleteTaskAsync(Guid workspaceId, Guid taskId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetProfilesAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>(this.Profiles);

        /// <inheritdoc/>
        public ValueTask<IReadOnlyList<WorkspaceActionBlockProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceActionBlockProfile>>(this.Profiles);

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByIdAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Profiles.FirstOrDefault(p => p.Id == profileId));

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile?> GetProfileByNameAsync(Guid workspaceId, string name, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.Profiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)));

        /// <inheritdoc/>
        public ValueTask<WorkspaceActionBlockProfile> UpsertProfileAsync(WorkspaceActionBlockProfile profile, CancellationToken cancellationToken = default)
        {
            _ = this.Profiles.RemoveAll(p => p.Id == profile.Id);
            this.Profiles.Add(profile);
            return ValueTask.FromResult(profile);
        }

        /// <inheritdoc/>
        public ValueTask<bool> SetProfileEnabledAsync(Guid workspaceId, Guid profileId, bool isEnabled, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc/>
        public ValueTask<bool> DeleteProfileAsync(Guid workspaceId, Guid profileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    #endregion Helpers
}
