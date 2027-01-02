using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StreamActions.Database.Migrations.Postgres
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
                    instance_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    mode = table.Column<int>(type: "integer", nullable: false),
                    runs_web_frontend = table.Column<bool>(type: "boolean", nullable: false),
                    hosts_cluster_hub = table.Column<bool>(type: "boolean", nullable: false),
                    hub_peer_url = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    software_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    is_draining = table.Column<bool>(type: "boolean", nullable: false),
                    load_score = table.Column<double>(type: "double precision", nullable: false),
                    started_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_heartbeat_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cluster_nodes", x => x.instance_id);
                });

            migrationBuilder.CreateTable(
                name: "cluster_partition_leases",
                columns: table => new
                {
                    role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    bucket_id = table.Column<int>(type: "integer", nullable: false),
                    owner_instance_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    fencing_token = table.Column<long>(type: "bigint", nullable: false),
                    is_handing_off = table.Column<bool>(type: "boolean", nullable: false),
                    pending_owner_instance_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    lease_acquired_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    lease_expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cluster_partition_leases", x => new { x.role, x.bucket_id });
                });

            migrationBuilder.CreateTable(
                name: "currency_exchange_rate_cache_entries",
                columns: table => new
                {
                    base_currency = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    rates_json = table.Column<string>(type: "text", nullable: false),
                    fetched_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    provider_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_currency_exchange_rate_cache_entries", x => x.base_currency);
                });

            migrationBuilder.CreateTable(
                name: "external_http_allowlist_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    scheme = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    authority = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    absolute_path = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    authorized_workspace_ids_json = table.Column<string>(type: "text", nullable: false),
                    allow_secrets = table.Column<bool>(type: "boolean", nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_external_http_allowlist_entries", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "instance_settings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    anonymous_install_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sentry_opt_in = table.Column<bool>(type: "boolean", nullable: false),
                    sentry_custom_dsn = table.Column<string>(type: "text", nullable: true),
                    sentry_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    sentry_traces_sample_rate = table.Column<double>(type: "double precision", nullable: false),
                    log_levels_json = table.Column<string>(type: "text", nullable: true),
                    backup_interval_hours = table.Column<int>(type: "integer", nullable: false),
                    max_backup_files = table.Column<int>(type: "integer", nullable: false),
                    instance_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    totp_issuer_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    instance_o_auth_app_policy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    platform_o_auth_app_policies_json = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: true),
                    instance_bot_account_policy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    encrypted_platform_o_auth_config_json = table.Column<string>(type: "text", nullable: true),
                    allow_open_registration = table.Column<bool>(type: "boolean", nullable: false),
                    external_oidc_login_mode = table.Column<int>(type: "integer", nullable: false),
                    mfa_passkey_availability = table.Column<int>(type: "integer", nullable: false),
                    mfa_totp_availability = table.Column<int>(type: "integer", nullable: false),
                    login_mfa_requirement = table.Column<int>(type: "integer", nullable: false),
                    step_up_sudo_policy = table.Column<int>(type: "integer", nullable: false),
                    require_verifier_token_expiry = table.Column<bool>(type: "boolean", nullable: false),
                    max_verifier_token_lifetime_days = table.Column<int>(type: "integer", nullable: true),
                    post_stream_grace_period_minutes = table.Column<int>(type: "integer", nullable: false),
                    off_stream_script_idle_timeout_minutes = table.Column<int>(type: "integer", nullable: false),
                    clear_script_execution_timeout_seconds = table.Column<int>(type: "integer", nullable: false),
                    clear_script_max_concurrency_per_workspace = table.Column<int>(type: "integer", nullable: false),
                    max_global_clear_script_ram_bytes = table.Column<long>(type: "bigint", nullable: true),
                    max_global_media_storage_bytes = table.Column<long>(type: "bigint", nullable: true),
                    max_global_clear_script_ram_percent = table.Column<int>(type: "integer", nullable: false),
                    clear_script_memory_pressure_high_watermark_percent = table.Column<int>(type: "integer", nullable: false),
                    default_theme = table.Column<int>(type: "integer", nullable: false),
                    default_ui_culture = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    broadcast_message = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    broadcast_severity = table.Column<int>(type: "integer", nullable: false),
                    broadcast_expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    dismissed_unsigned_plugin_fingerprint = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    dpapi_root_key_backup_fingerprint = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    plugin_update_auto_scan_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    plugin_update_scan_interval_minutes = table.Column<int>(type: "integer", nullable: false),
                    app_update_auto_scan_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    app_update_scan_interval_minutes = table.Column<int>(type: "integer", nullable: false),
                    public_webhook_base_url = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    platform_sharding_workspace_threshold = table.Column<int>(type: "integer", nullable: false),
                    twitch_event_sub_transport_mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    max_concurrent_global_backups = table.Column<int>(type: "integer", nullable: false),
                    max_queued_global_backups = table.Column<int>(type: "integer", nullable: false),
                    max_global_backup_storage_bytes = table.Column<long>(type: "bigint", nullable: false),
                    workspace_backup_job_timeout_minutes = table.Column<int>(type: "integer", nullable: false),
                    max_database_backup_storage_bytes = table.Column<long>(type: "bigint", nullable: false),
                    audit_log_retention_days = table.Column<int>(type: "integer", nullable: false),
                    account_lockout_threshold = table.Column<int>(type: "integer", nullable: false),
                    account_lockout_base_seconds = table.Column<int>(type: "integer", nullable: false),
                    account_lockout_max_seconds = table.Column<int>(type: "integer", nullable: false),
                    account_lockout_failure_window_minutes = table.Column<int>(type: "integer", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_instance_settings", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "panel_users",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    display_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    is_root = table.Column<bool>(type: "boolean", nullable: false),
                    is_global_admin = table.Column<bool>(type: "boolean", nullable: false),
                    mfa_reset_by_admin_notice_pending = table.Column<bool>(type: "boolean", nullable: false),
                    preferred_theme = table.Column<int>(type: "integer", nullable: true),
                    preferred_culture = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    dismissed_app_update_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    failed_auth_attempt_count = table.Column<int>(type: "integer", nullable: false),
                    last_failed_auth_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    locked_out_until_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_panel_users", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "platform_conduit_states",
                columns: table => new
                {
                    platform_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    scope_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    conduit_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    desired_shard_count = table.Column<int>(type: "integer", nullable: false),
                    active_shard_count = table.Column<int>(type: "integer", nullable: false),
                    preferred_transport_kind = table.Column<int>(type: "integer", nullable: false),
                    protected_webhook_secret = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    scale_down_candidate_since_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_platform_conduit_states", x => new { x.platform_id, x.scope_key });
                });

            migrationBuilder.CreateTable(
                name: "platform_shard_leases",
                columns: table => new
                {
                    platform_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    scope_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    shard_index = table.Column<int>(type: "integer", nullable: false),
                    external_coordinator_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    owner_instance_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    fencing_token = table.Column<long>(type: "bigint", nullable: false),
                    transport_kind = table.Column<int>(type: "integer", nullable: false),
                    shard_status = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    is_handing_off = table.Column<bool>(type: "boolean", nullable: false),
                    pending_owner_instance_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    lease_acquired_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    lease_expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_platform_shard_leases", x => new { x.platform_id, x.scope_key, x.shard_index });
                });

            migrationBuilder.CreateTable(
                name: "plugin_repositories",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    index_url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    is_built_in = table.Column<bool>(type: "boolean", nullable: false),
                    last_e_tag = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    last_fetched_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_plugin_repositories", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "plugin_trusted_keys",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    key_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    publisher_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    algorithm = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    public_key_pem = table.Column<string>(type: "text", nullable: false),
                    is_revoked = table.Column<bool>(type: "boolean", nullable: false),
                    notes = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    added_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_plugin_trusted_keys", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "panel_user_mfa_credentials",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    panel_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    method = table.Column<int>(type: "integer", nullable: false),
                    credential_data_encrypted = table.Column<string>(type: "text", nullable: false),
                    recovery_codes_hashes_json = table.Column<string>(type: "text", nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    panel_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_seen_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    remote_ip_address = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    user_agent = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    revoked_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    panel_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    provider_user_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    provider_username = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    slug = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    primary_platform_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    require_external_oidc_login = table.Column<bool>(type: "boolean", nullable: false),
                    allow_custom_bot_account_override = table.Column<bool>(type: "boolean", nullable: false),
                    allow_anonymous_public_pages = table.Column<bool>(type: "boolean", nullable: false),
                    allow_viewer_login = table.Column<bool>(type: "boolean", nullable: false),
                    mfa_passkey_availability = table.Column<int>(type: "integer", nullable: false),
                    mfa_totp_availability = table.Column<int>(type: "integer", nullable: false),
                    login_mfa_requirement = table.Column<int>(type: "integer", nullable: false),
                    step_up_sudo_policy = table.Column<int>(type: "integer", nullable: false),
                    require_verifier_token_expiry = table.Column<bool>(type: "boolean", nullable: false),
                    max_verifier_token_lifetime_days = table.Column<int>(type: "integer", nullable: true),
                    bot_culture = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    time_zone_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    source_url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    refresh_interval_minutes = table.Column<int>(type: "integer", nullable: false),
                    e_tag = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    last_fetched_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_status_code = table.Column<int>(type: "integer", nullable: true),
                    last_error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    entry_count = table.Column<int>(type: "integer", nullable: false),
                    cached_entries_json = table.Column<string>(type: "text", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: true),
                    slug = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    display_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    authority_url = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    client_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    encrypted_client_secret = table.Column<string>(type: "text", nullable: false),
                    scopes_json = table.Column<string>(type: "text", nullable: false),
                    group_claim_type = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    category = table.Column<int>(type: "integer", nullable: false),
                    rule_type = table.Column<int>(type: "integer", nullable: false),
                    pattern = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    priority = table.Column<int>(type: "integer", nullable: false),
                    required_game_pattern = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    required_title_pattern = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    exempt_game_pattern = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    exempt_title_pattern = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    apply_only_to_first_time_chatters = table.Column<bool>(type: "boolean", nullable: false),
                    min_account_age_days = table.Column<int>(type: "integer", nullable: true),
                    apply_to_suspicious_users_only = table.Column<bool>(type: "boolean", nullable: false),
                    punishment_policy_override_json = table.Column<string>(type: "text", nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    platform_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    platform_user_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    username = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    filter_category = table.Column<int>(type: "integer", nullable: false),
                    remaining_uses = table.Column<int>(type: "integer", nullable: false),
                    expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    granted_by_user_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    granted_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    mapped_platform_designation = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    mapped_oidc_group_claim = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    max_clear_script_total_ram_bytes = table.Column<long>(type: "bigint", nullable: true),
                    max_clear_script_burst_ram_bytes = table.Column<long>(type: "bigint", nullable: true),
                    max_action_blocks_per_flow = table.Column<int>(type: "integer", nullable: true),
                    max_action_block_flow_runtime_seconds = table.Column<int>(type: "integer", nullable: true),
                    max_media_file_size_bytes = table.Column<long>(type: "bigint", nullable: true),
                    max_workspace_media_storage_bytes = table.Column<long>(type: "bigint", nullable: true),
                    max_overlays_per_workspace = table.Column<int>(type: "integer", nullable: true),
                    max_components_per_overlay = table.Column<int>(type: "integer", nullable: true),
                    max_queued_announcements_per_workspace = table.Column<int>(type: "integer", nullable: true),
                    workspace_backup_cooldown_minutes = table.Column<int>(type: "integer", nullable: true),
                    max_ready_backups_per_workspace = table.Column<int>(type: "integer", nullable: true),
                    max_workspace_backup_storage_bytes = table.Column<long>(type: "bigint", nullable: true),
                    workspace_backup_retention_hours = table.Column<int>(type: "integer", nullable: true),
                    max_key_value_entries = table.Column<int>(type: "integer", nullable: true),
                    max_key_value_bytes = table.Column<int>(type: "integer", nullable: true)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: true),
                    platform_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    token_role = table.Column<int>(type: "integer", nullable: false),
                    encrypted_token_json = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: true),
                    plugin_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    settings_json = table.Column<string>(type: "text", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    platform_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    message_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    event_type = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    processed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    platform_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    platform_user_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    username = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    filter_category = table.Column<int>(type: "integer", nullable: false),
                    strike_count = table.Column<int>(type: "integer", nullable: false),
                    last_offense_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_action_type = table.Column<int>(type: "integer", nullable: false),
                    last_matched_rule_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    platform_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    platform_user_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    permission_key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    state = table.Column<int>(type: "integer", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    trigger = table.Column<string>(type: "text", nullable: false),
                    predicates = table.Column<string>(type: "text", nullable: true),
                    attached_task_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parameter_mappings = table.Column<string>(type: "text", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    input_parameters = table.Column<string>(type: "text", nullable: false),
                    blocks = table.Column<string>(type: "text", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    channel_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    platform_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    platform_channel_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    target_overlay_ids_json = table.Column<string>(type: "text", nullable: true),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    chat_sync_mode = table.Column<int>(type: "integer", nullable: false),
                    independent_chat_channel_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    event_category = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    source_plugin_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    actor_user_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    actor_display_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    viewer_message_text = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    summary_text = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    overlay_payload_json = table.Column<string>(type: "text", nullable: false),
                    coupled_chat_message_json = table.Column<string>(type: "text", nullable: true),
                    enqueued_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ready_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    held_expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    offline_grace_expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    played_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    moderation_matched_rule_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    moderation_filter_category = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    moderation_reason = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    normalized_matched_text = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    redacted_message_override = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    moderated_by_panel_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    keep_across_streams = table.Column<bool>(type: "boolean", nullable: false),
                    is_replay = table.Column<bool>(type: "boolean", nullable: false),
                    metadata_json = table.Column<string>(type: "text", nullable: true)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    channel_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    active_pause_reasons = table.Column<int>(type: "integer", nullable: false),
                    manual_paused_until_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    is_tts_muted = table.Column<bool>(type: "boolean", nullable: false),
                    auto_hold_when_no_visible_renderer = table.Column<bool>(type: "boolean", nullable: false),
                    mid_playback_hide_policy = table.Column<int>(type: "integer", nullable: false),
                    inter_alert_delay_ms = table.Column<int>(type: "integer", nullable: false),
                    chat_sync_mode = table.Column<int>(type: "integer", nullable: false),
                    max_queue_depth = table.Column<int>(type: "integer", nullable: false),
                    overflow_policy = table.Column<int>(type: "integer", nullable: false),
                    item_ttl_seconds = table.Column<int>(type: "integer", nullable: false),
                    stream_offline_policy = table.Column<int>(type: "integer", nullable: false),
                    review_delay_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    review_delay_categories_json = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    default_review_delay_seconds = table.Column<int>(type: "integer", nullable: false),
                    per_category_review_delay_json = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    moderation_hold_ttl_seconds = table.Column<int>(type: "integer", nullable: false),
                    max_moderation_hold_depth = table.Column<int>(type: "integer", nullable: false),
                    is_stream_online = table.Column<bool>(type: "boolean", nullable: false),
                    post_stream_grace_expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_dispatched_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    actor_display_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    source = table.Column<int>(type: "integer", nullable: false),
                    action_type = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    entity_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    before_json_redacted = table.Column<string>(type: "text", nullable: true),
                    after_json_redacted = table.Column<string>(type: "text", nullable: true),
                    timestamp_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    scope = table.Column<int>(type: "integer", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: true),
                    initiated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    initiated_by_display_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    status = table.Column<int>(type: "integer", nullable: false),
                    progress_percent = table.Column<int>(type: "integer", nullable: false),
                    stage_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    options_json = table.Column<string>(type: "text", nullable: false),
                    file_name = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: true),
                    blob_key = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    size_bytes = table.Column<long>(type: "bigint", nullable: true),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    error_message = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    started_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    deleted_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    slug = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    payout_mode = table.Column<int>(type: "integer", nullable: false),
                    min_bet_points = table.Column<long>(type: "bigint", nullable: false),
                    max_bet_points = table.Column<long>(type: "bigint", nullable: false),
                    lock_duration_seconds = table.Column<int>(type: "integer", nullable: true),
                    locks_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    winning_option_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    locked_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    resolved_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    description = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    default_permission_key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    default_global_cooldown_seconds = table.Column<int>(type: "integer", nullable: true),
                    default_user_cooldown_seconds = table.Column<int>(type: "integer", nullable: true),
                    default_cost_points = table.Column<long>(type: "bigint", nullable: true),
                    game_restriction = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    timer_slug = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    initial_duration_seconds = table.Column<long>(type: "bigint", nullable: false),
                    max_total_duration_seconds = table.Column<long>(type: "bigint", nullable: true),
                    display_template = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    zero_mode = table.Column<int>(type: "integer", nullable: false),
                    zero_custom_text = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    allow_increase_while_paused = table.Column<bool>(type: "boolean", nullable: false),
                    default_external_app_increase_seconds = table.Column<long>(type: "bigint", nullable: false),
                    run_status = table.Column<int>(type: "integer", nullable: false),
                    session_state = table.Column<int>(type: "integer", nullable: false),
                    remaining_seconds_at_anchor = table.Column<long>(type: "bigint", nullable: false),
                    cumulative_net_increase_seconds = table.Column<long>(type: "bigint", nullable: false),
                    state_anchored_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    stream_session_started_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    offline_grace_started_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    counter_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    scope_mode = table.Column<int>(type: "integer", nullable: false),
                    game_category = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    current_value = table.Column<long>(type: "bigint", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    max_active_queues = table.Column<int>(type: "integer", nullable: false),
                    max_active_polls = table.Column<int>(type: "integer", nullable: false),
                    max_active_raffles = table.Column<int>(type: "integer", nullable: false),
                    next_quote_number = table.Column<int>(type: "integer", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    gift_sub_announcement_mode = table.Column<int>(type: "integer", nullable: false),
                    gift_sub_debounce_seconds = table.Column<int>(type: "integer", nullable: false),
                    default_chat_sync_mode = table.Column<int>(type: "integer", nullable: false),
                    stream_offline_policy = table.Column<int>(type: "integer", nullable: false),
                    pre_air_review_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    pre_air_review_delay_seconds = table.Column<int>(type: "integer", nullable: false),
                    pre_air_review_categories_json = table.Column<string>(type: "text", nullable: false),
                    moderation_hold_ttl_seconds = table.Column<int>(type: "integer", nullable: false),
                    event_replay_deduplication_ttl_minutes = table.Column<int>(type: "integer", nullable: false),
                    auto_shoutout_on_raid_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    auto_shoutout_min_raid_viewers = table.Column<int>(type: "integer", nullable: false),
                    auto_shoutout_message_template = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    lurk_suppress_mentions = table.Column<bool>(type: "boolean", nullable: false),
                    lurk_exclude_from_random_chatter = table.Column<bool>(type: "boolean", nullable: false),
                    lurk_message_template = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    unlurk_message_template = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    trigger_clip_on_raid_shoutout = table.Column<bool>(type: "boolean", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    trigger_slug = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    action_type = table.Column<int>(type: "integer", nullable: false),
                    config_json = table.Column<string>(type: "text", nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    table_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    section = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    variable = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    value = table.Column<string>(type: "text", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    pattern = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    is_regex = table.Column<bool>(type: "boolean", nullable: false),
                    is_case_sensitive = table.Column<bool>(type: "boolean", nullable: false),
                    ignore_user_mentions = table.Column<bool>(type: "boolean", nullable: false),
                    game_restriction = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    required_permission_key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    global_cooldown_seconds = table.Column<int>(type: "integer", nullable: false),
                    user_cooldown_seconds = table.Column<int>(type: "integer", nullable: false),
                    stream_status_requirement = table.Column<int>(type: "integer", nullable: false),
                    routine_json = table.Column<string>(type: "text", nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    store_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_slug = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    item_title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    platform_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    platform_user_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    redeemer_login = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    redeemer_display_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    cost_points = table.Column<long>(type: "bigint", nullable: false),
                    user_input = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    stream_session_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<int>(type: "integer", nullable: false),
                    cancellation_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    moderated_by_panel_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    redeemed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resolved_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_loyalty_redemptions", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_loyalty_redemptions_panel_users_moderated_by_pane",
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_loyalty_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    currency_singular_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    currency_plural_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    online_tick_interval_seconds = table.Column<int>(type: "integer", nullable: false),
                    offline_tick_interval_seconds = table.Column<int>(type: "integer", nullable: false),
                    online_base_payout_points = table.Column<long>(type: "bigint", nullable: false),
                    offline_base_payout_points = table.Column<long>(type: "bigint", nullable: false),
                    tier1multiplier = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: false),
                    tier2multiplier = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: false),
                    tier3multiplier = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: false),
                    sub_base_award_points = table.Column<long>(type: "bigint", nullable: false),
                    resub_base_award_points = table.Column<long>(type: "bigint", nullable: false),
                    gift_sub_giver_points_per_sub = table.Column<long>(type: "bigint", nullable: false),
                    award_gift_sub_recipient_bonus = table.Column<bool>(type: "boolean", nullable: false),
                    gift_sub_recipient_bonus_points = table.Column<long>(type: "bigint", nullable: false),
                    inactivity_decay_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    inactivity_decay_days = table.Column<int>(type: "integer", nullable: false),
                    inactivity_decay_mode = table.Column<int>(type: "integer", nullable: false),
                    inactivity_decay_value = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: false),
                    inactivity_decay_floor_points = table.Column<long>(type: "bigint", nullable: false),
                    inactivity_decay_interval_hours = table.Column<int>(type: "integer", nullable: false),
                    is_xp_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    xp_per_chat_message = table.Column<long>(type: "bigint", nullable: false),
                    xp_chat_cooldown_seconds = table.Column<int>(type: "integer", nullable: false),
                    xp_base_requirement = table.Column<double>(type: "double precision", nullable: false),
                    xp_growth_factor = table.Column<double>(type: "double precision", nullable: false),
                    announce_level_up_in_chat = table.Column<bool>(type: "boolean", nullable: false),
                    rank_tiers_json = table.Column<string>(type: "text", nullable: false),
                    viewer_identity_link_cooldown_hours = table.Column<int>(type: "integer", nullable: false),
                    allow_point_transfers = table.Column<bool>(type: "boolean", nullable: false),
                    allow_portal_point_transfers = table.Column<bool>(type: "boolean", nullable: false),
                    min_point_transfer_amount = table.Column<long>(type: "bigint", nullable: false),
                    max_point_transfer_amount = table.Column<long>(type: "bigint", nullable: false),
                    point_transfer_cooldown_seconds = table.Column<int>(type: "integer", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    slug = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    item_type = table.Column<int>(type: "integer", nullable: false),
                    cost_points = table.Column<long>(type: "bigint", nullable: false),
                    global_cooldown_seconds = table.Column<int>(type: "integer", nullable: false),
                    user_cooldown_seconds = table.Column<int>(type: "integer", nullable: false),
                    max_redemptions_per_stream = table.Column<int>(type: "integer", nullable: true),
                    routine_json = table.Column<string>(type: "text", nullable: false),
                    action_task_id = table.Column<Guid>(type: "uuid", nullable: true),
                    sound_asset_key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    alert_template_text = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    countdown_timer_slug = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    countdown_timer_increase_seconds = table.Column<int>(type: "integer", nullable: true),
                    require_stream_live = table.Column<bool>(type: "boolean", nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vfs_path = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    display_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    mime_type = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    width = table.Column<int>(type: "integer", nullable: true),
                    height = table.Column<int>(type: "integer", nullable: true),
                    duration_ms = table.Column<int>(type: "integer", nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    roll_cooldown_seconds = table.Column<int>(type: "integer", nullable: false),
                    roll_cost_points = table.Column<long>(type: "bigint", nullable: false),
                    roll_max_sides = table.Column<int>(type: "integer", nullable: false),
                    roll_doubles_bonus_points = table.Column<long>(type: "bigint", nullable: false),
                    slot_cooldown_seconds = table.Column<int>(type: "integer", nullable: false),
                    slot_cost_points = table.Column<long>(type: "bigint", nullable: false),
                    slot_jackpot_multiplier = table.Column<int>(type: "integer", nullable: false),
                    slot_pair_multiplier = table.Column<int>(type: "integer", nullable: false),
                    roulette_cooldown_seconds = table.Column<int>(type: "integer", nullable: false),
                    roulette_chambers = table.Column<int>(type: "integer", nullable: false),
                    roulette_survival_reward_points = table.Column<long>(type: "bigint", nullable: false),
                    eight_ball_cooldown_seconds = table.Column<int>(type: "integer", nullable: false),
                    adventure_join_window_seconds = table.Column<int>(type: "integer", nullable: false),
                    adventure_cooldown_seconds = table.Column<int>(type: "integer", nullable: false),
                    adventure_min_bet_points = table.Column<long>(type: "bigint", nullable: false),
                    adventure_max_bet_points = table.Column<long>(type: "bigint", nullable: false),
                    adventure_win_chance_percent = table.Column<int>(type: "integer", nullable: false),
                    adventure_payout_multiplier = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    clear_strikes_on_manual_unban_or_untimeout = table.Column<bool>(type: "boolean", nullable: false),
                    default_warning_delivery_mode = table.Column<int>(type: "integer", nullable: false),
                    link_filter_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    link_filter_mode = table.Column<int>(type: "integer", nullable: false),
                    allowed_domains_json = table.Column<string>(type: "text", nullable: false),
                    caps_filter_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    caps_min_length = table.Column<int>(type: "integer", nullable: false),
                    caps_max_percentage = table.Column<int>(type: "integer", nullable: false),
                    symbols_filter_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    symbols_min_length = table.Column<int>(type: "integer", nullable: false),
                    symbols_max_percentage = table.Column<int>(type: "integer", nullable: false),
                    screen_alert_payloads_for_caps_and_symbols = table.Column<bool>(type: "boolean", nullable: false),
                    lockdown_active = table.Column<bool>(type: "boolean", nullable: false),
                    lockdown_policy = table.Column<int>(type: "integer", nullable: false),
                    lockdown_timeout_seconds = table.Column<int>(type: "integer", nullable: false),
                    lockdown_activated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    lockdown_expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    lockdown_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    lockdown_activate_shield_mode = table.Column<bool>(type: "boolean", nullable: false),
                    burst_shield_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    burst_shield_follow_threshold = table.Column<int>(type: "integer", nullable: false),
                    burst_shield_follow_window_seconds = table.Column<int>(type: "integer", nullable: false),
                    burst_shield_new_account_chat_threshold = table.Column<int>(type: "integer", nullable: false),
                    burst_shield_new_account_chat_window_seconds = table.Column<int>(type: "integer", nullable: false),
                    burst_shield_new_account_max_age_days = table.Column<int>(type: "integer", nullable: false),
                    burst_shield_quiet_recovery_seconds = table.Column<int>(type: "integer", nullable: false),
                    burst_shield_activate_shield_mode = table.Column<bool>(type: "boolean", nullable: false),
                    burst_shield_activate_lockdown = table.Column<bool>(type: "boolean", nullable: false),
                    burst_shield_auto_punish_accounts = table.Column<bool>(type: "boolean", nullable: false),
                    burst_shield_auto_punish_action = table.Column<int>(type: "integer", nullable: false),
                    burst_shield_auto_punish_timeout_seconds = table.Column<int>(type: "integer", nullable: false),
                    category_policies_json = table.Column<string>(type: "text", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    host = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    port = table.Column<int>(type: "integer", nullable: false),
                    use_tls = table.Column<bool>(type: "boolean", nullable: false),
                    encrypted_password = table.Column<string>(type: "text", nullable: true),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    auto_reconnect = table.Column<bool>(type: "boolean", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cup_slug = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    overlay_id = table.Column<Guid>(type: "uuid", nullable: true),
                    component_id = table.Column<Guid>(type: "uuid", nullable: true),
                    max_active_bodies = table.Column<int>(type: "integer", nullable: false),
                    max_tokens_per_drop = table.Column<int>(type: "integer", nullable: false),
                    overflow_behavior = table.Column<int>(type: "integer", nullable: false),
                    container_preset = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    background_asset_id = table.Column<Guid>(type: "uuid", nullable: true),
                    foreground_asset_id = table.Column<Guid>(type: "uuid", nullable: true),
                    tokens_json = table.Column<string>(type: "text", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    slug = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    width = table.Column<int>(type: "integer", nullable: false),
                    height = table.Column<int>(type: "integer", nullable: false),
                    scaling_mode = table.Column<int>(type: "integer", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    definition_json = table.Column<string>(type: "text", nullable: false),
                    custom_css = table.Column<string>(type: "text", nullable: true),
                    external_font_urls_json = table.Column<string>(type: "text", nullable: true),
                    editor_reference_asset_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    platform_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    platform_user_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    username = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    designations = table.Column<int>(type: "integer", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    platform_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    role = table.Column<int>(type: "integer", nullable: false),
                    platform_channel_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    custom_client_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    encrypted_custom_client_secret = table.Column<string>(type: "text", nullable: true),
                    custom_redirect_uri = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    metadata = table.Column<string>(type: "jsonb", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    slug = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    is_primary = table.Column<bool>(type: "boolean", nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    eligibility_rules_json = table.Column<string>(type: "text", nullable: false),
                    allow_vote_change = table.Column<bool>(type: "boolean", nullable: false),
                    require_command_to_vote = table.Column<bool>(type: "boolean", nullable: false),
                    custom_voting_command = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    max_choices = table.Column<int>(type: "integer", nullable: false),
                    allow_option_text_voting = table.Column<bool>(type: "boolean", nullable: false),
                    auto_close_duration_seconds = table.Column<int>(type: "integer", nullable: true),
                    closes_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    paused_remaining_seconds = table.Column<int>(type: "integer", nullable: true),
                    warning_before_close_seconds = table.Column<int>(type: "integer", nullable: true),
                    close_warning_sent_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    announce_on_auto_close = table.Column<bool>(type: "boolean", nullable: false),
                    results_visibility = table.Column<int>(type: "integer", nullable: false),
                    display_type = table.Column<int>(type: "integer", nullable: false),
                    show_vote_count = table.Column<bool>(type: "boolean", nullable: false),
                    show_vote_percent = table.Column<bool>(type: "boolean", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quote_number = table.Column<int>(type: "integer", nullable: false),
                    text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    author_display_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    game_category = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    slug = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    is_primary = table.Column<bool>(type: "boolean", nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    keyword = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    eligibility_rules_json = table.Column<string>(type: "text", nullable: false),
                    entry_cost_points = table.Column<long>(type: "bigint", nullable: false),
                    max_entries_per_viewer = table.Column<int>(type: "integer", nullable: false),
                    max_total_tickets_per_viewer = table.Column<int>(type: "integer", nullable: true),
                    refund_on_cancel_before_draw = table.Column<bool>(type: "boolean", nullable: false),
                    weight_stacking_mode = table.Column<int>(type: "integer", nullable: false),
                    weight_rules_json = table.Column<string>(type: "text", nullable: false),
                    remove_winner_on_redraw = table.Column<bool>(type: "boolean", nullable: false),
                    repeat_winner_cooldown_hours = table.Column<int>(type: "integer", nullable: false),
                    repeat_winner_cooldown_raffles = table.Column<int>(type: "integer", nullable: false),
                    allow_repeat_winners_override = table.Column<bool>(type: "boolean", nullable: false),
                    winner_claim_timeout_seconds = table.Column<int>(type: "integer", nullable: false),
                    auto_close_duration_seconds = table.Column<int>(type: "integer", nullable: true),
                    closes_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    paused_remaining_seconds = table.Column<int>(type: "integer", nullable: true),
                    warning_before_close_seconds = table.Column<int>(type: "integer", nullable: true),
                    close_warning_sent_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    announce_on_auto_close = table.Column<bool>(type: "boolean", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    path = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    code = table.Column<string>(type: "text", nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    is_permanently_loaded = table.Column<bool>(type: "boolean", nullable: false),
                    registered_commands = table.Column<string>(type: "text", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    secret_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    encrypted_value = table.Column<string>(type: "text", nullable: false),
                    allowed_host_patterns_json = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    video_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    title = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    channel_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    channel_title = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    duration_seconds = table.Column<int>(type: "integer", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    added_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entry_type = table.Column<int>(type: "integer", nullable: false),
                    target_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    video_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    title = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    channel_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    channel_title = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    duration_seconds = table.Column<int>(type: "integer", nullable: false),
                    requester_viewer_profile_id = table.Column<Guid>(type: "uuid", nullable: true),
                    requester_platform_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    requester_platform_user_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    requester_display_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    priority_tier = table.Column<int>(type: "integer", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    is_backup_playlist_item = table.Column<bool>(type: "boolean", nullable: false),
                    points_paid = table.Column<long>(type: "bigint", nullable: false),
                    points_refunded = table.Column<bool>(type: "boolean", nullable: false),
                    requested_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    started_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    max_duration_seconds = table.Column<int>(type: "integer", nullable: false),
                    min_view_count = table.Column<long>(type: "bigint", nullable: false),
                    min_like_to_view_ratio = table.Column<double>(type: "double precision", nullable: false),
                    require_embeddable = table.Column<bool>(type: "boolean", nullable: false),
                    block_live_streams = table.Column<bool>(type: "boolean", nullable: false),
                    block_age_restricted = table.Column<bool>(type: "boolean", nullable: false),
                    max_queue_size = table.Column<int>(type: "integer", nullable: false),
                    max_requests_per_viewer = table.Column<int>(type: "integer", nullable: false),
                    request_cost_points = table.Column<long>(type: "bigint", nullable: false),
                    refund_on_wrong_song = table.Column<bool>(type: "boolean", nullable: false),
                    allow_priority_promotion_for_subscribers = table.Column<bool>(type: "boolean", nullable: false),
                    allow_priority_promotion_for_vips = table.Column<bool>(type: "boolean", nullable: false),
                    vote_skip_threshold = table.Column<int>(type: "integer", nullable: false),
                    backup_playlist_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    backup_playlist_shuffle = table.Column<bool>(type: "boolean", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pool_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    selection_mode = table.Column<int>(type: "integer", nullable: false),
                    interval_seconds = table.Column<int>(type: "integer", nullable: false),
                    min_chat_lines_threshold = table.Column<int>(type: "integer", nullable: false),
                    stream_status_requirement = table.Column<int>(type: "integer", nullable: false),
                    game_restriction = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    routine_json = table.Column<string>(type: "text", nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    command_trigger = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    is_command_enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    mark_sent_on_command_trigger = table.Column<bool>(type: "boolean", nullable: false),
                    command_default_allowed_designations = table.Column<int>(type: "integer", nullable: false, defaultValue: 64),
                    command_global_cooldown_seconds = table.Column<int>(type: "integer", nullable: false),
                    command_user_cooldown_seconds = table.Column<int>(type: "integer", nullable: false),
                    show_command_in_public_portal = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    scope_level = table.Column<int>(type: "integer", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    token_hash_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    scopes_json = table.Column<string>(type: "text", nullable: false),
                    overlay_id = table.Column<Guid>(type: "uuid", nullable: true),
                    expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_used_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    last_known_login = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    last_known_display_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    points = table.Column<long>(type: "bigint", nullable: false),
                    watch_time_seconds = table.Column<long>(type: "bigint", nullable: false),
                    chat_xp = table.Column<long>(type: "bigint", nullable: false),
                    has_ever_followed = table.Column<bool>(type: "boolean", nullable: false),
                    first_followed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_activity_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_identity_unlinked_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    slug = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    is_primary = table.Column<bool>(type: "boolean", nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    eligibility_rules_json = table.Column<string>(type: "text", nullable: false),
                    max_size = table.Column<int>(type: "integer", nullable: true),
                    entry_cost_points = table.Column<long>(type: "bigint", nullable: false),
                    refund_on_leave = table.Column<bool>(type: "boolean", nullable: false),
                    refund_on_cancel = table.Column<bool>(type: "boolean", nullable: false),
                    bound_game_category = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    normalized_bound_game_category = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    bound_platform_category_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    auto_activate_on_category_match = table.Column<bool>(type: "boolean", nullable: false),
                    promote_to_primary_on_auto_activate = table.Column<bool>(type: "boolean", nullable: false),
                    auto_close_duration_seconds = table.Column<int>(type: "integer", nullable: true),
                    closes_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    paused_remaining_seconds = table.Column<int>(type: "integer", nullable: true),
                    warning_before_close_seconds = table.Column<int>(type: "integer", nullable: true),
                    close_warning_sent_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    announce_on_auto_close = table.Column<bool>(type: "boolean", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    permission_key = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    state = table.Column<int>(type: "integer", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    platform_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    platform_user_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    last_known_username = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    added_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    global_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    assigned_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_global_group_assignments", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_global_group_assignments_permission_groups_global",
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pool_id = table.Column<Guid>(type: "uuid", nullable: false),
                    option_number = table.Column<int>(type: "integer", nullable: false),
                    label = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    normalized_label = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    fixed_odds_multiplier = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    command_group_id = table.Column<Guid>(type: "uuid", nullable: true),
                    trigger = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    aliases_json = table.Column<string>(type: "text", nullable: false),
                    global_cooldown_seconds = table.Column<int>(type: "integer", nullable: false),
                    user_cooldown_seconds = table.Column<int>(type: "integer", nullable: false),
                    cost_points = table.Column<long>(type: "bigint", nullable: false),
                    reward_points = table.Column<long>(type: "bigint", nullable: false),
                    bound_counter_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    bound_counter_scope_mode = table.Column<int>(type: "integer", nullable: true),
                    counter_usage_behavior = table.Column<int>(type: "integer", nullable: false),
                    delivery_mode = table.Column<int>(type: "integer", nullable: false),
                    stream_status_requirement = table.Column<int>(type: "integer", nullable: false),
                    is_hidden_from_public_portal = table.Column<bool>(type: "boolean", nullable: false),
                    expose_as_discord_slash_command = table.Column<bool>(type: "boolean", nullable: false),
                    routine_json = table.Column<string>(type: "text", nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    metadata = table.Column<string>(type: "jsonb", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    timer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    timestamp_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    origin = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    external_app_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    viewer_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    event_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    event_description = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    raw_amount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    raw_currency = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    applied_delta_seconds = table.Column<long>(type: "bigint", nullable: false),
                    was_buffered = table.Column<bool>(type: "boolean", nullable: false),
                    was_clamped = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_countdown_timer_history_entries", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_countdown_timer_history_entries_workspace_countdo",
                        column: x => x.timer_id,
                        principalTable: "workspace_countdown_timers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_countdown_timer_platform_triggers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    timer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    platform_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    config_json = table.Column<string>(type: "text", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_countdown_timer_platform_triggers", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_countdown_timer_platform_triggers_workspace_count",
                        column: x => x.timer_id,
                        principalTable: "workspace_countdown_timers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_poll_options",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    poll_id = table.Column<Guid>(type: "uuid", nullable: false),
                    option_number = table.Column<int>(type: "integer", nullable: false),
                    label = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    normalized_label = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    raffle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    viewer_profile_id = table.Column<Guid>(type: "uuid", nullable: false),
                    platform_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    platform_user_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    display_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    purchased_entries = table.Column<int>(type: "integer", nullable: false),
                    bonus_entries = table.Column<int>(type: "integer", nullable: false),
                    effective_tickets = table.Column<int>(type: "integer", nullable: false),
                    points_paid = table.Column<long>(type: "bigint", nullable: false),
                    points_refunded = table.Column<bool>(type: "boolean", nullable: false),
                    is_removed_from_pool = table.Column<bool>(type: "boolean", nullable: false),
                    entered_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    raffle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    viewer_profile_id = table.Column<Guid>(type: "uuid", nullable: false),
                    platform_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    platform_user_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    display_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    draw_sequence = table.Column<int>(type: "integer", nullable: false),
                    is_reroll = table.Column<bool>(type: "boolean", nullable: false),
                    claim_deadline_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    claimed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    claimed_platform_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    claimed_message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    drawn_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    viewer_profile_id = table.Column<Guid>(type: "uuid", nullable: false),
                    platform_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    platform_user_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    normalized_login = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    display_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    is_primary = table.Column<bool>(type: "boolean", nullable: false),
                    linked_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_unlinked_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_viewer_identities", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_viewer_identities_workspace_viewer_profiles_viewe",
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    queue_id = table.Column<Guid>(type: "uuid", nullable: false),
                    viewer_profile_id = table.Column<Guid>(type: "uuid", nullable: true),
                    platform_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    platform_user_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    display_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    status = table.Column<int>(type: "integer", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    points_paid = table.Column<long>(type: "bigint", nullable: false),
                    points_refunded = table.Column<bool>(type: "boolean", nullable: false),
                    joined_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    picked_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workspace_viewer_queue_entries", x => x.id);
                    table.ForeignKey(
                        name: "fk_workspace_viewer_queue_entries_workspace_viewer_queues_queu",
                        column: x => x.queue_id,
                        principalTable: "workspace_viewer_queues",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workspace_betting_wagers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pool_id = table.Column<Guid>(type: "uuid", nullable: false),
                    option_id = table.Column<Guid>(type: "uuid", nullable: false),
                    viewer_profile_id = table.Column<Guid>(type: "uuid", nullable: false),
                    platform_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    platform_user_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    display_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    amount_points = table.Column<long>(type: "bigint", nullable: false),
                    payout_points = table.Column<long>(type: "bigint", nullable: false),
                    is_refunded = table.Column<bool>(type: "boolean", nullable: false),
                    placed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    poll_id = table.Column<Guid>(type: "uuid", nullable: false),
                    option_id = table.Column<Guid>(type: "uuid", nullable: false),
                    viewer_profile_id = table.Column<Guid>(type: "uuid", nullable: false),
                    platform_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    platform_user_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    display_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    voted_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
                name: "ix_moderation_permits_workspace_id_platform_id_platform_user_i",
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
                name: "ix_permission_group_members_group_id_platform_id_platform_user",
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
                name: "ix_processed_platform_events_workspace_id_platform_id_message_",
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
                name: "ix_user_moderation_records_workspace_id_platform_id_platform_u",
                table: "user_moderation_records",
                columns: new[] { "workspace_id", "platform_id", "platform_user_id", "filter_category" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_user_permission_overrides_workspace_id_platform_id_platform",
                table: "user_permission_overrides",
                columns: new[] { "workspace_id", "platform_id", "platform_user_id", "permission_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_action_block_profiles_workspace_id_attached_task_",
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
                name: "ix_workspace_announcement_queue_items_workspace_id_channel_nam",
                table: "workspace_announcement_queue_items",
                columns: new[] { "workspace_id", "channel_name", "status", "sort_order" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_announcement_queue_states_workspace_id_channel_na",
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
                name: "ix_workspace_betting_wagers_workspace_id_platform_id_platform_",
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
                name: "ix_workspace_countdown_timer_history_entries_timer_id_timestam",
                table: "workspace_countdown_timer_history_entries",
                columns: new[] { "timer_id", "timestamp_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_countdown_timer_history_entries_workspace_id_time",
                table: "workspace_countdown_timer_history_entries",
                columns: new[] { "workspace_id", "timer_id", "timestamp_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_countdown_timer_platform_triggers_timer_id_platfo",
                table: "workspace_countdown_timer_platform_triggers",
                columns: new[] { "timer_id", "platform_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_countdown_timer_platform_triggers_workspace_id_ti",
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
                name: "ix_workspace_counters_workspace_id_counter_name_scope_mode_gam",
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
                name: "ix_workspace_global_group_assignments_workspace_id_global_grou",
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
                name: "ix_workspace_loyalty_redemptions_workspace_id_platform_id_plat",
                table: "workspace_loyalty_redemptions",
                columns: new[] { "workspace_id", "platform_id", "platform_user_id" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_loyalty_redemptions_workspace_id_redeemed_at_utc",
                table: "workspace_loyalty_redemptions",
                columns: new[] { "workspace_id", "redeemed_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_loyalty_redemptions_workspace_id_store_item_id_st",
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
                name: "ix_workspace_platform_role_rosters_workspace_id_platform_id_pl",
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
                name: "ix_workspace_poll_votes_workspace_id_platform_id_platform_user",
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
                name: "ix_workspace_raffle_entries_workspace_id_platform_id_platform_",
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
                name: "ix_workspace_raffle_winners_workspace_id_viewer_profile_id_dra",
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
                name: "ix_workspace_song_blocklist_entries_workspace_id_entry_type_ta",
                table: "workspace_song_blocklist_entries",
                columns: new[] { "workspace_id", "entry_type", "target_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_workspace_song_queue_items_workspace_id_requester_platform_",
                table: "workspace_song_queue_items",
                columns: new[] { "workspace_id", "requester_platform_id", "requester_platform_user_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_song_queue_items_workspace_id_requester_viewer_pr",
                table: "workspace_song_queue_items",
                columns: new[] { "workspace_id", "requester_viewer_profile_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_song_queue_items_workspace_id_status_priority_tie",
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
                name: "ix_workspace_viewer_identities_workspace_id_platform_id_normal",
                table: "workspace_viewer_identities",
                columns: new[] { "workspace_id", "platform_id", "normalized_login" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_viewer_identities_workspace_id_platform_id_platfo",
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
                name: "ix_workspace_viewer_queue_entries_workspace_id_platform_id_pla",
                table: "workspace_viewer_queue_entries",
                columns: new[] { "workspace_id", "platform_id", "platform_user_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_workspace_viewer_queue_entries_workspace_id_viewer_profile_",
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
