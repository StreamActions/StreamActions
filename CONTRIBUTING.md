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

# Contributing to StreamActions

Thanks for taking the time to contribute to StreamActions!

The following guidelines cover contributing to StreamActions and its packages, which are hosted in the [StreamActions Organization](https://github.com/StreamActions) on GitHub. Use your best judgment, and feel free to propose updates to this document in a pull request.

## Table of Contents

- [Code of Conduct](#code-of-conduct)
- [Have a Question?](#have-a-question)
- [How Can I Contribute?](#how-can-i-contribute)
  - [Reporting Bugs](#reporting-bugs)
    - [Before Submitting a Bug Report](#before-submitting-a-bug-report)
    - [How Do I Submit a Good Bug Report?](#how-do-i-submit-a-good-bug-report)
  - [Suggesting Enhancements](#suggesting-enhancements)
    - [Before Submitting an Enhancement Suggestion](#before-submitting-an-enhancement-suggestion)
    - [How Do I Submit a Good Enhancement Suggestion?](#how-do-i-submit-a-good-enhancement-suggestion)
  - [Your First Code Contribution](#your-first-code-contribution)
  - [Pull Requests](#pull-requests)
- [Styleguides](#styleguides)
  - [Prose and Documentation Style](#prose-and-documentation-style)
  - [Git Commit Messages](#git-commit-messages)
  - [C# Styleguide](#c-styleguide)
    - [Types and Type Members](#types-and-type-members)
    - [Code](#code)
    - [Spacing, Indenting, and New Lines](#spacing-indenting-and-new-lines)
    - [Naming](#naming)
    - [XML Documentation](#xml-documentation)
    - [Versioning and GUIDs](#versioning-and-guids)
    - [Output and Logging](#output-and-logging)
    - [Testing](#testing)
  - [Database Styleguide (EF Core 10)](#database-styleguide-ef-core-10)
  - [Chat and Localization Styleguide](#chat-and-localization-styleguide)
- [Development Environment](#development-environment)
  - [Required Tools](#required-tools)
  - [Recommended Tools and Editors](#recommended-tools-and-editors)
  - [Optional Visual Studio Extensions](#optional-visual-studio-extensions)
  - [Offline Verification Workflow](#offline-verification-workflow)
- [Additional Notes](#additional-notes)
  - [Use of AI](#use-of-ai)
  - [Issue and Pull Request Labels](#issue-and-pull-request-labels)
    - [Type of Issue and Issue State](#type-of-issue-and-issue-state)
- [Acknowledgments](#acknowledgments)

## Code of Conduct

This project and everyone participating in it are governed by the [StreamActions Code of Conduct](CODE_OF_CONDUCT.md). By participating, you are expected to uphold this code. Please report unacceptable behavior using the instructions in `CODE_OF_CONDUCT.md`.

## Have a Question?

> **Note:** Please do not file an issue to ask a usage question. You will get faster help on Discord.

- [StreamActions Discord](https://discord.gg/awAuH8W)

## How Can I Contribute?

### Reporting Bugs

Before creating a bug report, check [this list](#before-submitting-a-bug-report) to see whether it has already been tracked. When filing a new report, fill out [the bug report template](.github/ISSUE_TEMPLATE/bug_report.md) with as much reproducible detail as possible.

> **Note:** If you find a **Closed** issue that appears to match what you are experiencing, open a new issue and link back to the original issue.

#### Before Submitting a Bug Report

- **Search existing issues** with [GitHub search](https://github.com/search?q=+is%3Aissue+user%3AStreamActions). If an open issue already covers the problem, add your diagnostic details there instead of opening a duplicate.

#### How Do I Submit a Good Bug Report?

Bugs are tracked as [GitHub issues](https://docs.github.com/en/issues/tracking-your-work-with-issues/using-issues/about-issues). Provide:

- **Clear, descriptive title** summarizing the failure.
- **Exact reproduction steps**, including how you launched StreamActions (for example, CLI command, container invocation, or service mode) and where the action originated (web panel, console/IPC, Twitch chat, YouTube Live, or Discord).
- **Specific examples**, formatted with [Markdown code blocks](https://docs.github.com/en/get-started/writing-on-github/getting-started-with-writing-and-format-on-github/basic-writing-and-formatting-syntax#quoting-code).
- **Observed behavior** and **expected behavior** (plus why you expected it).
- **Screenshots or short screen recordings**, captured with your operating system's built-in screen recorder or [OBS Studio](https://obsproject.com/).
- **Crash logs and stack traces**, attached as a [code block](https://docs.github.com/en/get-started/writing-on-github/getting-started-with-writing-and-format-on-github/basic-writing-and-formatting-syntax#quoting-code), [file attachment](https://docs.github.com/en/get-started/writing-on-github/working-with-advanced-formatting/attaching-files), or [GitHub Gist](https://gist.github.com/).
- **Performance or memory captures**, using [.NET diagnostics tools](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/) when reporting CPU, memory, or latency regressions.
- **Environment and configuration context:**
  - StreamActions version or commit SHA.
  - Operating system name and version (plus container/VM details, if applicable).
  - Database provider (SQLite, PostgreSQL, MySQL 8.4, MariaDB 11.8, or SQL Server) and whether it runs locally or remotely.
  - Node mode (`Source`, `Sink`, `Web`, or `Hub`) and whether multiple workspaces or channels run inside a single instance.
  - Whether external plugins or ClearScript V8 scripts are enabled.

### Suggesting Enhancements

Before creating an enhancement request, search [existing issues](https://github.com/search?q=+is%3Aissue+user%3AStreamActions). Fill out [the feature request template](.github/ISSUE_TEMPLATE/feature_request.md).

#### Before Submitting an Enhancement Suggestion

- Search open issues first and comment on an existing issue if it matches your proposal.

#### How Do I Submit a Good Enhancement Suggestion?

- **Clear, descriptive title** identifying the proposed capability.
- **Step-by-step workflow description**, including sample inputs or snippets in Markdown code blocks.
- **Current behavior vs. expected behavior**, explaining why the change helps most StreamActions users rather than belonging in an external `.saplugin` package.
- **Screenshots or screen recordings** (using your OS built-in recorder or [OBS Studio](https://obsproject.com/)), if helpful.
- **Examples from other tools or services**, if applicable.
- **StreamActions version and OS** you are using.

### Your First Code Contribution

Browse [help wanted issues][search-streamactions-repo-label-help-wanted] for good starting points.

### Pull Requests

Our pull request process aims to maintain code quality, solve real user problems, welcome community contributions, and keep review sustainable.

1. Follow the instructions in [the pull request template](.github/pull_request_template.md).
2. Follow the [styleguides](#styleguides) and repository rules in `AGENTS.md` and `.agents/rules/`.
3. After opening the pull request, confirm that all [status checks](https://docs.github.com/en/pull-requests/collaborating-with-pull-requests/collaborating-on-repositories-with-code-quality-features/about-status-checks) pass.
   <details><summary>What if a status check fails?</summary>If a status check fails and you believe the failure is unrelated to your change, leave a comment explaining why. A maintainer will review and re-run the check or open an issue if it is a false positive.</details>

Reviewers may request additional tests, documentation, or design adjustments before merging.

## Styleguides

### Prose and Documentation Style

- Use **serial (Oxford) commas** in prose, comments, XMLDoc, UI copy, and documentation (for example, "SQLite, PostgreSQL, and SQL Server"), except when clarity requires omitting them.
- Use standard ASCII apostrophes (`'`) instead of curly apostrophes.
- Use inclusive, neutral language across code, identifiers, UI copy, comments, and documentation (for example, `blocklist`, `allowlist`, `primary`/`main`, `sample`/`placeholder`, and `disable switch`).
- Do not add narrator comments that simply restate the next line of code.

### Git Commit Messages

- Use the present tense ("Add feature", not "Added feature").
- Use the imperative mood ("Move cursor to...", not "Moves cursor to...").
- Limit the first line to 72 characters or less.
- Reference issues and pull requests after the first line when relevant.
- Optionally start the commit message with an applicable emoji:
  - `:art:` when improving format or structure
  - `:racehorse:` when improving performance
  - `:non-potable_water:` when plugging memory leaks
  - `:memo:` when writing docs
  - `:penguin:` when fixing something on Linux
  - `:apple:` when fixing something on macOS
  - `:checkered_flag:` when fixing something on Windows
  - `:bug:` when fixing a bug
  - `:fire:` when removing code or files
  - `:green_heart:` when fixing the CI build
  - `:white_check_mark:` when adding tests
  - `:lock:` when dealing with security
  - `:arrow_up:` when upgrading dependencies
  - `:arrow_down:` when downgrading dependencies
  - `:shirt:` when removing analyzer or linter warnings

### C# Styleguide

All C# code must adhere to the [Microsoft .NET Framework Design Guidelines](https://learn.microsoft.com/en-us/dotnet/standard/design-guidelines/) and the analyzer and style rules configured in `.editorconfig` and `Directory.Build.props` (`AnalysisLevel` and `AnalysisLevelStyle` set to `latest-all`, `EnforceCodeStyleInBuild` enabled).

#### Types and Type Members

- Include XML documentation comments on all types and type members.
- Order `using` statements lexicographically.
- Keep formatting consistent with `.editorconfig` and `dotnet format`. Existing files may use `#region` blocks grouped by access level (`public`, `protected`, `internal`, `protected internal`, `private`, `private protected`) and member kind (fields, constructors, destructors, delegates, events, enums, interfaces, properties, indexers, methods, structs, and classes); do not introduce unnecessary churn just to reorder regions.

#### Code

- Avoid platform-dependent code where portable .NET APIs exist.
- Avoid P/Invoke unless explicitly approved by maintainers.
- Include the license header from `StreamActions.sln.licenseheader` at the top of files whose format supports it (files inside `.github/` and `.agents/` are exempt, and `README.md` uses a `## License` section).
- Qualify instance field, property, method, and event access with `this.`.
- Prefer predefined types (`string`, `int`, and so on).
- Use explicit types instead of `var`.
- Always use braces.
- Always use parentheses for clarity in arithmetic, binary, and relational expressions.
- Prefer object and collection initializers.
- Prefer pattern matching over `is` with casts or redundant null checks.
- Prefer conditional expressions where practical.
- Prefer compound assignments, index operators, and range operators.
- Use expression bodies where they improve clarity and match `.editorconfig`.
- Use the `_` discard operator when a return value is intentionally ignored.
- Prefer null-coalescing and null-conditional operators where appropriate.
- Use `is null` and `is not null` for reference null checks.
- Prefer `readonly` fields.
- Avoid unused parameters.
- Only suppress warnings when genuinely necessary, prefer attribute-based suppression in source, and provide a clear `Justification` explaining why.

#### Spacing, Indenting, and New Lines

- No trailing whitespace.
- Four-space indentation, no tabs.
- Indent block contents, `case` contents, and `case` labels, not braces.
- Place open braces, `else`, `catch`, and `finally` on new lines.
- Place members in object initializers and anonymous types on new lines.
- Place query expression clauses on new lines.
- Insert a space after flow-control keywords, before and after colons in base/interface declarations, after commas, after each semicolon in `for`, and on both sides of binary operators.

#### Naming

All members follow Microsoft naming conventions:

- Interfaces start with `I`.
- Types, non-field members, namespaces, delegates, and public or protected fields use `PascalCase`.
- Parameters use `camelCase`.
- Private and internal fields use `camelCase` with a `_` prefix.

#### XML Documentation

- XML documentation is required on all types and members, regardless of accessibility.
- Use `<see>` and `<paramref>` when referencing types, members, or parameters.
- Include `<exception>` tags when a member throws documented exceptions.
- Wrap language keywords such as `true`, `false`, and `null` in `<see langword="..."/>`.
- End XMLDoc sentences with a period.
- `<inheritdoc/>` is allowed where appropriate.

#### Versioning and GUIDs

- Plugins and platform modules implement the contracts in `StreamActions.Abstractions` (`IPlugin`, `IPluginStartup`, and related interfaces) and `StreamActions.Web.Abstractions` (`IPlatformUiModule` and related interfaces) rather than legacy monolithic base interfaces.
- Assemblies declare versions in their `.csproj` files (or shared MSBuild properties).
- Versioning follows `Major.Minor.Patch[.HotFix]`, where omitting `.HotFix` indicates `0`:
  - **Major:** Breaking changes; never decreases or resets.
  - **Minor:** Backward-compatible enhancements; resets `Patch` and `HotFix` to `0`.
  - **Patch:** Backward-compatible bug or security fixes; resets `HotFix` to `0`.
  - **HotFix:** Immediate fix for a regression introduced in the current `Patch` release.
- Identifiers that require GUIDs use randomly generated GUIDv4 values.

#### Output and Logging

- Use dependency-injected `ILogger<T>` instances (from `Microsoft.Extensions.Logging`) for diagnostic logging.
- Prefer source-generated `[LoggerMessage]` partial methods over interpolated log strings.
- Use US English and ISO 8601 timestamps for structured logs.
- Reserve `LogLevel.Information` and above for actionable operational events; keep `LogLevel.Debug` concise and place verbose tracing in `LogLevel.Trace`.
- Route user-facing output through `IStreamActionsLocalizer` so messages can be localized.

#### Testing

- Write xUnit v3 tests with FluentAssertions in the matching `<Project>.Tests` project.
- Cover all public members and practical non-public paths.
- Use `FakeTimeProvider` (`Microsoft.Extensions.TimeProvider.Testing`) instead of real wall-clock sleeps, and keep unit and integration tests completely offline (for example, in-memory SQLite and loopback/in-memory Kestrel via `WebApplicationFactory`).
- Add or update Playwright + Deque AxeCore WCAG 2.2 AA tests in `StreamActions.Web.E2E.Tests` when changing user-facing Blazor UI.

### Database Styleguide (EF Core 10)

Persistence lives in `StreamActions.Database` using EF Core 10 across five supported providers: **SQLite**, **PostgreSQL**, **MySQL 8.4**, **MariaDB 11.8**, and **SQL Server**.

- **Three-Tier Storage Model:** Separate host/cluster-level data, workspace-scoped tenant data, and platform/plugin-specific key-value or entity storage cleanly.
- **Entity Configuration:** Place fluent mappings in `IEntityTypeConfiguration<T>` classes under `StreamActions.Database/Configurations/<Area>/`, mirroring `StreamActions.Core/Entities/<Area>/`.
- **Naming Conventions:** Use `EFCore.NamingConventions` (`UseSnakeCaseNamingConvention()`) for consistent cross-provider table, column, and constraint naming rather than ad hoc camelCase table names.
- **Tenant Isolation:** Scope workspace-owned entities with `WorkspaceId`, and include it in indexes, unique constraints, and query filters so tenants cannot read or mutate each other's data.
- **Indexes and Foreign Keys:** Index only columns used regularly in `WHERE`, `ORDER BY`, or `GROUP BY` predicates, and define explicit foreign-key delete behaviors that work uniformly across SQLite, PostgreSQL, MySQL 8.4, MariaDB 11.8, and SQL Server.
- **Expand-and-Contract Migrations:** Keep schema migrations backward-compatible across rolling upgrades by adding nullable columns/tables first, backfilling data, switching reads/writes, and removing deprecated schema elements only in a later release.

### Chat and Localization Styleguide

- Use dependency-injected `IStreamActionsLocalizer` instead of static singletons for all hard-coded user-facing chat and UI strings.
- Dispatch built-in and custom commands through `ICommandDispatcher` and `IBuiltInCommandRegistry`, rather than hard-coding command prefixes or bypassing permission/cooldown checks.
- Author dynamic responses with `{tag}` AST templates (for example, `{sender}` and `{command.prefix}`) so command prefixes and localization stay configurable per workspace.
- Address the sender by display name when replying to interactive chat commands where appropriate.
- Follow the usage format `@{DisplayName}, Description. Usage: {CommandPrefix}command subcommand [required] [optional (optional)]`.
- Paginate multi-message outputs using `{CommandPrefix}command <page>`.

## Development Environment

### Required Tools

- **.NET 10.0 SDK**
- **Git** (GPG or SSH commit signing is optional, but encouraged)
- **GitHub account** linked to your commit email address
- **Python 3.13+ with [`uv`](https://docs.astral.sh/uv/)** (when working on `DocParser`, `TldRegexUpdater`, `DependencyUpdater`, or coverage gate scripts)
- **Node.js LTS** (when editing or running `.github/scripts/*.mjs` unit tests)
- **Playwright browsers** (when running `StreamActions.Web.E2E.Tests`)

Bootstrap local .NET tools after cloning:

```bash
dotnet tool restore
```

### Recommended Tools and Editors

StreamActions builds and runs cross-platform on Windows, Linux, and macOS using any of:

- **Visual Studio 2026** (with the *ASP.NET and web development* workload and optional *Python development* workload)
- **Visual Studio Code** (with C# Dev Kit)
- **JetBrains Rider**
- **Command line (`dotnet` CLI)**

### Optional Visual Studio Extensions

- **License Header Manager** (optional) — adds a right-click menu action in *Solution Explorer* to insert headers from `StreamActions.sln.licenseheader`.

Formatting, code style, and analyzer rules are enforced directly by `.editorconfig`, `Directory.Build.props`, and `dotnet format`, so no other IDE extensions are required.

### Offline Verification Workflow

Run verification commands scoped to the projects you touched (all unit and integration tests run offline using in-memory SQLite, `FakeTimeProvider`, and loopback test servers):

```bash
dotnet format StreamActions.sln --include <changed-files> --verify-no-changes
dotnet build <Project>/<Project>.csproj -warnaserror -v q -nologo
dotnet test <Project>.Tests/<Project>.Tests.csproj --filter "Category!=E2E" -v q -nologo
```

For JavaScript automation scripts in `.github/scripts/`:

```bash
node --test .github/scripts/update-docparser-issues.test.mjs
```

For Python tooling projects (`DocParser`, `TldRegexUpdater`, `DependencyUpdater`), run commands via `uv run --project <Folder>`.

## Additional Notes

### Use of AI

Contributors may use Generative AI coding platforms and models — including, but not limited to, Google Antigravity, GitHub Copilot, Gemini, Claude, or other AI coding agents — to assist with development.

All AI-assisted contributions follow a **No Vibecoding / No AI Slop** standard:

- You must read, understand, audit, and take full personal responsibility for every line you submit.
- Remove narrator comments, hallucinated APIs, dead abstractions, swallowed exceptions, and unjustified warning suppressions before opening a pull request.
- AI tools working in this repository should read and follow `AGENTS.md`, `.agents/rules/`, and `.agents/skills/` (including `.agents/skills/dotnet-build-verify/SKILL.md` for C# verification).
- AI-assisted pull requests must pass the exact same formatting, build, analyzer, test, accessibility, and review gates as human-authored pull requests.

### Issue and Pull Request Labels

Use [GitHub search](https://docs.github.com/en/search-github/searching-on-github/searching-issues-and-pull-requests) to filter issues and pull requests by label, such as [open pull requests with no comments](https://github.com/search?utf8=%E2%9C%93&q=is%3Aopen+is%3Apr+repo%3AStreamActions%2FStreamActions+comments%3A0).

#### Type of Issue and Issue State

| Label name | Search | Description |
| :-- | :-- | :-- |
| `bug` | [search][search-streamactions-repo-label-bug] | Something is not working. |
| `documentation` | [search][search-streamactions-repo-label-documentation] | Improvements or additions to documentation. |
| `duplicate` | [search][search-streamactions-repo-label-duplicate] | This issue or pull request already exists. |
| `enhancement` | [search][search-streamactions-repo-label-enhancement] | New features or feature requests. |
| `help wanted` | [search][search-streamactions-repo-label-help-wanted] | Extra attention is needed. |
| `invalid` | [search][search-streamactions-repo-label-invalid] | This does not seem right. |
| `question` | [search][search-streamactions-repo-label-question] | Further information is requested. |
| `performance` | [search][search-streamactions-repo-label-performance] | Something is too slow or wasting resources. |
| `refactor` | [search][search-streamactions-repo-label-refactor] | Code restructuring without behavior changes. |
| `testing` | [search][search-streamactions-repo-label-testing] | Something needs testing. |
| `wontfix` | [search][search-streamactions-repo-label-wontfix] | This will not be worked on. |

## Acknowledgments

Portions of the structure of this document were adapted from the original [Atom contributing guidelines](https://github.com/atom/atom/blob/master/CONTRIBUTING.md).

[search-streamactions-repo-label-bug]: https://github.com/search?q=is%3Aopen+is%3Aissue+repo%3AStreamActions%2FStreamActions+label%3Abug
[search-streamactions-repo-label-documentation]: https://github.com/search?q=is%3Aopen+is%3Aissue+repo%3AStreamActions%2FStreamActions+label%3Adocumentation
[search-streamactions-repo-label-duplicate]: https://github.com/search?q=is%3Aopen+is%3Aissue+repo%3AStreamActions%2FStreamActions+label%3Aduplicate
[search-streamactions-repo-label-enhancement]: https://github.com/search?q=is%3Aopen+is%3Aissue+repo%3AStreamActions%2FStreamActions+label%3Aenhancement
[search-streamactions-repo-label-help-wanted]: https://github.com/search?q=is%3Aopen+is%3Aissue+repo%3AStreamActions%2FStreamActions+label%3Ahelp%20wanted
[search-streamactions-repo-label-invalid]: https://github.com/search?q=is%3Aopen+is%3Aissue+repo%3AStreamActions%2FStreamActions+label%3Ainvalid
[search-streamactions-repo-label-question]: https://github.com/search?q=is%3Aopen+is%3Aissue+repo%3AStreamActions%2FStreamActions+label%3Aquestion
[search-streamactions-repo-label-performance]: https://github.com/search?q=is%3Aopen+is%3Aissue+repo%3AStreamActions%2FStreamActions+label%3Aperformance
[search-streamactions-repo-label-refactor]: https://github.com/search?q=is%3Aopen+is%3Aissue+repo%3AStreamActions%2FStreamActions+label%3Arefactor
[search-streamactions-repo-label-testing]: https://github.com/search?q=is%3Aopen+is%3Aissue+repo%3AStreamActions%2FStreamActions+label%3Atesting
[search-streamactions-repo-label-wontfix]: https://github.com/search?q=is%3Aopen+is%3Aissue+repo%3AStreamActions%2FStreamActions+label%3Awontfix
