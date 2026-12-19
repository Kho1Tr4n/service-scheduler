---
name: write-tests
description: Use when writing or reviewing tests for scheduling rules, booking persistence, the appointments API or concurrency in this repo. Defines which tests are required, how they are named, and which anti-patterns to avoid.
---

# Writing tests

Tests come first (CLAUDE.md, working process 2). Write them, run them, see them fail for the
expected reason, then implement.

## Naming

Every test references the acceptance criterion it proves, from the feature file:

```
AC3_BackToBackSlots_DoNotConflict
AC5_ParallelRequestsForSameSlot_ExactlyOneConfirmed
```

A test without an AC id either belongs to another AC or reveals a missing AC — ask.

## Unit tests (`tests/*UnitTests`) — no database, no Docker

Overlap and availability rules, with intervals half-open `[start, end)`:
- Overlapping ranges conflict; partial overlap at either end conflicts.
- Back-to-back slots (`[09:00,10:00)` and `[10:00,11:00)`) do NOT conflict.
- A range fully contained in another (and the reverse) conflicts.
- Cancelled appointments never block a slot.
- Working-hours boundaries: a slot starting exactly at opening and one ending exactly at
  closing are valid; one starting before opening or ending after closing is rejected.
- Technician skill matching: only technicians with the required skill are candidates;
  no qualified technician → no availability.
- Technician selection: the qualified, free technician with the fewest booked minutes that
  day wins; ties are broken by the lowest technician id (deterministic).

Time: inject `TimeProvider` and use `FakeTimeProvider` in tests. All values are UTC.

## Integration tests (`tests/*IntegrationTests`) — Testcontainers PostgreSQL

Use a real PostgreSQL container with the real migrations applied (ADR 0001: the database
enforces the invariant, so only a real database can prove it).
- Inserting two overlapping active appointments for the same **bay** (different technicians)
  fails with SQLSTATE `23P01`.
- Same for the same **technician** (different bays) — a separate test, because these are two
  separate constraints.
- Back-to-back appointments on the same bay and technician both succeed.
- After an appointment is cancelled, a new appointment for the same slot succeeds.
- API: when no bay/technician pair is free, `POST /appointments` returns `409` with a
  ProblemDetails body containing alternative slots.

Isolate data per test (fresh schema/database or cleanup) so tests can run in any order.

## Concurrency test

N parallel booking requests (e.g. N = 10) for a slot with exactly one free bay and one
qualified technician:
- Start all requests together through a gate (`TaskCompletionSource`, `Barrier` or
  `SemaphoreSlim`), then `await Task.WhenAll(...)`.
- Assert: exactly 1 response is a success, N − 1 are `409`, and the database contains exactly
  one non-cancelled appointment for that slot.

## Anti-patterns (do not do these)

| Anti-pattern | Why |
|---|---|
| Mocking the database or using an in-memory provider for constraint tests | Exclusion constraints exist only in PostgreSQL; a mock proves nothing about the invariant |
| `Thread.Sleep` / `Task.Delay` to line up concurrent requests | Timing-dependent and flaky; use a synchronization primitive as the gate |
| Asserting on log text | Logs are not a contract; assert on responses and database state |
| Depending on the current date/time (`DateTime.Now`, `UtcNow`) | Fails on weekends, at midnight or in other time zones; use `TimeProvider` |
| Several unrelated ACs in one test | A failure no longer says which rule broke |
