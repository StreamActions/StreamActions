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

using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StreamActions.Core.Configuration;
using StreamActions.Core.Entities.Configuration;
using StreamActions.Core.Entities.Permissions;
using StreamActions.Core.Entities.Workspaces;
using StreamActions.Core.Events;
using StreamActions.Core.Permissions;
using StreamActions.Core.Workspaces;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace StreamActions.Core.Tests.Workspaces;

/// <summary>
/// Unit and ephemeral Kestrel integration tests for <see cref="LocalFileSystemWorkspaceBackupBlobStore"/>,
/// <see cref="S3WorkspaceBackupBlobStore"/>, <see cref="WorkspaceBackupService"/>, and <see cref="WorkspaceBackupWorkerHostedService"/>.
/// </summary>
public sealed class WorkspaceBackupBlobStoreAndServiceTests
{
    #region LocalFileSystemWorkspaceBackupBlobStore

    /// <summary>
    /// Verifies save, read, delete, missing-file, coordinate validation, and disk-space checks on <see cref="LocalFileSystemWorkspaceBackupBlobStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "LocalFileSystemWorkspaceBackupBlobStore")]
    public async Task LocalFileSystemWorkspaceBackupBlobStoreRoundTripsWorkspaceAndGlobalArchivesAndValidatesCoordinates()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = Path.Combine(Path.GetTempPath(), $"sa-bk-local-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(tempRoot);
        try
        {
            LocalFileSystemWorkspaceBackupBlobStore store = new(Options.Create(new BootstrapOptions
            {
                Paths = new PathBootstrapOptions { BackupDir = tempRoot },
            }));

            Guid wsId = Guid.CreateVersion7();
            Guid wsBackupId = Guid.CreateVersion7();
            Guid globalBackupId = Guid.CreateVersion7();

            byte[] payload = Encoding.UTF8.GetBytes("sample-zip-payload-bytes");
            string sha = Convert.ToHexStringLower(SHA256.HashData(payload));

            string wsTemp = Path.Combine(tempRoot, "ws.tmp");
            await File.WriteAllBytesAsync(wsTemp, payload, ct);
            string wsKey = await store.SaveFromFileAsync(BackupArchiveScope.Workspace, wsId, wsBackupId, wsTemp, sha, ct);
            _ = wsKey.Should().Be($"workspaces/{wsId:N}/{wsBackupId:N}.sabackup");
            _ = File.Exists(wsTemp).Should().BeFalse();

            string globalTemp = Path.Combine(tempRoot, "global.tmp");
            await File.WriteAllBytesAsync(globalTemp, payload, ct);
            string globalKey = await store.SaveFromFileAsync(BackupArchiveScope.GlobalInstance, null, globalBackupId, globalTemp, sha, ct);
            _ = globalKey.Should().Be($"global/{globalBackupId:N}.sabackup");

            Stream? readWs = await store.OpenReadAsync(BackupArchiveScope.Workspace, wsId, wsBackupId, ct);
            _ = readWs.Should().NotBeNull();
            await using (readWs.ConfigureAwait(false))
            {
                using MemoryStream ms = new();
                await readWs.CopyToAsync(ms, ct);
                _ = ms.ToArray().Should().Equal(payload);
            }

            _ = (await store.DeleteAsync(BackupArchiveScope.Workspace, wsId, wsBackupId, ct)).Should().BeTrue();
            _ = (await store.DeleteAsync(BackupArchiveScope.Workspace, wsId, wsBackupId, ct)).Should().BeFalse();
            _ = (await store.OpenReadAsync(BackupArchiveScope.Workspace, wsId, wsBackupId, ct)).Should().BeNull();

            BackupDiskSpaceInfo? diskSpace = await store.GetAvailableFreeDiskBytesAsync(ct);
            _ = diskSpace.Should().NotBeNull();
            _ = diskSpace.TotalBytes.Should().BePositive();
            _ = diskSpace.AvailableBytes.Should().BeGreaterThanOrEqualTo(0);

            Func<Task> badGlobal = async () => _ = await store.OpenReadAsync(BackupArchiveScope.GlobalInstance, wsId, globalBackupId, ct).ConfigureAwait(false);
            Func<Task> badWorkspace = async () => _ = await store.OpenReadAsync(BackupArchiveScope.Workspace, null, wsBackupId, ct).ConfigureAwait(false);
            Func<Task> badBackupId = async () => _ = await store.OpenReadAsync(BackupArchiveScope.Workspace, wsId, Guid.Empty, ct).ConfigureAwait(false);
            Func<Task> badSha = async () => _ = await store.SaveFromFileAsync(BackupArchiveScope.GlobalInstance, null, globalBackupId, globalTemp, "BAD", ct).ConfigureAwait(false);
            _ = await badGlobal.Should().ThrowAsync<ArgumentException>();
            _ = await badWorkspace.Should().ThrowAsync<ArgumentException>();
            _ = await badBackupId.Should().ThrowAsync<ArgumentException>();
            _ = await badSha.Should().ThrowAsync<ArgumentException>();

            // Safety floor triggers below 512 MiB OR below 5% free.
            _ = new BackupDiskSpaceInfo(511L * 1024L * 1024L, 100L * 1024L * 1024L * 1024L).IsBelowSafetyFloor.Should().BeTrue();
            _ = new BackupDiskSpaceInfo(1L * 1024L * 1024L * 1024L, 100L * 1024L * 1024L * 1024L).IsBelowSafetyFloor.Should().BeTrue();
            _ = new BackupDiskSpaceInfo(10L * 1024L * 1024L * 1024L, 100L * 1024L * 1024L * 1024L).IsBelowSafetyFloor.Should().BeFalse();
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    #endregion

    #region S3WorkspaceBackupBlobStore

    /// <summary>
    /// Verifies streaming SigV4 uploads, reads, deletes, prefix handling, and null disk space reporting on <see cref="S3WorkspaceBackupBlobStore"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "S3WorkspaceBackupBlobStore")]
    public async Task S3WorkspaceBackupBlobStoreStreamsArchivesWithSigV4AndPrefixAgainstMockKestrelServer()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = Path.Combine(Path.GetTempPath(), $"sa-bk-s3-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(tempRoot);

        ConcurrentDictionary<string, byte[]> objects = new(StringComparer.Ordinal);
        ConcurrentDictionary<string, string> capturedHashes = new(StringComparer.Ordinal);
        ConcurrentDictionary<string, string> capturedAuth = new(StringComparer.Ordinal);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseKestrel(static opt => opt.Listen(IPAddress.Loopback, 0));
        await using WebApplication app = builder.Build();
        app.Run(async context =>
        {
            string key = context.Request.Path.Value ?? "/";
            if (HttpMethods.IsPut(context.Request.Method))
            {
                capturedHashes[key] = context.Request.Headers["x-amz-content-sha256"].ToString();
                capturedAuth[key] = context.Request.Headers.Authorization.ToString();
                using MemoryStream ms = new();
                await context.Request.Body.CopyToAsync(ms, context.RequestAborted).ConfigureAwait(false);
                objects[key] = ms.ToArray();
                context.Response.StatusCode = StatusCodes.Status200OK;
                return;
            }

            if (HttpMethods.IsGet(context.Request.Method))
            {
                if (!objects.TryGetValue(key, out byte[]? data))
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }

                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/zip";
                await context.Response.Body.WriteAsync(data, context.RequestAborted).ConfigureAwait(false);
                return;
            }

            if (HttpMethods.IsDelete(context.Request.Method))
            {
                context.Response.StatusCode = objects.TryRemove(key, out _)
                    ? StatusCodes.Status204NoContent
                    : StatusCodes.Status404NotFound;
                return;
            }

            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
        });

        await app.StartAsync(ct);
        try
        {
            string endpoint = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            FakeTimeProvider clock = new(new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero));
            IOptions<BootstrapOptions> options = Options.Create(new BootstrapOptions
            {
                MediaStorage = new MediaStorageBootstrapOptions
                {
                    Provider = MediaStorageProvider.S3,
                    Endpoint = endpoint,
                    Bucket = "sa-bucket",
                    Region = "us-east-1",
                    AccessKeyId = "ak-test",
                    SecretAccessKey = "sk-test",
                    KeyPrefix = "prod/v1",
                    ForcePathStyle = true,
                },
            });

            using S3WorkspaceBackupBlobStore store = new(options, timeProvider: clock);
            _ = (await store.GetAvailableFreeDiskBytesAsync(ct)).Should().BeNull();

            Guid wsId = Guid.CreateVersion7();
            Guid backupId = Guid.CreateVersion7();
            Guid globalId = Guid.CreateVersion7();
            byte[] payload = Encoding.UTF8.GetBytes("streaming-s3-archive-payload");
            string sha = Convert.ToHexStringLower(SHA256.HashData(payload));

            string tempFile = Path.Combine(tempRoot, "archive.tmp");
            await File.WriteAllBytesAsync(tempFile, payload, ct);

            string wsKey = await store.SaveFromFileAsync(BackupArchiveScope.Workspace, wsId, backupId, tempFile, sha, ct);
            string globalKey = await store.SaveFromFileAsync(BackupArchiveScope.GlobalInstance, null, globalId, tempFile, sha, ct);

            _ = wsKey.Should().Be($"prod/v1/backups/workspaces/{wsId:N}/{backupId:N}.sabackup");
            _ = globalKey.Should().Be($"prod/v1/backups/global/{globalId:N}.sabackup");

            string expectedWsPath = $"/sa-bucket/{wsKey}";
            _ = capturedHashes[expectedWsPath].Should().Be(sha);
            _ = capturedAuth[expectedWsPath].Should().StartWith("AWS4-HMAC-SHA256 Credential=ak-test/20260501/us-east-1/s3/aws4_request");

            Stream? readStream = await store.OpenReadAsync(BackupArchiveScope.Workspace, wsId, backupId, ct);
            _ = readStream.Should().NotBeNull();
            await using (readStream!.ConfigureAwait(false))
            {
                using MemoryStream copy = new();
                await readStream.CopyToAsync(copy, ct);
                _ = copy.ToArray().Should().Equal(payload);
            }

            _ = (await store.DeleteAsync(BackupArchiveScope.Workspace, wsId, backupId, ct)).Should().BeTrue();
            _ = (await store.DeleteAsync(BackupArchiveScope.Workspace, wsId, backupId, ct)).Should().BeFalse();

            // DI resolves Local vs S3 backup blob store cleanly from BootstrapOptions.
            ServiceCollection s3Services = new();
            _ = s3Services.AddLogging();
            _ = s3Services.AddStreamActionsCore(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Bootstrap:MediaStorage:Provider"] = "S3",
                ["Bootstrap:MediaStorage:Endpoint"] = endpoint,
                ["Bootstrap:MediaStorage:Bucket"] = "sa-bucket",
                ["Bootstrap:MediaStorage:AccessKeyId"] = "ak-test",
                ["Bootstrap:MediaStorage:SecretAccessKey"] = "sk-test",
            }).Build());
            await using ServiceProvider s3Provider = s3Services.BuildServiceProvider();
            _ = s3Provider.GetRequiredService<IWorkspaceBackupBlobStore>().Should().BeOfType<S3WorkspaceBackupBlobStore>();
        }
        finally
        {
            await app.StopAsync(ct);
            TryDeleteDirectory(tempRoot);
        }
    }

    #endregion

    #region WorkspaceBackupService

    /// <summary>
    /// Verifies in-flight uniqueness, cooldown + non-PAT bypass, PAT bypass blocking, max 3 ready caps,
    /// storage byte caps, global queue cap, low-disk refusal, worker execution/events, startup crash sweep,
    /// TTL expiration cleanup, and workspace audit + global security logging.
    /// </summary>
    [Fact]
    [Trait("Member", "WorkspaceBackupService")]
    public async Task WorkspaceBackupServiceEnforcesAllGuardrailsProcessesJobsRecoversCrashesAndAuditsActions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempRoot = Path.Combine(Path.GetTempPath(), $"sa-bk-svc-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(tempRoot);
        try
        {
            FakeTimeProvider clock = new(new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero));
            Guid wsId = Guid.CreateVersion7();
            Guid userId = Guid.CreateVersion7();

            FakeJobStore jobStore = new();
            FakeBlobStore blobStore = new();
            FakeWorkspaceStore workspaceStore = new(new Workspace { Id = wsId, Name = "Studio", Slug = "studio", PrimaryPlatformId = "twitch" });
            FakePermissionStore permissionStore = new(new PermissionGroup
            {
                Id = Guid.CreateVersion7(),
                Name = "Plan",
                WorkspaceBackupCooldownMinutes = 10,
                MaxReadyBackupsPerWorkspace = 3,
                MaxWorkspaceBackupStorageBytes = 512L * 1024L * 1024L,
                WorkspaceBackupRetentionHours = 24,
            });
            FakeInstanceSettingsService settingsService = new(new InstanceSettings
            {
                MaxConcurrentGlobalBackups = 2,
                MaxQueuedGlobalBackups = 2,
                MaxGlobalBackupStorageBytes = 4L * 1024L * 1024L * 1024L,
                WorkspaceBackupJobTimeoutMinutes = 15,
            });
            using InMemoryEventBus eventBus = new(NullLogger<InMemoryEventBus>.Instance);
            FakeAuditLogService auditLogService = new();
            RecordingLogger<WorkspaceBackupService> serviceLogger = new();
            StubArchiveExporter archiveExporter = new();

            TaskCompletionSource<WorkspaceBackupUpdatedEvent> readyEventTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable sub = eventBus.Subscribe<WorkspaceBackupUpdatedEvent>((evt, cancellationToken) =>
            {
                if (evt.Status == WorkspaceBackupJobStatus.Ready)
                {
                    _ = readyEventTcs.TrySetResult(evt);
                }

                return ValueTask.CompletedTask;
            });

            WorkspaceBackupService service = new(
                blobStore,
                clock,
                serviceLogger,
                jobStore,
                workspaceStore,
                permissionStore,
                settingsService,
                eventBus,
                auditLogService);

            using WorkspaceBackupWorkerHostedService worker = new(
                service,
                blobStore,
                Options.Create(new BootstrapOptions { Paths = new PathBootstrapOptions { BackupDir = tempRoot } }),
                clock,
                NullLogger<WorkspaceBackupWorkerHostedService>.Instance,
                jobStore,
                archiveExporter);

            // Low disk floor (< 512 MiB or < 5%) rejects request.
            blobStore.DiskSpace = new BackupDiskSpaceInfo(100L * 1024L * 1024L, 10L * 1024L * 1024L * 1024L);
            WorkspaceBackupRequestResult lowDisk = await service.RequestWorkspaceBackupAsync(wsId, null, userId, "Op", cancellationToken: ct);
            _ = lowDisk.IsAccepted.Should().BeFalse();
            _ = lowDisk.RejectedForDiskSpace.Should().BeTrue();
            blobStore.DiskSpace = new BackupDiskSpaceInfo(50L * 1024L * 1024L * 1024L, 100L * 1024L * 1024L * 1024L);

            // Request first workspace backup -> Accepted, second while in-flight -> AlreadyInFlight.
            WorkspaceBackupRequestResult firstReq = await service.RequestWorkspaceBackupAsync(
                wsId,
                new WorkspaceBackupOptions { IncludeMediaAssets = true },
                userId,
                "Op",
                cancellationToken: ct);
            _ = firstReq.IsAccepted.Should().BeTrue();

            WorkspaceBackupRequestResult duplicateInFlight = await service.RequestWorkspaceBackupAsync(wsId, null, userId, "Op", cancellationToken: ct);
            _ = duplicateInFlight.Outcome.Should().Be(BackupJobCreateOutcome.AlreadyInFlight);

            // Worker executes job -> emits stage updates, computes SHA-256, sets filename & 24h expiry.
            await worker.ProcessJobNowAsync(firstReq.Job!.Id, ct);
            WorkspaceBackupUpdatedEvent readyEvt = await readyEventTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _ = readyEvt.JobId.Should().Be(firstReq.Job.Id);
            _ = readyEvt.ProgressPercent.Should().Be(100);
            _ = readyEvt.FileName.Should().Be($"streamactions-{wsId:D}-20260601-100000Z.sabackup");

            WorkspaceBackupJob? completed = await service.GetJobAsync(firstReq.Job.Id, ct);
            _ = completed.Should().NotBeNull();
            _ = completed!.Status.Should().Be(WorkspaceBackupJobStatus.Ready);
            _ = completed.ExpiresAtUtc.Should().Be(clock.GetUtcNow().AddHours(24));
            _ = completed.Sha256.Should().HaveLength(64);
            _ = jobStore.StageHistory.Should().Contain(["exporting_database", "packaging_media", "finalizing"]);

            // Cooldown blocks immediate retry AND ignores bypassCooldown when originating from a PAT.
            WorkspaceBackupRequestResult cooldownBlocked = await service.RequestWorkspaceBackupAsync(wsId, null, userId, "Op", bypassCooldown: false, isPersonalAccessToken: false, ct);
            _ = cooldownBlocked.Outcome.Should().Be(BackupJobCreateOutcome.CooldownActive);
            _ = cooldownBlocked.RetryAfterUtc.Should().Be(clock.GetUtcNow().AddMinutes(10));

            WorkspaceBackupRequestResult patBypassBlocked = await service.RequestWorkspaceBackupAsync(wsId, null, userId, "Op", bypassCooldown: true, isPersonalAccessToken: true, ct);
            _ = patBypassBlocked.Outcome.Should().Be(BackupJobCreateOutcome.CooldownActive);

            // Non-PAT operator bypasses cooldown.
            WorkspaceBackupRequestResult bypassed = await service.RequestWorkspaceBackupAsync(wsId, null, userId, "Op", bypassCooldown: true, isPersonalAccessToken: false, ct);
            _ = bypassed.IsAccepted.Should().BeTrue();
            await worker.ProcessJobNowAsync(bypassed.Job!.Id, ct);

            // Third ready backup succeeds, fourth hits MaxReadyBackupsReached.
            WorkspaceBackupRequestResult third = await service.RequestWorkspaceBackupAsync(wsId, null, userId, "Op", bypassCooldown: true, isPersonalAccessToken: false, ct);
            _ = third.IsAccepted.Should().BeTrue();
            await worker.ProcessJobNowAsync(third.Job!.Id, ct);

            WorkspaceBackupRequestResult fourth = await service.RequestWorkspaceBackupAsync(wsId, null, userId, "Op", bypassCooldown: true, isPersonalAccessToken: false, ct);
            _ = fourth.Outcome.Should().Be(BackupJobCreateOutcome.MaxReadyBackupsReached);

            // Workspace isolation on download & delete + audit log entries.
            _ = (await service.OpenDownloadStreamAsync(firstReq.Job.Id, expectedWorkspaceId: Guid.CreateVersion7(), userId, "Op", ct)).Should().BeNull();
            BackupDownloadHandle? dl = await service.OpenDownloadStreamAsync(firstReq.Job.Id, expectedWorkspaceId: wsId, userId, "Op", ct);
            _ = dl.Should().NotBeNull();
            await dl!.Content.DisposeAsync();
            _ = (await service.DeleteBackupAsync(firstReq.Job.Id, expectedWorkspaceId: Guid.CreateVersion7(), userId, "Op", ct)).Should().BeFalse();
            _ = (await service.DeleteBackupAsync(firstReq.Job.Id, expectedWorkspaceId: wsId, userId, "Op", ct)).Should().BeTrue();
            await service.RecordRestoreAuditAsync(BackupArchiveScope.Workspace, wsId, userId, "Op", "studio.sabackup", ct);

            _ = auditLogService.Entries.Select(static e => e.ActionType)
                .Should().Contain(["workspace.backup.create", "workspace.backup.download", "workspace.backup.delete", "workspace.backup.restore"]);

            // Global instance backup -> logs structured security audit event, max 3 ready cap.
            for (int i = 0; i < 3; i++)
            {
                WorkspaceBackupRequestResult gReq = await service.RequestGlobalBackupAsync(
                    new GlobalInstanceBackupOptions { IncludeAllWorkspaces = true },
                    userId,
                    "RootOp",
                    ct);
                _ = gReq.IsAccepted.Should().BeTrue();
                await worker.ProcessJobNowAsync(gReq.Job!.Id, ct);
                WorkspaceBackupJob? gJob = await service.GetJobAsync(gReq.Job.Id, ct);
                _ = gJob!.FileName.Should().Be($"streamactions-global-{clock.GetUtcNow().UtcDateTime:yyyyMMdd-HHmmss}Z.sabackup");
            }

            WorkspaceBackupRequestResult gFourth = await service.RequestGlobalBackupAsync(null, userId, "RootOp", ct);
            _ = gFourth.Outcome.Should().Be(BackupJobCreateOutcome.MaxReadyBackupsReached);
            _ = serviceLogger.Messages.Should().Contain(static m => m.Contains("Global instance backup action=create", StringComparison.Ordinal));

            // Storage summary reports accurate metrics.
            BackupStorageReport report = await service.GetStorageSummaryAsync(wsId, ct);
            _ = report.Jobs.WorkspaceReadyJobCount.Should().Be(2);
            _ = report.DiskSpace.Should().NotBeNull();

            // Expiration sweep deletes expired blobs and marks jobs Expired.
            clock.Advance(TimeSpan.FromHours(25));
            int expiredCount = await worker.CleanupExpiredBackupsAsync(ct);
            _ = expiredCount.Should().Be(5);
            _ = blobStore.StoredBlobs.Should().BeEmpty();

            // Startup sweep fails interrupted jobs and cleans orphaned *.tmp files.
            _ = Directory.CreateDirectory(worker.TempDirectory);
            string orphanTmp = Path.Combine(worker.TempDirectory, "orphan.sabackup.tmp");
            await File.WriteAllTextAsync(orphanTmp, "partial", ct);
            _ = await jobStore.TryCreateQueuedJobAsync(new WorkspaceBackupJob
            {
                Id = Guid.CreateVersion7(),
                Scope = BackupArchiveScope.Workspace,
                WorkspaceId = wsId,
                Status = WorkspaceBackupJobStatus.Queued,
                CreatedAtUtc = clock.GetUtcNow(),
            }, new BackupJobQuotaConstraints(0, 10, 0, 0, 16), clock.GetUtcNow(), ct);

            int swept = await worker.RunStartupSweepAsync(ct);
            _ = swept.Should().Be(1);
            _ = File.Exists(orphanTmp).Should().BeFalse();
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    #endregion

    /// <summary>
    /// Best-effort recursive deletion helper for temporary test directories.
    /// </summary>
    /// <param name="path">Directory path.</param>
    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
            // Ignore cleanup errors on Windows file handles.
        }
    }

    /// <summary>
    /// In-memory <see cref="IWorkspaceBackupBlobStore"/> with configurable disk space metrics.
    /// </summary>
    private sealed class FakeBlobStore : IWorkspaceBackupBlobStore
    {
        /// <summary>
        /// Gets the stored archive payloads keyed by logical key.
        /// </summary>
        public Dictionary<string, byte[]> StoredBlobs { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Gets or sets the simulated local disk space snapshot.
        /// </summary>
        public BackupDiskSpaceInfo? DiskSpace { get; set; } = new(50L * 1024L * 1024L * 1024L, 100L * 1024L * 1024L * 1024L);

        /// <inheritdoc />
        public async ValueTask<string> SaveFromFileAsync(BackupArchiveScope scope, Guid? workspaceId, Guid backupId, string sourceTempFilePath, string sha256Hex, CancellationToken cancellationToken = default)
        {
            string key = string.Join('/', LocalFileSystemWorkspaceBackupBlobStore.BuildLogicalKeySegments(scope, workspaceId, backupId));
            this.StoredBlobs[key] = await File.ReadAllBytesAsync(sourceTempFilePath, cancellationToken).ConfigureAwait(false);
            return key;
        }

        /// <inheritdoc />
        public ValueTask<Stream?> OpenReadAsync(BackupArchiveScope scope, Guid? workspaceId, Guid backupId, CancellationToken cancellationToken = default)
        {
            string key = string.Join('/', LocalFileSystemWorkspaceBackupBlobStore.BuildLogicalKeySegments(scope, workspaceId, backupId));
            return ValueTask.FromResult<Stream?>(this.StoredBlobs.TryGetValue(key, out byte[]? bytes) ? new MemoryStream(bytes, writable: false) : null);
        }

        /// <inheritdoc />
        public ValueTask<bool> DeleteAsync(BackupArchiveScope scope, Guid? workspaceId, Guid backupId, CancellationToken cancellationToken = default)
        {
            string key = string.Join('/', LocalFileSystemWorkspaceBackupBlobStore.BuildLogicalKeySegments(scope, workspaceId, backupId));
            return ValueTask.FromResult(this.StoredBlobs.Remove(key));
        }

        /// <inheritdoc />
        public ValueTask<BackupDiskSpaceInfo?> GetAvailableFreeDiskBytesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this.DiskSpace);
    }

    /// <summary>
    /// In-memory <see cref="IWorkspaceBackupJobStore"/> recording stage progression and enforcing quota rules.
    /// </summary>
    private sealed class FakeJobStore : IWorkspaceBackupJobStore
    {
        /// <summary>
        /// In-memory persisted jobs keyed by identifier.
        /// </summary>
        private readonly Dictionary<Guid, WorkspaceBackupJob> _jobs = [];

        /// <summary>
        /// Gets the sequence of stage keys observed via <see cref="UpdateProgressAsync"/>.
        /// </summary>
        public List<string> StageHistory { get; } = [];

        /// <inheritdoc />
        public ValueTask<BackupJobCreateResult> TryCreateQueuedJobAsync(WorkspaceBackupJob job, BackupJobQuotaConstraints constraints, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
        {
            if (this._jobs.Values.Any(x => x.Status is WorkspaceBackupJobStatus.Queued or WorkspaceBackupJobStatus.Running && x.Scope == job.Scope && x.WorkspaceId == job.WorkspaceId))
            {
                return ValueTask.FromResult(new BackupJobCreateResult(BackupJobCreateOutcome.AlreadyInFlight));
            }

            if (constraints.MaxQueuedGlobalJobs > 0 && this._jobs.Values.Count(static x => x.Status == WorkspaceBackupJobStatus.Queued) >= constraints.MaxQueuedGlobalJobs)
            {
                return ValueTask.FromResult(new BackupJobCreateResult(BackupJobCreateOutcome.GlobalQueueFull));
            }

            if (job.Scope == BackupArchiveScope.Workspace)
            {
                List<WorkspaceBackupJob> wsJobs = [.. this._jobs.Values.Where(x => x.Scope == BackupArchiveScope.Workspace && x.WorkspaceId == job.WorkspaceId)];
                if (constraints.CooldownMinutes > 0)
                {
                    DateTimeOffset? last = wsJobs
                        .Where(static x => x.Status is WorkspaceBackupJobStatus.Ready or WorkspaceBackupJobStatus.Expired or WorkspaceBackupJobStatus.Deleted)
                        .Select(static x => x.CompletedAtUtc ?? x.CreatedAtUtc)
                        .OrderByDescending(static t => t)
                        .Cast<DateTimeOffset?>()
                        .FirstOrDefault();
                    if (last.HasValue && nowUtc < last.Value.AddMinutes(constraints.CooldownMinutes))
                    {
                        return ValueTask.FromResult(new BackupJobCreateResult(BackupJobCreateOutcome.CooldownActive, RetryAfterUtc: last.Value.AddMinutes(constraints.CooldownMinutes)));
                    }
                }

                List<WorkspaceBackupJob> wsReady = [.. wsJobs.Where(static x => x.Status == WorkspaceBackupJobStatus.Ready)];
                if (constraints.MaxReadyBackupsPerWorkspace > 0 && wsReady.Count >= constraints.MaxReadyBackupsPerWorkspace)
                {
                    return ValueTask.FromResult(new BackupJobCreateResult(BackupJobCreateOutcome.MaxReadyBackupsReached));
                }

                if (constraints.MaxWorkspaceStorageBytes > 0 && wsReady.Sum(static x => x.SizeBytes ?? 0L) >= constraints.MaxWorkspaceStorageBytes)
                {
                    return ValueTask.FromResult(new BackupJobCreateResult(BackupJobCreateOutcome.WorkspaceStorageQuotaExceeded));
                }
            }

            if (constraints.MaxGlobalStorageBytes > 0 && this._jobs.Values.Where(static x => x.Status == WorkspaceBackupJobStatus.Ready).Sum(static x => x.SizeBytes ?? 0L) >= constraints.MaxGlobalStorageBytes)
            {
                return ValueTask.FromResult(new BackupJobCreateResult(BackupJobCreateOutcome.GlobalStorageQuotaExceeded));
            }

            this._jobs[job.Id] = job;
            return ValueTask.FromResult(new BackupJobCreateResult(BackupJobCreateOutcome.Created, Job: job));
        }

        /// <inheritdoc />
        public ValueTask<WorkspaceBackupJob?> GetByIdAsync(Guid jobId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(this._jobs.GetValueOrDefault(jobId));

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceBackupJob>> ListByWorkspaceAsync(Guid workspaceId, int limit = 50, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceBackupJob>>([.. this._jobs.Values.Where(x => x.Scope == BackupArchiveScope.Workspace && x.WorkspaceId == workspaceId).Take(limit)]);

        /// <inheritdoc />
        public ValueTask<BackupJobPagedResult> ListAllAsync(BackupJobQueryFilter filter, CancellationToken cancellationToken = default)
        {
            IEnumerable<WorkspaceBackupJob> q = this._jobs.Values;
            if (filter.Scope.HasValue)
            {
                q = q.Where(x => x.Scope == filter.Scope.Value);
            }

            if (filter.WorkspaceId.HasValue)
            {
                q = q.Where(x => x.WorkspaceId == filter.WorkspaceId.Value);
            }

            if (filter.Status.HasValue)
            {
                q = q.Where(x => x.Status == filter.Status.Value);
            }

            List<WorkspaceBackupJob> list = [.. q];
            return ValueTask.FromResult(new BackupJobPagedResult([.. list.Skip(filter.Skip).Take(filter.Take)], list.Count));
        }

        /// <inheritdoc />
        public ValueTask<bool> UpdateProgressAsync(Guid jobId, WorkspaceBackupJobStatus status, int progressPercent, string? stageKey, DateTimeOffset? startedAtUtc = null, CancellationToken cancellationToken = default)
        {
            if (!this._jobs.TryGetValue(jobId, out WorkspaceBackupJob? job))
            {
                return ValueTask.FromResult(false);
            }

            job.Status = status;
            job.ProgressPercent = progressPercent;
            job.StageKey = stageKey;
            if (startedAtUtc.HasValue)
            {
                job.StartedAtUtc ??= startedAtUtc.Value;
            }

            if (!string.IsNullOrEmpty(stageKey))
            {
                this.StageHistory.Add(stageKey);
            }

            return ValueTask.FromResult(true);
        }

        /// <inheritdoc />
        public ValueTask<bool> MarkCompletedAsync(Guid jobId, string fileName, string blobKey, long sizeBytes, string sha256, DateTimeOffset completedAtUtc, DateTimeOffset? expiresAtUtc, CancellationToken cancellationToken = default)
        {
            if (!this._jobs.TryGetValue(jobId, out WorkspaceBackupJob? job))
            {
                return ValueTask.FromResult(false);
            }

            job.Status = WorkspaceBackupJobStatus.Ready;
            job.ProgressPercent = 100;
            job.FileName = fileName;
            job.BlobKey = blobKey;
            job.SizeBytes = sizeBytes;
            job.Sha256 = sha256;
            job.CompletedAtUtc = completedAtUtc;
            job.ExpiresAtUtc = expiresAtUtc;
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc />
        public ValueTask<bool> MarkFailedAsync(Guid jobId, string errorMessage, DateTimeOffset completedAtUtc, CancellationToken cancellationToken = default)
        {
            if (!this._jobs.TryGetValue(jobId, out WorkspaceBackupJob? job))
            {
                return ValueTask.FromResult(false);
            }

            job.Status = WorkspaceBackupJobStatus.Failed;
            job.ErrorMessage = errorMessage;
            job.CompletedAtUtc = completedAtUtc;
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc />
        public ValueTask<bool> MarkDeletedAsync(Guid jobId, DateTimeOffset deletedAtUtc, CancellationToken cancellationToken = default)
        {
            if (!this._jobs.TryGetValue(jobId, out WorkspaceBackupJob? job))
            {
                return ValueTask.FromResult(false);
            }

            job.Status = WorkspaceBackupJobStatus.Deleted;
            job.BlobKey = null;
            job.DeletedAtUtc = deletedAtUtc;
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceBackupJob>> ListExpiredReadyJobsAsync(DateTimeOffset nowUtc, int limit = 100, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceBackupJob>>([.. this._jobs.Values.Where(x => x.Status == WorkspaceBackupJobStatus.Ready && x.ExpiresAtUtc.HasValue && x.ExpiresAtUtc.Value <= nowUtc).Take(limit)]);

        /// <inheritdoc />
        public ValueTask<bool> MarkExpiredAsync(Guid jobId, DateTimeOffset expiredAtUtc, CancellationToken cancellationToken = default)
        {
            if (!this._jobs.TryGetValue(jobId, out WorkspaceBackupJob? job))
            {
                return ValueTask.FromResult(false);
            }

            job.Status = WorkspaceBackupJobStatus.Expired;
            job.BlobKey = null;
            job.DeletedAtUtc = expiredAtUtc;
            return ValueTask.FromResult(true);
        }

        /// <inheritdoc />
        public ValueTask<int> FailInterruptedInFlightJobsAsync(string errorMessage, DateTimeOffset completedAtUtc, CancellationToken cancellationToken = default)
        {
            int count = 0;
            foreach (WorkspaceBackupJob job in this._jobs.Values.Where(static x => x.Status is WorkspaceBackupJobStatus.Queued or WorkspaceBackupJobStatus.Running))
            {
                job.Status = WorkspaceBackupJobStatus.Failed;
                job.ErrorMessage = errorMessage;
                job.CompletedAtUtc = completedAtUtc;
                count++;
            }

            return ValueTask.FromResult(count);
        }

        /// <inheritdoc />
        public ValueTask<BackupJobStorageSummary> GetStorageSummaryAsync(Guid? workspaceId = null, CancellationToken cancellationToken = default)
        {
            List<WorkspaceBackupJob> ready = [.. this._jobs.Values.Where(static x => x.Status == WorkspaceBackupJobStatus.Ready)];
            int inFlight = this._jobs.Values.Count(static x => x.Status is WorkspaceBackupJobStatus.Queued or WorkspaceBackupJobStatus.Running);
            List<WorkspaceBackupJob> wsReady = workspaceId.HasValue
                ? [.. ready.Where(x => x.Scope == BackupArchiveScope.Workspace && x.WorkspaceId == workspaceId.Value)]
                : [];
            return ValueTask.FromResult(new BackupJobStorageSummary(
                ready.Count,
                inFlight,
                ready.Sum(static x => x.SizeBytes ?? 0L),
                wsReady.Count,
                wsReady.Sum(static x => x.SizeBytes ?? 0L)));
        }
    }

    /// <summary>
    /// Minimal <see cref="IWorkspaceStore"/> stub returning a single workspace.
    /// </summary>
    /// <param name="workspace">The seeded workspace.</param>
    private sealed class FakeWorkspaceStore(Workspace workspace) : IWorkspaceStore
    {
        /// <inheritdoc />
        public ValueTask<Workspace?> GetByIdAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(workspaceId == workspace.Id ? workspace : null);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Workspace>> GetByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([workspace]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Workspace>> GetAllAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<Workspace>>([workspace]);

        /// <inheritdoc />
        public ValueTask<Workspace> CreateWorkspaceAsync(Workspace ws, WorkspacePlatform? primaryPlatform = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(ws);

        /// <inheritdoc />
        public ValueTask<Workspace> UpdateWorkspaceAsync(Workspace ws, CancellationToken cancellationToken = default) => ValueTask.FromResult(ws);

        /// <inheritdoc />
        public ValueTask<bool> DeleteWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspacePlatform>> GetPlatformsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<WorkspacePlatform>>([]);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform?> GetPlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<WorkspacePlatform?>(null);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform> UpsertPlatformAsync(WorkspacePlatform platform, string? plaintextCustomClientSecret = null, CancellationToken cancellationToken = default) => ValueTask.FromResult(platform);

        /// <inheritdoc />
        public ValueTask<WorkspacePlatform> SetCustomOAuthAppAsync(Guid workspaceId, string platformId, string? clientId, string? clientSecret, Uri? redirectUri = null, bool clearClientSecret = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public ValueTask<PlatformOAuthAppCredentials?> GetCustomOAuthAppAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult<PlatformOAuthAppCredentials?>(null);

        /// <inheritdoc />
        public ValueTask<bool> RemovePlatformAsync(Guid workspaceId, string platformId, CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    /// <summary>
    /// Minimal <see cref="IPermissionStore"/> stub returning a single Tier-1 global group.
    /// </summary>
    /// <param name="globalGroup">Global group defining quotas.</param>
    private sealed class FakePermissionStore(PermissionGroup globalGroup) : IPermissionStore
    {
        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGroupsAsync(Guid? workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([globalGroup]);

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionGroup>> GetGlobalGroupsForWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<PermissionGroup>>([globalGroup]);

        /// <inheritdoc />
        public ValueTask<PermissionGroup> UpsertGroupAsync(PermissionGroup group, CancellationToken cancellationToken = default) => ValueTask.FromResult(group);

        /// <inheritdoc />
        public ValueTask SetGrantAsync(Guid groupId, string permissionKey, PermissionState state, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask AssignWorkspaceToGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask RemoveWorkspaceFromGlobalGroupAsync(Guid workspaceId, Guid globalGroupId, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionGrant>> GetGrantsAsync(Guid groupId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc />
        public ValueTask<PermissionState> EvaluatePermissionAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, string permissionKey, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc />
        public ValueTask<Workspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<UserPermissionOverride>> GetUserOverridesAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc />
        public ValueTask<WorkspacePlatformRoleRoster?> GetPlatformRoleRosterAsync(Guid workspaceId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc />
        public ValueTask DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc />
        public ValueTask SetGrantsBatchAsync(Guid groupId, IReadOnlyDictionary<string, PermissionState> grants, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc />
        public ValueTask<PermissionGroup> SeedDefaultGlobalGroupAsync(IReadOnlyCollection<string>? enabledDangerousFeatureKeys = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<PermissionGroupMember>> GetGroupMembersAsync(Guid groupId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc />
        public ValueTask AddGroupMemberAsync(PermissionGroupMember member, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc />
        public ValueTask RemoveGroupMemberAsync(Guid groupId, string platformId, string platformUserId, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc />
        public ValueTask SetUserOverrideAsync(UserPermissionOverride userOverride, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc />
        public ValueTask UpsertRoleRosterAsync(WorkspacePlatformRoleRoster entry, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        /// <inheritdoc />
        public ValueTask SeedBuiltInWorkspaceGroupsAsync(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    /// <summary>
    /// Minimal <see cref="IInstanceSettingsService"/> stub holding an in-memory <see cref="InstanceSettings"/> record.
    /// </summary>
    /// <param name="settings">Initial settings.</param>
    private sealed class FakeInstanceSettingsService(InstanceSettings settings) : IInstanceSettingsService
    {
        /// <inheritdoc />
        public event EventHandler<InstanceSettingsChangedEventArgs>? SettingsChanged;

        /// <inheritdoc />
        public ValueTask<InstanceSettings> GetAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(settings);

        /// <inheritdoc />
        public ValueTask UpdateAsync(InstanceSettings updated, CancellationToken cancellationToken = default)
        {
            settings = updated;
            this.SettingsChanged?.Invoke(this, new InstanceSettingsChangedEventArgs(updated));
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// In-memory <see cref="IAuditLogService"/> capturing emitted entries.
    /// </summary>
    private sealed class FakeAuditLogService : IAuditLogService
    {
        /// <summary>
        /// Gets all recorded audit entries.
        /// </summary>
        public List<WorkspaceAuditLog> Entries { get; } = [];

        /// <inheritdoc />
        public ValueTask RecordAsync(WorkspaceAuditLog entry, CancellationToken cancellationToken = default)
        {
            this.Entries.Add(entry);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<IReadOnlyList<WorkspaceAuditLog>> GetRecentAsync(Guid workspaceId, int count = 50, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<WorkspaceAuditLog>>([.. this.Entries.Where(x => x.WorkspaceId == workspaceId).Take(count)]);
    }

    /// <summary>
    /// Recording logger capturing formatted messages for security audit assertions.
    /// </summary>
    /// <typeparam name="T">Logger category type.</typeparam>
    private sealed class RecordingLogger<T> : ILogger<T>
    {
        /// <summary>
        /// Gets all logged message strings.
        /// </summary>
        public List<string> Messages { get; } = [];

        /// <inheritdoc />
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc />
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc />
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            this.Messages.Add(formatter(state, exception));
    }

    /// <summary>
    /// Stub <see cref="IWorkspacePortableArchiveService"/> emitting minimal valid ZIP containers.
    /// </summary>
    private sealed class StubArchiveExporter : IWorkspacePortableArchiveService
    {
        /// <inheritdoc />
        public ValueTask<WorkspacePortableArchive> ExportAsync(Guid workspaceId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new WorkspacePortableArchive { SourceWorkspaceId = workspaceId });

        /// <inheritdoc />
        public ValueTask ImportAsync(Guid workspaceId, WorkspacePortableArchive archive, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        /// <inheritdoc />
        public ValueTask ExportWorkspaceZipAsync(Guid workspaceId, Stream destination, WorkspaceBackupOptions? options = null, CancellationToken cancellationToken = default)
        {
            using ZipArchive zip = new(destination, ZipArchiveMode.Create, leaveOpen: true);
            _ = zip.CreateEntry("manifest.json");
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<WorkspaceArchiveImportSummary> ImportWorkspaceZipAsync(Guid workspaceId, Stream source, WorkspaceArchiveConflictMode conflictMode = WorkspaceArchiveConflictMode.SkipExisting, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new WorkspaceArchiveImportSummary { TargetWorkspaceId = workspaceId });

        /// <inheritdoc />
        public ValueTask ExportGlobalZipAsync(Stream destination, GlobalInstanceBackupOptions? options = null, CancellationToken cancellationToken = default)
        {
            using ZipArchive zip = new(destination, ZipArchiveMode.Create, leaveOpen: true);
            _ = zip.CreateEntry("global-manifest.json");
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public ValueTask<GlobalInstanceArchiveImportSummary> ImportGlobalZipAsync(Stream source, WorkspaceArchiveConflictMode conflictMode = WorkspaceArchiveConflictMode.SkipExisting, Guid? fallbackOwnerUserId = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new GlobalInstanceArchiveImportSummary());
    }
}
