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

using StreamActions.Core.Actions;
using StreamActions.Core.Entities.Features;
using StreamActions.Core.Events;
using StreamActions.Core.Templates;
using StreamActions.Core.Templates.Handlers;
using System.Globalization;
using System.Text;

namespace StreamActions.Core.Commands;

/// <summary>
/// Shared helper formatting <c>!lurk</c>/<c>!unlurk</c> messages with optional <c>@mention</c> suppression and dispatching <see cref="BuiltInTriggerIds.ViewerReturnFromLurk"/> events.
/// </summary>
internal static class LurkResponseHelper
{
    /// <summary>
    /// Default <c>!lurk</c> chat template when <see cref="WorkspaceEventSettings.LurkSuppressMentions"/> is enabled.
    /// </summary>
    private const string _defaultLurkSuppressedTemplate = "{sender} is now lurking. Enjoy the lurk!";

    /// <summary>
    /// Default <c>!lurk</c> chat template when <see cref="WorkspaceEventSettings.LurkSuppressMentions"/> is disabled.
    /// </summary>
    private const string _defaultLurkMentionTemplate = "@{sender} is now lurking. Enjoy the lurk!";

    /// <summary>
    /// Default <c>!unlurk</c> / return-from-lurk chat template when <see cref="WorkspaceEventSettings.LurkSuppressMentions"/> is enabled.
    /// </summary>
    private const string _defaultUnlurkSuppressedTemplate = "Welcome back, {sender}! You lurked for {duration}.";

    /// <summary>
    /// Default <c>!unlurk</c> / return-from-lurk chat template when <see cref="WorkspaceEventSettings.LurkSuppressMentions"/> is disabled.
    /// </summary>
    private const string _defaultUnlurkMentionTemplate = "Welcome back, @{sender}! You lurked for {duration}.";

    /// <summary>
    /// Resolves <see cref="WorkspaceEventSettings"/> when <paramref name="settingsStore"/> is available.
    /// </summary>
    /// <param name="settingsStore">Optional workspace event settings store.</param>
    /// <param name="workspaceId">The workspace identifier.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The loaded <see cref="WorkspaceEventSettings"/>, or <see langword="null"/> when unavailable.</returns>
    internal static async ValueTask<WorkspaceEventSettings?> GetSettingsAsync(
        IWorkspaceEventSettingsStore? settingsStore,
        Guid workspaceId,
        CancellationToken cancellationToken) =>
        settingsStore is not null
            ? await settingsStore.GetAsync(workspaceId, cancellationToken).ConfigureAwait(false)
            : null;

