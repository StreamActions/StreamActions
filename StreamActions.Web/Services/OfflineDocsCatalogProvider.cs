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

using StreamActions.Web.Components.Layout;
using System.Reflection;
using System.Text.Json;

namespace StreamActions.Web.Services;

/// <summary>
/// Loads and caches the offline JSON documentation catalogs embedded inside <c>StreamActions.Web</c>.
/// </summary>
public sealed class OfflineDocsCatalogProvider
{
    /// <summary>
    /// Embedded resource name for the command template tags catalog.
    /// </summary>
    private const string _tagsResourceName = "StreamActions.Web.Resources.Docs.tags-catalog.json";

    /// <summary>
    /// Embedded resource name for the Action Blocks catalog.
    /// </summary>
    private const string _actionBlocksResourceName = "StreamActions.Web.Resources.Docs.action-blocks.json";

    /// <summary>
    /// Embedded resource name for the permissions catalog.
    /// </summary>
    private const string _permissionsResourceName = "StreamActions.Web.Resources.Docs.permissions-catalog.json";

    /// <summary>
    /// Case-insensitive JSON serializer options used when deserializing embedded catalog payloads.
    /// </summary>
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// Lazy-loaded embedded tag catalog snapshot.
    /// </summary>
    private readonly Lazy<IReadOnlyList<DocsTagEntry>> _tags;

    /// <summary>
    /// Lazy-loaded embedded Action Blocks catalog snapshot.
    /// </summary>
    private readonly Lazy<DocsActionBlocksCatalog> _actionBlocks;

    /// <summary>
    /// Lazy-loaded embedded permissions catalog snapshot.
    /// </summary>
    private readonly Lazy<IReadOnlyList<DocsPermissionEntry>> _permissions;

    /// <summary>
    /// Initializes a new instance of the <see cref="OfflineDocsCatalogProvider"/> class loading from the <see cref="HelpDrawer"/> assembly.
    /// </summary>
    public OfflineDocsCatalogProvider()
        : this(typeof(HelpDrawer).Assembly)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="OfflineDocsCatalogProvider"/> class loading embedded resources from <paramref name="resourceAssembly"/>.
    /// </summary>
    /// <param name="resourceAssembly">The assembly containing embedded JSON documentation catalogs.</param>
    public OfflineDocsCatalogProvider(Assembly resourceAssembly)
    {
        ArgumentNullException.ThrowIfNull(resourceAssembly);

        this._tags = new Lazy<IReadOnlyList<DocsTagEntry>>(() => LoadTags(resourceAssembly));
        this._actionBlocks = new Lazy<DocsActionBlocksCatalog>(() => LoadActionBlocks(resourceAssembly));
        this._permissions = new Lazy<IReadOnlyList<DocsPermissionEntry>>(() => LoadPermissions(resourceAssembly));
    }

    /// <summary>
    /// Gets a shared cached instance backed by the <see cref="HelpDrawer"/> assembly.
    /// </summary>
    public static OfflineDocsCatalogProvider Shared { get; } = new();

    /// <summary>
    /// Gets all embedded command template tag entries ordered deterministically by platform and tag name.
    /// </summary>
    /// <returns>A read-only list of <see cref="DocsTagEntry"/> records, or an empty list when unbundled.</returns>
    public IReadOnlyList<DocsTagEntry> GetTags() => this._tags.Value;

    /// <summary>
    /// Gets the embedded Action Blocks catalog containing actions, triggers, and predicates.
    /// </summary>
    /// <returns>A <see cref="DocsActionBlocksCatalog"/> snapshot, defaulting to empty collections when unbundled.</returns>
    public DocsActionBlocksCatalog GetActionBlocks() => this._actionBlocks.Value;

    /// <summary>
    /// Gets all embedded permission descriptor entries ordered deterministically by category and key.
    /// </summary>
    /// <returns>A read-only list of <see cref="DocsPermissionEntry"/> records, or an empty list when unbundled.</returns>
    public IReadOnlyList<DocsPermissionEntry> GetPermissions() => this._permissions.Value;

    /// <summary>
    /// Reads and deserializes the embedded <c>tags-catalog.json</c> resource safely.
    /// </summary>
    /// <param name="assembly">The assembly to read from.</param>
    /// <returns>The parsed tag entries, or an empty list if absent or malformed.</returns>
    private static IReadOnlyList<DocsTagEntry> LoadTags(Assembly assembly)
    {
        DocsTagsCatalogEnvelope? envelope = ReadEmbeddedJson<DocsTagsCatalogEnvelope>(assembly, _tagsResourceName);
        return envelope?.Tags is { Count: > 0 } tags ? tags : [];
    }

