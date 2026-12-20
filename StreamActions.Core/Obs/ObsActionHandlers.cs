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

namespace StreamActions.Core.Obs;

/// <summary>
/// Action Block handler switching the active OBS Studio program scene (<c>obs.switch_scene</c>).
/// </summary>
internal sealed class ObsSwitchSceneActionHandler : IPlatformActionHandler
{
    /// <inheritdoc/>
    public string ActionId => "obs.switch_scene";

    /// <inheritdoc/>
    public string PlatformId => "obs";

    /// <inheritdoc/>
    public IReadOnlyList<string> CategoryPath => ["OBS", "Scenes"];

    /// <inheritdoc/>
    public string DisplayName => "Switch OBS Scene";

    /// <inheritdoc/>
    public string RequiredPermissionKey => BuiltInPermissionKeys.ActionObsSwitchScene;

    /// <inheritdoc/>
    public IReadOnlyList<ActionParameterSchema> Parameters =>
    [
        new("sceneName", "Scene Name", ActionInputKind.TemplateString, IsRequired: true),
    ];

    /// <inheritdoc/>
    public async ValueTask<string?> ExecuteAsync(
        IActionExecutionContext context,
        IReadOnlyDictionary<string, string> resolvedParameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolvedParameters);

        string sceneName = resolvedParameters.GetValueOrDefault("sceneName") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(sceneName))
        {
            throw new ArgumentException("OBS sceneName parameter is required.", nameof(resolvedParameters));
        }

        if (context.DryRun)
        {
            return sceneName.Trim();
        }

        if (context.ServiceProvider?.GetService(typeof(IObsWebSocketService)) is not IObsWebSocketService obsService)
        {
            throw new InvalidOperationException("IObsWebSocketService is not registered.");
        }

        await obsService.SwitchSceneAsync(context.WorkspaceId, sceneName.Trim(), cancellationToken).ConfigureAwait(false);
        return sceneName.Trim();
    }
}

/// <summary>
/// Action Block handler setting or toggling OBS Studio scene source visibility (<c>obs.toggle_source</c>).
/// </summary>
internal sealed class ObsToggleSourceActionHandler : IPlatformActionHandler
{
    /// <inheritdoc/>
    public string ActionId => "obs.toggle_source";

    /// <inheritdoc/>
    public string PlatformId => "obs";

    /// <inheritdoc/>
    public IReadOnlyList<string> CategoryPath => ["OBS", "Sources"];

    /// <inheritdoc/>
    public string DisplayName => "Toggle OBS Source Visibility";

    /// <inheritdoc/>
    public string RequiredPermissionKey => BuiltInPermissionKeys.ActionObsToggleSource;

    /// <inheritdoc/>
    public string DefaultOutputVariableName => "obsSourceEnabled";

    /// <inheritdoc/>
    public IReadOnlyList<ActionParameterSchema> Parameters =>
    [
        new("sceneName", "Scene Name", ActionInputKind.TemplateString, IsRequired: true),
        new("sourceName", "Source Name", ActionInputKind.TemplateString, IsRequired: true),
        new("enabled", "Visibility State", ActionInputKind.SelectList, IsRequired: false, DefaultValue: "toggle", AllowedValues: ["toggle", "true", "false"]),
    ];

    /// <inheritdoc/>
    public async ValueTask<string?> ExecuteAsync(
        IActionExecutionContext context,
        IReadOnlyDictionary<string, string> resolvedParameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolvedParameters);

        string sceneName = resolvedParameters.GetValueOrDefault("sceneName") ?? string.Empty;
        string sourceName = resolvedParameters.GetValueOrDefault("sourceName") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(sceneName))
        {
            throw new ArgumentException("OBS sceneName parameter is required.", nameof(resolvedParameters));
        }

        if (string.IsNullOrWhiteSpace(sourceName))
        {
            throw new ArgumentException("OBS sourceName parameter is required.", nameof(resolvedParameters));
        }

        string rawEnabled = (resolvedParameters.GetValueOrDefault("enabled") ?? "toggle").Trim();
        bool? targetEnabled = rawEnabled.ToUpperInvariant() switch
        {
            "" or "TOGGLE" => null,
            "TRUE" => true,
            "FALSE" => false,
            _ => throw new ArgumentOutOfRangeException(
                nameof(resolvedParameters),
                rawEnabled,
                "OBS enabled parameter must be 'true', 'false', or 'toggle'."),
        };

        if (context.DryRun)
        {
            return targetEnabled.HasValue ? (targetEnabled.Value ? "true" : "false") : "toggle";
        }

        if (context.ServiceProvider?.GetService(typeof(IObsWebSocketService)) is not IObsWebSocketService obsService)
        {
            throw new InvalidOperationException("IObsWebSocketService is not registered.");
        }

        bool resultingState = await obsService
            .SetSourceVisibilityAsync(context.WorkspaceId, sceneName.Trim(), sourceName.Trim(), targetEnabled, cancellationToken)
            .ConfigureAwait(false);
        return resultingState ? "true" : "false";
    }
}