    /// <summary>
    /// Formats a <c>!lurk</c> confirmation message honoring <see cref="WorkspaceEventSettings.LurkMessageTemplate"/> and <see cref="WorkspaceEventSettings.LurkSuppressMentions"/>.
    /// </summary>
    /// <param name="envelope">The inbound command or message envelope.</param>
    /// <param name="settings">Optional workspace event settings.</param>
    /// <param name="localizer">Optional localizer.</param>
    /// <param name="tagRegistry">Optional tag registry for evaluating custom templates.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The formatted lurk chat message.</returns>
    internal static async ValueTask<string> FormatLurkMessageAsync(
        IMessageEnvelope envelope,
        WorkspaceEventSettings? settings,
        IStreamActionsLocalizer? localizer,
        ITagRegistry? tagRegistry,
        TimeProvider? timeProvider,
        CancellationToken cancellationToken)
    {
        bool suppressMentions = settings?.LurkSuppressMentions ?? true;
        string? template = !string.IsNullOrWhiteSpace(settings?.LurkMessageTemplate)
            ? settings.LurkMessageTemplate
            : null;

        if (template is null && localizer is not null)
        {
            template = await localizer
                .GetResponseTemplateAsync(envelope.WorkspaceId, "core", "lurkStarted", cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        template ??= suppressMentions ? _defaultLurkSuppressedTemplate : _defaultLurkMentionTemplate;

        return await FormatAndEvaluateAsync(
            envelope,
            template,
            formattedDuration: null,
            suppressMentions,
            tagRegistry,
            timeProvider,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Formats a welcome-back message honoring <see cref="WorkspaceEventSettings.UnlurkMessageTemplate"/> and <see cref="WorkspaceEventSettings.LurkSuppressMentions"/>.
    /// </summary>
    /// <param name="envelope">The inbound command or message envelope.</param>
    /// <param name="lurkDuration">The elapsed lurk duration.</param>
    /// <param name="settings">Optional workspace event settings.</param>
    /// <param name="localizer">Optional localizer.</param>
    /// <param name="tagRegistry">Optional tag registry for evaluating custom templates.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>The formatted welcome-back chat message.</returns>
    internal static async ValueTask<string> FormatUnlurkMessageAsync(
        IMessageEnvelope envelope,
        TimeSpan lurkDuration,
        WorkspaceEventSettings? settings,
        IStreamActionsLocalizer? localizer,
        ITagRegistry? tagRegistry,
        TimeProvider? timeProvider,
        CancellationToken cancellationToken)
    {
        bool suppressMentions = settings?.LurkSuppressMentions ?? true;
        string formattedDuration = TimeTagFormatting.FormatDuration(lurkDuration);
        string? template = !string.IsNullOrWhiteSpace(settings?.UnlurkMessageTemplate)
            ? settings.UnlurkMessageTemplate
            : null;

        if (template is null && localizer is not null)
        {
            template = await localizer
                .GetResponseTemplateAsync(envelope.WorkspaceId, "core", "lurkEnded", cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        template ??= suppressMentions ? _defaultUnlurkSuppressedTemplate : _defaultUnlurkMentionTemplate;

        return await FormatAndEvaluateAsync(
            envelope,
            template,
            formattedDuration,
            suppressMentions,
            tagRegistry,
            timeProvider,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Emits the <see cref="BuiltInTriggerIds.ViewerReturnFromLurk"/> Action Block trigger when <paramref name="triggerDispatcher"/> is present.
    /// </summary>
    /// <param name="triggerDispatcher">Optional Action Block trigger dispatcher.</param>
    /// <param name="envelope">The inbound message or command invocation.</param>
    /// <param name="lurkDuration">The elapsed lurk duration.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous dispatch operation.</returns>
    internal static async ValueTask DispatchReturnFromLurkTriggerAsync(
        IActionBlockTriggerDispatcher? triggerDispatcher,
        IMessageEnvelope envelope,
        TimeSpan lurkDuration,
        CancellationToken cancellationToken)
    {
        if (triggerDispatcher is null)
        {
            return;
        }

        string formattedDuration = TimeTagFormatting.FormatDuration(lurkDuration);
        long wholeSeconds = Math.Max(0L, (long)lurkDuration.TotalSeconds);

        Dictionary<string, string> payload = new(StringComparer.OrdinalIgnoreCase)
        {
            ["senderLogin"] = envelope.Sender.Username,
            ["senderDisplayName"] = envelope.Sender.DisplayName,
            ["platformId"] = envelope.PlatformId,
            ["lurkDurationSeconds"] = wholeSeconds.ToString(CultureInfo.InvariantCulture),
            ["lurkDuration"] = formattedDuration,
        };

        IChatMessage? chatMessage = envelope as IChatMessage;
        ActionBlockTriggerEvent triggerEvent = new(
            envelope.WorkspaceId,
            BuiltInTriggerIds.ViewerReturnFromLurk,
            envelope.PlatformId,
            chatMessage?.Channel.ChannelId ?? string.Empty,
            chatMessage?.Channel.ChannelName ?? string.Empty,
            envelope.Sender.ToIdentity(),
            envelope,
            payload);

        _ = await triggerDispatcher.DispatchEventTriggerAsync(triggerEvent, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Determines whether an inbound chat command targets <c>!lurk</c> or <c>!bot lurk</c>.
    /// </summary>
    /// <param name="command">The parsed inbound chat command.</param>
    /// <returns><see langword="true"/> if the command invokes the lurk command; otherwise, <see langword="false"/>.</returns>
    internal static bool IsLurkCommand(IChatCommand command) =>
        string.Equals(BuiltInCommandRegistry.NormalizeTrigger(command.Trigger), "lurk", StringComparison.OrdinalIgnoreCase)
        || (string.Equals(BuiltInCommandRegistry.NormalizeTrigger(command.Trigger), "bot", StringComparison.OrdinalIgnoreCase)
            && command.Arguments.Count > 0
            && string.Equals(BuiltInCommandRegistry.NormalizeTrigger(command.Arguments[0]), "lurk", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Determines whether an inbound chat command targets <c>!unlurk</c> or <c>!bot unlurk</c>.
    /// </summary>
    /// <param name="command">The parsed inbound chat command.</param>
    /// <returns><see langword="true"/> if the command invokes the unlurk command; otherwise, <see langword="false"/>.</returns>
    internal static bool IsUnlurkCommand(IChatCommand command) =>
        string.Equals(BuiltInCommandRegistry.NormalizeTrigger(command.Trigger), "unlurk", StringComparison.OrdinalIgnoreCase)
        || (string.Equals(BuiltInCommandRegistry.NormalizeTrigger(command.Trigger), "bot", StringComparison.OrdinalIgnoreCase)
            && command.Arguments.Count > 0
            && string.Equals(BuiltInCommandRegistry.NormalizeTrigger(command.Arguments[0]), "unlurk", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Substitutes <c>{sender}</c>, <c>{duration}</c>, and <c>{1}</c> placeholders, evaluates any remaining template tags, and suppresses <c>@mention</c> prefixes when requested.
    /// </summary>
    private static async ValueTask<string> FormatAndEvaluateAsync(
        IMessageEnvelope envelope,
        string template,
        string? formattedDuration,
        bool suppressMentions,
        ITagRegistry? tagRegistry,
        TimeProvider? timeProvider,
        CancellationToken cancellationToken)
    {
        string senderName = envelope.Sender.DisplayName;
        string replaced = ReplacePlaceholders(template, senderName, formattedDuration, suppressMentions);

        if (tagRegistry is not null && replaced.Contains('{', StringComparison.Ordinal))
        {
            TagEvaluationDependencies dependencies = new()
            {
                TimeProvider = timeProvider ?? TimeProvider.System,
            };

            TagEvaluationContext evalContext = new(
                envelope,
                tagRegistry,
                dependencies: dependencies,
                timeProvider: timeProvider ?? TimeProvider.System);

            if (formattedDuration is not null)
            {
                evalContext.SetVariable("duration", formattedDuration);
            }

            TemplateParseResult parsed = TemplateParser.Parse(replaced, tagRegistry, envelope.PlatformId);
            TagResult result = await TemplateEvaluator
                .EvaluateAsync(parsed.Root, evalContext, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (!evalContext.IsCanceled && !string.IsNullOrWhiteSpace(result.Value))
            {
                replaced = result.Value.Trim();
            }
        }

        if (suppressMentions)
        {
            replaced = SuppressSenderMention(replaced, envelope.Sender.DisplayName);
            if (!string.Equals(envelope.Sender.Username, envelope.Sender.DisplayName, StringComparison.OrdinalIgnoreCase))
            {
                replaced = SuppressSenderMention(replaced, envelope.Sender.Username);
            }
        }

        return replaced.Trim();
    }

    /// <summary>
    /// Replaces <c>{sender}</c>, <c>{duration}</c>, and <c>{1}</c> placeholders in a single left-to-right pass while preserving unrecognized <c>{tag}</c> tokens.
    /// </summary>
    private static string ReplacePlaceholders(
        string template,
        string senderDisplayName,
        string? formattedDuration,
        bool suppressMentions)
    {
        StringBuilder sb = new(template.Length + 32);
        int index = 0;

        while (index < template.Length)
        {
            char c = template[index];
            if (c == '{')
            {
                int close = template.IndexOf('}', index + 1);
                if (close > index + 1)
                {
                    string token = template[(index + 1)..close];
                    if (string.Equals(token, "sender", StringComparison.OrdinalIgnoreCase))
                    {
                        if (suppressMentions && sb.Length > 0 && sb[^1] == '@')
                        {
                            sb.Length -= 1;
                        }

                        _ = sb.Append(senderDisplayName);
                        index = close + 1;
                        continue;
                    }

                    if (formattedDuration is not null
                        && (string.Equals(token, "duration", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(token, "1", StringComparison.Ordinal)))
                    {
                        _ = sb.Append(formattedDuration);
                        index = close + 1;
                        continue;
                    }
                }
            }

            _ = sb.Append(c);
            index++;
        }

        return sb.ToString();
    }

    /// <summary>
    /// Removes a leading <c>@</c> immediately preceding <paramref name="name"/> when mention suppression is enabled.
    /// </summary>
    private static string SuppressSenderMention(string text, string name)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(name))
        {
            return text;
        }

        string needle = $"@{name}";
        return text.Contains(needle, StringComparison.OrdinalIgnoreCase)
            ? text.Replace(needle, name, StringComparison.OrdinalIgnoreCase)
            : text;
    }
}
