# Keyloop Unified Service Scheduler — AI working rules

## Context
Technical assessment, Scenario A: appointment scheduler for dealership service departments.
Backend implemented fully (ASP.NET Core, .NET 10, PostgreSQL); client layer stubbed via OpenAPI + `.http` files.

## Non-negotiable invariant
A ServiceBay or a Technician can never hold two non-cancelled appointments whose
`[start_at, end_at)` intervals overlap. This MUST be enforced by the database
(PostgreSQL exclusion constraints), not only by application checks.

## Architecture rules
- Layers: Domain -> Application -> Infrastructure -> Api. Domain has no framework dependencies.
- Keep it proportionate: no MediatR/event bus unless justified in an ADR.
- Times stored as UTC (`timestamptz`); intervals are half-open `[start, end)`.
- Errors returned as RFC 7807 ProblemDetails; booking conflict = 409.
- POST /appointments supports an `Idempotency-Key` header.

## Working process
1. Propose a plan before writing code; wait for approval.
2. Write or update tests for business rules before/with the implementation.
3. Never mark work done without running `dotnet test`.
4. Record notable AI mistakes/corrections in `docs/ai-log.md`.
5. Record architectural decisions in `docs/adr/`.
