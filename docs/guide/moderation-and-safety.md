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

# Moderation and Safety

StreamActions combines layered automated chat filters, Unicode normalization, first-time chatter safeguards, temporary link permits, and rapid emergency controls to keep busy chats safe.

## Link and TLD Filters

Link protection checks incoming messages against an IANA-derived TLD matching expression and configurable domain allowlists/blocklists. Choose one of three enforcement presets per workspace:

| Preset | Behavior |
| --- | --- |
| `Basic` | Blocks known malicious, phishing, or explicitly blocklisted domains while permitting common links. |
| `Moderate` | Blocks most unapproved external links and IP-address URLs, allowing configured trusted domains (such as clips on your own channel). |
| `Strict` | Blocks all detected links, obfuscated URLs, and invite codes unless the sender holds an exempt role or an active `!permit`. |

## Unicode Homoglyph Normalization

Attackers often disguise slurs, scam domains, or banned phrases using visually identical Unicode characters (confusables), zero-width joiners, or mixed scripts. Before running keyword, regex, or link filters, StreamActions normalizes chat messages to fold homoglyphs, strip invisible formatting characters, and detect obfuscated domains consistently across Latin, Cyrillic, Greek, and full-width character sets.

## First-Time Chatter Rules

When enabled, extra screening applies to accounts speaking in your workspace for the first time:

- Require stricter link filtering or hold first messages for moderator review.
- Trigger automated greetings or moderator highlights without flooding chat.
- Graduate chatters automatically after a configurable message count or follow age.

## Temporary Link Permits (`!permit`)

Moderators can temporarily allow a viewer to post a single link without modifying workspace filter rules:

```text
!permit <username> [duration]
```

Once the viewer posts a permitted message or the timer expires, standard link filtering resumes automatically.

## Emergency Lockdown

During a sudden brigade or harassment wave, moderators with the appropriate permission can trigger **Emergency Lockdown** from the web panel or chat:

- Switches chat into elevated restriction mode (for example, follower-only, subscriber-only, or slow mode depending on platform support).
- Pauses unmoderated overlay alerts and text-to-speech playback when linked to the Moderator Panic Bar.
- Logs the activation, actor, and timestamp in the workspace audit log.

Review channel conditions carefully before clearing lockdown and restoring normal chat rules.

## Automated Follow-Bot and Hate-Raid Burst Shield

StreamActions monitors follow, join, and message arrival rates over sliding windows. When a surge crosses your configured burst threshold:

1. Activates defensive actions automatically (such as enabling follower-only/sub-only verification, pausing on-screen follow alerts so bot names are not broadcast on stream, and elevating spam sensitivity).
2. Notifies moderators in the control panel and optional Discord mod-log channel.
3. Supports one-click recovery once the burst subsides, including exporting flagged account lists for platform reporting.

Tune burst thresholds to match your normal raid size so legitimate community raids are celebrated without triggering defensive suppression.