/// <summary>
/// Action Block handler triggering an OBS Studio hotkey by name (<c>obs.trigger_hotkey</c>).
/// </summary>
internal sealed class ObsTriggerHotkeyActionHandler : IPlatformActionHandler
{
    /// <inheritdoc/>
    public string ActionId => "obs.trigger_hotkey";

    /// <inheritdoc/>
    public string PlatformId => "obs";

    /// <inheritdoc/>
    public IReadOnlyList<string> CategoryPath => ["OBS", "Hotkeys"];

    /// <inheritdoc/>
    public string DisplayName => "Trigger OBS Hotkey";

    /// <inheritdoc/>
    public string RequiredPermissionKey => BuiltInPermissionKeys.ActionObsTriggerHotkey;

    /// <inheritdoc/>
    public IReadOnlyList<ActionParameterSchema> Parameters =>
    [
        new("hotkeyName", "Hotkey Name", ActionInputKind.TemplateString, IsRequired: true),
    ];

    /// <inheritdoc/>
    public async ValueTask<string?> ExecuteAsync(
        IActionExecutionContext context,
        IReadOnlyDictionary<string, string> resolvedParameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolvedParameters);

        string hotkeyName = resolvedParameters.GetValueOrDefault("hotkeyName") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(hotkeyName))
        {
            throw new ArgumentException("OBS hotkeyName parameter is required.", nameof(resolvedParameters));
        }

        if (context.DryRun)
        {
            return hotkeyName.Trim();
        }

        if (context.ServiceProvider?.GetService(typeof(IObsWebSocketService)) is not IObsWebSocketService obsService)
        {
            throw new InvalidOperationException("IObsWebSocketService is not registered.");
        }

        await obsService.TriggerHotkeyAsync(context.WorkspaceId, hotkeyName.Trim(), cancellationToken).ConfigureAwait(false);
        return hotkeyName.Trim();
    }
}

/// <summary>
/// Action Block handler updating text on an OBS Studio text source (<c>obs.set_text_gdi</c>).
/// </summary>
internal sealed class ObsSetTextGdiActionHandler : IPlatformActionHandler
{
    /// <inheritdoc/>
    public string ActionId => "obs.set_text_gdi";

    /// <inheritdoc/>
    public string PlatformId => "obs";

    /// <inheritdoc/>
    public IReadOnlyList<string> CategoryPath => ["OBS", "Sources"];

    /// <inheritdoc/>
    public string DisplayName => "Set OBS Text Source";

    /// <inheritdoc/>
    public string RequiredPermissionKey => BuiltInPermissionKeys.ActionObsSetTextGdi;

    /// <inheritdoc/>
    public IReadOnlyList<ActionParameterSchema> Parameters =>
    [
        new("inputName", "Input Name", ActionInputKind.TemplateString, IsRequired: true),
        new("text", "Text", ActionInputKind.TemplateString, IsRequired: true),
    ];

    /// <inheritdoc/>
    public async ValueTask<string?> ExecuteAsync(
        IActionExecutionContext context,
        IReadOnlyDictionary<string, string> resolvedParameters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolvedParameters);

        string inputName = resolvedParameters.GetValueOrDefault("inputName") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(inputName))
        {
            throw new ArgumentException("OBS inputName parameter is required.", nameof(resolvedParameters));
        }

        string text = resolvedParameters.GetValueOrDefault("text") ?? string.Empty;

        if (context.DryRun)
        {
            return text;
        }

        if (context.ServiceProvider?.GetService(typeof(IObsWebSocketService)) is not IObsWebSocketService obsService)
        {
            throw new InvalidOperationException("IObsWebSocketService is not registered.");
        }

        await obsService.SetTextGdiAsync(context.WorkspaceId, inputName.Trim(), text, cancellationToken).ConfigureAwait(false);
        return text;
    }
}
