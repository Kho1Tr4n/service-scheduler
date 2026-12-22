# 01 — Solution and database foundation

Status: Done <!-- Spec draft → Spec approved → Plan approved → In progress → In review → Done -->

## Spec

**Requirement (user's words):**
> - .NET 10 solution with the 4 projects from CLAUDE.md, plus tests/Scheduler.UnitTests and
>   tests/Scheduler.IntegrationTests.
> - EF Core + Npgsql. Entities and the first migration for the data model in docs/system-design.md.
> - Both exclusion constraints from ADR 0001, written as raw SQL in the migration
>   (EF can't model EXCLUDE). Enable btree_gist in the same migration.
> - Seed data: 1–2 dealerships with bays, technicians and skills, service types,
>   vehicle types, customers and vehicles. Enough to demo a conflict.
> - docker-compose.yml with PostgreSQL and the API. The API applies migrations on startup.
>   `docker compose up` must be the only command a reviewer needs.
> - A /health endpoint that checks the database.
>
> Out of scope: booking logic and the other endpoints (Feature 02).
>
> Tests: integration tests (Testcontainers): overlapping active appointments for the same bay
> fail with 23P01; same for the same technician; back-to-back appointments succeed;
> a cancelled appointment doesn't block its slot.
>
> Don't put secrets in appsettings.json; use environment variables in docker-compose.

**Assumptions:**
- Projects: `src/Scheduler.Domain`, `src/Scheduler.Application`, `src/Scheduler.Infrastructure`, `src/Scheduler.Api`, `tests/Scheduler.UnitTests`, `tests/Scheduler.IntegrationTests`, in one `Scheduler.sln`.
- Table and column names follow docs/system-design.md exactly (singular, snake_case: `appointment`, `bay`, ...). Constraint names are `no_bay_overlap` and `no_technician_overlap`, as in ADR 0001.
- `appointment.status` is stored as text (`Confirmed` | `Cancelled`) with a CHECK constraint, and `end_at > start_at` is a CHECK constraint. Neither adds a column.
- Ids are `uuid`; seed rows use fixed, hard-coded ids so demos and `.http` files can reference them.
- The migration is schema-only. Demo data is seeded on API startup, after migrations, only when the environment is `Development`, and only if the database has no dealerships yet (so restarts don't duplicate it). It contains no appointments. docker-compose.yml sets `ASPNETCORE_ENVIRONMENT=Development`.
- Test framework: xUnit, following the `write-tests` skill. Integration tests use Testcontainers PostgreSQL and the real migration, not `EnsureCreated`. Each test creates the data it needs and does not depend on the demo seed.
- PostgreSQL image: `postgres:17`. The database password is a local development value set as an environment variable in docker-compose.yml only; appsettings.json holds no connection string with a password.
- `/health` returns `200` when the database is reachable and `503` when it isn't (ASP.NET Core health checks).
- Unit tests project exists and builds; it may hold no meaningful tests yet, since there is no booking logic.

**Out of scope:**
- Booking, availability, cancel and read endpoints; booking rules; error codes (Feature 02).
- `.http` examples (Feature 02). Generated OpenAPI (comes with the endpoints).
- A database constraint that bay and technician share a dealership (decided: application only).

**Acceptance criteria:**
- AC-1: Given the repo, when `dotnet build` runs, then the solution with all 6 projects builds, and Domain references no framework packages.
- AC-2: Given an empty PostgreSQL database, when the migration is applied, then every table and column in docs/system-design.md §5 exists, `btree_gist` is enabled, and constraints `no_bay_overlap` and `no_technician_overlap` exist on `appointment`.
- AC-3: Given two `Confirmed` appointments for the same bay and different technicians with overlapping `[start_at, end_at)`, when the second is inserted, then it fails with SQLSTATE `23P01` and constraint `no_bay_overlap`.
- AC-4: Given two `Confirmed` appointments for the same technician and different bays with overlapping intervals, when the second is inserted, then it fails with SQLSTATE `23P01` and constraint `no_technician_overlap`.
- AC-5: Given appointments `[09:00,10:00)` and `[10:00,11:00)` for the same bay and technician, when both are inserted, then both succeed.
- AC-6: Given a `Cancelled` appointment, when a `Confirmed` appointment overlapping it on the same bay and technician is inserted, then it succeeds.
- AC-7: Given two `Confirmed` appointments with overlapping intervals on different bays and different technicians, when both are inserted, then both succeed.
- AC-8: Given the API started in `Development` against an empty migrated database, then the seed contains at least 1 dealership with ≥2 bays, ≥2 technicians with skills, service types with vehicle-type links, and customers with vehicles; and at least one service type has exactly one qualified technician at a dealership, so a conflict can be demonstrated. Starting the API a second time adds no duplicate rows. Outside `Development`, nothing is seeded.
- AC-9: Given the API started against a reachable database, when `GET /health` is called, then it returns `200`; given an unreachable database, it returns `503`.
- AC-10: Given a fresh clone, when `docker compose up` runs, then PostgreSQL starts, the API applies migrations on startup and `GET /health` returns `200`. (Checked manually; recorded in Verification.)
- AC-11: Given the repo, then no appsettings file contains a database password.

## Plan

**Approach:**
- Plain entity classes in Domain; all mapping in Infrastructure with the EF Fluent API (explicit `ToTable("appointment")` etc. and snake_case column names via `EFCore.NamingConventions`). `AppointmentStatus` is an enum stored as text.
- One migration, `InitialSchema`, generated by `dotnet ef` (local tool manifest), `btree_gist` (`HasPostgresExtension`) and the two CHECK constraints (`HasCheckConstraint`) are in the EF model, so the model snapshot knows them. Only the two `EXCLUDE` constraints from ADR 0001, which EF cannot model, are added by hand with `migrationBuilder.Sql(...)`; `Down` drops them.
- Tests first for the constraints: the schema migration lands first, the AC-3/AC-4 tests are written and fail (no constraint yet), then the raw SQL is added and they pass.
- API startup: `Database.MigrateAsync()`, then `DemoSeeder.SeedAsync()` only if `IsDevelopment()` and `dealership` is empty. Health: `AddHealthChecks().AddDbContextCheck<SchedulerDbContext>()` mapped to `/health` (healthy → 200, unhealthy → 503).
- Connection string read from `ConnectionStrings__Scheduler` (environment variable). appsettings.json has no connection string.
- Integration tests: one PostgreSQL Testcontainer per test collection (`postgres:17`), migrated once with the real migration. Each test inserts its own dealership, bays, technicians, etc. with new GUIDs, so tests don't share rows and can run in any order without cleanup. API-level tests use `WebApplicationFactory<Program>` pointed at the container. Fixed UTC instants (e.g. 2030-01-07) are used; no clock is read.
- Constraint violations are asserted as `DbUpdateException` whose inner `PostgresException` has `SqlState == "23P01"` and the expected `ConstraintName`.

**Affected layers and files:**
- Domain: `Dealership`, `Bay`, `Technician`, `Skill`, `TechnicianSkill`, `VehicleType`, `ServiceType`, `ServiceTypeVehicleType`, `Customer`, `Vehicle`, `Appointment`, `AppointmentStatus`. No package references.
- Application: empty project (referenced by Api; booking logic comes in Feature 02).
- Infrastructure: `Persistence/SchedulerDbContext.cs`, `Persistence/Configurations/*.cs`, `Persistence/Migrations/*_InitialSchema.cs`, `Persistence/DemoSeeder.cs`, `DependencyInjection.cs`. Packages: `Npgsql.EntityFrameworkCore.PostgreSQL`, `EFCore.NamingConventions`, `Microsoft.EntityFrameworkCore.Design`.
- Api: `Program.cs` (DI, migrate, seed, `/health`), `appsettings.json` (logging only), `Dockerfile`. Package: `Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore`.
- Root: `Scheduler.sln`, `docker-compose.yml`, `.dockerignore`, `dotnet-tools.json`, `Directory.Build.props` (net10.0, nullable, warnings as errors).
- Tests: `tests/Scheduler.UnitTests` (architecture and config checks), `tests/Scheduler.IntegrationTests` (`PostgresFixture`, schema, constraint, seed and health tests). Packages: xUnit, `Testcontainers.PostgreSql`, `Microsoft.AspNetCore.Mvc.Testing`.

**Data / schema changes:** Migration `InitialSchema` creates all 11 tables from docs/system-design.md §5, enables `btree_gist`, and adds `no_bay_overlap` and `no_technician_overlap` exactly as in ADR 0001 (`WHERE (status <> 'Cancelled')`), plus CHECK constraints on `status` and `end_at > start_at`. No seed data in the migration.

**Risks:**
- Migrate-on-startup with several API instances can race. Acceptable here (one instance in docker-compose); production would run migrations as a separate step. Noted for Future Work.
- EF's model snapshot doesn't know about the raw-SQL constraints; a later migration that rebuilds `appointment` could drop them. Mitigated by the AC-2 schema test, which fails if they disappear.
- Testcontainers needs Docker running on the machine and in CI.
- The constraint SQL uses the literal string `'Cancelled'`; renaming the `AppointmentStatus.Cancelled` enum member (stored as text) would break it silently. AC-6 catches it.
- The API container must wait for PostgreSQL: docker-compose uses a `pg_isready` healthcheck with `depends_on: condition: service_healthy`.

**Applicable ADRs:** ADR 0001 (exclusion constraints; this feature creates them and proves them with integration tests). No new ADR: migrate-on-startup and Development-only seeding are local-demo conveniences, recorded as risks above.

## Tasks

- [x] T1: Create solution, 6 projects, references (Api → Application, Infrastructure; Infrastructure → Application → Domain; tests → as needed), `Directory.Build.props`. Unit test: Domain assembly references no `Microsoft.*`/third-party assemblies. (AC-1)
- [x] T2: Domain entities, `SchedulerDbContext`, Fluent configurations, `InitialSchema` migration (tables, CHECK constraints, `btree_gist`, no exclusion constraints yet). `PostgresFixture`. Integration test for tables, columns, extension and both constraint names — the constraint-name part fails until T3. Switch the AC-1 test to `typeof(Appointment).Assembly`. (AC-1, AC-2)
  - Deviation: the exclusion-constraint check (`AC2_Migration_CreatesBothExclusionConstraintsOnAppointment`) is committed with `Skip = "Exclusion constraints are added in T3"` instead of failing, so no red test is committed. T3 removes the skip.
  - Deviation: there is no `Persistence/Configurations/` folder; all Fluent mapping is inline in `SchedulerDbContext.OnModelCreating`, which is short enough for 11 tables. Two files not in the plan were added: `SchedulerDbContextOptions.cs` (one place that configures Npgsql and snake_case, shared by the API, `dotnet ef` and tests) and `DesignTimeDbContextFactory.cs` (lets `dotnet ef` build the model without a connection or password). Found by the reviewer agent (finding 1).
- [x] T3: Write constraint tests AC-3, AC-4, AC-5, AC-6, AC-7; remove the `Skip` from `AC2_Migration_CreatesBothExclusionConstraintsOnAppointment`; confirm AC-3/AC-4 fail (and AC-2's constraint check), and paste that failing output into Verification. Add the `EXCLUDE` constraints as raw SQL to the migration; all pass. (AC-2, AC-3, AC-4, AC-5, AC-6, AC-7)
- [x] T4: Api startup: config from `ConnectionStrings__Scheduler`, migrate on startup, `/health` with DB check. Integration tests: 200 against the container, 503 against an unreachable port, using a short connection timeout (`Timeout=2`) so the test does not hang. (AC-9)
  - Deviation: the 503 test does not use an unreachable port. The API migrates on startup, so it cannot start without a database; the test starts a dedicated container, starts the API, stops the container, then calls `/health`. `Timeout=2` is kept. The 200 test runs in environment `Testing` so the demo seed never writes into the shared test database.
- [x] T5: `DemoSeeder` (2 dealerships; one service type with exactly one qualified technician at a dealership), run on startup in Development when empty. Integration tests: seed present in Development, no duplicates after a second start, nothing seeded in Production. (AC-8)
  - Deviation: `DemoSeeder` is split into `DemoData` (fixed ids and rows) and `DatabaseInitializer` (migrate, then seed if Development and no dealerships). Seed tests each create their own empty database in the shared container (`PostgresFixture.CreateEmptyDatabaseAsync`), because the seed only runs on an empty database. The seed also includes one inactive bay and one inactive technician (who holds the EV skill), so Feature 02 can show they are not candidates.
- [x] T6: `Dockerfile`, `.dockerignore`, `docker-compose.yml` (postgres with healthcheck; API with `ASPNETCORE_ENVIRONMENT=Development` and `ConnectionStrings__Scheduler`). Unit test: no `appsettings*.json` contains `Password=`. Manual check: `docker compose up` from a clean state, then `GET /health` → 200; output recorded in Verification. (AC-10, AC-11)
  - Addition (requested): `restart: on-failure` on the API service, because the API exits if it cannot reach the database at startup.
  - Deviation: the PostgreSQL port is not published to the host (only the API on 8080), so it cannot clash with a local PostgreSQL. The password defaults to a local development value and can be overridden with `POSTGRES_PASSWORD`.

## Verification

### Manual check by the user, 2026-12-20
- `docker compose up -d --build` from a clean state: db healthy, api started,
  `GET /health` returned Healthy.
- psql: an EV battery check for Ana in Bay 1, 09:00 to 11:00, was accepted. A second one for
  Ana in Bay 2, 10:00 to 12:00, was rejected by `no_technician_overlap`.

### T3: failing run before the exclusion constraints existed

`dotnet test tests/Scheduler.IntegrationTests`, after writing the AC-3 to AC-7 tests and removing the Skip from the AC-2 constraint check, before adding the `EXCLUDE` SQL. AC-5, AC-6 and AC-7 passed in this run because nothing blocks anything without the constraints; they become meaningful once the constraints exist.

```
  Failed Scheduler.IntegrationTests.Persistence.SchemaTests.AC2_Migration_CreatesBothExclusionConstraintsOnAppointment [9 ms]
  Error Message:
   Assert.Equal() Failure: Collections differ
                                           ↓ (pos 0)
Expected: string[]                        ["no_bay_overlap", "no_technician_overlap"]
Actual:   OrderedIterator<string, string> []
  Stack Trace:
--- End of stack trace from previous location ---
  Failed Scheduler.IntegrationTests.Persistence.ExclusionConstraintTests.AC4_OverlappingAppointmentsForSameTechnician_DifferentBays_FailWithNoTechnicianOverlap [14 ms]
  Error Message:
   Assert.Throws() Failure: No exception was thrown
Expected: typeof(Microsoft.EntityFrameworkCore.DbUpdateException)
  Stack Trace:
--- End of stack trace from previous location ---
  Failed Scheduler.IntegrationTests.Persistence.ExclusionConstraintTests.AC3_OverlappingAppointmentsOnSameBay_DifferentTechnicians_FailWithNoBayOverlap [13 ms]
  Error Message:
   Assert.Throws() Failure: No exception was thrown
Expected: typeof(Microsoft.EntityFrameworkCore.DbUpdateException)
  Stack Trace:
--- End of stack trace from previous location ---
Failed!  - Failed:     3, Passed:    17, Skipped:     0, Total:    20, Duration: 976 ms - Scheduler.IntegrationTests.dll (net10.0)
```

After adding the constraints: unit 1 passed / 0 failed; integration 20 passed / 0 failed / 0 skipped.

### T6: manual `docker compose up` check (AC-10), 2026-12-20

From a clean state (`docker compose down -v`, then `docker compose up -d --build`):
- `db` healthy, then `api` started; API log: `Applying migration '20261220064210_InitialSchema'`, `Now listening on: http://[::]:8080`. (One `fail:` log line before it is EF Core querying `__EFMigrationsHistory` before it exists; expected on a new database.)
- `GET http://localhost:8080/health` → `200 Healthy` about 4 s after the API started.
- Database: 2 dealerships, 5 bays, 5 technicians, 4 vehicles; exclusion constraints `no_bay_overlap`, `no_technician_overlap`.
- `docker compose restart api` → still `Healthy`, still 2 dealerships (no duplicate seed).
- `restart: on-failure`: with `db` stopped, the API exited at startup and was restarted by Docker; after `db` started again, `/health` → `200` within about 10 s (restart count 2).
- Stack removed afterwards with `docker compose down -v`.

After T6: build 0 warnings / 0 errors; unit 2 passed / 0 failed / 0 skipped; integration 25 passed / 0 failed / 0 skipped.

### Final verification and review, 2026-12-20

- Commands run (after review fixes): `dotnet build`; `dotnet test` (both projects).
- Results: build 0 warnings / 0 errors; unit 2 passed / 0 failed / 0 skipped; integration 25 passed / 0 failed / 0 skipped.
- Verdict of the reviewer agent: **REVIEW: PASS** (1 warning, 5 nits).
- Findings fixed: 1 (unrecorded deviation, now under T2), 2 (status), 3 (Verification placeholder), 4 (AC-8 seed test also asserts customers).
- Findings not fixed (user's decision): 5 (back-to-back only tested earlier-slot-first; `[)` bounds make the reverse order equivalent), 6 (literal `'Cancelled'` in the constraint SQL; already a recorded risk, caught by AC-6).
- Also updated: ADR 0001 Verification section now lists the tests that exist (constraint names, AC-6, AC-7 control case) and what remains for Feature 02.

**Not covered by the reviewer agent:**
- AC-10 (`docker compose up` from a clean state): the reviewer agent cannot run commands and relied only on the manual record above. It was checked by the user, not by the reviewer agent.
- Files the reviewer agent did not read: `Dockerfile`, `.dockerignore`, `Directory.Build.props`, `src/Scheduler.Domain/Entities.cs`, `src/Scheduler.Infrastructure/Persistence/DemoData.cs`, `tests/Scheduler.IntegrationTests/Infrastructure/PostgresFixture.cs`, `ApiFactory.cs`, `TestData.cs`, `src/Scheduler.Api/appsettings.json`, `docs/system-design.md` §5, `docs/ai-log.md`. Its check that columns match §5 rests only on the expected lists in `SchemaTests.cs`. The user reviewed these files during each task.

**Open issues:** none blocking. Carried to Feature 02: concurrency test (ADR 0001) and translating `23P01` into a retry or `409`. Carried to Future Work: run migrations as a separate deployment step when there is more than one API instance.
