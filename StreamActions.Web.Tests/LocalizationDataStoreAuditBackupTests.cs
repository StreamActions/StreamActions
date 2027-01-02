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

using AngleSharp.Dom;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StreamActions.Core.Auth;
using StreamActions.Core.Entities.Auth;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Localization;
using StreamActions.Core.Templates;
using StreamActions.Core.Workspaces;
using StreamActions.Daemon;
using StreamActions.Web.Components.Pages;
using StreamActions.Web.Endpoints;
using StreamActions.Web.Security;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Formats.Tar;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Xunit;
using CoreLocalizationOptions = StreamActions.Core.Configuration.LocalizationOptions;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Web.Tests;

/// <summary>
/// bUnit and HTTP integration tests covering <see cref="WorkspaceExportEndpoints"/>,
/// <see cref="LocalizationEditor"/>, <see cref="DataStoreEditor"/>, <see cref="AuditLog"/>,
/// and <see cref="WorkspaceBackup"/>.
/// </summary>
public sealed class LocalizationDataStoreAuditBackupTests
{
    /// <summary>
    /// Shared web JSON serializer options for archive serialization and deserialization in tests.
    /// </summary>
    private static readonly JsonSerializerOptions _webJsonOptions = new(JsonSerializerDefaults.Web);

    #region LocalizationEditor