    /// <summary>
    /// Reads and deserializes the embedded <c>action-blocks.json</c> resource safely.
    /// </summary>
    /// <param name="assembly">The assembly to read from.</param>
    /// <returns>The parsed Action Blocks catalog, or an empty snapshot if absent or malformed.</returns>
    private static DocsActionBlocksCatalog LoadActionBlocks(Assembly assembly)
    {
        DocsActionBlocksCatalog? catalog = ReadEmbeddedJson<DocsActionBlocksCatalog>(assembly, _actionBlocksResourceName);
        return catalog is null
            ? DocsActionBlocksCatalog.Empty
            : new DocsActionBlocksCatalog
            {
                SchemaVersion = catalog.SchemaVersion,
                Actions = catalog.Actions ?? [],
                Triggers = catalog.Triggers ?? [],
                Predicates = catalog.Predicates ?? [],
            };
    }

    /// <summary>
    /// Reads and deserializes the embedded <c>permissions-catalog.json</c> resource safely.
    /// </summary>
    /// <param name="assembly">The assembly to read from.</param>
    /// <returns>The parsed permission entries, or an empty list if absent or malformed.</returns>
    private static IReadOnlyList<DocsPermissionEntry> LoadPermissions(Assembly assembly)
    {
        DocsPermissionsCatalogEnvelope? envelope = ReadEmbeddedJson<DocsPermissionsCatalogEnvelope>(assembly, _permissionsResourceName);
        return envelope?.Permissions is { Count: > 0 } permissions ? permissions : [];
    }

