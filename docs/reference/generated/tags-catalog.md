<!--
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
-->
# Template Tags Reference

Generated deterministically from core and first-party `ICommandTagHandler` registrations. Download the machine-readable catalog at [tags-catalog.json](tags-catalog.json).

| Platform | Tag | Handler | Description | Examples |
| :-- | :-- | :-- | :-- | :-- |
| universal | `{!=}` | `ComparisonTagHandler` | Handles standalone binary comparison tags (`{eq}`, `{==}`, `{ne}`, `{!=}`, `{gt}`, `{>}`, `{lt}`, `{<}`, `{gte}`, `{>=}`, `{lte}`, `{<=}`, and `{contains}`), returning `"true"` or `"false"`. | `{!= {1} "vip"}`<br/>`{if {1} != "vip" "Allowed" "Denied"}` |
| universal | `{1}` | `PositionalArgumentTagHandler` | Handles 1-based positional command argument tags `{1}` through `{9}`, returning Incomplete when missing or empty. | `{1}`<br/>`{or {1} "default"}` |
| universal | `{2}` | `PositionalArgumentTagHandler` | Handles 1-based positional command argument tags `{1}` through `{9}`, returning Incomplete when missing or empty. | `{2}`<br/>`{or {2} "default"}` |
| universal | `{3}` | `PositionalArgumentTagHandler` | Handles 1-based positional command argument tags `{1}` through `{9}`, returning Incomplete when missing or empty. | `{3}`<br/>`{or {3} "default"}` |
| universal | `{4}` | `PositionalArgumentTagHandler` | Handles 1-based positional command argument tags `{1}` through `{9}`, returning Incomplete when missing or empty. | `{4}`<br/>`{or {4} "default"}` |
| universal | `{5}` | `PositionalArgumentTagHandler` | Handles 1-based positional command argument tags `{1}` through `{9}`, returning Incomplete when missing or empty. | `{5}`<br/>`{or {5} "default"}` |
| universal | `{6}` | `PositionalArgumentTagHandler` | Handles 1-based positional command argument tags `{1}` through `{9}`, returning Incomplete when missing or empty. | `{6}`<br/>`{or {6} "default"}` |
| universal | `{7}` | `PositionalArgumentTagHandler` | Handles 1-based positional command argument tags `{1}` through `{9}`, returning Incomplete when missing or empty. | `{7}`<br/>`{or {7} "default"}` |
| universal | `{8}` | `PositionalArgumentTagHandler` | Handles 1-based positional command argument tags `{1}` through `{9}`, returning Incomplete when missing or empty. | `{8}`<br/>`{or {8} "default"}` |
| universal | `{9}` | `PositionalArgumentTagHandler` | Handles 1-based positional command argument tags `{1}` through `{9}`, returning Incomplete when missing or empty. | `{9}`<br/>`{or {9} "default"}` |
| universal | `{<}` | `ComparisonTagHandler` | Handles standalone binary comparison tags (`{eq}`, `{==}`, `{ne}`, `{!=}`, `{gt}`, `{>}`, `{lt}`, `{<}`, `{gte}`, `{>=}`, `{lte}`, `{<=}`, and `{contains}`), returning `"true"` or `"false"`. | `{< {points} 100}`<br/>`{if {points} < 100 "Eligible" "Not eligible"}` |
| universal | `{<=}` | `ComparisonTagHandler` | Handles standalone binary comparison tags (`{eq}`, `{==}`, `{ne}`, `{!=}`, `{gt}`, `{>}`, `{lt}`, `{<}`, `{gte}`, `{>=}`, `{lte}`, `{<=}`, and `{contains}`), returning `"true"` or `"false"`. | `{<= {points} 100}`<br/>`{if {points} <= 100 "Eligible" "Not eligible"}` |
| universal | `{==}` | `ComparisonTagHandler` | Handles standalone binary comparison tags (`{eq}`, `{==}`, `{ne}`, `{!=}`, `{gt}`, `{>}`, `{lt}`, `{<}`, `{gte}`, `{>=}`, `{lte}`, `{<=}`, and `{contains}`), returning `"true"` or `"false"`. | `{== {1} "vip"}`<br/>`{if {1} == "vip" "Allowed" "Denied"}` |
| universal | `{>}` | `ComparisonTagHandler` | Handles standalone binary comparison tags (`{eq}`, `{==}`, `{ne}`, `{!=}`, `{gt}`, `{>}`, `{lt}`, `{<}`, `{gte}`, `{>=}`, `{lte}`, `{<=}`, and `{contains}`), returning `"true"` or `"false"`. | `{> {points} 100}`<br/>`{if {points} > 100 "Eligible" "Not eligible"}` |
| universal | `{>=}` | `ComparisonTagHandler` | Handles standalone binary comparison tags (`{eq}`, `{==}`, `{ne}`, `{!=}`, `{gt}`, `{>}`, `{lt}`, `{<}`, `{gte}`, `{>=}`, `{lte}`, `{<=}`, and `{contains}`), returning `"true"` or `"false"`. | `{>= {points} 100}`<br/>`{if {points} >= 100 "Eligible" "Not eligible"}` |
| universal | `{@sender}` | `AtSenderTagHandler` | Handles the `{@sender}` tag, returning a platform-appropriate mention for the invoking user (`<@userId>` on Discord or `@DisplayName` elsewhere). | `{@sender}` |
| universal | `{account_age}` | `AccountAgeTagHandler` | Handles the `{account_age [user]}` tag using IPlatformUserLookup and TimeProvider. | `{account_age}`<br/>`{account_age "@bob"}` |
| universal | `{alert}` | `AlertTagHandler` | Handles the `{alert <file> [sec [vol [css [msg]]]]}` tag, dispatching a sanitized media alert via IOverlayAlertDispatcher. | `{alert "horn.webm"}`<br/>`{alert "horn.webm" 4.5 0.8}`<br/>`{alert "horn.webm" 4.5 0.8 "color: #fff;" "Sub hype!"}` |
| universal | `{alerttext}` | `AlertTextTagHandler` | Handles the `{alerttext [-d sec] [-c css] <msg>}` tag, dispatching a sanitized text alert via IOverlayAlertDispatcher. | `{alerttext "Welcome!"}`<br/>`{alerttext -d 6 -c "font-size: 24px;" "Welcome, {sender}!"}` |
| universal | `{api}` | `ApiTagHandler` | Handles the `{api ...}` tag backed by ISafeExternalHttpClient, supporting HTTP methods, headers, request bodies, JSON path extraction, status mappings, and per-message GET memoization. | `{api "https://api.example.com/status" json=data.state}`<br/>`{api "https://api.example.com/user" json=name json=role -> "{0} ({1})" 404-> "Not found" !-> "Error"}`<br/>`{api POST "https://api.example.com/hook" "header=X-Api-Key: secret" body="hello" into=reply}` |
| universal | `{args}` | `ArgsTagHandler` | Handles the `{args [startIndex [stopIndex]]}` tag, returning raw command arguments or an inclusive 1-based slice capped at index MaxArgumentIndex (20). | `{args}`<br/>`{args 2}`<br/>`{args 2 4}`<br/>`{args 10 10}` |
| universal | `{bare_sender}` | `BareSenderTagHandler` | Handles the `{bare_sender}` tag, returning the invoking user's login username without any leading `@`. | `{bare_sender}` |
| universal | `{bluesky_last_post}` | `BlueskyLastPostTagHandler` | Handles the `{bluesky_last_post}` template tag. | `{bluesky_last_post}`<br/>`{bluesky_last_post "URL"}`<br/>`{bluesky_last_post "TEXT"}` |
| universal | `{botcmd}` | `BotCmdTagHandler` | Handles the `{botcmd <name> [args...]}` tag, dispatching a nested command through ICommandDispatcher while enforcing MaxCommandChainDepth and cycle prevention. | `{botcmd rules}`<br/>`{botcmd shoutout {target}}` |
| universal | `{cancel}` | `CancelTagHandler` | Handles the `{cancel [reason]}` tag, marking the evaluation context as canceled and short-circuiting subsequent nodes. | `{cancel}`<br/>`{cancel "Cooldown active."}` |
| universal | `{channel}` | `ChannelTagHandler` | Handles the `{channel}` tag, returning the channel name associated with the message. | `{channel}` |
| universal | `{charity_goal}` | `CharityGoalTagHandler` | Handles the `{charity_goal}` template tag. | `{charity_goal}` |
| universal | `{charity_total}` | `CharityTotalTagHandler` | Handles the `{charity_total}` template tag. | `{charity_total}` |
| universal | `{clean_user}` | `CleanUserTagHandler` | Handles the `{clean_user <str>}` tag, stripping whitespace, leading `@` characters, and disallowed username characters. | `{clean_user {1}}`<br/>`{clean_user "@Alice!"}` |
| universal | `{commands_list}` | `CommandsListTagHandler` | Handles the `{commands_list [prefix]}` tag, listing enabled, non-hidden commands from ICommandRepository. | `{commands_list}`<br/>`{commands_list "?"}` |
| universal | `{contains}` | `ComparisonTagHandler` | Handles standalone binary comparison tags (`{eq}`, `{==}`, `{ne}`, `{!=}`, `{gt}`, `{>}`, `{lt}`, `{<}`, `{gte}`, `{>=}`, `{lte}`, `{<=}`, and `{contains}`), returning `"true"` or `"false"`. | `{contains {args} "hello"}`<br/>`{if {args} contains "hello" "Matched" "No match"}` |
| universal | `{count}` | `CountTagHandler` | Handles the `{count [-noprefix] [delta] [name]}` tag, supporting bound counter behaviors and inline counter adjustments. | `{count}`<br/>`{count "+1" "deaths"}`<br/>`{count -noprefix "deaths" "=5"}` |
| universal | `{count_reset}` | `CountResetTagHandler` | Handles the `{count_reset [name]}` tag, resetting the target or bound counter to zero. | `{count_reset}`<br/>`{count_reset "deaths"}` |
| universal | `{countdown}` | `CountdownTagHandler` | Handles the `{countdown <isoOrUnixTimestamp>}` tag, formatting the remaining duration until a target ISO-8601/date string or Unix timestamp (in seconds or milliseconds). | `{countdown "2027-01-01T00:00:00Z"}`<br/>`{countdown 1798761600}`<br/>`{countdown 1798761600000}` |
| universal | `{counter_get}` | `CounterGetTagHandler` | Handles the `{counter_get <name> [game]}` tag, reading a counter's value without mutating it. | `{counter_get "deaths"}`<br/>`{counter_get "deaths" "Elden Ring"}` |
| universal | `{counter_total}` | `CounterTotalTagHandler` | Handles the `{counter_total <name>}` tag, summing all global and per-game entries for a counter name. | `{counter_total "deaths"}` |
| universal | `{countup}` | `CountupTagHandler` | Handles the `{countup <isoOrUnixTimestamp>}` tag, formatting the elapsed duration since a past ISO-8601/date string or Unix timestamp (in seconds or milliseconds). | `{countup "2026-01-01T00:00:00Z"}`<br/>`{countup 1767225600}`<br/>`{countup 1767225600000}` |
| universal | `{delaycommand}` | `DelayCommandTagHandler` | Handles the `{delaycommand <sec> <name> [args...]}` tag, scheduling a delayed command via IDelayedCommandScheduler while enforcing chain depth, cycle detection, and the per-evaluation delayed action cap. | `{delaycommand 5 rules}`<br/>`{delaycommand 30 shoutout {target}}` |
| universal | `{delaysay}` | `DelaySayTagHandler` | Handles the `{delaysay <sec> <msg>}` tag, scheduling a delayed chat message via ICrossPlatformMessageDispatcher while enforcing the per-evaluation delayed action cap. | `{delaysay 10 "Reminder: hydrate!"}`<br/>`{delaysay 5 Time is up, {sender}!}` |
| universal | `{discordsay}` | `DiscordSayTagHandler` | Handles the `{discordsay <chan> <msg>}` tag, sending an immediate message to a Discord channel via ICrossPlatformMessageDispatcher. | `{discordsay "general" "Stream is live!"}`<br/>`{discordsay "announcements" {args}}` |
| universal | `{eq}` | `ComparisonTagHandler` | Handles standalone binary comparison tags (`{eq}`, `{==}`, `{ne}`, `{!=}`, `{gt}`, `{>}`, `{lt}`, `{<}`, `{gte}`, `{>=}`, `{lte}`, `{<=}`, and `{contains}`), returning `"true"` or `"false"`. | `{eq {1} "vip"}`<br/>`{if {1} eq "vip" "Allowed" "Denied"}` |
| universal | `{gt}` | `ComparisonTagHandler` | Handles standalone binary comparison tags (`{eq}`, `{==}`, `{ne}`, `{!=}`, `{gt}`, `{>}`, `{lt}`, `{<}`, `{gte}`, `{>=}`, `{lte}`, `{<=}`, and `{contains}`), returning `"true"` or `"false"`. | `{gt {points} 100}`<br/>`{if {points} gt 100 "Eligible" "Not eligible"}` |
| universal | `{gte}` | `ComparisonTagHandler` | Handles standalone binary comparison tags (`{eq}`, `{==}`, `{ne}`, `{!=}`, `{gt}`, `{>}`, `{lt}`, `{<}`, `{gte}`, `{>=}`, `{lte}`, `{<=}`, and `{contains}`), returning `"true"` or `"false"`. | `{gte {points} 100}`<br/>`{if {points} gte 100 "Eligible" "Not eligible"}` |
| universal | `{if}` | `IfTagHandler` | Handles the `{if <cond> <then> [else]}` tag with lazy branching, supporting truthy conditions as well as binary `eq`/`==`, `ne`/`!=`, `gt`/`>`, `lt`/`<`, `gte`/`>=`, `lte`/`<=`, and `contains` expressions in prefix or infix form. | `{if {1} "Arg given" "No arg"}`<br/>`{if {points} >= 100 "VIP" "Member"}`<br/>`{if gte {points} 100 "VIP" "Member"}` |
| universal | `{json_get}` | `JsonGetTagHandler` | Handles the `{json_get <jsonOrVarName> <path> [defaultValue]}` tag for extracting values from JSON payloads or routine variables. | `{json_get reply "data.items[0].name"}`<br/>`{json_get "{\"score\":42}" "score" "0"}` |
| universal | `{kv_append}` | `KvAppendTagHandler` | Handles the `{kv_append <table> <section> <key> <val>}` tag, appending a newline-separated value in IWorkspaceKeyValueStore. | `{kv_append "files" "quotes.txt" "lines" "A new quote"}` |
| universal | `{kv_get}` | `KvGetTagHandler` | Handles the `{kv_get <table> <section> <key> [default]}` tag using IWorkspaceKeyValueStore. | `{kv_get "settings" "general" "greeting"}`<br/>`{kv_get "settings" "general" "greeting" "Hello!"}` |
| universal | `{kv_rand}` | `KvRandTagHandler` | Handles the `{kv_rand <table> [section]}` tag, picking a random entry from IWorkspaceKeyValueStore. | `{kv_rand "quotes"}`<br/>`{kv_rand "quotes" "funny"}` |
| universal | `{kv_set}` | `KvSetTagHandler` | Handles the `{kv_set <table> <section> <key> <val>}` tag using IWorkspaceKeyValueStore. | `{kv_set "settings" "general" "greeting" "Welcome!"}` |
| universal | `{last_charity_donation}` | `LastCharityDonationTagHandler` | Handles the `{last_charity_donation}` template tag. | `{last_charity_donation}` |
| universal | `{last_merch}` | `LastMerchTagHandler` | Handles the `{last_merch}` template tag. | `{last_merch}` |
| universal | `{last_tip}` | `LastTipTagHandler` | Handles the `{last_tip}` tag using ITipProvider. | `{last_tip}` |
| universal | `{last_wishlist_gift}` | `LastWishlistGiftTagHandler` | Handles the `{last_wishlist_gift}` template tag, concealing item names for surprise gifts. | `{last_wishlist_gift}` |
| universal | `{lower}` | `LowerTagHandler` | Handles the `{lower <str>}` tag, converting text to lowercase using invariant culture. | `{lower "HELLO"}`<br/>`{lower {sender}}` |
| universal | `{lt}` | `ComparisonTagHandler` | Handles standalone binary comparison tags (`{eq}`, `{==}`, `{ne}`, `{!=}`, `{gt}`, `{>}`, `{lt}`, `{<}`, `{gte}`, `{>=}`, `{lte}`, `{<=}`, and `{contains}`), returning `"true"` or `"false"`. | `{lt {points} 100}`<br/>`{if {points} lt 100 "Eligible" "Not eligible"}` |
| universal | `{lte}` | `ComparisonTagHandler` | Handles standalone binary comparison tags (`{eq}`, `{==}`, `{ne}`, `{!=}`, `{gt}`, `{>}`, `{lt}`, `{<}`, `{gte}`, `{>=}`, `{lte}`, `{<=}`, and `{contains}`), returning `"true"` or `"false"`. | `{lte {points} 100}`<br/>`{if {points} lte 100 "Eligible" "Not eligible"}` |
| universal | `{mastodon_last_post}` | `MastodonLastPostTagHandler` | Handles the `{mastodon_last_post}` template tag. | `{mastodon_last_post}`<br/>`{mastodon_last_post "URL"}`<br/>`{mastodon_last_post "TEXT"}` |
| universal | `{math}` | `MathTagHandler` | Handles the `{math <op> <n1> [n2...]}` tag supporting `add`, `sub`, `mul`, `div`, `mod`, `pow`, `abs`, `ceil`, `floor`, `round`, `min`, and `max` with InvariantCulture. | `{math add 2 3 4}`<br/>`{math round 3.14159 2}`<br/>`{math abs -5}` |
| universal | `{ne}` | `ComparisonTagHandler` | Handles standalone binary comparison tags (`{eq}`, `{==}`, `{ne}`, `{!=}`, `{gt}`, `{>}`, `{lt}`, `{<}`, `{gte}`, `{>=}`, `{lte}`, `{<=}`, and `{contains}`), returning `"true"` or `"false"`. | `{ne {1} "vip"}`<br/>`{if {1} ne "vip" "Allowed" "Denied"}` |
| universal | `{nl}` | `NewLineTagHandler` | Handles the `{nl}` tag, emitting a newline character. | `Line 1{nl}Line 2` |
| universal | `{or}` | `OrTagHandler` | Handles the `{or <expr1> <expr2> ...}` tag with lazy left-to-right short-circuiting, returning the first complete non-empty result. | `{or {1} "Guest"}`<br/>`{or {1} {2} {sender}}` |
| universal | `{pay}` | `PayTagHandler` | Handles the `{pay [cmd]}` tag, returning the loyalty point reward configured on a command. | `{pay}`<br/>`{pay "gift"}` |
| universal | `{playsound}` | `PlaySoundTagHandler` | Handles the `{playsound <hook> [vol]}` tag, triggering a registered soundboard hook via IOverlayAlertDispatcher. | `{playsound "airhorn"}`<br/>`{playsound "airhorn" 0.5}`<br/>`{playsound "airhorn\|0.5"}` |
| universal | `{point_to_user}` | `PointToUserTagHandler` | Handles the `{point_to_user}` tag, formatting `{target} -> ` for directed replies. | `{point_to_user}Thanks for stopping by!` |
| universal | `{pointname}` | `PointNameTagHandler` | Handles the `{pointname [amount]}` tag, returning the configured singular or plural loyalty currency name. | `{pointname}`<br/>`{pointname {points}}`<br/>`{pointname 1}` |
| universal | `{points}` | `PointsTagHandler` | Handles the `{points [user]}` tag, returning the viewer's loyalty point balance formatted with InvariantCulture. | `{points}`<br/>`{points "@bob"}` |
| universal | `{points_add}` | `PointsAddTagHandler` | Handles the `{points_add <amt> [user]}` tag, crediting loyalty points to a viewer. | `{points_add 100}`<br/>`{points_add 100 "@bob"}` |
| universal | `{points_take}` | `PointsTakeTagHandler` | Handles the `{points_take <amt> [user]}` tag, deducting loyalty points from a viewer. | `{points_take 30}`<br/>`{points_take 30 "@bob"}` |
| universal | `{points_take_or_cancel}` | `PointsTakeOrCancelTagHandler` | Handles the `{points_take_or_cancel <amt> [user]}` tag, atomically deducting points or canceling execution if the balance is insufficient. | `{points_take_or_cancel 50}`<br/>`{points_take_or_cancel 50 "@bob"}` |
| universal | `{points_transfer}` | `PointsTransferTagHandler` | Handles the `{points_transfer <amt> <to> [from]}` tag, atomically spending from the source viewer before crediting the recipient. | `{points_transfer 25 "@bob"}`<br/>`{points_transfer 25 "bob" "alice"}` |
| universal | `{price}` | `PriceTagHandler` | Handles the `{price [cmd]}` tag, returning the loyalty point cost configured on a command. | `{price}`<br/>`{price "spin"}` |
| universal | `{random}` | `RandomChoiceTagHandler` | Handles `{random <opt1> ...}` and `{random_choice <opt1> ...}`, lazily evaluating one cryptographically chosen argument. | `{random "heads" "tails"}`<br/>`{random "rock" "paper" "scissors"}` |
| universal | `{random_chatter}` | `RandomChatterTagHandler` | Handles the `{random_chatter}` tag, selecting a random active chatter from IChannelChatterProvider. | `{random_chatter}` |
| universal | `{random_choice}` | `RandomChoiceTagHandler` | Handles `{random <opt1> ...}` and `{random_choice <opt1> ...}`, lazily evaluating one cryptographically chosen argument. | `{random_choice "heads" "tails"}`<br/>`{random_choice "rock" "paper" "scissors"}` |
| universal | `{random_code}` | `RandomCodeTagHandler` | Handles `{random_code <len>}`, generating a cryptographically random alphanumeric code of the requested length. | `{random_code 8}` |
| universal | `{random_int}` | `RandomIntTagHandler` | Handles `{random_int [min] [max]}`, generating a cryptographically random inclusive integer formatted with InvariantCulture. | `{random_int}`<br/>`{random_int 20}`<br/>`{random_int 1 6}` |
| universal | `{rank}` | `RankTagHandler` | Handles the `{rank [user]}` tag, returning only the loyalty rank title for the specified user or sender. | `{rank}`<br/>`{rank "@bob"}` |
| universal | `{repeat}` | `RepeatTagHandler` | Handles the `{repeat <count> <str>}` tag with a bounded repetition cap. | `{repeat 3 "ha"}` |
| universal | `{replace}` | `ReplaceTagHandler` | Handles the `{replace <str> <find> [repl]}` tag using ordinal string replacement. | `{replace "hello world" "world" "chat"}`<br/>`{replace "a-b-c" "-"}` |
| universal | `{sender}` | `SenderTagHandler` | Handles the `{sender}` tag, returning the invoking user's display name (falling back to username). | `{sender}` |
| universal | `{sender_id}` | `SenderIdTagHandler` | Handles the `{sender_id}` tag, returning the invoking user's platform user identifier. | `{sender_id}` |
| universal | `{sender_rank}` | `SenderRankTagHandler` | Handles the `{sender_rank}` tag, returning the invoking user's loyalty rank title combined with their display name. | `{sender_rank}` |
| universal | `{social_last_mention}` | `SocialLastMentionTagHandler` | Handles the `{social_last_mention}` template tag. | `{social_last_mention}`<br/>`{social_last_mention "URL"}`<br/>`{social_last_mention "TEXT"}` |
| universal | `{social_last_post}` | `SocialLastPostTagHandler` | Handles the `{social_last_post}` template tag. | `{social_last_post}`<br/>`{social_last_post "URL"}`<br/>`{social_last_post "TEXT"}` |
| universal | `{social_last_repost}` | `SocialLastRepostTagHandler` | Handles the `{social_last_repost}` template tag. | `{social_last_repost}`<br/>`{social_last_repost "URL"}`<br/>`{social_last_repost "TEXT"}` |
| universal | `{target}` | `TargetTagHandler` | Handles the `{target}` tag, returning the cleaned first command argument if provided, otherwise falling back to the sender name. | `{target}` |
| universal | `{threads_last_post}` | `ThreadsLastPostTagHandler` | Handles the `{threads_last_post}` template tag. | `{threads_last_post}`<br/>`{threads_last_post "URL"}`<br/>`{threads_last_post "TEXT"}` |
| universal | `{time}` | `TimeTagHandler` | Handles the `{time [tz] [format]}` tag using TimeProvider and InvariantCulture. | `{time}`<br/>`{time "America/New_York"}`<br/>`{time "UTC" "yyyy-MM-dd HH:mm"}` |
| universal | `{timer}` | `TimerTagHandler` | Handles the `{timer "<nameOrSlug>"}` AST tag by resolving the named workspace countdown timer from ICountdownTimerService and returning its formatted live display text. | `{timer "launch"}`<br/>`{timer "subathon-goal"}` |
| universal | `{twitchsay}` | `TwitchSayTagHandler` | Handles the `{twitchsay <msg>}` tag, sending an immediate message to Twitch via ICrossPlatformMessageDispatcher. | `{twitchsay "Hello Twitch!"}`<br/>`{twitchsay Welcome to the stream, {sender}!}` |
| universal | `{upper}` | `UpperTagHandler` | Handles the `{upper <str>}` tag, converting text to uppercase using invariant culture. | `{upper "hello"}`<br/>`{upper {sender}}` |
| universal | `{url_encode}` | `UrlEncodeTagHandler` | Handles the `{url_encode <str>}` tag using String). | `{url_encode "hello world"}`<br/>`{url_encode {args}}` |
| universal | `{var}` | `VarTagHandler` | Handles the `{var <name> [value]}` tag for reading and writing routine-scoped variables on ITagEvaluationContext. | `{var "greeting" "Hello!"}`<br/>`{var "greeting"}` |
| twitch | `{account_age}` | `TwitchAccountAgeTagHandler` | Handles the Twitch `{account_age [user]}` tag override using memoized String}) and TimeProvider. | `{account_age}`<br/>`{account_age "@alice"}`<br/>`{account_age {1}}` |
| twitch | `{cp_cancel}` | `CpCancelTagHandler` | Handles the Twitch `{cp_cancel}` tag, marking the active redemption as Canceled (refunding points) via Helix. | `{cp_cancel}` |
| twitch | `{cp_cost}` | `CpCostTagHandler` | Handles the Twitch `{cp_cost}` tag returning the redeemed custom reward channel point cost formatted with InvariantCulture. | `{cp_cost}` |
| twitch | `{cp_fulfill}` | `CpFulfillTagHandler` | Handles the Twitch `{cp_fulfill}` tag, marking the active redemption as Fulfilled via Helix. | `{cp_fulfill}` |
| twitch | `{cp_input}` | `CpInputTagHandler` | Handles the Twitch `{cp_input}` tag returning the viewer's literal text input without re-parsing template syntax. | `{cp_input}` |
| twitch | `{cp_prompt}` | `CpPromptTagHandler` | Handles the Twitch `{cp_prompt}` tag returning the redeemed custom reward prompt description. | `{cp_prompt}` |
| twitch | `{cp_redemption_id}` | `CpRedemptionIdTagHandler` | Handles the Twitch `{cp_redemption_id}` tag returning the unique redemption identifier. | `{cp_redemption_id}` |
| twitch | `{cp_reward_id}` | `CpRewardIdTagHandler` | Handles the Twitch `{cp_reward_id}` tag returning the custom reward identifier. | `{cp_reward_id}` |
| twitch | `{cp_status}` | `CpStatusTagHandler` | Handles the Twitch `{cp_status}` tag returning the current redemption fulfillment status. | `{cp_status}` |
| twitch | `{cp_title}` | `CpTitleTagHandler` | Handles the Twitch `{cp_title}` tag returning the redeemed custom reward title. | `{cp_title}` |
| twitch | `{cp_user}` | `CpUserTagHandler` | Handles the Twitch `{cp_user}` tag returning the redeemer's display name (falling back to login). | `{cp_user}` |
| twitch | `{cp_user_id}` | `CpUserIdTagHandler` | Handles the Twitch `{cp_user_id}` tag returning the redeemer's Twitch user ID. | `{cp_user_id}` |
| twitch | `{cp_username}` | `CpUsernameTagHandler` | Handles the Twitch `{cp_username}` tag returning the redeemer's login name. | `{cp_username}` |
| twitch | `{downtime}` | `TwitchDowntimeTagHandler` | Handles the Twitch `{downtime [channel]}` tag using memoized String) and ITwitchStreamHistoryProvider. | `{downtime}`<br/>`{downtime "twitchdev"}`<br/>`{downtime {1}}` |
| twitch | `{followage}` | `TwitchFollowageTagHandler` | Handles the Twitch `{followage [user] [channel]}` tag using memoized String}) and String) lookups. | `{followage}`<br/>`{followage "@alice"}`<br/>`{followage "alice" "twitchdev"}` |
| twitch | `{followdate}` | `TwitchFollowdateTagHandler` | Handles the Twitch `{followdate [user] [channel]}` tag using memoized String}) and String) lookups. | `{followdate}`<br/>`{followdate "@alice"}`<br/>`{followdate "alice" "twitchdev"}` |
| twitch | `{followers}` | `TwitchFollowersTagHandler` | Handles the Twitch `{followers [channel]}` tag with memoized String) lookup. | `{followers}`<br/>`{followers "twitchdev"}`<br/>`{followers {1}}` |
| twitch | `{game}` | `TwitchGameTagHandler` | Handles the Twitch `{game [channel]}` tag with per-message memoization over String) and String}) fallback. | `{game}`<br/>`{game "twitchdev"}`<br/>`{game {1}}` |
| twitch | `{games_played}` | `TwitchGamesPlayedTagHandler` | Handles the Twitch `{games_played}` tag using ITwitchStreamHistoryProvider. | `{games_played}` |
| twitch | `{hours}` | `TwitchHoursTagHandler` | Handles the Twitch `{hours [user] [decimals]}` tag using IViewerLoyaltyStore watch time formatted with InvariantCulture. | `{hours}`<br/>`{hours "@alice"}`<br/>`{hours "alice" 1}` |
| twitch | `{playtime}` | `TwitchPlaytimeTagHandler` | Handles the Twitch `{playtime}` tag using ITwitchStreamHistoryProvider and TimeProvider. | `{playtime}` |
| twitch | `{subscribers}` | `TwitchSubscribersTagHandler` | Handles the Twitch `{subscribers}` tag with memoized String) lookup. | `{subscribers}` |
| twitch | `{team_member_followers}` | `TwitchTeamMemberFollowersTagHandler` | Handles the Twitch `{team_member_followers <team> <user>}` tag using memoized team and follower lookups. | `{team_member_followers "streamers" "alice"}`<br/>`{team_member_followers "streamers" "@alice"}`<br/>`{team_member_followers "streamers" {1}}` |
| twitch | `{team_member_game}` | `TwitchTeamMemberGameTagHandler` | Handles the Twitch `{team_member_game <team> <user>}` tag using memoized team, stream, and channel lookups. | `{team_member_game "streamers" "alice"}`<br/>`{team_member_game "streamers" "@alice"}`<br/>`{team_member_game "streamers" {1}}` |
| twitch | `{team_member_url}` | `TwitchTeamMemberUrlTagHandler` | Handles the Twitch `{team_member_url <team> <user>}` tag using memoized String). | `{team_member_url "streamers" "alice"}`<br/>`{team_member_url "streamers" "@alice"}`<br/>`{team_member_url "streamers" {1}}` |
| twitch | `{team_members}` | `TwitchTeamMembersTagHandler` | Handles the Twitch `{team_members <team>}` tag using memoized String). | `{team_members "streamers"}`<br/>`{team_members {1}}` |
| twitch | `{team_name}` | `TwitchTeamNameTagHandler` | Handles the Twitch `{team_name <team>}` tag using memoized String). | `{team_name "streamers"}`<br/>`{team_name {1}}` |
| twitch | `{team_random_member}` | `TwitchTeamRandomMemberTagHandler` | Handles the Twitch `{team_random_member <team>}` tag using memoized String). | `{team_random_member "streamers"}`<br/>`{team_random_member {1}}` |
| twitch | `{team_url}` | `TwitchTeamUrlTagHandler` | Handles the Twitch `{team_url <team>}` tag using memoized String). | `{team_url "streamers"}`<br/>`{team_url {1}}` |
| twitch | `{title}` | `TwitchTitleTagHandler` | Handles the Twitch `{title [channel]}` tag with per-message memoization over String) and String}) fallback. | `{title}`<br/>`{title "twitchdev"}`<br/>`{title {1}}` |
| twitch | `{uptime}` | `TwitchUptimeTagHandler` | Handles the Twitch `{uptime [channel]}` tag using memoized String) and TimeProvider. | `{uptime}`<br/>`{uptime "twitchdev"}`<br/>`{uptime {1}}` |
| twitch | `{viewers}` | `TwitchViewersTagHandler` | Handles the Twitch `{viewers [channel]}` tag with memoized String) lookup. | `{viewers}`<br/>`{viewers "twitchdev"}`<br/>`{viewers {1}}` |
| youtube | `{yt_chapters}` | `YouTubeChaptersTagHandler` | Handles the `{yt_chapters}` YouTube template tag, returning the formatted `HH:mm:ss` VOD chapter block. | `{yt_chapters}` |
| youtube | `{yt_latest_short}` | `YouTubeLatestShortTagHandler` | Handles the `{yt_latest_short}` YouTube template tag. | `{yt_latest_short}`<br/>`{yt_latest_short "URL"}`<br/>`{yt_latest_short "TITLE"}` |
| youtube | `{yt_latest_video}` | `YouTubeLatestVideoTagHandler` | Handles the `{yt_latest_video}` YouTube template tag. | `{yt_latest_video}`<br/>`{yt_latest_video "URL"}`<br/>`{yt_latest_video "TITLE"}` |
