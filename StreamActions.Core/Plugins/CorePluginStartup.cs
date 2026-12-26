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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StreamActions.Core.Betting;
using StreamActions.Core.Commands;
using StreamActions.Core.Loyalty;
using StreamActions.Core.Minigames;
using StreamActions.Core.Moderation;
using StreamActions.Core.Polls;
using StreamActions.Core.Queues;
using StreamActions.Core.Quotes;
using StreamActions.Core.Raffles;
using StreamActions.Core.SongRequests;

namespace StreamActions.Core.Plugins;

/// <summary>
/// First-party <see cref="IPluginStartup"/> registering built-in command management, moderation, and loyalty plugin services.
/// </summary>
public sealed class CorePluginStartup : IPluginStartup
{
    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services, IPluginHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(environment);

        services.TryAddSingleton<BotCommandSubCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, BotCommandSubCommandHandler>(
            static sp => sp.GetRequiredService<BotCommandSubCommandHandler>()));
        services.TryAddSingleton<BotPluginSubCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, BotPluginSubCommandHandler>(
            static sp => sp.GetRequiredService<BotPluginSubCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, CommandsPlugin>());

        services.TryAddSingleton<PermitCommandHandler>();
        services.TryAddSingleton<FilterCommandHandler>();
        services.TryAddSingleton<ForgiveCommandHandler>();
        services.TryAddSingleton<LockdownCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, PermitCommandHandler>(
            static sp => sp.GetRequiredService<PermitCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, FilterCommandHandler>(
            static sp => sp.GetRequiredService<FilterCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, ForgiveCommandHandler>(
            static sp => sp.GetRequiredService<ForgiveCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, LockdownCommandHandler>(
            static sp => sp.GetRequiredService<LockdownCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, ModerationPlugin>());

        services.TryAddSingleton<PointsCommandHandler>();
        services.TryAddSingleton<RedeemCommandHandler>();
        services.TryAddSingleton<UserManagementCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, PointsCommandHandler>(
            static sp => sp.GetRequiredService<PointsCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, RedeemCommandHandler>(
            static sp => sp.GetRequiredService<RedeemCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, UserManagementCommandHandler>(
            static sp => sp.GetRequiredService<UserManagementCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, LoyaltyPlugin>());

        services.TryAddSingleton<QuoteCommandHandler>();
        services.TryAddSingleton<AddQuoteCommandHandler>();
        services.TryAddSingleton<EditQuoteCommandHandler>();
        services.TryAddSingleton<DelQuoteCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, QuoteCommandHandler>(
            static sp => sp.GetRequiredService<QuoteCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, AddQuoteCommandHandler>(
            static sp => sp.GetRequiredService<AddQuoteCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, EditQuoteCommandHandler>(
            static sp => sp.GetRequiredService<EditQuoteCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, DelQuoteCommandHandler>(
            static sp => sp.GetRequiredService<DelQuoteCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, QuotesPlugin>());

        services.TryAddSingleton<QueueCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, QueueCommandHandler>(
            static sp => sp.GetRequiredService<QueueCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, QueuesPlugin>());

        services.TryAddSingleton<VoteCommandHandler>();
        services.TryAddSingleton<PollCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, VoteCommandHandler>(
            static sp => sp.GetRequiredService<VoteCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, PollCommandHandler>(
            static sp => sp.GetRequiredService<PollCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, PollsPlugin>());

        services.TryAddSingleton<RaffleCommandHandler>();
        services.TryAddSingleton<TicketCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, RaffleCommandHandler>(
            static sp => sp.GetRequiredService<RaffleCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, TicketCommandHandler>(
            static sp => sp.GetRequiredService<TicketCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, RafflesPlugin>());

        services.TryAddSingleton<SrCommandHandler>();
        services.TryAddSingleton<WrongSongCommandHandler>();
        services.TryAddSingleton<VoteSkipCommandHandler>();
        services.TryAddSingleton<CurrentSongCommandHandler>();
        services.TryAddSingleton<SongListCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, SrCommandHandler>(
            static sp => sp.GetRequiredService<SrCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, WrongSongCommandHandler>(
            static sp => sp.GetRequiredService<WrongSongCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, VoteSkipCommandHandler>(
            static sp => sp.GetRequiredService<VoteSkipCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, CurrentSongCommandHandler>(
            static sp => sp.GetRequiredService<CurrentSongCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, SongListCommandHandler>(
            static sp => sp.GetRequiredService<SongListCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, SongRequestsPlugin>());

        services.TryAddSingleton<BetCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, BetCommandHandler>(
            static sp => sp.GetRequiredService<BetCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, BettingPlugin>());

        services.TryAddSingleton<RollCommandHandler>();
        services.TryAddSingleton<SlotCommandHandler>();
        services.TryAddSingleton<RouletteCommandHandler>();
        services.TryAddSingleton<EightBallCommandHandler>();
        services.TryAddSingleton<AdventureCommandHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, RollCommandHandler>(
            static sp => sp.GetRequiredService<RollCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, SlotCommandHandler>(
            static sp => sp.GetRequiredService<SlotCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, RouletteCommandHandler>(
            static sp => sp.GetRequiredService<RouletteCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, EightBallCommandHandler>(
            static sp => sp.GetRequiredService<EightBallCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IBuiltInCommandHandler, AdventureCommandHandler>(
            static sp => sp.GetRequiredService<AdventureCommandHandler>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPlugin, MinigamesPlugin>());
    }
}

