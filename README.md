# Keyloop Unified Service Scheduler

Backend for booking dealership service appointments with real-time bay and technician availability.

## Build, Run, Test
_TODO_

## API
_TODO_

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
