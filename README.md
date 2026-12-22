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

### How I worked

I used two Claude sessions with different jobs. One session worked in this repository: it wrote the feature spec, the tests and the code. The other session was an independent reviewer. I asked it to criticise my ideas and the code, not to agree with me. I passed its findings to the first session, and I made the decisions.

Every feature followed the same steps, set up as a Claude Code skill: a spec with acceptance criteria that I approved, then a plan, then tests written first and shown failing, then the code. Inside the repo, a read only reviewer agent checked each feature against its plan as a step of the workflow. A stop hook ran the unit tests every time the AI stopped and made it report any failure. Integration tests I ran myself, or asked the AI to run, before each commit. Every time the AI was wrong and someone corrected it, I recorded it in [docs/ai-log.md](docs/ai-log.md).

I made the design decisions: the scope (Scenario A, backend only), the data model, choosing the least busy technician, and one rule for "the appointment has started" (`start_at <= now`) for both booking and cancelling. When there were options, I chose between them after reading the trade-offs. I also checked things by hand: I ran the API in Docker, checked the database with psql, and broke the architecture test on purpose to see it fail.

### The most useful bug

The concurrency test sends 20 booking requests for the same slot. It must give one 201 and nineteen 409. The reviewer ran the test suite many times and saw it fail once: the losers got 500 after up to 19 seconds. We asked the implementing session to print every status and exception instead of guessing. The cause was a PostgreSQL deadlock (40P01) inside the exclusion constraint check. No double booking happened, but the response was wrong.

There were two options: treat 40P01 like a normal conflict and retry, or remove the cause. I chose to remove the cause. Each insert now takes advisory locks on the bay and then the technician, always in that order, so requests for the same resource take turns. The constraint is still the only guarantee against double booking ([ADR 0002](docs/adr/0002-advisory-locks-against-constraint-deadlocks.md)). After the fix, 20 runs in a row passed, and the test takes under one second. A retry would have hidden the problem.

### When the reviewer was wrong

AI review is not always right. The reviewer once suggested an extra condition in the cancel query and gave a reason for it. The implementing session added it and repeated the reason in four places without checking it. In the next review the reviewer found that the reason was impossible: the service reads the clock once and uses the same value in both checks. We kept the code as an extra safety check and fixed every description. The lesson I took from this: check every reason against the code, whoever gives it.

### What I learned

The database has to own the rule. I put the no-overlap rule in PostgreSQL from the start, as an exclusion constraint, because a check in C# cannot see a second request that runs at the same moment. The constraint is checked inside the transaction, so two bookings for the same bay or technician can never both be saved.

A test that passes once proves very little. The concurrency test passed on my machine, but it deadlocked when we ran the suite many times in a row. Since then I run a concurrency test 20 times before I trust it.

A confident answer is not evidence. Both the AI and the reviewer were wrong at least once, and they sounded just as sure as when they were right. Now I ask for a failing test or a log line before I accept a finding.

If I did it again, I would study each review finding myself before accepting it, not only read the report. I would also run the concurrency tests many times from the first day, not only after something failed.

## Claude Code setup

Minimal configuration under `.claude/` that enforces the workflow
spec → approval → plan + tasks → approval → tests first → implementation → build/test → read-only review → final decision.

- `skills/feature-workflow/SKILL.md`: defines the gates and the rules: stop for explicit approval after the spec and after the plan, write tests before code, never change scope silently, record decisions as ADRs. It names the CLAUDE.md invariant and requires it to be enforced in the database.
- `skills/feature-workflow/templates/feature.md`: one file per feature (`docs/features/<NN>-<slug>.md`) with Spec (numbered ACs), Plan, Tasks and Verification, so scope, progress and evidence live in one place.
- `skills/write-tests/SKILL.md`: the tests each business rule needs (overlap rules, Testcontainers PostgreSQL for the exclusion constraints, a parallel-booking concurrency test), test names tied to AC ids, and anti-patterns to avoid.
- `agents/reviewer.md`: an independent reviewer with only Read, Grep and Glob, so it cannot modify files or run commands. It receives build/test output, checks AC coverage, the invariant, ADRs, layers, errors, idempotency, performance, security and logging, and ends with `REVIEW: PASS` or `REVIEW: FAIL`.
- `settings.json`: allows only the dotnet, docker compose and local git commands the workflow needs; denies force-push and reading `.env` files; registers the Stop hook.
- `hooks/verify-on-stop.sh`: when a solution exists, runs the unit tests (or the build if there is no UnitTests project yet) before Claude may finish, and feeds any failure back so it is reported instead of claimed as done. It skips when no `.sln` exists and does not loop on repeated failures.
