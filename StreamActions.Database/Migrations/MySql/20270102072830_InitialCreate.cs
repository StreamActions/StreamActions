using System;
using Doka.EntityFrameworkCore.MySql;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StreamActions.Database.Migrations.MySql
{
    /// <inheritdoc />
    public partial class InitialCreate : Microsoft.EntityFrameworkCore.Migrations.Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "cluster_nodes",
                columns: table => new
                {
                    instance_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    mode = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    runs_web_frontend = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    hosts_cluster_hub = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    hub_peer_url = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    software_version = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_draining = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    load_score = table.Column<double>(type: "double", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    started_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    last_heartbeat_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cluster_nodes", x => x.instance_id);
                });

            migrationBuilder.CreateTable(
                name: "cluster_partition_leases",
                columns: table => new
                {
                    role = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    bucket_id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    owner_instance_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    fencing_token = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_handing_off = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    pending_owner_instance_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    lease_acquired_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    lease_expires_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cluster_partition_leases", x => new { x.role, x.bucket_id });
                });

            migrationBuilder.CreateTable(
                name: "currency_exchange_rate_cache_entries",
                columns: table => new
                {
                    base_currency = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    rates_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    fetched_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    provider_name = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_currency_exchange_rate_cache_entries", x => x.base_currency);
                });

            migrationBuilder.CreateTable(
                name: "external_http_allowlist_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    label = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    scheme = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    authority = table.Column<string>(type: "varchar(320)", maxLength: 320, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    absolute_path = table.Column<string>(type: "varchar(2048)", maxLength: 2048, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    authorized_workspace_ids_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    allow_secrets = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_external_http_allowlist_entries", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "instance_settings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    anonymous_install_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    sentry_opt_in = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    sentry_custom_dsn = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    sentry_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    sentry_traces_sample_rate = table.Column<double>(type: "double", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    log_levels_json = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    backup_interval_hours = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_backup_files = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    instance_name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    totp_issuer_name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    instance_o_auth_app_policy = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_o_auth_app_policies_json = table.Column<string>(type: "varchar(4096)", maxLength: 4096, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    instance_bot_account_policy = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    encrypted_platform_o_auth_config_json = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    allow_open_registration = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    external_oidc_login_mode = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    mfa_passkey_availability = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    mfa_totp_availability = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    login_mfa_requirement = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    step_up_sudo_policy = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    require_verifier_token_expiry = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_verifier_token_lifetime_days = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    post_stream_grace_period_minutes = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    off_stream_script_idle_timeout_minutes = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    clear_script_execution_timeout_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    clear_script_max_concurrency_per_workspace = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_global_clear_script_ram_bytes = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_global_media_storage_bytes = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_global_clear_script_ram_percent = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    clear_script_memory_pressure_high_watermark_percent = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    default_theme = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    default_ui_culture = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    broadcast_message = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    broadcast_severity = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    broadcast_expires_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    dismissed_unsigned_plugin_fingerprint = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    dpapi_root_key_backup_fingerprint = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    plugin_update_auto_scan_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    plugin_update_scan_interval_minutes = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    app_update_auto_scan_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    app_update_scan_interval_minutes = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    public_webhook_base_url = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_sharding_workspace_threshold = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    twitch_event_sub_transport_mode = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_concurrent_global_backups = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_queued_global_backups = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_global_backup_storage_bytes = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    workspace_backup_job_timeout_minutes = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_database_backup_storage_bytes = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    audit_log_retention_days = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    account_lockout_threshold = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    account_lockout_base_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    account_lockout_max_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    account_lockout_failure_window_minutes = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_instance_settings", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "panel_users",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    display_name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_root = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_global_admin = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    mfa_reset_by_admin_notice_pending = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    preferred_theme = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    preferred_culture = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    dismissed_app_update_version = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    failed_auth_attempt_count = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    last_failed_auth_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    locked_out_until_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_panel_users", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "platform_conduit_states",
                columns: table => new
                {
                    platform_id = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    scope_key = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    conduit_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    desired_shard_count = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    active_shard_count = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    preferred_transport_kind = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    protected_webhook_secret = table.Column<string>(type: "varchar(1024)", maxLength: 1024, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    scale_down_candidate_since_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_platform_conduit_states", x => new { x.platform_id, x.scope_key });
                });

            migrationBuilder.CreateTable(
                name: "platform_shard_leases",
                columns: table => new
                {
                    platform_id = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    scope_key = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    shard_index = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    external_coordinator_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    owner_instance_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    fencing_token = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    transport_kind = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    shard_status = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_handing_off = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    pending_owner_instance_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    lease_acquired_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    lease_expires_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_platform_shard_leases", x => new { x.platform_id, x.scope_key, x.shard_index });
                });

            migrationBuilder.CreateTable(
                name: "plugin_repositories",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    repository_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    name = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    index_url = table.Column<string>(type: "varchar(2048)", maxLength: 2048, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_built_in = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    last_e_tag = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    last_fetched_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    last_error = table.Column<string>(type: "varchar(1024)", maxLength: 1024, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_plugin_repositories", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "plugin_trusted_keys",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    key_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    publisher_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    algorithm = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    public_key_pem = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_revoked = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    notes = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    added_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_plugin_trusted_keys", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "panel_user_mfa_credentials",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    panel_user_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    method = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    credential_data_encrypted = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    recovery_codes_hashes_json = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_panel_user_mfa_credentials", x => x.id);
                    table.ForeignKey(
                        name: "fk_panel_user_mfa_credentials_panel_users_panel_user_id",
                        column: x => x.panel_user_id,
                        principalTable: "panel_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "panel_user_sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    panel_user_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    provider_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    last_seen_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    remote_ip_address = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    user_agent = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    revoked_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_panel_user_sessions", x => x.id);
                    table.ForeignKey(
                        name: "fk_panel_user_sessions_panel_users_panel_user_id",
                        column: x => x.panel_user_id,
                        principalTable: "panel_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_login_identities",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    panel_user_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    provider_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    provider_user_id = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    provider_username = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_login_identities", x => x.id);
                    table.ForeignKey(
                        name: "fk_user_login_identities_panel_users_panel_user_id",
                        column: x => x.panel_user_id,
                        principalTable: "panel_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspaces",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    owner_user_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    slug = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    primary_platform_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    require_external_oidc_login = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    allow_custom_bot_account_override = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    allow_anonymous_public_pages = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    allow_viewer_login = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    mfa_passkey_availability = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    mfa_totp_availability = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    login_mfa_requirement = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    step_up_sudo_policy = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    require_verifier_token_expiry = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_verifier_token_lifetime_days = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    bot_culture = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    time_zone_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspaces", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspaces_panel_users_owner_user_id",
                        column: x => x.owner_user_id,
                        principalTable: "panel_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "blocklist_subscriptions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    source_url = table.Column<string>(type: "varchar(2048)", maxLength: 2048, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    refresh_interval_minutes = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    e_tag = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    last_fetched_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    last_status_code = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    last_error = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    entry_count = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    cached_entries_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_blocklist_subscriptions", x => x.id);
                    table.ForeignKey(
                        name: "fk_blocklist_subscriptions_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "external_oidc_providers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    slug = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    display_name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    authority_url = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    client_id = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    encrypted_client_secret = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    scopes_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    group_claim_type = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_external_oidc_providers", x => x.id);
                    table.ForeignKey(
                        name: "fk_external_oidc_providers_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "moderation_filter_rules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    category = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    rule_type = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    pattern = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    priority = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    required_game_pattern = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    required_title_pattern = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    exempt_game_pattern = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    exempt_title_pattern = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    apply_only_to_first_time_chatters = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    min_account_age_days = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    apply_to_suspicious_users_only = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    punishment_policy_override_json = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_moderation_filter_rules", x => x.id);
                    table.ForeignKey(
                        name: "fk_moderation_filter_rules_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "moderation_permits",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_user_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    username = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    filter_category = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    remaining_uses = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    expires_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    granted_by_user_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    granted_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_moderation_permits", x => x.id);
                    table.ForeignKey(
                        name: "fk_moderation_permits_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "permission_groups",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    mapped_platform_designation = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    mapped_oidc_group_claim = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_clear_script_total_ram_bytes = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_clear_script_burst_ram_bytes = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_action_blocks_per_flow = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_action_block_flow_runtime_seconds = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_media_file_size_bytes = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_workspace_media_storage_bytes = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_overlays_per_workspace = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_components_per_overlay = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_queued_announcements_per_workspace = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    workspace_backup_cooldown_minutes = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_ready_backups_per_workspace = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_workspace_backup_storage_bytes = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    workspace_backup_retention_hours = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_key_value_entries = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_key_value_bytes = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_permission_groups", x => x.id);
                    table.ForeignKey(
                        name: "fk_permission_groups_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "platform_credentials",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    token_role = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    encrypted_token_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    status = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    expires_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_platform_credentials", x => x.id);
                    table.ForeignKey(
                        name: "fk_platform_credentials_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "plugin_states",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    plugin_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    settings_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_plugin_states", x => x.id);
                    table.ForeignKey(
                        name: "fk_plugin_states_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "processed_platform_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    message_id = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    event_type = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    processed_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    expires_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_processed_platform_events", x => x.id);
                    table.ForeignKey(
                        name: "fk_processed_platform_events_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_moderation_records",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_user_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    username = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    filter_category = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    strike_count = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    last_offense_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    last_action_type = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    last_matched_rule_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_moderation_records", x => x.id);
                    table.ForeignKey(
                        name: "fk_user_moderation_records_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_permission_overrides",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_user_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    permission_key = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    state = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_permission_overrides", x => x.id);
                    table.ForeignKey(
                        name: "fk_user_permission_overrides_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_action_block_profiles",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    trigger = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    predicates = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    attached_task_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    parameter_mappings = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_action_block_profiles", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_action_block_profiles_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_action_block_tasks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    input_parameters = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    blocks = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_action_block_tasks", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_action_block_tasks_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_announcement_queue_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    channel_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_channel_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    target_overlay_ids_json = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    sort_order = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    status = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    chat_sync_mode = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    independent_chat_channel_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    event_category = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    source_plugin_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    actor_user_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    actor_display_name = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    viewer_message_text = table.Column<string>(type: "varchar(2048)", maxLength: 2048, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    summary_text = table.Column<string>(type: "varchar(2048)", maxLength: 2048, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    overlay_payload_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    coupled_chat_message_json = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    enqueued_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ready_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    expires_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    held_expires_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    offline_grace_expires_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    played_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    moderation_matched_rule_id = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    moderation_filter_category = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    moderation_reason = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    normalized_matched_text = table.Column<string>(type: "varchar(1024)", maxLength: 1024, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    redacted_message_override = table.Column<string>(type: "varchar(2048)", maxLength: 2048, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    moderated_by_panel_user_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    keep_across_streams = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_replay = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    metadata_json = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_announcement_queue_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_announcement_queue_items_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_announcement_queue_states",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    channel_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    active_pause_reasons = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    manual_paused_until_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_tts_muted = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    auto_hold_when_no_visible_renderer = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    mid_playback_hide_policy = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    inter_alert_delay_ms = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    chat_sync_mode = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_queue_depth = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    overflow_policy = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    item_ttl_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    stream_offline_policy = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    review_delay_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    review_delay_categories_json = table.Column<string>(type: "varchar(4000)", maxLength: 4000, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    default_review_delay_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    per_category_review_delay_json = table.Column<string>(type: "varchar(4000)", maxLength: 4000, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    moderation_hold_ttl_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_moderation_hold_depth = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_stream_online = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    post_stream_grace_expires_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    last_dispatched_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_announcement_queue_states", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_announcement_queue_states_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_audit_logs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    actor_user_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    actor_display_name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    source = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    action_type = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    entity_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    before_json_redacted = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    after_json_redacted = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    timestamp_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_audit_logs", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_audit_logs_panel_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalTable: "panel_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_workspace_audit_logs_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_backup_jobs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    scope = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    initiated_by_user_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    initiated_by_display_name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    status = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    progress_percent = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    stage_key = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    options_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    file_name = table.Column<string>(type: "varchar(260)", maxLength: 260, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    blob_key = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    size_bytes = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    sha256 = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    error_message = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    started_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    completed_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    expires_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    deleted_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_backup_jobs", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_backup_jobs_panel_users_initiated_by_user_id",
                        column: x => x.initiated_by_user_id,
                        principalTable: "panel_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_workspace_backup_jobs_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_betting_pools",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    title = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    slug = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    status = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    payout_mode = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    min_bet_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_bet_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    lock_duration_seconds = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    locks_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    winning_option_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    locked_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    resolved_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_betting_pools", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_betting_pools_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_command_groups",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    description = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    default_permission_key = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    default_global_cooldown_seconds = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    default_user_cooldown_seconds = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    default_cost_points = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    game_restriction = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    sort_order = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_command_groups", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_command_groups_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_countdown_timers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    timer_slug = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    initial_duration_seconds = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_total_duration_seconds = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    display_template = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    zero_mode = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    zero_custom_text = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    allow_increase_while_paused = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    default_external_app_increase_seconds = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    run_status = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    session_state = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    remaining_seconds_at_anchor = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    cumulative_net_increase_seconds = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    state_anchored_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    stream_session_started_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    offline_grace_started_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_countdown_timers", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_countdown_timers_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_counters",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    counter_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    scope_mode = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    game_category = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    current_value = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_counters", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_counters_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_engagement_settings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_active_queues = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_active_polls = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_active_raffles = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    next_quote_number = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_engagement_settings", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_engagement_settings_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_event_settings",
                columns: table => new
                {
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    gift_sub_announcement_mode = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    gift_sub_debounce_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    default_chat_sync_mode = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    stream_offline_policy = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    pre_air_review_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    pre_air_review_delay_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    pre_air_review_categories_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    moderation_hold_ttl_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    event_replay_deduplication_ttl_minutes = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    auto_shoutout_on_raid_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    auto_shoutout_min_raid_viewers = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    auto_shoutout_message_template = table.Column<string>(type: "varchar(1024)", maxLength: 1024, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    lurk_suppress_mentions = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    lurk_exclude_from_random_chatter = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    lurk_message_template = table.Column<string>(type: "varchar(1024)", maxLength: 1024, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    unlurk_message_template = table.Column<string>(type: "varchar(1024)", maxLength: 1024, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    trigger_clip_on_raid_shoutout = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_event_settings", x => x.workspace_id);
                    table.ForeignKey(
                        name: "fk_workspace_event_settings_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_external_triggers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    trigger_slug = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    action_type = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    config_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_external_triggers", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_external_triggers_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_key_value_entries",
                columns: table => new
                {
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    table_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    section = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    variable = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    value = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_key_value_entries", x => new { x.workspace_id, x.table_name, x.section, x.variable });
                    table.ForeignKey(
                        name: "fk_workspace_key_value_entries_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_keywords",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    pattern = table.Column<string>(type: "varchar(1024)", maxLength: 1024, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_regex = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_case_sensitive = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ignore_user_mentions = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    game_restriction = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    required_permission_key = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    global_cooldown_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    user_cooldown_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    stream_status_requirement = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    routine_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_keywords", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_keywords_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_loyalty_redemptions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    store_item_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    item_slug = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    item_title = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_user_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    redeemer_login = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    redeemer_display_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    cost_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    user_input = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    stream_session_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    status = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    cancellation_reason = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    moderated_by_panel_user_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    redeemed_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    resolved_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_loyalty_redemptions", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_loyalty_redemptions_panel_users_moderated_by_panel",
                        column: x => x.moderated_by_panel_user_id,
                        principalTable: "panel_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_workspace_loyalty_redemptions_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_loyalty_settings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_loyalty_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    currency_singular_name = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    currency_plural_name = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    online_tick_interval_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    offline_tick_interval_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    online_base_payout_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    offline_base_payout_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    tier1multiplier = table.Column<decimal>(type: "decimal(10,4)", precision: 10, scale: 4, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    tier2multiplier = table.Column<decimal>(type: "decimal(10,4)", precision: 10, scale: 4, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    tier3multiplier = table.Column<decimal>(type: "decimal(10,4)", precision: 10, scale: 4, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    sub_base_award_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    resub_base_award_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    gift_sub_giver_points_per_sub = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    award_gift_sub_recipient_bonus = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    gift_sub_recipient_bonus_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    inactivity_decay_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    inactivity_decay_days = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    inactivity_decay_mode = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    inactivity_decay_value = table.Column<decimal>(type: "decimal(10,4)", precision: 10, scale: 4, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    inactivity_decay_floor_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    inactivity_decay_interval_hours = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_xp_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    xp_per_chat_message = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    xp_chat_cooldown_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    xp_base_requirement = table.Column<double>(type: "double", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    xp_growth_factor = table.Column<double>(type: "double", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    announce_level_up_in_chat = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    rank_tiers_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    viewer_identity_link_cooldown_hours = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    allow_point_transfers = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    allow_portal_point_transfers = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    min_point_transfer_amount = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_point_transfer_amount = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    point_transfer_cooldown_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_loyalty_settings", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_loyalty_settings_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_loyalty_store_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    slug = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    title = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    description = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    item_type = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    cost_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    global_cooldown_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    user_cooldown_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_redemptions_per_stream = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    routine_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    action_task_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    sound_asset_key = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    alert_template_text = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    countdown_timer_slug = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    countdown_timer_increase_seconds = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    require_stream_live = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_loyalty_store_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_loyalty_store_items_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_media_assets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    vfs_path = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    display_name = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    mime_type = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    sha256 = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    width = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    height = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    duration_ms = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_media_assets", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_media_assets_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_minigame_settings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    roll_cooldown_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    roll_cost_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    roll_max_sides = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    roll_doubles_bonus_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    slot_cooldown_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    slot_cost_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    slot_jackpot_multiplier = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    slot_pair_multiplier = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    roulette_cooldown_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    roulette_chambers = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    roulette_survival_reward_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    eight_ball_cooldown_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    adventure_join_window_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    adventure_cooldown_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    adventure_min_bet_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    adventure_max_bet_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    adventure_win_chance_percent = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    adventure_payout_multiplier = table.Column<decimal>(type: "decimal(10,4)", precision: 10, scale: 4, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_minigame_settings", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_minigame_settings_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_moderation_settings",
                columns: table => new
                {
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    clear_strikes_on_manual_unban_or_untimeout = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    default_warning_delivery_mode = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    link_filter_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    link_filter_mode = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    allowed_domains_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    caps_filter_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    caps_min_length = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    caps_max_percentage = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    symbols_filter_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    symbols_min_length = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    symbols_max_percentage = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    screen_alert_payloads_for_caps_and_symbols = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    lockdown_active = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    lockdown_policy = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    lockdown_timeout_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    lockdown_activated_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    lockdown_expires_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    lockdown_reason = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    lockdown_activate_shield_mode = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    burst_shield_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    burst_shield_follow_threshold = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    burst_shield_follow_window_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    burst_shield_new_account_chat_threshold = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    burst_shield_new_account_chat_window_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    burst_shield_new_account_max_age_days = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    burst_shield_quiet_recovery_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    burst_shield_activate_shield_mode = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    burst_shield_activate_lockdown = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    burst_shield_auto_punish_accounts = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    burst_shield_auto_punish_action = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    burst_shield_auto_punish_timeout_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    category_policies_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_moderation_settings", x => x.workspace_id);
                    table.ForeignKey(
                        name: "fk_workspace_moderation_settings_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_obs_connections",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    host = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    port = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    use_tls = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    encrypted_password = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    auto_reconnect = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_obs_connections", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_obs_connections_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_overlay_cup_states",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    cup_slug = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    overlay_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    component_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_active_bodies = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_tokens_per_drop = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    overflow_behavior = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    container_preset = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    background_asset_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    foreground_asset_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    tokens_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_overlay_cup_states", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_overlay_cup_states_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_overlays",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    slug = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    width = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    height = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    scaling_mode = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    revision = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    definition_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    custom_css = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    external_font_urls_json = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    editor_reference_asset_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_overlays", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_overlays_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_platform_role_rosters",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_user_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    username = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    designations = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_platform_role_rosters", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_platform_role_rosters_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_platforms",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    role = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_channel_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    custom_client_id = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    encrypted_custom_client_secret = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    custom_redirect_uri = table.Column<string>(type: "varchar(2048)", maxLength: 2048, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    metadata = table.Column<string>(type: "json", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_platforms", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_platforms_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_polls",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    title = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    slug = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_primary = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    status = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    eligibility_rules_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    allow_vote_change = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    require_command_to_vote = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    custom_voting_command = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_choices = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    allow_option_text_voting = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    auto_close_duration_seconds = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    closes_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    paused_remaining_seconds = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    warning_before_close_seconds = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    close_warning_sent_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    announce_on_auto_close = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    results_visibility = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    display_type = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    show_vote_count = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    show_vote_percent = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    closed_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_polls", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_polls_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_quotes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    quote_number = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    text = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    author_display_name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    game_category = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_quotes", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_quotes_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_raffles",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    title = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    slug = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_primary = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    status = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    keyword = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    eligibility_rules_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    entry_cost_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_entries_per_viewer = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_total_tickets_per_viewer = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    refund_on_cancel_before_draw = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    weight_stacking_mode = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    weight_rules_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    remove_winner_on_redraw = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    repeat_winner_cooldown_hours = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    repeat_winner_cooldown_raffles = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    allow_repeat_winners_override = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    winner_claim_timeout_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    auto_close_duration_seconds = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    closes_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    paused_remaining_seconds = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    warning_before_close_seconds = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    close_warning_sent_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    announce_on_auto_close = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    closed_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_raffles", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_raffles_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_scripts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    path = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    code = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_permanently_loaded = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    registered_commands = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_scripts", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_scripts_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_secrets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    secret_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    encrypted_value = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    allowed_host_patterns_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    status = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    expires_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_secrets", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_secrets_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_song_backup_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    video_id = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    title = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    channel_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    channel_title = table.Column<string>(type: "varchar(160)", maxLength: 160, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    duration_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    sort_order = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    added_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_song_backup_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_song_backup_items_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_song_blocklist_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    entry_type = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    target_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    reason = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_song_blocklist_entries", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_song_blocklist_entries_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_song_queue_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    video_id = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    title = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    channel_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    channel_title = table.Column<string>(type: "varchar(160)", maxLength: 160, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    duration_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    requester_viewer_profile_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    requester_platform_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    requester_platform_user_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    requester_display_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    priority_tier = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    position = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    status = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_backup_playlist_item = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    points_paid = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    points_refunded = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    requested_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    started_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    completed_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_song_queue_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_song_queue_items_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_song_request_settings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_duration_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    min_view_count = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    min_like_to_view_ratio = table.Column<double>(type: "double", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    require_embeddable = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    block_live_streams = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    block_age_restricted = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_queue_size = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_requests_per_viewer = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    request_cost_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    refund_on_wrong_song = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    allow_priority_promotion_for_subscribers = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    allow_priority_promotion_for_vips = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    vote_skip_threshold = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    backup_playlist_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    backup_playlist_shuffle = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_song_request_settings", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_song_request_settings_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_timers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    pool_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    selection_mode = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    interval_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    min_chat_lines_threshold = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    stream_status_requirement = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    game_restriction = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    routine_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    command_trigger = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_command_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: true),
                    mark_sent_on_command_trigger = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    command_default_allowed_designations = table.Column<int>(type: "int", nullable: false, defaultValue: 64),
                    command_global_cooldown_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    command_user_cooldown_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    show_command_in_public_portal = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_timers", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_timers_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_verifier_tokens",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    scope_level = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_by_user_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    token_hash_sha256 = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    scopes_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    overlay_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    expires_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    last_used_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_verifier_tokens", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_verifier_tokens_panel_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "panel_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_workspace_verifier_tokens_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_viewer_profiles",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    last_known_login = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    last_known_display_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    watch_time_seconds = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    chat_xp = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    has_ever_followed = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    first_followed_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    last_activity_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    last_identity_unlinked_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_viewer_profiles", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_viewer_profiles_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_viewer_queues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    title = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    slug = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_primary = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    status = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    eligibility_rules_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    max_size = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    entry_cost_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    refund_on_leave = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    refund_on_cancel = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    bound_game_category = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    normalized_bound_game_category = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    bound_platform_category_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    auto_activate_on_category_match = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    promote_to_primary_on_auto_activate = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    auto_close_duration_seconds = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    closes_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    paused_remaining_seconds = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    warning_before_close_seconds = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    close_warning_sent_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    announce_on_auto_close = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    created_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    closed_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_viewer_queues", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_viewer_queues_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "permission_grants",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    group_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    permission_key = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    state = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_permission_grants", x => x.id);
                    table.ForeignKey(
                        name: "fk_permission_grants_permission_groups_group_id",
                        column: x => x.group_id,
                        principalTable: "permission_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "permission_group_members",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    group_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_user_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    last_known_username = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    added_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_permission_group_members", x => x.id);
                    table.ForeignKey(
                        name: "fk_permission_group_members_permission_groups_group_id",
                        column: x => x.group_id,
                        principalTable: "permission_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_global_group_assignments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    global_group_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    assigned_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_global_group_assignments", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_global_group_assignments_permission_groups_global_",
                        column: x => x.global_group_id,
                        principalTable: "permission_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_workspace_global_group_assignments_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_betting_options",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    pool_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    option_number = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    label = table.Column<string>(type: "varchar(160)", maxLength: 160, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    normalized_label = table.Column<string>(type: "varchar(160)", maxLength: 160, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    fixed_odds_multiplier = table.Column<decimal>(type: "decimal(10,4)", precision: 10, scale: 4, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_betting_options", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_betting_options_workspace_betting_pools_pool_id",
                        column: x => x.pool_id,
                        principalTable: "workspace_betting_pools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "custom_commands",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    command_group_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    trigger = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    aliases_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    global_cooldown_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    user_cooldown_seconds = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    cost_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    reward_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    bound_counter_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    bound_counter_scope_mode = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    counter_usage_behavior = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    delivery_mode = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    stream_status_requirement = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_hidden_from_public_portal = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    expose_as_discord_slash_command = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    routine_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    metadata = table.Column<string>(type: "json", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_custom_commands", x => x.id);
                    table.ForeignKey(
                        name: "fk_custom_commands_workspace_command_groups_command_group_id",
                        column: x => x.command_group_id,
                        principalTable: "workspace_command_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_custom_commands_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_countdown_timer_history_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    timer_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    timestamp_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    origin = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    external_app_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    viewer_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    event_type = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    event_description = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    raw_amount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    raw_currency = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    applied_delta_seconds = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    was_buffered = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    was_clamped = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_countdown_timer_history_entries", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_countdown_timer_history_entries_workspace_countdow",
                        column: x => x.timer_id,
                        principalTable: "workspace_countdown_timers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_countdown_timer_platform_triggers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    timer_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_enabled = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    config_json = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_countdown_timer_platform_triggers", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_countdown_timer_platform_triggers_workspace_countd",
                        column: x => x.timer_id,
                        principalTable: "workspace_countdown_timers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_poll_options",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    poll_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    option_number = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    label = table.Column<string>(type: "varchar(160)", maxLength: 160, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    normalized_label = table.Column<string>(type: "varchar(160)", maxLength: 160, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_poll_options", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_poll_options_workspace_polls_poll_id",
                        column: x => x.poll_id,
                        principalTable: "workspace_polls",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_raffle_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    raffle_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    viewer_profile_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_user_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    display_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    purchased_entries = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    bonus_entries = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    effective_tickets = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    points_paid = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    points_refunded = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_removed_from_pool = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    entered_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_raffle_entries", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_raffle_entries_workspace_raffles_raffle_id",
                        column: x => x.raffle_id,
                        principalTable: "workspace_raffles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_raffle_winners",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    raffle_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    viewer_profile_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_user_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    display_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    draw_sequence = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_reroll = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    claim_deadline_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    claimed_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    claimed_platform_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    claimed_message = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    drawn_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_raffle_winners", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_raffle_winners_workspace_raffles_raffle_id",
                        column: x => x.raffle_id,
                        principalTable: "workspace_raffles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_viewer_identities",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    viewer_profile_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_user_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    normalized_login = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    display_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_primary = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    linked_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    last_unlinked_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_viewer_identities", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_viewer_identities_workspace_viewer_profiles_viewer",
                        column: x => x.viewer_profile_id,
                        principalTable: "workspace_viewer_profiles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_workspace_viewer_identities_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "workspace_viewer_queue_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    queue_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    viewer_profile_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: true)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_user_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    display_name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    note = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    status = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    position = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    points_paid = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    points_refunded = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    joined_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    picked_at_utc = table.Column<string>(type: "varchar(48)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_viewer_queue_entries", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_viewer_queue_entries_workspace_viewer_queues_queue",
                        column: x => x.queue_id,
                        principalTable: "workspace_viewer_queues",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_betting_wagers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    pool_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    option_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    viewer_profile_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_user_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    display_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    amount_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    payout_points = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    is_refunded = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    placed_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_betting_wagers", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_betting_wagers_workspace_betting_options_option_id",
                        column: x => x.option_id,
                        principalTable: "workspace_betting_options",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_workspace_betting_wagers_workspace_betting_pools_pool_id",
                        column: x => x.pool_id,
                        principalTable: "workspace_betting_pools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_poll_votes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.ClientGuid),
                    workspace_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    poll_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    option_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    viewer_profile_id = table.Column<Guid>(type: "binary(16)", fixedLength: true, maxLength: 16, nullable: false)
                        .Annotation("Doka:MySql:GuidFormat", MySqlGuidFormat.Binary16)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    platform_user_id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    display_name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    voted_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    updated_at_utc = table.Column<string>(type: "varchar(48)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_poll_votes", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_poll_votes_workspace_poll_options_option_id",
                        column: x => x.option_id,
                        principalTable: "workspace_poll_options",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_workspace_poll_votes_workspace_polls_poll_id",
                        column: x => x.poll_id,
                        principalTable: "workspace_polls",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_blocklist_subscriptions_workspace_id_is_enabled",
                table: "blocklist_subscriptions",
                columns: new[] { "workspace_id", "is_enabled" });

            migrationBuilder.CreateIndex(
                name: "ix_cluster_nodes_mode_is_draining",
                table: "cluster_nodes",
                columns: new[] { "mode", "is_draining" });

            migrationBuilder.CreateIndex(
                name: "ix_cluster_partition_leases_owner_instance_id",
                table: "cluster_partition_leases",
                column: "owner_instance_id");

            migrationBuilder.CreateIndex(
                name: "ix_custom_commands_command_group_id",
                table: "custom_commands",
                column: "command_group_id");

            migrationBuilder.CreateIndex(
                name: "ix_custom_commands_workspace_id_command_group_id",
                table: "custom_commands",
                columns: new[] { "workspace_id", "command_group_id" });

            migrationBuilder.CreateIndex(
                name: "ix_custom_commands_workspace_id_trigger",
                table: "custom_commands",
                columns: new[] { "workspace_id", "trigger" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_external_http_allowlist_entries_scheme_authority",
                table: "external_http_allowlist_entries",
                columns: new[] { "scheme", "authority" });

            migrationBuilder.CreateIndex(
                name: "ix_external_oidc_providers_workspace_id_slug",
                table: "external_oidc_providers",
                columns: new[] { "workspace_id", "slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_moderation_filter_rules_workspace_id_priority",
                table: "moderation_filter_rules",
                columns: new[] { "workspace_id", "priority" });

            migrationBuilder.CreateIndex(
                name: "ix_moderation_permits_expires_at_utc",
                table: "moderation_permits",
                column: "expires_at_utc");

            migrationBuilder.CreateIndex(
                name: "ix_moderation_permits_workspace_id_platform_id_platform_user_id",
                table: "moderation_permits",
                columns: new[] { "workspace_id", "platform_id", "platform_user_id", "filter_category" });

            migrationBuilder.CreateIndex(
                name: "ix_panel_user_mfa_credentials_panel_user_id",
                table: "panel_user_mfa_credentials",
                column: "panel_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_panel_user_sessions_panel_user_id_revoked_at_utc",
                table: "panel_user_sessions",
                columns: new[] { "panel_user_id", "revoked_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_permission_grants_group_id_permission_key",
                table: "permission_grants",
                columns: new[] { "group_id", "permission_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_permission_group_members_group_id_platform_id_platform_user_",
                table: "permission_group_members",
                columns: new[] { "group_id", "platform_id", "platform_user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_permission_groups_workspace_id_name",
                table: "permission_groups",
                columns: new[] { "workspace_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_platform_credentials_workspace_id_platform_id_token_role",
                table: "platform_credentials",
                columns: new[] { "workspace_id", "platform_id", "token_role" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_platform_shard_leases_owner_instance_id",
                table: "platform_shard_leases",
                column: "owner_instance_id");

            migrationBuilder.CreateIndex(
                name: "ix_plugin_repositories_repository_id",
                table: "plugin_repositories",
                column: "repository_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_plugin_states_workspace_id_plugin_id",
                table: "plugin_states",
                columns: new[] { "workspace_id", "plugin_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_plugin_trusted_keys_key_id",
                table: "plugin_trusted_keys",
                column: "key_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_processed_platform_events_expires_at_utc",
                table: "processed_platform_events",
                column: "expires_at_utc");

            migrationBuilder.CreateIndex(
                name: "ix_processed_platform_events_workspace_id_platform_id_message_id",
                table: "processed_platform_events",
                columns: new[] { "workspace_id", "platform_id", "message_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_user_login_identities_panel_user_id",
                table: "user_login_identities",
                column: "panel_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_user_login_identities_provider_id_provider_user_id",
                table: "user_login_identities",
                columns: new[] { "provider_id", "provider_user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_user_moderation_records_workspace_id_platform_id_platform_us",
                table: "user_moderation_records",
                columns: new[] { "workspace_id", "platform_id", "platform_user_id", "filter_category" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_user_permission_overrides_workspace_id_platform_id_platform_",
                table: "user_permission_overrides",
                columns: new[] { "workspace_id", "platform_id", "platform_user_id", "permission_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_action_block_profiles_workspace_id_attached_task_id",
                table: "workspace_action_block_profiles",
                columns: new[] { "workspace_id", "attached_task_id" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_action_block_profiles_workspace_id_name",
                table: "workspace_action_block_profiles",
                columns: new[] { "workspace_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_action_block_tasks_workspace_id_name",
                table: "workspace_action_block_tasks",
                columns: new[] { "workspace_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_announcement_queue_items_workspace_id_channel_name",
                table: "workspace_announcement_queue_items",
                columns: new[] { "workspace_id", "channel_name", "status", "sort_order" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_announcement_queue_states_workspace_id_channel_name",
                table: "workspace_announcement_queue_states",
                columns: new[] { "workspace_id", "channel_name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_audit_logs_actor_user_id",
                table: "workspace_audit_logs",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_workspace_audit_logs_workspace_id_timestamp_utc",
                table: "workspace_audit_logs",
                columns: new[] { "workspace_id", "timestamp_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_backup_jobs_initiated_by_user_id",
                table: "workspace_backup_jobs",
                column: "initiated_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_workspace_backup_jobs_scope_workspace_id_created_at_utc",
                table: "workspace_backup_jobs",
                columns: new[] { "scope", "workspace_id", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_backup_jobs_scope_workspace_id_status",
                table: "workspace_backup_jobs",
                columns: new[] { "scope", "workspace_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_backup_jobs_status_expires_at_utc",
                table: "workspace_backup_jobs",
                columns: new[] { "status", "expires_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_backup_jobs_workspace_id",
                table: "workspace_backup_jobs",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_workspace_betting_options_pool_id_normalized_label",
                table: "workspace_betting_options",
                columns: new[] { "pool_id", "normalized_label" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_betting_options_pool_id_option_number",
                table: "workspace_betting_options",
                columns: new[] { "pool_id", "option_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_betting_pools_workspace_id_slug",
                table: "workspace_betting_pools",
                columns: new[] { "workspace_id", "slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_betting_pools_workspace_id_status",
                table: "workspace_betting_pools",
                columns: new[] { "workspace_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_betting_wagers_option_id",
                table: "workspace_betting_wagers",
                column: "option_id");

            migrationBuilder.CreateIndex(
                name: "ix_workspace_betting_wagers_pool_id_viewer_profile_id",
                table: "workspace_betting_wagers",
                columns: new[] { "pool_id", "viewer_profile_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_betting_wagers_workspace_id_platform_id_platform_u",
                table: "workspace_betting_wagers",
                columns: new[] { "workspace_id", "platform_id", "platform_user_id" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_betting_wagers_workspace_id_viewer_profile_id",
                table: "workspace_betting_wagers",
                columns: new[] { "workspace_id", "viewer_profile_id" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_command_groups_workspace_id_name",
                table: "workspace_command_groups",
                columns: new[] { "workspace_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_countdown_timer_history_entries_timer_id_timestamp",
                table: "workspace_countdown_timer_history_entries",
                columns: new[] { "timer_id", "timestamp_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_countdown_timer_history_entries_workspace_id_timer",
                table: "workspace_countdown_timer_history_entries",
                columns: new[] { "workspace_id", "timer_id", "timestamp_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_countdown_timer_platform_triggers_timer_id_platfor",
                table: "workspace_countdown_timer_platform_triggers",
                columns: new[] { "timer_id", "platform_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_countdown_timer_platform_triggers_workspace_id_tim",
                table: "workspace_countdown_timer_platform_triggers",
                columns: new[] { "workspace_id", "timer_id" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_countdown_timers_run_status_session_state",
                table: "workspace_countdown_timers",
                columns: new[] { "run_status", "session_state" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_countdown_timers_workspace_id_run_status",
                table: "workspace_countdown_timers",
                columns: new[] { "workspace_id", "run_status" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_countdown_timers_workspace_id_timer_slug",
                table: "workspace_countdown_timers",
                columns: new[] { "workspace_id", "timer_slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_counters_workspace_id_counter_name_scope_mode_game",
                table: "workspace_counters",
                columns: new[] { "workspace_id", "counter_name", "scope_mode", "game_category" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_engagement_settings_workspace_id",
                table: "workspace_engagement_settings",
                column: "workspace_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_external_triggers_workspace_id_trigger_slug",
                table: "workspace_external_triggers",
                columns: new[] { "workspace_id", "trigger_slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_global_group_assignments_global_group_id",
                table: "workspace_global_group_assignments",
                column: "global_group_id");

            migrationBuilder.CreateIndex(
                name: "ix_workspace_global_group_assignments_workspace_id_global_group",
                table: "workspace_global_group_assignments",
                columns: new[] { "workspace_id", "global_group_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_keywords_workspace_id_name",
                table: "workspace_keywords",
                columns: new[] { "workspace_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_loyalty_redemptions_moderated_by_panel_user_id",
                table: "workspace_loyalty_redemptions",
                column: "moderated_by_panel_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_workspace_loyalty_redemptions_workspace_id_platform_id_platf",
                table: "workspace_loyalty_redemptions",
                columns: new[] { "workspace_id", "platform_id", "platform_user_id" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_loyalty_redemptions_workspace_id_redeemed_at_utc",
                table: "workspace_loyalty_redemptions",
                columns: new[] { "workspace_id", "redeemed_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_loyalty_redemptions_workspace_id_store_item_id_str",
                table: "workspace_loyalty_redemptions",
                columns: new[] { "workspace_id", "store_item_id", "stream_session_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_loyalty_settings_workspace_id",
                table: "workspace_loyalty_settings",
                column: "workspace_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_loyalty_store_items_workspace_id_slug",
                table: "workspace_loyalty_store_items",
                columns: new[] { "workspace_id", "slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_media_assets_workspace_id_sha256",
                table: "workspace_media_assets",
                columns: new[] { "workspace_id", "sha256" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_media_assets_workspace_id_vfs_path",
                table: "workspace_media_assets",
                columns: new[] { "workspace_id", "vfs_path" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_minigame_settings_workspace_id",
                table: "workspace_minigame_settings",
                column: "workspace_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_obs_connections_workspace_id",
                table: "workspace_obs_connections",
                column: "workspace_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_overlay_cup_states_workspace_id_cup_slug",
                table: "workspace_overlay_cup_states",
                columns: new[] { "workspace_id", "cup_slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_overlays_workspace_id_slug",
                table: "workspace_overlays",
                columns: new[] { "workspace_id", "slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_platform_role_rosters_workspace_id_platform_id_pla",
                table: "workspace_platform_role_rosters",
                columns: new[] { "workspace_id", "platform_id", "platform_user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_platforms_workspace_id_platform_id",
                table: "workspace_platforms",
                columns: new[] { "workspace_id", "platform_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_poll_options_poll_id_option_number",
                table: "workspace_poll_options",
                columns: new[] { "poll_id", "option_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_poll_options_workspace_id_poll_id",
                table: "workspace_poll_options",
                columns: new[] { "workspace_id", "poll_id" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_poll_votes_option_id",
                table: "workspace_poll_votes",
                column: "option_id");

            migrationBuilder.CreateIndex(
                name: "ix_workspace_poll_votes_poll_id_viewer_profile_id_option_id",
                table: "workspace_poll_votes",
                columns: new[] { "poll_id", "viewer_profile_id", "option_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_poll_votes_workspace_id_platform_id_platform_user_",
                table: "workspace_poll_votes",
                columns: new[] { "workspace_id", "platform_id", "platform_user_id" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_poll_votes_workspace_id_viewer_profile_id",
                table: "workspace_poll_votes",
                columns: new[] { "workspace_id", "viewer_profile_id" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_polls_workspace_id_custom_voting_command",
                table: "workspace_polls",
                columns: new[] { "workspace_id", "custom_voting_command" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_polls_workspace_id_slug",
                table: "workspace_polls",
                columns: new[] { "workspace_id", "slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_polls_workspace_id_status",
                table: "workspace_polls",
                columns: new[] { "workspace_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_quotes_workspace_id_quote_number",
                table: "workspace_quotes",
                columns: new[] { "workspace_id", "quote_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_raffle_entries_raffle_id_viewer_profile_id",
                table: "workspace_raffle_entries",
                columns: new[] { "raffle_id", "viewer_profile_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_raffle_entries_workspace_id_platform_id_platform_u",
                table: "workspace_raffle_entries",
                columns: new[] { "workspace_id", "platform_id", "platform_user_id" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_raffle_entries_workspace_id_viewer_profile_id",
                table: "workspace_raffle_entries",
                columns: new[] { "workspace_id", "viewer_profile_id" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_raffle_winners_raffle_id",
                table: "workspace_raffle_winners",
                column: "raffle_id");

            migrationBuilder.CreateIndex(
                name: "ix_workspace_raffle_winners_workspace_id_viewer_profile_id_draw",
                table: "workspace_raffle_winners",
                columns: new[] { "workspace_id", "viewer_profile_id", "drawn_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_raffles_workspace_id_slug",
                table: "workspace_raffles",
                columns: new[] { "workspace_id", "slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_raffles_workspace_id_status",
                table: "workspace_raffles",
                columns: new[] { "workspace_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_scripts_workspace_id_path",
                table: "workspace_scripts",
                columns: new[] { "workspace_id", "path" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_secrets_workspace_id_secret_name",
                table: "workspace_secrets",
                columns: new[] { "workspace_id", "secret_name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_song_backup_items_workspace_id_sort_order",
                table: "workspace_song_backup_items",
                columns: new[] { "workspace_id", "sort_order" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_song_backup_items_workspace_id_video_id",
                table: "workspace_song_backup_items",
                columns: new[] { "workspace_id", "video_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_song_blocklist_entries_workspace_id_entry_type_tar",
                table: "workspace_song_blocklist_entries",
                columns: new[] { "workspace_id", "entry_type", "target_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_song_queue_items_workspace_id_requester_platform_i",
                table: "workspace_song_queue_items",
                columns: new[] { "workspace_id", "requester_platform_id", "requester_platform_user_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_song_queue_items_workspace_id_requester_viewer_pro",
                table: "workspace_song_queue_items",
                columns: new[] { "workspace_id", "requester_viewer_profile_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_song_queue_items_workspace_id_status_priority_tier",
                table: "workspace_song_queue_items",
                columns: new[] { "workspace_id", "status", "priority_tier", "position" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_song_request_settings_workspace_id",
                table: "workspace_song_request_settings",
                column: "workspace_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_timers_workspace_id_command_trigger",
                table: "workspace_timers",
                columns: new[] { "workspace_id", "command_trigger" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_timers_workspace_id_pool_name",
                table: "workspace_timers",
                columns: new[] { "workspace_id", "pool_name" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_verifier_tokens_created_by_user_id",
                table: "workspace_verifier_tokens",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_workspace_verifier_tokens_scope_level_workspace_id",
                table: "workspace_verifier_tokens",
                columns: new[] { "scope_level", "workspace_id" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_verifier_tokens_token_hash_sha256",
                table: "workspace_verifier_tokens",
                column: "token_hash_sha256",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_verifier_tokens_workspace_id",
                table: "workspace_verifier_tokens",
                column: "workspace_id");

            migrationBuilder.CreateIndex(
                name: "ix_workspace_verifier_tokens_workspace_id_overlay_id",
                table: "workspace_verifier_tokens",
                columns: new[] { "workspace_id", "overlay_id" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_viewer_identities_viewer_profile_id",
                table: "workspace_viewer_identities",
                column: "viewer_profile_id");

            migrationBuilder.CreateIndex(
                name: "ix_workspace_viewer_identities_workspace_id_platform_id_normali",
                table: "workspace_viewer_identities",
                columns: new[] { "workspace_id", "platform_id", "normalized_login" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_viewer_identities_workspace_id_platform_id_platfor",
                table: "workspace_viewer_identities",
                columns: new[] { "workspace_id", "platform_id", "platform_user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_viewer_profiles_workspace_id_last_activity_at_utc",
                table: "workspace_viewer_profiles",
                columns: new[] { "workspace_id", "last_activity_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_viewer_queue_entries_queue_id_status_position",
                table: "workspace_viewer_queue_entries",
                columns: new[] { "queue_id", "status", "position" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_viewer_queue_entries_workspace_id_platform_id_plat",
                table: "workspace_viewer_queue_entries",
                columns: new[] { "workspace_id", "platform_id", "platform_user_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_viewer_queue_entries_workspace_id_viewer_profile_i",
                table: "workspace_viewer_queue_entries",
                columns: new[] { "workspace_id", "viewer_profile_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_viewer_queues_workspace_id_slug",
                table: "workspace_viewer_queues",
                columns: new[] { "workspace_id", "slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_viewer_queues_workspace_id_status",
                table: "workspace_viewer_queues",
                columns: new[] { "workspace_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_workspaces_owner_user_id",
                table: "workspaces",
                column: "owner_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_workspaces_slug",
                table: "workspaces",
                column: "slug",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "blocklist_subscriptions");

            migrationBuilder.DropTable(
                name: "cluster_nodes");

            migrationBuilder.DropTable(
                name: "cluster_partition_leases");

            migrationBuilder.DropTable(
                name: "currency_exchange_rate_cache_entries");

            migrationBuilder.DropTable(
                name: "custom_commands");

            migrationBuilder.DropTable(
                name: "external_http_allowlist_entries");

            migrationBuilder.DropTable(
                name: "external_oidc_providers");

            migrationBuilder.DropTable(
                name: "instance_settings");

            migrationBuilder.DropTable(
                name: "moderation_filter_rules");

            migrationBuilder.DropTable(
                name: "moderation_permits");

            migrationBuilder.DropTable(
                name: "panel_user_mfa_credentials");

            migrationBuilder.DropTable(
                name: "panel_user_sessions");

            migrationBuilder.DropTable(
                name: "permission_grants");

            migrationBuilder.DropTable(
                name: "permission_group_members");

            migrationBuilder.DropTable(
                name: "platform_conduit_states");

            migrationBuilder.DropTable(
                name: "platform_credentials");

            migrationBuilder.DropTable(
                name: "platform_shard_leases");

            migrationBuilder.DropTable(
                name: "plugin_repositories");

            migrationBuilder.DropTable(
                name: "plugin_states");

            migrationBuilder.DropTable(
                name: "plugin_trusted_keys");

            migrationBuilder.DropTable(
                name: "processed_platform_events");

            migrationBuilder.DropTable(
                name: "user_login_identities");

            migrationBuilder.DropTable(
                name: "user_moderation_records");

            migrationBuilder.DropTable(
                name: "user_permission_overrides");

            migrationBuilder.DropTable(
                name: "workspace_action_block_profiles");

            migrationBuilder.DropTable(
                name: "workspace_action_block_tasks");

            migrationBuilder.DropTable(
                name: "workspace_announcement_queue_items");

            migrationBuilder.DropTable(
                name: "workspace_announcement_queue_states");

            migrationBuilder.DropTable(
                name: "workspace_audit_logs");

            migrationBuilder.DropTable(
                name: "workspace_backup_jobs");

            migrationBuilder.DropTable(
                name: "workspace_betting_wagers");

            migrationBuilder.DropTable(
                name: "workspace_countdown_timer_history_entries");

            migrationBuilder.DropTable(
                name: "workspace_countdown_timer_platform_triggers");

            migrationBuilder.DropTable(
                name: "workspace_counters");

            migrationBuilder.DropTable(
                name: "workspace_engagement_settings");

            migrationBuilder.DropTable(
                name: "workspace_event_settings");

            migrationBuilder.DropTable(
                name: "workspace_external_triggers");

            migrationBuilder.DropTable(
                name: "workspace_global_group_assignments");

            migrationBuilder.DropTable(
                name: "workspace_key_value_entries");

            migrationBuilder.DropTable(
                name: "workspace_keywords");

            migrationBuilder.DropTable(
                name: "workspace_loyalty_redemptions");

            migrationBuilder.DropTable(
                name: "workspace_loyalty_settings");

            migrationBuilder.DropTable(
                name: "workspace_loyalty_store_items");

            migrationBuilder.DropTable(
                name: "workspace_media_assets");

            migrationBuilder.DropTable(
                name: "workspace_minigame_settings");

            migrationBuilder.DropTable(
                name: "workspace_moderation_settings");

            migrationBuilder.DropTable(
                name: "workspace_obs_connections");

            migrationBuilder.DropTable(
                name: "workspace_overlay_cup_states");

            migrationBuilder.DropTable(
                name: "workspace_overlays");

            migrationBuilder.DropTable(
                name: "workspace_platform_role_rosters");

            migrationBuilder.DropTable(
                name: "workspace_platforms");

            migrationBuilder.DropTable(
                name: "workspace_poll_votes");

            migrationBuilder.DropTable(
                name: "workspace_quotes");

            migrationBuilder.DropTable(
                name: "workspace_raffle_entries");

            migrationBuilder.DropTable(
                name: "workspace_raffle_winners");

            migrationBuilder.DropTable(
                name: "workspace_scripts");

            migrationBuilder.DropTable(
                name: "workspace_secrets");

            migrationBuilder.DropTable(
                name: "workspace_song_backup_items");

            migrationBuilder.DropTable(
                name: "workspace_song_blocklist_entries");

            migrationBuilder.DropTable(
                name: "workspace_song_queue_items");

            migrationBuilder.DropTable(
                name: "workspace_song_request_settings");

            migrationBuilder.DropTable(
                name: "workspace_timers");

            migrationBuilder.DropTable(
                name: "workspace_verifier_tokens");

            migrationBuilder.DropTable(
                name: "workspace_viewer_identities");

            migrationBuilder.DropTable(
                name: "workspace_viewer_queue_entries");

            migrationBuilder.DropTable(
                name: "workspace_command_groups");

            migrationBuilder.DropTable(
                name: "workspace_betting_options");

            migrationBuilder.DropTable(
                name: "workspace_countdown_timers");

            migrationBuilder.DropTable(
                name: "permission_groups");

            migrationBuilder.DropTable(
                name: "workspace_poll_options");

            migrationBuilder.DropTable(
                name: "workspace_raffles");

            migrationBuilder.DropTable(
                name: "workspace_viewer_profiles");

            migrationBuilder.DropTable(
                name: "workspace_viewer_queues");

            migrationBuilder.DropTable(
                name: "workspace_betting_pools");

            migrationBuilder.DropTable(
                name: "workspace_polls");

            migrationBuilder.DropTable(
                name: "workspaces");

            migrationBuilder.DropTable(
                name: "panel_users");
        }
    }
}
