<!--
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
-->

# Migrating from PhantomBot

The StreamActions Migration Wizard imports PhantomBot data directly from multiple datastore formats without requiring you to re-enter commands, aliases, quotes, or death counters by hand.

## Supported PhantomBot Export Formats

- **`com.gmt2001.datastore2` SQLite database** (`.db` / `.sqlite` / `.sqlite3`)
- **H2 backup archives** (`./dbbackup/*.h2.sql.gz`)
- **MySQL / MariaDB SQL dumps** (`.sql`)

Take a fresh backup while PhantomBot is idle (or stop PhantomBot briefly before copying SQLite files) so the snapshot is consistent.

## Data Mapping

| PhantomBot Table / Artifact | StreamActions Destination |
| --- | --- |
| Custom commands and aliases | `Commands.razor` with `{tag}` AST responses and shared-state aliases |
| `phantombot_commandtoken` | Workspace encrypted secret vault referenced as `$secret.NAME` (never left in plain-text command strings) |
| `phantombot_deathctr` | `WorkspaceCounters` (scoped `PerGame` by game/category name so historical death totals stay intact) |
| Virtual `.txt` files (`readfile` / `writefile` targets) | Workspace data store editable in `DataStoreEditor.razor` |
| Quotes, timers, cooldowns, and point balances | Matching workspace quotes, timers, command cooldowns, and loyalty balances |

## Step-by-Step Checklist

1. Open **Migration** (`MigrationWizard.razor`) and select **PhantomBot**.
2. Upload your SQLite file, `./dbbackup/*.h2.sql.gz` archive, or MySQL/MariaDB SQL dump.
3. Review every flagged item in the dry-run preview:
   - Confirm each migrated `phantombot_commandtoken` maps to its intended `$secret.NAME` entry and verify the secret value after import.
   - Check `phantombot_deathctr` entries and confirm each counter command binds the right `BoundCounterName` and `PerGame` scope.
   - Inspect commands referencing virtual `.txt` files and verify they now read/write through `DataStoreEditor.razor`.
   - Rewrite any skipped `(customapi ...)` or inline script commands using ClearScript V8 (`fetch()` + `$secret.NAME`) or Action Blocks (`HttpRequest`).
4. Commit the import and test `!deaths`, aliases, quotes, and migrated API commands in a private test or offline chat.