    /// <summary>
    /// Reads an embedded JSON resource stream and deserializes it to <typeparamref name="T"/>, falling back to <see langword="default"/> on absence or parse error.
    /// </summary>
    /// <typeparam name="T">The target JSON payload type.</typeparam>
    /// <param name="assembly">The assembly hosting the embedded resource.</param>
    /// <param name="resourceName">The manifest resource name.</param>
    /// <returns>The deserialized value, or <see langword="null"/> if unavailable.</returns>
    private static T? ReadEmbeddedJson<T>(Assembly assembly, string resourceName) where T : class
    {
        using Stream? stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(stream, _jsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// JSON envelope for <c>tags-catalog.json</c>.
    /// </summary>
    private sealed record DocsTagsCatalogEnvelope
    {
        /// <summary>Gets the catalog schema version.</summary>
        public int? SchemaVersion { get; init; }

        /// <summary>Gets the list of template tag entries.</summary>
        public IReadOnlyList<DocsTagEntry>? Tags { get; init; }
    }

    /// <summary>
    /// JSON envelope for <c>permissions-catalog.json</c>.
    /// </summary>
    private sealed record DocsPermissionsCatalogEnvelope
    {
        /// <summary>Gets the catalog schema version.</summary>
        public int? SchemaVersion { get; init; }

        /// <summary>Gets the list of permission entries.</summary>
        public IReadOnlyList<DocsPermissionEntry>? Permissions { get; init; }
    }
}

/// <summary>
/// Represents a single offline documentation entry for a command template tag.
/// </summary>
public sealed record DocsTagEntry
{
    /// <summary>Gets the case-insensitive tag identifier.</summary>
    public string? TagName { get; init; }

    /// <summary>Gets the owning platform identifier, or <see langword="null"/> for universal tags.</summary>
    public string? PlatformId { get; init; }

    /// <summary>Gets the copyable template syntax snippet (for example, <c>{sender}</c>).</summary>
    public string? Syntax { get; init; }

    /// <summary>Gets the implementing CLR handler type full name.</summary>
    public string? HandlerType { get; init; }

    /// <summary>Gets the default English summary description.</summary>
    public string? Description { get; init; }

    /// <summary>Gets the usage example snippets extracted from the handler's XML documentation.</summary>
    public IReadOnlyList<string>? Examples { get; init; }
}

/// <summary>
/// Represents the offline Action Blocks documentation catalog.
/// </summary>
public sealed record DocsActionBlocksCatalog
{
    /// <summary>Gets an empty Action Blocks catalog instance.</summary>
    public static DocsActionBlocksCatalog Empty { get; } = new()
    {
        Actions = [],
        Triggers = [],
        Predicates = [],
    };

    /// <summary>Gets the catalog schema version.</summary>
    public int? SchemaVersion { get; init; }

    /// <summary>Gets all documented Action Block action handlers.</summary>
    public IReadOnlyList<DocsActionEntry>? Actions { get; init; }

    /// <summary>Gets all documented Action Block trigger descriptors.</summary>
    public IReadOnlyList<DocsTriggerEntry>? Triggers { get; init; }

    /// <summary>Gets all documented Action Block predicate descriptors.</summary>
    public IReadOnlyList<DocsPredicateEntry>? Predicates { get; init; }
}

/// <summary>
/// Represents a single offline documentation entry for an Action Block action handler.
/// </summary>
public sealed record DocsActionEntry
{
    /// <summary>Gets the unique action identifier.</summary>
    public string? ActionId { get; init; }

    /// <summary>Gets the owning platform identifier.</summary>
    public string? PlatformId { get; init; }

    /// <summary>Gets the human-readable action display name.</summary>
    public string? DisplayName { get; init; }

    /// <summary>Gets the hierarchical category path segments.</summary>
    public IReadOnlyList<string>? CategoryPath { get; init; }

    /// <summary>Gets the optional permission key required by this action.</summary>
    public string? RequiredPermissionKey { get; init; }

    /// <summary>Gets the optional default output variable name.</summary>
    public string? DefaultOutputVariableName { get; init; }

    /// <summary>Gets the ordered parameter schemas accepted by this action.</summary>
    public IReadOnlyList<DocsActionParameterEntry>? Parameters { get; init; }
}

/// <summary>
/// Represents a typed parameter schema for a documented Action Block action handler.
/// </summary>
public sealed record DocsActionParameterEntry
{
    /// <summary>Gets the parameter key.</summary>
    public string? Key { get; init; }

    /// <summary>Gets the UI display label.</summary>
    public string? Label { get; init; }

    /// <summary>Gets the parameter input kind name.</summary>
    public string? Kind { get; init; }

    /// <summary>Gets a value indicating whether the parameter is required.</summary>
    public bool? IsRequired { get; init; }

    /// <summary>Gets the optional default value.</summary>
    public string? DefaultValue { get; init; }

    /// <summary>Gets the optional fixed allowed values.</summary>
    public IReadOnlyList<string>? AllowedValues { get; init; }
}

/// <summary>
/// Represents a single offline documentation entry for an Action Block trigger descriptor.
/// </summary>
public sealed record DocsTriggerEntry
{
    /// <summary>Gets the unique trigger identifier.</summary>
    public string? TriggerId { get; init; }

    /// <summary>Gets the owning platform identifier.</summary>
    public string? PlatformId { get; init; }

    /// <summary>Gets the human-readable trigger display name.</summary>
    public string? DisplayName { get; init; }

    /// <summary>Gets the trigger description.</summary>
    public string? Description { get; init; }

    /// <summary>Gets the hierarchical category path segments.</summary>
    public IReadOnlyList<string>? CategoryPath { get; init; }

    /// <summary>Gets a value indicating whether this trigger supports cron or interval schedules.</summary>
    public bool? SupportsSchedule { get; init; }

    /// <summary>Gets the ordered output parameter definitions emitted by this trigger.</summary>
    public IReadOnlyList<DocsTriggerOutputEntry>? OutputParameters { get; init; }
}

/// <summary>
/// Represents an output parameter emitted by a documented Action Block trigger.
/// </summary>
public sealed record DocsTriggerOutputEntry
{
    /// <summary>Gets the output variable name.</summary>
    public string? Name { get; init; }

    /// <summary>Gets the human-readable parameter label.</summary>
    public string? Label { get; init; }

    /// <summary>Gets the parameter input kind name.</summary>
    public string? Kind { get; init; }
}

/// <summary>
/// Represents a single offline documentation entry for an Action Block predicate descriptor.
/// </summary>
public sealed record DocsPredicateEntry
{
    /// <summary>Gets the unique predicate dot-path key.</summary>
    public string? Key { get; init; }

    /// <summary>Gets the human-readable display label.</summary>
    public string? Label { get; init; }

    /// <summary>Gets the hierarchical category path segments.</summary>
    public IReadOnlyList<string>? CategoryPath { get; init; }

    /// <summary>Gets the expected value input kind name.</summary>
    public string? ValueKind { get; init; }

    /// <summary>Gets the optional predicate description.</summary>
    public string? Description { get; init; }

    /// <summary>Gets a value indicating whether the key supports a colon-delimited argument suffix.</summary>
    public bool? SupportsKeyArgument { get; init; }

    /// <summary>Gets the optional argument placeholder text.</summary>
    public string? ArgumentPlaceholder { get; init; }

    /// <summary>Gets the optional fixed list of allowed values.</summary>
    public IReadOnlyList<string>? AllowedValues { get; init; }
}

/// <summary>
/// Represents a single offline documentation entry for a permission descriptor.
/// </summary>
public sealed record DocsPermissionEntry
{
    /// <summary>Gets the unique permission key.</summary>
    public string? Key { get; init; }

    /// <summary>Gets the permission category name.</summary>
    public string? Category { get; init; }

    /// <summary>Gets the human-readable display name.</summary>
    public string? DisplayName { get; init; }

    /// <summary>Gets the default English description.</summary>
    public string? Description { get; init; }

    /// <summary>Gets a value indicating whether the permission is globally gated in Tier 1.</summary>
    public bool? IsGloballyGated { get; init; }

    /// <summary>Gets a value indicating whether the permission is a restricted global feature.</summary>
    public bool? IsDangerousGlobalFeature { get; init; }

    /// <summary>Gets the comma-separated default allowed platform designations.</summary>
    public string? DefaultAllowedDesignations { get; init; }

    /// <summary>Gets the default permission evaluation state name.</summary>
    public string? DefaultState { get; init; }
}