    /// <summary>
    /// Verifies that <see cref="LocalizationEditor"/> explores host and plugin catalog modules,
    /// renders the <c>.sa-diff-split</c> editor with live <see cref="TemplateParser"/> diagnostics,
    /// saves and reverts string overrides, saves built-in command triggers, and renders zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "LocalizationEditor")]
    public async Task LocalizationEditor_ExploresHostAndPluginModules_SavesAndRevertsOverride_AndShowsLiveAstDiagnostics()
    {
        Guid wsId = Guid.NewGuid();
        Workspace workspace = CreateWorkspace(wsId, "LocaleStudio", "es-ES");
        AccessibleWorkspace accessible = new(workspace, IsOwner: false, Platforms: [], WorkspaceSessionAuthStatus.Ready);
        PanelUser editorUser = new() { Id = Guid.NewGuid(), DisplayName = "Translator" };

        InMemoryKeyValueStore kvStore = new();
        StubLocalizationService localizer = new(kvStore, wsId);
        StubPermissionService permissions = new([
            BuiltInPermissionKeys.UiLocalizationView,
            BuiltInPermissionKeys.UiLocalizationEdit,
        ]);

        using BunitContext context = new();
        ConfigureBunitAuth(context, editorUser, accessible, permissions);
        _ = context.Services.AddSingleton<IStreamActionsLocalizer>(localizer);
        _ = context.Services.AddSingleton<ILocalizationCatalogExplorer>(localizer);
        _ = context.Services.AddSingleton<IWorkspaceKeyValueStore>(kvStore);
        _ = context.Services.AddSingleton<IWorkspaceKeyValueExplorer>(kvStore);
        _ = context.Services.AddSingleton<ITagRegistry>(CoreTagRegistryFactory.CreateDefaultRegistry());
        _ = context.Services.AddSingleton<IWorkspaceLocalizationArchiveService>(
            new WorkspaceLocalizationArchiveService(localizer, localizer, kvStore, kvStore));

        IRenderedComponent<LocalizationEditor> component = context.Render<LocalizationEditor>();

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-i18n-toolbar='true']").Should().NotBeNull();
            _ = component.Find("[data-i18n-string-row='core:responses.hello']").Should().NotBeNull();
            _ = component.Find("[data-i18n-string-row='twitch:responses.raid']").Should().NotBeNull();
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Filter by plugin module ("twitch") hides host "core" string.
        await component.ChangeElementAsync("[data-i18n-module-filter='true']", "twitch");
        component.WaitForAssertion(() =>
        {
            _ = component.FindAll("[data-i18n-string-row='core:responses.hello']").Should().BeEmpty();
            _ = component.Find("[data-i18n-string-row='twitch:responses.raid']").Should().NotBeNull();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Reset filter to All and open diff editor for core:responses.hello.
        await component.ChangeElementAsync("[data-i18n-module-filter='true']", "__all__");
        await component.ClickElementAsync("[data-i18n-edit-string='core:responses.hello']");

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-i18n-diff-split='true']").Should().NotBeNull();
            _ = component.Find("[data-i18n-reference-value='true']").TextContent.Should().Contain("Hello {sender}!");
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Invalid template AST triggers live diagnostic and disables Save Override.
        IElement overrideInput = component.Find("[data-i18n-override-input='true']");
        await component.InvokeAsync(() => overrideInput.InputAsync(new ChangeEventArgs { Value = "Hola {sender" }));

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-i18n-template-diagnostics='true']").TextContent.Should().Contain(nameof(TemplateDiagnosticCode.UnclosedBrace));
            _ = component.Find("[data-i18n-save-override='true']").HasAttribute("disabled").Should().BeTrue();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Valid template clears errors and saves override.
        await component.InvokeAsync(() => component.Find("[data-i18n-override-input='true']")
            .InputAsync(new ChangeEventArgs { Value = "Hola {sender}!" }));
        await component.ClickElementAsync("[data-i18n-save-override='true']");

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-i18n-override-badge='core:responses.hello']").Should().NotBeNull();
            _ = component.Find("[data-i18n-row-effective='core:responses.hello']").TextContent.Should().Be("Hola {sender}!");
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        _ = (await kvStore.GetStringAsync(wsId, "i18n", "core", "responses.hello", null, XunitTestContext.Current.CancellationToken))
            .Should().Be("Hola {sender}!");

        // Revert override restores catalog value.
        await component.ClickElementAsync("[data-i18n-revert-override='true']");
        component.WaitForAssertion(() => _ = component.FindAll("[data-i18n-override-badge='core:responses.hello']").Should().BeEmpty(), BunitInteractionExtensions.DefaultWaitTimeout);

        // Built-In Commands tab saves custom command triggers.
        await component.ClickElementAsync("[data-i18n-tab='commands']");
        await component.ClickElementAsync("[data-i18n-edit-cmd='bot.permit']");
        await component.ChangeElementAsync("[data-i18n-cmd-triggers-input='true']", "!permitir, !pase");
        await component.ClickElementAsync("[data-i18n-save-cmd-triggers='true']");

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-i18n-cmd-row='bot.permit']").TextContent.Should().Contain("!permitir");
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);
    }

    /// <summary>
    /// Verifies that <see cref="LocalizationEditor"/> imports flat <c>.i18n.json</c> and structured <c>.zip</c>
    /// bundles via <see cref="IWorkspaceLocalizationArchiveService"/> and exposes all three export links.
    /// </summary>
    [Fact]
    [Trait("Member", "LocalizationEditor")]
    public async Task LocalizationEditor_ImportsFlatJsonAndZipArchives_AndReportsCountsAndWarnings()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid wsId = Guid.NewGuid();
        Workspace workspace = CreateWorkspace(wsId, "ArchiveStudio", "es-ES");
        AccessibleWorkspace accessible = new(workspace, IsOwner: true, Platforms: [], WorkspaceSessionAuthStatus.Ready);
        PanelUser ownerUser = new() { Id = Guid.NewGuid(), DisplayName = "Owner" };

        using TempDirectory tempDir = new();
        string enDir = Path.Combine(tempDir.Path, "en-US");
        string esDir = Path.Combine(tempDir.Path, "es-ES");
        _ = Directory.CreateDirectory(enDir);
        _ = Directory.CreateDirectory(esDir);
        await File.WriteAllTextAsync(Path.Combine(enDir, "core.json"), "{\"responses\":{\"greet\":\"Hello {sender}!\"}}", ct);
        await File.WriteAllTextAsync(Path.Combine(esDir, "core.json"), "{\"responses\":{\"greet\":\"Hola {sender}!\"}}", ct);

        InMemoryKeyValueStore kvStore = new();
        using ServiceProvider realLocProvider = BuildRealLocalizerProvider(tempDir.Path, kvStore);
        IStreamActionsLocalizer localizer = realLocProvider.GetRequiredService<IStreamActionsLocalizer>();
        ILocalizationCatalogExplorer explorer = realLocProvider.GetRequiredService<ILocalizationCatalogExplorer>();
        WorkspaceLocalizationArchiveService archiveService = new(localizer, explorer, kvStore, kvStore);

        using BunitContext context = new();
        ConfigureBunitAuth(context, ownerUser, accessible, new StubPermissionService([
            BuiltInPermissionKeys.UiLocalizationView,
            BuiltInPermissionKeys.UiLocalizationEdit,
        ]));
        _ = context.Services.AddSingleton(localizer);
        _ = context.Services.AddSingleton(explorer);
        _ = context.Services.AddSingleton<IWorkspaceKeyValueStore>(kvStore);
        _ = context.Services.AddSingleton<IWorkspaceKeyValueExplorer>(kvStore);
        _ = context.Services.AddSingleton<IWorkspaceLocalizationArchiveService>(archiveService);

        IRenderedComponent<LocalizationEditor> component = context.Render<LocalizationEditor>();

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-i18n-export-json='true']").GetAttribute("href")
                .Should().Be("/workspace/localization/export?culture=es-ES&format=json");
            _ = component.Find("[data-i18n-export-zip='true']").GetAttribute("href")
                .Should().Be("/workspace/localization/export?culture=es-ES&format=zip");
            _ = component.Find("[data-i18n-export-tgz='true']").GetAttribute("href")
                .Should().Be("/workspace/localization/export?culture=es-ES&format=tgz");
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // 1. Flat .i18n.json import with one valid string, one warning (bad key), and one command override.
        string flatJson = "{\"formatVersion\":1,\"culture\":\"es-ES\",\"strings\":{\"core:responses.greet\":\"Buenas {sender}!\",\"badkey\":\"ignored\"},\"commands\":{\"bot.permit\":[\"!permitir\"]}}";
        IRenderedComponent<InputFile> inputFile = component.FindComponent<InputFile>();
        await component.InvokeAsync(() => inputFile.UploadFiles(
            InputFileContent.CreateFromText(flatJson, "workspace.i18n.json", contentType: "application/json")));

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-i18n-import-summary='true']").TextContent.Should().Contain("1 string override(s)");
            _ = component.Find("[data-i18n-import-summary='true']").TextContent.Should().Contain("1 command trigger override(s)");
            _ = component.Find("[data-i18n-import-warnings='true']").TextContent.Should().Contain("badkey");
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // 2. Structured .zip import.
        byte[] zipBytes;
        using (MemoryStream zipStream = new())
        {
            using (ZipArchive zip = new(zipStream, ZipArchiveMode.Create, leaveOpen: true))
            {
                ZipArchiveEntry entry = zip.CreateEntry("locales/es-ES/core.json");
                Stream entryStream = await entry.OpenAsync(ct);
                await using (entryStream.ConfigureAwait(false))
                {
                    byte[] jsonBytes = Encoding.UTF8.GetBytes("{\"responses\":{\"greet\":\"Saludos {sender}!\"}}");
                    await entryStream.WriteAsync(jsonBytes, ct);
                }
            }

            zipBytes = zipStream.ToArray();
        }

        await component.InvokeAsync(() => inputFile.UploadFiles(
            InputFileContent.CreateFromBinary(zipBytes, "bundle.zip", contentType: "application/zip")));

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-i18n-row-effective='core:responses.greet']").TextContent.Should().Be("Saludos {sender}!");
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);
    }

    #endregion

    #region DataStoreEditor

    /// <summary>
    /// Verifies that <see cref="DataStoreEditor"/> manages virtual <c>.txt</c> files across multi-line and
    /// line-by-line views with <c>.sa-touch-target</c> Up/Down reordering, <c>{kv_rand}</c>/<c>{kv_get}</c> copy pills,
    /// bounded <c>.txt</c> upload, confirmed deletion, audit recording, and zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "DataStoreEditor")]
    public async Task DataStoreEditor_ManagesVirtualTextFiles_LineReorder_TagPills_AndUpload()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid wsId = Guid.NewGuid();
        Workspace workspace = CreateWorkspace(wsId, "DataStudio", "en-US");
        AccessibleWorkspace accessible = new(workspace, IsOwner: false, Platforms: [], WorkspaceSessionAuthStatus.Ready);
        PanelUser editorUser = new() { Id = Guid.NewGuid(), DisplayName = "Editor" };

        InMemoryKeyValueStore kvStore = new();
        await kvStore.SetAsync(wsId, "files", "default", "quotes.txt", "Alpha\nBeta\nGamma", ct);
        InMemoryAuditLogService auditLogService = new();

        using BunitContext context = new();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        ConfigureBunitAuth(context, editorUser, accessible, new StubPermissionService([
            BuiltInPermissionKeys.UiDatastoreView,
            BuiltInPermissionKeys.UiDatastoreEdit,
            BuiltInPermissionKeys.UiDatastoreDelete,
        ]));
        _ = context.Services.AddSingleton<IWorkspaceKeyValueStore>(kvStore);
        _ = context.Services.AddSingleton<IWorkspaceKeyValueExplorer>(kvStore);
        _ = context.Services.AddSingleton<IAuditLogService>(auditLogService);

        IRenderedComponent<DataStoreEditor> component = context.Render<DataStoreEditor>();

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-ds-files-section='true']").Should().NotBeNull();
            _ = component.Find("[data-ds-download-file='true']").GetAttribute("href")
                .Should().Be("/workspace/datastore/files/quotes.txt/download");
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Copy {kv_rand} and {kv_get} pills invoke clipboard JS and show confirmation.
        await component.ClickElementAsync("[data-ds-copy-kv-rand='true']");
        _ = context.JSInterop.VerifyInvoke("navigator.clipboard.writeText");
        _ = component.Find("[data-ds-status='true']").TextContent.Should().Contain("{kv_rand \"files\" \"default\"}");

        await component.ClickElementAsync("[data-ds-copy-kv-get='true']");
        _ = component.Find("[data-ds-status='true']").TextContent.Should().Contain("{kv_get \"files\" \"default\" \"quotes.txt\"}");

        // Switch to Line-by-Line view, verify touch targets, add line, and reorder Up/Down.
        await component.ClickElementAsync("[data-ds-mode-lines='true']");
        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-ds-line-row='0']").Should().NotBeNull();
            _ = component.Find("[data-ds-line-up='1']").ClassList.Should().Contain("sa-touch-target");
            _ = component.Find("[data-ds-line-down='0']").ClassList.Should().Contain("sa-touch-target");
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ChangeElementAsync("[data-ds-add-line-input='true']", "Delta");
        await component.ClickElementAsync("[data-ds-add-line-btn='true']");

        await component.ClickElementAsync("[data-ds-line-down='0']");

        _ = (await kvStore.GetStringAsync(wsId, "files", "default", "quotes.txt", null, ct))
            .Should().Be("Beta\nAlpha\nGamma\nDelta");

        // Upload a .txt file and reject oversized >512 KB upload.
        IRenderedComponent<InputFile> uploadInput = component.FindComponent<InputFile>();
        await component.InvokeAsync(() => uploadInput.UploadFiles(
            InputFileContent.CreateFromText("LineOne\nLineTwo", "tips.txt", contentType: "text/plain")));

        component.WaitForAssertion(() => _ = component.Find("[data-ds-status='true']").TextContent.Should().Contain("tips.txt"), BunitInteractionExtensions.DefaultWaitTimeout);

        byte[] oversized = new byte[(512 * 1024) + 1];
        await component.InvokeAsync(() => uploadInput.UploadFiles(
            InputFileContent.CreateFromBinary(oversized, "too-big.txt", contentType: "text/plain")));

        component.WaitForAssertion(() => _ = component.Find("[data-ds-error='true']").TextContent.Should().Contain("512 KB"), BunitInteractionExtensions.DefaultWaitTimeout);

        // Delete file with confirmation.
        await component.ClickElementAsync("[data-ds-request-delete-file='true']");
        await component.ClickElementAsync("[data-confirm-delete-file='true']");

        _ = (await kvStore.GetStringAsync(wsId, "files", "default", "tips.txt", null, ct)).Should().BeNull();
        _ = auditLogService.Entries.Should().Contain(e => e.ActionType == "datastore.deleted" && e.EntityId == "files:default:tips.txt");
        _ = component.FindAll("[style]").Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that <see cref="DataStoreEditor"/> Key-Value Table Explorer validates typed <c>Int</c>/<c>Bool</c>
    /// values, persists entries, and records audit snapshots compatible with <see cref="AuditLogRollbackService"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "DataStoreEditor")]
    public async Task DataStoreEditor_KeyValueExplorer_ValidatesTypedValues_RecordsRollbackCompatibleAudit_AndDeletes()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid wsId = Guid.NewGuid();
        Workspace workspace = CreateWorkspace(wsId, "KvStudio", "en-US");
        AccessibleWorkspace accessible = new(workspace, IsOwner: false, Platforms: [], WorkspaceSessionAuthStatus.Ready);
        PanelUser editorUser = new() { Id = Guid.NewGuid(), DisplayName = "KvAdmin" };

        InMemoryKeyValueStore kvStore = new();
        await kvStore.SetAsync(wsId, "custom", "counters", "deaths", 7, ct);
        InMemoryAuditLogService auditLogService = new();

        using BunitContext context = new();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        ConfigureBunitAuth(context, editorUser, accessible, new StubPermissionService([
            BuiltInPermissionKeys.UiDatastoreView,
            BuiltInPermissionKeys.UiDatastoreEdit,
            BuiltInPermissionKeys.UiDatastoreDelete,
        ]));
        _ = context.Services.AddSingleton<IWorkspaceKeyValueStore>(kvStore);
        _ = context.Services.AddSingleton<IWorkspaceKeyValueExplorer>(kvStore);
        _ = context.Services.AddSingleton<IAuditLogService>(auditLogService);

        IRenderedComponent<DataStoreEditor> component = context.Render<DataStoreEditor>();
        component.WaitForAssertion(() => _ = component.Find("[data-ds-tab='explorer']").Should().NotBeNull(),
            BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ClickElementAsync("[data-ds-tab='explorer']");
        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-ds-kv-row='custom:counters:deaths']").Should().NotBeNull();
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Edit existing key with invalid Int value -> error shown and value unchanged.
        await component.ClickElementAsync("[data-ds-kv-edit='custom:counters:deaths']");
        await component.ChangeElementAsync("[data-ds-kv-type='true']", "Int");
        await component.ChangeElementAsync("[data-ds-kv-value='true']", "not-an-integer");
        await component.ClickElementAsync("[data-ds-kv-save='true']");

        component.WaitForAssertion(() => _ = component.Find("[data-ds-error='true']").TextContent.Should().Contain("32-bit integer"), BunitInteractionExtensions.DefaultWaitTimeout);
        _ = (await kvStore.GetIntAsync(wsId, "custom", "counters", "deaths", 0, ct)).Should().Be(7);

        // Invalid Bool rejected.
        await component.ChangeElementAsync("[data-ds-kv-type='true']", "Bool");
        await component.ChangeElementAsync("[data-ds-kv-value='true']", "maybe");
        await component.ClickElementAsync("[data-ds-kv-save='true']");

        component.WaitForAssertion(() => _ = component.Find("[data-ds-error='true']").TextContent.Should().Contain("boolean"), BunitInteractionExtensions.DefaultWaitTimeout);

        // Valid Int update succeeds and records AuditLogRollbackService-compatible snapshot.
        await component.ChangeElementAsync("[data-ds-kv-type='true']", "Int");
        await component.ChangeElementAsync("[data-ds-kv-value='true']", "99");
        await component.ClickElementAsync("[data-ds-kv-save='true']");

        _ = (await kvStore.GetIntAsync(wsId, "custom", "counters", "deaths", 0, ct)).Should().Be(99);

        WorkspaceAuditLog editAudit = auditLogService.Entries.Should().ContainSingle(e => e.ActionType == "datastore.edited").Subject;
        AuditLogRollbackService rollbackService = new(auditLogService, TimeProvider.System, keyValueStore: kvStore);
        _ = rollbackService.CanRollback(editAudit).Should().BeTrue();

        AuditLogRollbackResult rollbackResult = await rollbackService.RollbackAsync(wsId, editAudit.Id, editorUser.Id, "KvAdmin", ct);
        _ = rollbackResult.Succeeded.Should().BeTrue();
        _ = (await kvStore.GetIntAsync(wsId, "custom", "counters", "deaths", 0, ct)).Should().Be(7);
        _ = component.FindAll("[style]").Should().BeEmpty();
    }

    #endregion

    #region AuditLog

    /// <summary>
    /// Verifies that <see cref="AuditLog"/> pre-fills <c>?q=</c>, filters by source and action type,
    /// formats timestamps in the workspace timezone, redacts sensitive values in the <c>.sa-diff-split</c>
    /// diff viewer, executes confirmed rollbacks via <see cref="IAuditLogRollbackService"/>, and renders zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "AuditLog")]
    public async Task AuditLog_PreFillsQueryParam_FiltersBySourceAndAction_RedactsDiff_AndRollsBack()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid wsId = Guid.NewGuid();
        Workspace workspace = CreateWorkspace(wsId, "AuditStudio", "en-US", timeZoneId: "America/New_York");
        AccessibleWorkspace accessible = new(workspace, IsOwner: false, Platforms: [], WorkspaceSessionAuthStatus.Ready);
        PanelUser auditor = new() { Id = Guid.NewGuid(), DisplayName = "Auditor" };

        InMemoryKeyValueStore kvStore = new();
        await kvStore.SetAsync(wsId, "custom", "vars", "motd", "New MOTD", ct);

        InMemoryAuditLogService auditLogService = new();
        Guid motdAuditId = Guid.NewGuid();
        Guid otherAuditId = Guid.NewGuid();

        await auditLogService.RecordAsync(new WorkspaceAuditLog
        {
            Id = motdAuditId,
            WorkspaceId = wsId,
            ActorUserId = auditor.Id,
            ActorDisplayName = "Moderator",
            Source = AuditSource.WebUI,
            ActionType = "datastore.edited",
            EntityId = "custom:vars:motd",
            BeforeJsonRedacted = "{\"tableName\":\"custom\",\"section\":\"vars\",\"variable\":\"motd\",\"value\":\"Old MOTD secret-token-xyz\"}",
            AfterJsonRedacted = "{\"tableName\":\"custom\",\"section\":\"vars\",\"variable\":\"motd\",\"value\":\"New MOTD\"}",
            TimestampUtc = new DateTimeOffset(2026, 6, 15, 16, 30, 0, TimeSpan.Zero),
        }, ct);

        await auditLogService.RecordAsync(new WorkspaceAuditLog
        {
            Id = otherAuditId,
            WorkspaceId = wsId,
            ActorDisplayName = "ChatBot",
            Source = AuditSource.ChatCommand,
            ActionType = "command.created",
            EntityId = "!greet",
            AfterJsonRedacted = "{\"trigger\":\"!greet\"}",
            TimestampUtc = new DateTimeOffset(2026, 6, 15, 17, 0, 0, TimeSpan.Zero),
        }, ct);

        StubSecretRedactor redactor = new("secret-token-xyz");
        AuditLogRollbackService rollbackService = new(auditLogService, TimeProvider.System, keyValueStore: kvStore);

        using BunitContext context = new();
        ConfigureBunitAuth(context, auditor, accessible, new StubPermissionService([
            BuiltInPermissionKeys.UiAuditLogView,
            BuiltInPermissionKeys.UiAuditLogRollback,
        ]));
        _ = context.Services.AddSingleton<IAuditLogService>(auditLogService);
        _ = context.Services.AddSingleton<IAuditLogRollbackService>(rollbackService);
        _ = context.Services.AddSingleton<ISecretRedactor>(redactor);

        NavigationManager nav = context.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/audit-log?q=motd");

        IRenderedComponent<AuditLog> component = context.Render<AuditLog>();

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-audit-search='true']").GetAttribute("value").Should().Be("motd");
            _ = component.Find($"[data-audit-row='{motdAuditId}']").Should().NotBeNull();
            _ = component.FindAll($"[data-audit-row='{otherAuditId}']").Should().BeEmpty();
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Clear search and test Source filter.
        await component.InvokeAsync(() => component.Find("[data-audit-search='true']").InputAsync(new ChangeEventArgs { Value = string.Empty }));
        component.WaitForAssertion(() => _ = component.Find($"[data-audit-row='{otherAuditId}']").Should().NotBeNull(), BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ChangeElementAsync("[data-audit-source-filter='true']", nameof(AuditSource.ChatCommand));
        component.WaitForAssertion(() =>
        {
            _ = component.FindAll($"[data-audit-row='{motdAuditId}']").Should().BeEmpty();
            _ = component.Find($"[data-audit-row='{otherAuditId}']").Should().NotBeNull();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ChangeElementAsync("[data-audit-source-filter='true']", "__all__");
        await component.ChangeElementAsync("[data-audit-action-filter='true']", "datastore.edited");

        // Inspect Diff verifies ISecretRedactor scrubbed the secret token inside .sa-diff-split.
        await component.ClickElementAsync($"[data-audit-toggle-diff='{motdAuditId}']");
        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-audit-diff-split='true']").Should().NotBeNull();
            string beforeText = component.Find("[data-audit-diff-before='true']").TextContent;
            _ = beforeText.Should().Contain("[REDACTED]");
            _ = beforeText.Should().NotContain("secret-token-xyz");
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        // Confirmed Rollback restores entity and reloads timeline with AuditLogRollback entry.
        await component.ClickElementAsync($"[data-audit-rollback='{motdAuditId}']");
        await component.ClickElementAsync("[data-confirm-rollback='true']");

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-audit-status='true']").TextContent.Should().Contain("Rolled back");
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        await component.ChangeElementAsync("[data-audit-action-filter='true']", "__all__");
        component.WaitForAssertion(() => _ = component.Markup.Should().Contain(AuditLogRollbackService.RollbackActionType), BunitInteractionExtensions.DefaultWaitTimeout);

        _ = (await kvStore.GetStringAsync(wsId, "custom", "vars", "motd", null, ct)).Should().Be("Old MOTD secret-token-xyz");
    }

    #endregion

    #region WorkspaceBackup

    /// <summary>
    /// Verifies that <see cref="WorkspaceBackup"/> exposes the <c>.sabackup</c> export link,
    /// imports a streaming ZIP <c>.sabackup</c> archive via <see cref="IWorkspacePortableArchiveService.ImportWorkspaceZipAsync"/>,
    /// renders guided write-only <c>$secret.NAME</c> re-entry fields saved through <see cref="ISecretVault"/>,
    /// and renders zero inline styles.
    /// </summary>
    [Fact]
    [Trait("Member", "WorkspaceBackup")]
    public async Task WorkspaceBackup_RendersExportLink_ImportsSabackup_AndGuidesWriteOnlySecretReentry()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid wsId = Guid.NewGuid();
        Workspace workspace = CreateWorkspace(wsId, "BackupStudio", "en-US");
        AccessibleWorkspace accessible = new(workspace, IsOwner: false, Platforms: [], WorkspaceSessionAuthStatus.Ready);
        PanelUser operatorUser = new() { Id = Guid.NewGuid(), DisplayName = "BackupOp" };

        StubPortableArchiveService archiveService = new();
        StubSecretVault secretVault = new();

        using BunitContext context = new();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        ConfigureBunitAuth(context, operatorUser, accessible, new StubPermissionService([BuiltInPermissionKeys.UiWorkspaceBackup]));
        _ = context.Services.AddSingleton<IWorkspacePortableArchiveService>(archiveService);
        _ = context.Services.AddSingleton<ISecretVault>(secretVault);
        _ = context.Services.AddSingleton<TimeProvider>(TimeProvider.System);
        _ = context.Services.AddSingleton<IMfaPolicyService>(new OptionalStepUpMfaPolicyService());

        IRenderedComponent<WorkspaceBackup> component = context.Render<WorkspaceBackup>();

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-backup-create-button='true']").Should().NotBeNull();
            string notice = component.Find("[data-backup-secret-notice='true']").TextContent;
            _ = notice.Should().Contain("$secret.NAME").And.Contain("never").And.Contain("exec backup-root-key");
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        WorkspacePortableArchive sampleArchive = new()
        {
            FormatVersion = 1,
            ExportedAtUtc = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero),
            SourceWorkspaceId = Guid.NewGuid(),
            WorkspaceName = "OldStudio",
            PrimaryPlatformId = "twitch",
            Commands = [new PortableCommandDto { Trigger = "!hello" }],
            Timers = [new PortableTimerDto { PoolName = "Alerts", IntervalSeconds = 300 }],
            Counters = [new PortableCounterDto { CounterName = "wins", CurrentValue = 5 }],
            KeyValueEntries = [new PortableKeyValueEntryDto { TableName = "default", Section = "default", Variable = "k", Value = "v" }],
            SecretMetadata =
            [
                new PortableSecretMetadataDto
                {
                    SecretName = "webhook_token",
                    AllowedHostPatternsJson = "[\"hooks.example.com\"]",
                },
                new PortableSecretMetadataDto
                {
                    SecretName = "api_key",
                    AllowedHostPatternsJson = "[\"api.example.com\"]",
                },
            ],
        };

        byte[] zipBackup = CompressPortableArchive(sampleArchive);
        IRenderedComponent<InputFile> inputFile = component.FindComponent<InputFile>();
        await component.InvokeAsync(() => inputFile.UploadFiles(
            InputFileContent.CreateFromBinary(zipBackup, "studio.sabackup", contentType: "application/zip")));
        await component.ClickElementAsync("[data-backup-restore-submit='true']");

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-backup-count-commands='true']").TextContent.Trim().Should().Be("1");
            _ = component.Find("[data-backup-count-timers='true']").TextContent.Trim().Should().Be("1");
            _ = component.Find("[data-backup-count-counters='true']").TextContent.Trim().Should().Be("1");
            _ = component.Find("[data-backup-secret-card='webhook_token']").Should().NotBeNull();
            _ = component.Find("[data-backup-secret-card='api_key']").Should().NotBeNull();
            _ = component.Find("[data-backup-secret-input='webhook_token']").GetAttribute("type").Should().Be("password");
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        const string secretValue = "super-secret-write-only-token-999";
        await component.ChangeElementAsync("[data-backup-secret-input='webhook_token']", secretValue);
        await component.ClickElementAsync("[data-backup-save-secret='webhook_token']");

        component.WaitForAssertion(() =>
        {
            _ = component.Find("[data-backup-secret-saved='webhook_token']").Should().NotBeNull();
            _ = component.FindAll("[style]").Should().BeEmpty();
        }, BunitInteractionExtensions.DefaultWaitTimeout);

        _ = secretVault.Stored[(wsId, "webhook_token")].Plaintext.Should().Be(secretValue);
        _ = secretVault.Stored[(wsId, "webhook_token")].Hosts.Should().Equal("hooks.example.com");
        _ = component.Markup.Should().NotContain(secretValue);
        _ = archiveService.ImportedArchives.Should().ContainSingle();
        _ = ct;
    }

    #endregion

    #region WorkspaceExportEndpoints

    /// <summary>
    /// Verifies that unauthenticated requests to <see cref="WorkspaceExportEndpoints"/> redirect to <c>/login</c>,
    /// authenticated unauthorized callers receive <c>403 Forbidden</c>, path traversal is rejected, and authorized
    /// callers receive valid <c>.i18n.json</c>, <c>.zip</c>, <c>.tar.gz</c>, <c>.txt</c>, and <c>.sabackup</c> attachments.
    /// </summary>
    [Fact]
    [Trait("Member", "MapWorkspaceExportEndpoints")]
    public async Task WorkspaceExportEndpoints_EnforcesAuthAndPermissions_AndServesAllExportFormats()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;

        // 1. Full Daemon/Web host enforces PanelAuthenticatedPolicy redirect on unauthenticated requests.
        using TempDirectory hostDirs = new();
        using ExportTestWebApplicationFactory factory = new(hostDirs);
        using HttpClient anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false,
        });

        foreach (string path in new[]
        {
            "/workspace/localization/export?culture=en-US&format=json",
            "/workspace/datastore/files/notes.txt/download",
            "/workspace/backup/jobs",
        })
        {
            HttpResponseMessage anonResp = await anonClient.GetAsync(new Uri(path, UriKind.Relative), ct);
            _ = anonResp.StatusCode.Should().Be(HttpStatusCode.Redirect);
            _ = anonResp.Headers.Location!.AbsolutePath.Should().Be("/login");
        }

        // 2. Authenticated endpoint matrix via Kestrel minimal server.
        Guid wsId = Guid.NewGuid();
        PanelUser actorUser = new() { Id = Guid.NewGuid(), DisplayName = "Exporter" };
        Workspace workspace = CreateWorkspace(wsId, "ExportStudio", "es-ES");
        AccessibleWorkspace accessible = new(workspace, IsOwner: false, Platforms: [], WorkspaceSessionAuthStatus.Ready);

        InMemoryKeyValueStore kvStore = new();
        await kvStore.SetAsync(wsId, "files", "default", "quotes.txt", "Line 1\nLine 2", ct);

        using TempDirectory localesDir = new();
        string enDir = Path.Combine(localesDir.Path, "en-US");
        string esDir = Path.Combine(localesDir.Path, "es-ES");
        _ = Directory.CreateDirectory(enDir);
        _ = Directory.CreateDirectory(esDir);
        await File.WriteAllTextAsync(Path.Combine(enDir, "core.json"), "{\"responses\":{\"hi\":\"Hi\"}}", ct);
        await File.WriteAllTextAsync(Path.Combine(esDir, "core.json"), "{\"responses\":{\"hi\":\"Hola\"}}", ct);

        using ServiceProvider locProvider = BuildRealLocalizerProvider(localesDir.Path, kvStore);
        IStreamActionsLocalizer localizer = locProvider.GetRequiredService<IStreamActionsLocalizer>();
        ILocalizationCatalogExplorer explorer = locProvider.GetRequiredService<ILocalizationCatalogExplorer>();
        WorkspaceLocalizationArchiveService i18nArchiveService = new(localizer, explorer, kvStore, kvStore);
        StubPortableArchiveService backupArchiveService = new();
        ToggleablePermissionService permissionService = new();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        _ = builder.Services.AddAuthentication("TestScheme")
            .AddScheme<AuthenticationSchemeOptions, HeaderTestAuthHandler>("TestScheme", null);
        _ = builder.Services.AddAuthorization(static options => options.AddPolicy(AuthClaims.PanelAuthenticatedPolicy, static policy =>
                _ = policy.RequireAuthenticatedUser()));
        _ = builder.Services.AddSingleton<IWorkspaceSessionContext>(new SingleWorkspaceSessionContext(accessible));
        _ = builder.Services.AddSingleton<IPanelUserStore>(new SinglePanelUserStore(actorUser));
        _ = builder.Services.AddSingleton<IWorkspaceAccessService>(new SingleWorkspaceAccessService(accessible));
        _ = builder.Services.AddSingleton<IPermissionService>(permissionService);
        _ = builder.Services.AddSingleton<IWorkspaceLocalizationArchiveService>(i18nArchiveService);
        _ = builder.Services.AddSingleton<IWorkspaceKeyValueStore>(kvStore);
        _ = builder.Services.AddSingleton<IWorkspacePortableArchiveService>(backupArchiveService);

        WebApplication app = builder.Build();
        _ = app.UseAuthentication();
        _ = app.UseAuthorization();
        _ = app.MapWorkspaceExportEndpoints();

        await app.StartAsync(ct);
        try
        {
            Uri baseUri = new(app.Services.GetRequiredService<IServer>().Features
                .Get<IServerAddressesFeature>()!
                .Addresses
                .First());

            using HttpClient client = new() { BaseAddress = baseUri };
            client.DefaultRequestHeaders.Add("X-Test-UserId", actorUser.Id.ToString("D"));

            // Denied without permissions -> 403 Forbidden.
            _ = (await client.GetAsync(new Uri("/workspace/localization/export?culture=es-ES&format=json", UriKind.Relative), ct))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden);
            _ = (await client.GetAsync(new Uri("/workspace/datastore/files/quotes.txt/download", UriKind.Relative), ct))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden);
            _ = (await client.GetAsync(new Uri("/workspace/backup/jobs", UriKind.Relative), ct))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden);

            // Grant permissions.
            permissionService.Allow(BuiltInPermissionKeys.UiLocalizationView);
            permissionService.Allow(BuiltInPermissionKeys.UiDatastoreView);
            permissionService.Allow(BuiltInPermissionKeys.UiWorkspaceBackup);

            // Localization flat JSON export.
            HttpResponseMessage jsonResp = await client.GetAsync(
                new Uri("/workspace/localization/export?culture=es-ES&format=json", UriKind.Relative), ct);
            _ = jsonResp.StatusCode.Should().Be(HttpStatusCode.OK);
            _ = jsonResp.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
            _ = jsonResp.Content.Headers.ContentDisposition!.FileName.Should().Contain("es-ES.i18n.json");
            string jsonBody = await jsonResp.Content.ReadAsStringAsync(ct);
            _ = jsonBody.Should().Contain("core:responses.hi").And.Contain("Hola");

            // Localization ZIP export.
            HttpResponseMessage zipResp = await client.GetAsync(
                new Uri("/workspace/localization/export?culture=es-ES&format=zip", UriKind.Relative), ct);
            _ = zipResp.StatusCode.Should().Be(HttpStatusCode.OK);
            _ = zipResp.Content.Headers.ContentType!.MediaType.Should().Be("application/zip");
            _ = zipResp.Content.Headers.ContentDisposition!.FileName.Should().Contain("localization-es-ES.zip");
            byte[] zipBytes = await zipResp.Content.ReadAsByteArrayAsync(ct);
            using (MemoryStream ms = new(zipBytes))
            using (ZipArchive zip = new(ms, ZipArchiveMode.Read))
            {
                _ = zip.Entries.Should().Contain(e => e.FullName == "locales/es-ES/core.json");
            }

            // Localization TAR.GZ export.
            HttpResponseMessage tgzResp = await client.GetAsync(
                new Uri("/workspace/localization/export?culture=es-ES&format=tgz", UriKind.Relative), ct);
            _ = tgzResp.StatusCode.Should().Be(HttpStatusCode.OK);
            _ = tgzResp.Content.Headers.ContentType!.MediaType.Should().Be("application/gzip");
            _ = tgzResp.Content.Headers.ContentDisposition!.FileName.Should().Contain("localization-es-ES.tar.gz");
            byte[] tgzBytes = await tgzResp.Content.ReadAsByteArrayAsync(ct);
            using MemoryStream tgzMs = new(tgzBytes);
            GZipStream gz = new(tgzMs, CompressionMode.Decompress);
            await using (gz.ConfigureAwait(false))
            {
                TarReader tar = new(gz);
                await using (tar.ConfigureAwait(false))
                {
                    TarEntry? firstEntry = await tar.GetNextEntryAsync(copyData: false, ct);
                    _ = firstEntry.Should().NotBeNull();
                    _ = firstEntry!.Name.Should().Be("locales/es-ES/core.json");
                }
            }

            // Virtual .txt file download.
            HttpResponseMessage txtResp = await client.GetAsync(
                new Uri("/workspace/datastore/files/quotes.txt/download", UriKind.Relative), ct);
            _ = txtResp.StatusCode.Should().Be(HttpStatusCode.OK);
            _ = txtResp.Content.Headers.ContentType!.MediaType.Should().Be("text/plain");
            _ = txtResp.Content.Headers.ContentDisposition!.FileName.Should().Contain("quotes.txt");
            _ = (await txtResp.Content.ReadAsStringAsync(ct)).Should().Be("Line 1\nLine 2");

            // Path traversal attempts rejected.
            foreach (string badPath in new[]
            {
                "/workspace/datastore/files/..%2Fsecret.txt/download",
                "/workspace/datastore/files/../download",
            })
            {
                HttpResponseMessage badResp = await client.GetAsync(new Uri(badPath, UriKind.Relative), ct);
                _ = badResp.StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.NotFound);
            }

            // Legacy synchronous backup export endpoint has been removed.
            HttpResponseMessage legacyBackupResp = await client.GetAsync(
                new Uri("/workspace/backup/export", UriKind.Relative), ct);
            _ = legacyBackupResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await app.StopAsync(ct);
            await app.DisposeAsync();
        }
    }

    #endregion

    /// <summary>
    /// Creates a sample <see cref="Workspace"/> for test scenarios.
    /// </summary>
    /// <param name="id">The workspace identifier.</param>
    /// <param name="name">The workspace display name.</param>
    /// <param name="botCulture">The configured bot culture.</param>
    /// <param name="timeZoneId">The configured timezone identifier.</param>
    /// <returns>A configured <see cref="Workspace"/> instance.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Workspace slugs are canonicalized to lowercase.")]
    private static Workspace CreateWorkspace(Guid id, string name, string botCulture, string timeZoneId = "UTC") => new()
    {
        Id = id,
        OwnerUserId = Guid.NewGuid(),
        Name = name,
        Slug = name.ToLowerInvariant(),
        PrimaryPlatformId = "twitch",
        BotCulture = botCulture,
        TimeZoneId = timeZoneId,
        CreatedAtUtc = DateTimeOffset.UtcNow,
    };

    /// <summary>
    /// Registers common bUnit authentication, workspace session, and permission stubs.
    /// </summary>
    /// <param name="context">The bUnit test context.</param>
    /// <param name="user">The authenticated user.</param>
    /// <param name="accessible">The active accessible workspace.</param>
    /// <param name="permissionService">The permission service stub.</param>
    private static void ConfigureBunitAuth(
        BunitContext context,
        PanelUser user,
        AccessibleWorkspace accessible,
        IPermissionService permissionService)
    {
        _ = context.AddAuthorization().SetAuthorized(user.DisplayName).SetPolicies(AuthClaims.PanelAuthenticatedPolicy);
        _ = context.Services.AddSingleton<AuthenticationStateProvider>(
            new StubAuthStateProvider(AuthClaims.BuildClaimsPrincipal(user)));
        _ = context.Services.AddSingleton<IWorkspaceSessionContext>(new SingleWorkspaceSessionContext(accessible));
        _ = context.Services.AddSingleton<IPanelUserStore>(new SinglePanelUserStore(user));
        _ = context.Services.AddSingleton(permissionService);
        _ = context.Services.AddSingleton<IWorkspaceStore>(new SingleWorkspaceStore(accessible.Workspace));
        _ = context.Services.AddSingleton<IInstanceSettingsService>(new StubInstanceSettingsService(new InstanceSettings()));
    }

    /// <summary>
    /// Builds a real <see cref="StreamActionsLocalizer"/> service provider backed by a temp locales directory.
    /// </summary>
    /// <param name="localesDirectory">The root locales directory path.</param>
    /// <param name="kvStore">The workspace key-value store.</param>
    /// <returns>The built <see cref="ServiceProvider"/>.</returns>
    private static ServiceProvider BuildRealLocalizerProvider(string localesDirectory, IWorkspaceKeyValueStore kvStore)
    {
        ServiceCollection services = new();
        _ = services.AddHybridCache();
        _ = services.AddSingleton(kvStore);
        _ = services.AddSingleton(Options.Create(new CoreLocalizationOptions
        {
            LocalesDirectory = localesDirectory,
            DefaultCulture = "en-US",
        }));
        _ = services.AddSingleton(sp => new StreamActionsLocalizer(
            sp.GetRequiredService<HybridCache>(),
            sp.GetRequiredService<IOptions<CoreLocalizationOptions>>(),
            NullLogger<StreamActionsLocalizer>.Instance,
            keyValueStore: kvStore));
        _ = services.AddSingleton<IStreamActionsLocalizer>(static sp => sp.GetRequiredService<StreamActionsLocalizer>());
        _ = services.AddSingleton<ILocalizationCatalogExplorer>(static sp => sp.GetRequiredService<StreamActionsLocalizer>());
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Serializes a <see cref="WorkspacePortableArchive"/> as a ZIP container containing <c>manifest.json</c> for upload tests.
    /// </summary>
    /// <param name="archive">The archive model.</param>
    /// <returns>The ZIP <c>.sabackup</c> bytes.</returns>
    private static byte[] CompressPortableArchive(WorkspacePortableArchive archive)
    {
        using MemoryStream ms = new();
        using (ZipArchive zip = new(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry manifestEntry = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
            using Stream entryStream = manifestEntry.Open();
            JsonSerializer.Serialize(entryStream, archive, _webJsonOptions);
        }

        return ms.ToArray();
    }

    /// <summary>
    /// <see cref="WebApplicationFactory{TEntryPoint}"/> configured for testing unauthenticated redirects.
    /// </summary>
    /// <param name="dirs">Temporary directories for isolated test configuration.</param>
    private sealed class ExportTestWebApplicationFactory(TempDirectory dirs) : WebApplicationFactory<Program>
    {
        /// <inheritdoc />
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            _ = builder.UseEnvironment("Testing");
            _ = builder.UseSetting("NoWeb", "false");
            _ = builder.UseSetting("Bootstrap:Paths:ConfigDir", dirs.ConfigDir);
            _ = builder.UseSetting("Bootstrap:Paths:DataDir", dirs.DataDir);
            _ = builder.UseSetting("Bootstrap:Paths:LogDir", dirs.LogDir);
            _ = builder.UseSetting("Bootstrap:Paths:PluginsDir", dirs.PluginsDir);
            _ = builder.UseSetting("Bootstrap:Paths:BackupDir", dirs.BackupDir);
            _ = builder.UseSetting("Bootstrap:Node:InstanceId", $"export-test-{Guid.NewGuid():N}");
            _ = builder.UseSetting("Bootstrap:Sentry:Enabled", "false");
        }
    }

    /// <summary>
    /// Temporary directory helper with automatic cleanup.
    /// </summary>
    private sealed class TempDirectory : IDisposable
    {
        /// <summary>
        /// Initializes a new unique temporary directory.
        /// </summary>
        public TempDirectory()
        {
            this.Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"sa-web-export-test-{Guid.NewGuid():N}");
            this.ConfigDir = System.IO.Path.Combine(this.Path, "config");
            this.DataDir = System.IO.Path.Combine(this.Path, "data");
            this.LogDir = System.IO.Path.Combine(this.Path, "logs");
            this.PluginsDir = System.IO.Path.Combine(this.Path, "plugins");
            this.BackupDir = System.IO.Path.Combine(this.Path, "backups");
            _ = Directory.CreateDirectory(this.Path);
        }

        /// <summary>
        /// Gets the root temporary path.
        /// </summary>
        public string Path { get; }

        /// <summary>
        /// Gets the config directory path.
        /// </summary>
        public string ConfigDir { get; }

        /// <summary>
        /// Gets the data directory path.
        /// </summary>
        public string DataDir { get; }

        /// <summary>
        /// Gets the log directory path.
        /// </summary>
        public string LogDir { get; }

        /// <summary>
        /// Gets the plugins directory path.
        /// </summary>
        public string PluginsDir { get; }

        /// <summary>
        /// Gets the backup directory path.
        /// </summary>
        public string BackupDir { get; }

        /// <inheritdoc />
        public void Dispose()
        {
            if (Directory.Exists(this.Path))
            {
                try
                {
                    Directory.Delete(this.Path, recursive: true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }

    /// <summary>
    /// Header-based test <see cref="AuthenticationHandler{TOptions}"/> for endpoint permission tests.
    /// </summary>
    /// <param name="options">Authentication scheme options monitor.</param>
    /// <param name="logger">Logger factory.</param>
    /// <param name="encoder">URL encoder.</param>
    [SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "Instantiated by ASP.NET Core authentication scheme activation.")]
    private sealed class HeaderTestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        Microsoft.Extensions.Logging.ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        /// <inheritdoc />
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!this.Request.Headers.TryGetValue("X-Test-UserId", out Microsoft.Extensions.Primitives.StringValues rawId)
                || !Guid.TryParse(rawId.FirstOrDefault(), out Guid userId))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            PanelUser user = new() { Id = userId, DisplayName = "Exporter" };
            ClaimsPrincipal principal = AuthClaims.BuildClaimsPrincipal(user);
            AuthenticationTicket ticket = new(principal, this.Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }

    /// <summary>
    /// Stub <see cref="AuthenticationStateProvider"/> returning a fixed principal.
    /// </summary>
    /// <param name="principal">The claims principal.</param>
    private sealed class StubAuthStateProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        /// <inheritdoc />
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(principal));
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceSessionContext"/> exposing one active workspace.
    /// </summary>
    /// <param name="active">The active accessible workspace.</param>
    private sealed class SingleWorkspaceSessionContext(AccessibleWorkspace active) : IWorkspaceSessionContext
    {
        /// <inheritdoc />
        public event EventHandler? WorkspaceChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public Guid? ActiveWorkspaceId => active.Workspace.Id;

        /// <inheritdoc />
        public AccessibleWorkspace? ActiveWorkspace => active;

        /// <inheritdoc />
        public IReadOnlyList<AccessibleWorkspace> AccessibleWorkspaces => [active];

        /// <inheritdoc />
        public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask RefreshAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<bool> SelectWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(active.Workspace.Id == workspaceId);
    }

    /// <summary>
    /// Stub <see cref="IWorkspaceAccessService"/> returning one accessible workspace.
    /// </summary>
    /// <param name="accessible">The accessible workspace.</param>
    private sealed class SingleWorkspaceAccessService(AccessibleWorkspace accessible) : IWorkspaceAccessService
    {
        /// <inheritdoc />
        public ValueTask<bool> CanAccessWorkspaceAsync(
            Guid workspaceId,
            PanelUser user,
            IReadOnlyList<UserLoginIdentity> identities,
            IReadOnlyCollection<string>? oidcGroupClaims = null,
            string? authProvider = null,
            bool isMfaVerified = false,
            CancellationToken ct = default) =>
            ValueTask.FromResult(accessible.Workspace.Id == workspaceId);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<AccessibleWorkspace>> GetAccessibleWorkspacesAsync(
            PanelUser user,
            IReadOnlyList<UserLoginIdentity> identities,
            IReadOnlyCollection<string>? oidcGroupClaims = null,
            string? currentAuthProvider = null,
            bool isMfaVerified = false,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<AccessibleWorkspace>>([accessible]);

        /// <inheritdoc />
        public ValueTask<bool> HasPermissionInWorkspaceAsync(
            Guid workspaceId,
            PanelUser user,
            IReadOnlyList<UserLoginIdentity> identities,
            string permissionKey,
            IReadOnlyCollection<string>? oidcGroupClaims = null,
            CancellationToken ct = default) =>
            ValueTask.FromResult(accessible.Workspace.Id == workspaceId);
    }

    /// <summary>
    /// Stub <see cref="IPanelUserStore"/> returning a single user.
    /// </summary>
    /// <param name="user">The panel user.</param>
    private sealed class SinglePanelUserStore(PanelUser user) : IPanelUserStore
    {
        /// <inheritdoc />
        public ValueTask<bool> HasAnyUsersAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        /// <inheritdoc />
        public ValueTask<bool> HasRootUserAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(user.IsRoot);

        /// <inheritdoc />
        public ValueTask<PanelUser?> GetByIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PanelUser?>(userId == user.Id ? user : null);

        /// <inheritdoc />
        public ValueTask<PanelUser?> GetByLoginIdentityAsync(string providerId, string providerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PanelUser?>(null);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PanelUser>> GetAllUsersAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<PanelUser>>([user]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<UserLoginIdentity>> GetLoginIdentitiesAsync(Guid panelUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<UserLoginIdentity>>([]);

        /// <inheritdoc />
        public ValueTask<PanelUser> CreateUserAsync(PanelUser created, UserLoginIdentity? initialIdentity = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(created);

        /// <inheritdoc />
        public ValueTask<PanelUser> UpdateUserAsync(PanelUser updated, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(updated);

        /// <inheritdoc />
        public ValueTask<UserLoginIdentity> LinkLoginIdentityAsync(UserLoginIdentity identity, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(identity);

        /// <inheritdoc />
        public ValueTask<bool> UnlinkLoginIdentityAsync(Guid panelUserId, string providerId, string providerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<AccountLockoutState> RecordFailedAuthAttemptAsync(Guid userId, DateTimeOffset nowUtc, AccountLockoutPolicy policy, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new AccountLockoutState(false, 0, null, 0));

        /// <inheritdoc />
        public ValueTask<bool> ClearLockoutAsync(Guid userId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Minimal <see cref="IWorkspaceStore"/> returning one workspace.
    /// </summary>
    /// <param name="workspace">The workspace entity.</param>
    private sealed class SingleWorkspaceStore(Workspace workspace) : IWorkspaceStore
    {
        /// <inheritdoc />
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Workspace?>(workspaceId == workspace.Id ? workspace : null);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Workspace>>([workspace]);

        /// <inheritdoc />
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace created, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(created);

        /// <inheritdoc />
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace updated, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(updated);

        /// <inheritdoc />
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>([]);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkspacePlatform?>(null);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(platform);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc />
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Stub <see cref="IInstanceSettingsService"/>.
    /// </summary>
    /// <param name="settings">Initial settings.</param>
    private sealed class StubInstanceSettingsService(InstanceSettings settings) : IInstanceSettingsService
    {
        /// <inheritdoc />
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged
        {
            add { }
            remove { }
        }

        /// <inheritdoc />
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(settings);

        /// <inheritdoc />
        public ValueTask UpdateAsync(InstanceSettings updated, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    /// <summary>
    /// Permission service stub granting a fixed set of keys.
    /// </summary>
    /// <param name="allowedKeys">Allowed permission keys.</param>
    private sealed class StubPermissionService(IReadOnlyCollection<string> allowedKeys) : IPermissionService
    {
        /// <summary>
        /// Allowed permission key set.
        /// </summary>
        private readonly HashSet<string> _allowed = new(allowedKeys, StringComparer.OrdinalIgnoreCase);

        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default)
        {
            bool ok = this._allowed.Contains(permissionKey);
            return ValueTask.FromResult(new PermissionEvaluationResult(ok, ok ? PermissionState.Allow : PermissionState.Deny, "Stub"));
        }

        /// <inheritdoc />
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._allowed.Contains(permissionKey));

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Mutable permission service stub for testing 403 -> 200 transitions on endpoints.
    /// </summary>
    private sealed class ToggleablePermissionService : IPermissionService
    {
        /// <summary>
        /// Granted permission key set.
        /// </summary>
        private readonly HashSet<string> _allowed = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Grants a permission key.
        /// </summary>
        /// <param name="permissionKey">The permission key.</param>
        public void Allow(string permissionKey) => _ = this._allowed.Add(permissionKey);

        /// <inheritdoc />
        public ValueTask<PermissionEvaluationResult> EvaluateAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default)
        {
            bool ok = this._allowed.Contains(permissionKey);
            return ValueTask.FromResult(new PermissionEvaluationResult(ok, ok ? PermissionState.Allow : PermissionState.Deny, "Toggleable"));
        }

        /// <inheritdoc />
        public ValueTask<bool> IsAllowedAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._allowed.Contains(permissionKey));

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainWorkspacePermissionAsync(Guid workspaceId, string permissionKey, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainWorkspacePermissionsAsync(Guid workspaceId, bool viewerIsRootOrGlobalAdmin = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PermissionAuditBreakdown> ExplainUserPermissionAsync(Guid workspaceId, PlatformUserIdentity actor, string permissionKey, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionAuditBreakdown>> ExplainUserPermissionsAsync(Guid workspaceId, PlatformUserIdentity actor, bool viewerIsRootOrGlobalAdmin = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<WorkspaceResourceQuotas> GetEffectiveResourceQuotasAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(WorkspaceResourceQuotas.DefaultBaseline);

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask InvalidateGlobalAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// In-memory <see cref="IWorkspaceKeyValueStore"/> and <see cref="IWorkspaceKeyValueExplorer"/>.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Matches WorkspaceKeyValueStore lowercase normalization.")]
    private sealed class InMemoryKeyValueStore : IWorkspaceKeyValueStore, IWorkspaceKeyValueExplorer
    {
        /// <summary>
        /// Stored entries keyed by normalized coordinates.
        /// </summary>
        private readonly ConcurrentDictionary<(Guid WorkspaceId, string Table, string Section, string Variable), string> _entries = new();

        /// <inheritdoc />
        public ValueTask<string?> GetStringAsync(Guid workspaceId, string table, string section, string variable, string? defaultValue = null, CancellationToken ct = default) =>
            ValueTask.FromResult(this.TryGetRaw(workspaceId, table, section, variable) ?? defaultValue);

        /// <inheritdoc />
        public ValueTask<bool> GetBoolAsync(Guid workspaceId, string table, string section, string variable, bool defaultValue = false, CancellationToken ct = default)
        {
            string? raw = this.TryGetRaw(workspaceId, table, section, variable);
            return ValueTask.FromResult(bool.TryParse(raw, out bool parsed) ? parsed : defaultValue);
        }

        /// <inheritdoc />
        public ValueTask<int> GetIntAsync(Guid workspaceId, string table, string section, string variable, int defaultValue = 0, CancellationToken ct = default)
        {
            string? raw = this.TryGetRaw(workspaceId, table, section, variable);
            return ValueTask.FromResult(int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : defaultValue);
        }

        /// <inheritdoc />
        public ValueTask<long> GetLongAsync(Guid workspaceId, string table, string section, string variable, long defaultValue = 0, CancellationToken ct = default)
        {
            string? raw = this.TryGetRaw(workspaceId, table, section, variable);
            return ValueTask.FromResult(long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed) ? parsed : defaultValue);
        }

        /// <inheritdoc />
        public ValueTask<float> GetFloatAsync(Guid workspaceId, string table, string section, string variable, float defaultValue = 0, CancellationToken ct = default)
        {
            string? raw = this.TryGetRaw(workspaceId, table, section, variable);
            return ValueTask.FromResult(float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) ? parsed : defaultValue);
        }

        /// <inheritdoc />
        public ValueTask<double> GetDoubleAsync(Guid workspaceId, string table, string section, string variable, double defaultValue = 0, CancellationToken ct = default)
        {
            string? raw = this.TryGetRaw(workspaceId, table, section, variable);
            return ValueTask.FromResult(double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ? parsed : defaultValue);
        }

        /// <summary>
        /// Looks up a raw string value synchronously without allocating or blocking on a <see cref="ValueTask"/>.
        /// </summary>
        /// <param name="workspaceId">The workspace identifier.</param>
        /// <param name="table">The table name.</param>
        /// <param name="section">The section name.</param>
        /// <param name="variable">The variable name.</param>
        /// <returns>The stored string value, or <see langword="null"/> if absent.</returns>
        private string? TryGetRaw(Guid workspaceId, string table, string section, string variable)
        {
            (string t, string s, string v) = Normalize(table, section, variable);
            return this._entries.TryGetValue((workspaceId, t, s, v), out string? val) ? val : null;
        }

        /// <inheritdoc />
        public ValueTask SetAsync<T>(Guid workspaceId, string table, string section, string variable, T value, CancellationToken ct = default)
        {
            (string t, string s, string v) = Normalize(table, section, variable);
            this._entries[(workspaceId, t, s, v)] = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<long> IncrementLongAsync(Guid workspaceId, string table, string section, string variable, long delta = 1, CancellationToken ct = default) =>
            ValueTask.FromResult(delta);

        /// <inheritdoc />
        public ValueTask<bool> DeleteAsync(Guid workspaceId, string table, string section, string variable, CancellationToken ct = default)
        {
            (string t, string s, string v) = Normalize(table, section, variable);
            return ValueTask.FromResult(this._entries.TryRemove((workspaceId, t, s, v), out _));
        }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<string>> GetKeysAsync(Guid workspaceId, string table, string section, CancellationToken ct = default)
        {
            (string t, string s, _) = Normalize(table, section, "_");
            IReadOnlyList<string> keys = [.. this._entries.Keys
                .Where(k => k.WorkspaceId == workspaceId && k.Table == t && k.Section == s)
                .Select(static k => k.Variable)
                .OrderBy(static v => v, StringComparer.Ordinal)];
            return ValueTask.FromResult(keys);
        }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceKeyValueItem>> ListEntriesAsync(Guid workspaceId, string? tableName = null, CancellationToken cancellationToken = default)
        {
            string? normalizedTable = string.IsNullOrWhiteSpace(tableName) ? null : tableName.Trim().ToLowerInvariant();
            IReadOnlyList<WorkspaceKeyValueItem> items =
            [
                .. this._entries
                    .Where(kv => kv.Key.WorkspaceId == workspaceId
                        && (normalizedTable is null || string.Equals(kv.Key.Table, normalizedTable, StringComparison.Ordinal)))
                    .OrderBy(static kv => kv.Key.Table, StringComparer.Ordinal)
                    .ThenBy(static kv => kv.Key.Section, StringComparer.Ordinal)
                    .ThenBy(static kv => kv.Key.Variable, StringComparer.Ordinal)
                    .Select(static kv => new WorkspaceKeyValueItem(kv.Key.Table, kv.Key.Section, kv.Key.Variable, kv.Value))
            ];
            return ValueTask.FromResult(items);
        }

        /// <summary>
        /// Normalizes table, section, and variable coordinates.
        /// </summary>
        /// <param name="table">The table name.</param>
        /// <param name="section">The section name.</param>
        /// <param name="variable">The variable name.</param>
        /// <returns>The normalized coordinate tuple.</returns>
        private static (string Table, string Section, string Variable) Normalize(string table, string section, string variable) =>
            (table.Trim().ToLowerInvariant(), section.Trim().ToLowerInvariant(), variable.Trim().ToLowerInvariant());
    }

    /// <summary>
    /// Stub <see cref="IStreamActionsLocalizer"/> and <see cref="ILocalizationCatalogExplorer"/> exposing host and plugin modules.
    /// </summary>
    /// <param name="kvStore">Backing key-value store for workspace overrides.</param>
    /// <param name="workspaceId">Target workspace identifier.</param>
    private sealed class StubLocalizationService(InMemoryKeyValueStore kvStore, Guid workspaceId)
        : IStreamActionsLocalizer, ILocalizationCatalogExplorer
    {
        /// <inheritdoc />
        public LocalizedString this[string name] => new(name, name, resourceNotFound: true);

        /// <inheritdoc />
        public LocalizedString this[string name, params object[] arguments] => new(name, name, resourceNotFound: true);

        /// <inheritdoc />
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<string>> GetAvailableCulturesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<string>>(["en-US", "es-ES"]);

        /// <inheritdoc />
        public IReadOnlyList<string> GetCatalogModules(string culture) => ["core", "twitch"];

        /// <inheritdoc />
        public IReadOnlyList<LocalizationCatalogStringEntry> GetCatalogStrings(string culture) =>
        [
            new("core", "responses.hello", "Hello {sender}!", string.Equals(culture, "es-ES", StringComparison.OrdinalIgnoreCase) ? "¡Hola {sender}!" : "Hello {sender}!"),
            new("twitch", "responses.raid", "Welcome {raider}!", "Welcome {raider}!"),
        ];

        /// <inheritdoc />
        public IReadOnlyList<LocalizedCommandDefinition> GetCatalogCommands(string culture) =>
        [
            new("bot.permit", ["!permit"], "Temporarily permits a user to post links", "core"),
        ];

        /// <inheritdoc />
        public async ValueTask<IReadOnlyList<LocalizedCommandDefinition>> GetCommandDefinitionsAsync(Guid id, string? cultureOverride = null, CancellationToken cancellationToken = default)
        {
            string? customJson = await kvStore.GetStringAsync(id, "i18n", "commands", "bot.permit", null, cancellationToken).ConfigureAwait(false);
            List<string> triggers = ["!permit"];
            if (!string.IsNullOrWhiteSpace(customJson))
            {
                List<string>? parsed = JsonSerializer.Deserialize<List<string>>(customJson);
                if (parsed is not null)
                {
                    triggers = [.. parsed, .. triggers];
                }
            }

            return [new("bot.permit", triggers, "Temporarily permits a user to post links", "core")];
        }

        /// <inheritdoc />
        public ValueTask<string?> GetStringAsync(Guid id, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            kvStore.GetStringAsync(id, "i18n", module, key, null, cancellationToken);

        /// <inheritdoc />
        public ValueTask<string> GetUiStringAsync(Guid? id, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(key);

        /// <inheritdoc />
        public ValueTask<string?> GetResponseTemplateAsync(Guid id, string module, string key, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>(null);

        /// <inheritdoc />
        public ValueTask<string?> ResolveCommandIdAsync(Guid id, string trigger, string? cultureOverride = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>(null);

        /// <inheritdoc />
        public ValueTask SetWorkspaceOverrideAsync(Guid id, string module, string key, string value, CancellationToken cancellationToken = default) =>
            kvStore.SetAsync(id, "i18n", module, key, value, cancellationToken);

        /// <inheritdoc />
        public ValueTask<bool> RemoveWorkspaceOverrideAsync(Guid id, string module, string key, CancellationToken cancellationToken = default) =>
            kvStore.DeleteAsync(id, "i18n", module, key, cancellationToken);

        /// <inheritdoc />
        public ValueTask SetWorkspaceCommandTriggersAsync(Guid id, string commandId, IReadOnlyCollection<string> triggers, CancellationToken cancellationToken = default) =>
            kvStore.SetAsync(id, "i18n", "commands", commandId, JsonSerializer.Serialize(triggers), cancellationToken);

        /// <inheritdoc />
        public ValueTask InvalidateWorkspaceCacheAsync(Guid id, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public void ReloadCatalogs() => _ = workspaceId;
    }

    /// <summary>
    /// In-memory <see cref="IAuditLogService"/> for testing audit recording and timeline queries.
    /// </summary>
    private sealed class InMemoryAuditLogService : IAuditLogService
    {
        /// <summary>
        /// Gets the recorded audit log entries.
        /// </summary>
        public List<WorkspaceAuditLog> Entries { get; } = [];

        /// <inheritdoc />
        public ValueTask RecordAsync(WorkspaceAuditLog entry, CancellationToken cancellationToken = default)
        {
            this.Entries.Add(entry);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceAuditLog>> GetRecentAsync(Guid workspaceId, int count = 50, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<WorkspaceAuditLog> result =
            [
                .. this.Entries
                    .Where(e => e.WorkspaceId == workspaceId)
                    .OrderByDescending(static e => e.TimestampUtc)
                    .Take(count)
            ];
            return ValueTask.FromResult(result);
        }
    }

    /// <summary>
    /// Stub <see cref="ISecretRedactor"/> replacing registered secret tokens with <c>[REDACTED]</c>.
    /// </summary>
    /// <param name="initialSecret">Initial secret token to scrub.</param>
    private sealed class StubSecretRedactor(string initialSecret) : ISecretRedactor
    {
        /// <summary>
        /// Registered secret tokens.
        /// </summary>
        private readonly List<string> _secrets = [initialSecret];

        /// <inheritdoc />
        public string? Redact(string? input)
        {
            if (input is null)
            {
                return null;
            }

            string result = input;
            foreach (string secret in this._secrets)
            {
                result = result.Replace(secret, "[REDACTED]", StringComparison.Ordinal);
            }

            return result;
        }

        /// <inheritdoc />
        public void RegisterSecret(string secretValue)
        {
            if (!string.IsNullOrEmpty(secretValue))
            {
                this._secrets.Add(secretValue);
            }
        }
    }

    /// <summary>
    /// Stub <see cref="IWorkspacePortableArchiveService"/> capturing imported archives and producing sample exports.
    /// </summary>
    private sealed class StubPortableArchiveService : IWorkspacePortableArchiveService
    {
        /// <summary>
        /// Gets the list of imported archives.
        /// </summary>
        public List<(Guid WorkspaceId, WorkspacePortableArchive Archive)> ImportedArchives { get; } = [];

        /// <inheritdoc />
        public ValueTask<WorkspacePortableArchive> ExportAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new WorkspacePortableArchive
            {
                FormatVersion = 1,
                ExportedAtUtc = DateTimeOffset.UtcNow,
                SourceWorkspaceId = workspaceId,
                WorkspaceName = "ExportStudio",
                PrimaryPlatformId = "twitch",
            });

        /// <inheritdoc />
        public ValueTask ImportAsync(Guid workspaceId, WorkspacePortableArchive archive, CancellationToken cancellationToken = default)
        {
            this.ImportedArchives.Add((workspaceId, archive));
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public async ValueTask ExportWorkspaceZipAsync(
            Guid workspaceId,
            Stream destination,
            WorkspaceBackupOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            WorkspacePortableArchive manifest = await this.ExportAsync(workspaceId, cancellationToken).ConfigureAwait(false);
            using ZipArchive zip = new(destination, ZipArchiveMode.Create, leaveOpen: true);
            ZipArchiveEntry entry = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
            Stream es = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using (es.ConfigureAwait(false))
            {
                await JsonSerializer.SerializeAsync(es, manifest, _webJsonOptions, cancellationToken).ConfigureAwait(false);
            }
        }

        /// <inheritdoc />
        public async ValueTask<WorkspaceArchiveImportSummary> ImportWorkspaceZipAsync(
            Guid workspaceId,
            Stream source,
            WorkspaceArchiveConflictMode conflictMode = WorkspaceArchiveConflictMode.SkipExisting,
            CancellationToken cancellationToken = default)
        {
            using ZipArchive zip = new(source, ZipArchiveMode.Read, leaveOpen: true);
            ZipArchiveEntry entry = zip.GetEntry("manifest.json") ?? throw new InvalidDataException("Missing manifest.json");
            Stream es = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
            WorkspacePortableArchive archive;
            await using (es.ConfigureAwait(false))
            {
                archive = await JsonSerializer.DeserializeAsync<WorkspacePortableArchive>(es, _webJsonOptions, cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidDataException("Invalid manifest.json");
            }
            this.ImportedArchives.Add((workspaceId, archive));
            Dictionary<string, int> counts = new(StringComparer.Ordinal)
            {
                ["commands"] = archive.Commands.Count,
                ["timers"] = archive.Timers.Count,
                ["permissionGroups"] = archive.PermissionGroups.Count,
                ["permissionGrants"] = archive.PermissionGrants.Count,
                ["counters"] = archive.Counters.Count,
                ["viewerProfiles"] = archive.ViewerProfiles.Count,
                ["viewerIdentities"] = archive.ViewerIdentities.Count,
                ["keyValueEntries"] = archive.KeyValueEntries.Count,
            };
            return new WorkspaceArchiveImportSummary
            {
                TargetWorkspaceId = workspaceId,
                SourceWorkspaceId = archive.SourceWorkspaceId,
                SourceWorkspaceName = archive.WorkspaceName,
                SourceWorkspaceSlug = archive.WorkspaceSlug,
                ExportedAtUtc = archive.ExportedAtUtc,
                ConflictMode = conflictMode,
                ImportedCounts = counts,
                ExcludedSecrets = archive.ExcludedSecrets,
                SecretMetadata = archive.SecretMetadata,
            };
        }

        /// <inheritdoc />
        public ValueTask ExportGlobalZipAsync(
            Stream destination,
            GlobalInstanceBackupOptions? options = null,
            CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<GlobalInstanceArchiveImportSummary> ImportGlobalZipAsync(
            Stream source,
            WorkspaceArchiveConflictMode conflictMode = WorkspaceArchiveConflictMode.SkipExisting,
            Guid? fallbackOwnerUserId = null,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new GlobalInstanceArchiveImportSummary { ConflictMode = conflictMode });
    }

    /// <summary>
    /// Stub <see cref="IMfaPolicyService"/> treating step-up MFA as optional for component tests.
    /// </summary>
    private sealed class OptionalStepUpMfaPolicyService : IMfaPolicyService
    {
        /// <inheritdoc />
        public EffectiveMfaPolicy ComputeEffectivePolicy(InstanceSettings instanceSettings, Workspace? workspace = null) =>
            new(MfaMethodAvailability.Allowed, MfaMethodAvailability.Allowed, PanelLoginMfaRequirement.Optional, StepUpSudoPolicy.Optional);

        /// <inheritdoc />
        public ValueTask<EffectiveMfaPolicy> GetEffectivePolicyAsync(Guid? workspaceId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new EffectiveMfaPolicy(MfaMethodAvailability.Allowed, MfaMethodAvailability.Allowed, PanelLoginMfaRequirement.Optional, StepUpSudoPolicy.Optional));

        /// <inheritdoc />
        public ValueTask<EffectiveMfaPolicy> GetEffectivePolicyForUserAsync(
            PanelUser user,
            IReadOnlyList<UserLoginIdentity> identities,
            IReadOnlyCollection<string>? oidcGroupClaims = null,
            Guid? workspaceId = null,
            CancellationToken cancellationToken = default) =>
            this.GetEffectivePolicyAsync(workspaceId, cancellationToken);

        /// <inheritdoc />
        public ValueTask<bool> IsLoginMfaRequiredAsync(
            PanelUser user,
            IReadOnlyList<UserLoginIdentity> identities,
            IReadOnlyCollection<string>? oidcGroupClaims = null,
            Guid? workspaceId = null,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    /// <summary>
    /// Stub <see cref="ISecretVault"/> capturing encrypted secret writes.
    /// </summary>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Secret names are canonicalized to lowercase.")]
    private sealed class StubSecretVault : ISecretVault
    {
        /// <summary>
        /// Gets the captured secret writes keyed by <c>(WorkspaceId, SecretName)</c>.
        /// </summary>
        public Dictionary<(Guid WorkspaceId, string SecretName), (string Plaintext, IReadOnlyList<string> Hosts)> Stored { get; } = [];

        /// <inheritdoc />
        public ValueTask<string?> GetSecretValueAsync(Guid workspaceId, string secretName, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<string?>(null);

        /// <inheritdoc />
        public ValueTask SetSecretAsync(
            Guid workspaceId,
            string secretName,
            string plaintextValue,
            IReadOnlyCollection<string> allowedHostPatterns,
            DateTimeOffset? expiresAtUtc = null,
            CancellationToken cancellationToken = default)
        {
            this.Stored[(workspaceId, secretName.Trim().ToLowerInvariant())] = (plaintextValue, [.. allowedHostPatterns]);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<bool> DeleteSecretAsync(Guid workspaceId, string secretName, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceSecretMetadata>> GetSecretsMetadataAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceSecretMetadata>>([]);

        /// <inheritdoc />
        public ValueTask UpdateSecretPolicyAsync(
            Guid workspaceId,
            string secretName,
            IReadOnlyCollection<string> allowedHostPatterns,
            DateTimeOffset? expiresAtUtc = null,
            string? newPlaintextValue = null,
            bool broadcasterConfirmed = false,
            CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<SecretResolutionResult> ResolveForHostAsync(Guid workspaceId, string secretName, Uri targetUri, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new SecretResolutionResult(SecretResolutionStatus.NotFound));
    }
}
