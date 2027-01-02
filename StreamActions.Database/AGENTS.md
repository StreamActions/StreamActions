# StreamActions.Database Invariants

## Expand-and-Contract Schema Evolution
- Schema changes follow a mandatory 3-phase Expand-and-Contract workflow:
  1. **Expand (Release `N`):** Add nullable or defaulted columns/tables, and keep dual-write and fallback-read behavior active so `N-1` and `N` run safely against the expanded schema.
  2. **Backfill:** Run an idempotent, bounded backfill for existing rows.
  3. **Contract (Release `N+1`):** Remove deprecated columns, rename objects, or tighten constraints only in a subsequent release, marked with `[ContractMigration("prior-release / justification")]` or `# expand-contract: contract`, and reviewed by `CODEOWNERS`.
- Never drop, rename, or tighten columns or constraints in-place in the same release.

## Four-Provider Migrations
- Whenever modifying entities, `IEntityTypeConfiguration<T>`, or `StreamActionsDbContext`, generate migrations across **all 4 provider contexts** into `Migrations/{Sqlite,Postgres,MySql,SqlServer}/`:
  - `SqliteStreamActionsDbContext` -> `Migrations/Sqlite/`
  - `PostgresStreamActionsDbContext` -> `Migrations/Postgres/`
  - `MySqlStreamActionsDbContext` -> `Migrations/MySql/`
  - `SqlServerStreamActionsDbContext` -> `Migrations/SqlServer/`
- Command template:
  `dotnet tool run dotnet-ef migrations add <Name> --project StreamActions.Database/StreamActions.Database.csproj --context <Context> --output-dir Migrations/<Provider>`
- Before completing a schema change, verify across all 4 contexts:
  - `dotnet tool run dotnet-ef migrations has-pending-model-changes --project StreamActions.Database/StreamActions.Database.csproj --context <Context>`
  - `dotnet tool run dotnet-ef migrations script --project StreamActions.Database/StreamActions.Database.csproj --context SqliteStreamActionsDbContext` (EF Core's `SqliteHistoryRepository` throws `NotSupportedException` for `--idempotent` on SQLite, so omit `--idempotent` for SQLite)
  - `dotnet tool run dotnet-ef migrations script --idempotent --project StreamActions.Database/StreamActions.Database.csproj --context <Postgres|MySql|SqlServer>StreamActionsDbContext`
- `StreamActions.Database.Migration` (`DatabaseDatastoreReader.cs`) shadows `Microsoft.EntityFrameworkCore.Migrations.Migration`, so newly generated migration classes must qualify `: Microsoft.EntityFrameworkCore.Migrations.Migration`.
- Run SQLite `MigrateAsync()` tests in `StreamActions.Database.Tests`.

## Design-Time Factories and Startup Behavior
- `IDesignTimeDbContextFactory<T>` implementations must remain 100% offline.
- `MySqlDesignTimeDbContextFactory` must use an explicit pinned `MySqlServerVersion` compatible with both MySQL 8.4 and MariaDB 11.8 (never `ServerVersion.AutoDetect`).
- Keep `EnsureCreatedAsync()` strictly inside test helpers. Production startup must fail fast when `GetMigrations()` is empty or when `Database:AutoMigrate=false` encounters pending core or plugin migrations, while tolerating future applied migrations in `__EFMigrationsHistory` (`N-1` rolling compatibility).
