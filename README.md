# Keyloop Unified Service Scheduler

Backend for booking dealership service appointments with real-time bay and technician availability.

## Build, Run, Test
Needs Docker. The .NET 10 SDK is needed only to build and test outside Docker.

From clone to a first booking (bash or Git Bash; PowerShell below):

```sh
git clone https://github.com/Kho1Tr4n/service-scheduler keyloop-service-scheduler && cd keyloop-service-scheduler
docker compose up -d --build        # PostgreSQL + API on http://localhost:8080 (Development, demo data seeded)
curl http://localhost:8080/health   # 200 once the API has migrated the database

# Free start times for an EV battery check at the demo dealership Northside
curl "http://localhost:8080/dealerships/10000000-0000-0000-0000-000000000001/availability?serviceTypeId=40000000-0000-0000-0000-000000000004&date=2027-09-14"

# Book one of them
curl -i -X POST http://localhost:8080/appointments -H "Content-Type: application/json" -d '{
  "dealershipId": "10000000-0000-0000-0000-000000000001",
  "vehicleId": "80000000-0000-0000-0000-000000000002",
  "serviceTypeId": "40000000-0000-0000-0000-000000000004",
  "startAt": "2027-09-14T10:00:00+01:00"
}'
```

In PowerShell, `-d '{...}'` does not work: PowerShell changes the quotes before curl sees them. Put the body
in a file and send the file, and call `curl.exe` (in Windows PowerShell 5.1, `curl` is an alias for `Invoke-WebRequest`):

```powershell
@'
{
  "dealershipId": "10000000-0000-0000-0000-000000000001",
  "vehicleId": "80000000-0000-0000-0000-000000000002",
  "serviceTypeId": "40000000-0000-0000-0000-000000000004",
  "startAt": "2027-09-14T10:00:00+01:00"
}
'@ | Set-Content -Encoding ascii body.json
curl.exe -i -X POST http://localhost:8080/appointments -H "Content-Type: application/json" --data "@body.json"
```

Or skip curl and use the `.http` file below.

The full walkthrough, with every endpoint and every error, is [`docs/api/booking.http`](docs/api/booking.http)
(VS Code REST Client, Visual Studio or Rider). The OpenAPI document is at http://localhost:8080/openapi/v1.json in Development.

Demo data is seeded only into an empty database. `docker compose down -v` removes it, so the next `up` seeds it again.

Tests (need Docker for the integration tests, which start PostgreSQL with Testcontainers):

```sh
dotnet build
dotnet test tests/Scheduler.UnitTests
dotnet test tests/Scheduler.IntegrationTests
```

## API
Endpoints, error codes and check order: [`docs/system-design.md`](docs/system-design.md), section 4 (API).

## AI Collaboration Narrative
_TODO_

## Claude Code setup

Minimal configuration under `.claude/` that enforces the workflow
spec → approval → plan + tasks → approval → tests first → implementation → build/test → read-only review → final decision.

- `skills/feature-workflow/SKILL.md`: defines the gates and the rules: stop for explicit approval after the spec and after the plan, write tests before code, never change scope silently, record decisions as ADRs. It names the CLAUDE.md invariant and requires it to be enforced in the database.
- `skills/feature-workflow/templates/feature.md`: one file per feature (`docs/features/<NN>-<slug>.md`) with Spec (numbered ACs), Plan, Tasks and Verification, so scope, progress and evidence live in one place.
- `skills/write-tests/SKILL.md`: the tests each business rule needs (overlap rules, Testcontainers PostgreSQL for the exclusion constraints, a parallel-booking concurrency test), test names tied to AC ids, and anti-patterns to avoid.
- `agents/reviewer.md`: an independent reviewer with only Read, Grep and Glob, so it cannot modify files or run commands. It receives build/test output, checks AC coverage, the invariant, ADRs, layers, errors, idempotency, performance, security and logging, and ends with `REVIEW: PASS` or `REVIEW: FAIL`.
- `settings.json`: allows only the dotnet, docker compose and local git commands the workflow needs; denies force-push and reading `.env` files; registers the Stop hook.
- `hooks/verify-on-stop.sh`: when a solution exists, runs the unit tests (or the build if there is no UnitTests project yet) before Claude may finish, and feeds any failure back so it is reported instead of claimed as done. It skips when no `.sln` exists and does not loop on repeated failures.
