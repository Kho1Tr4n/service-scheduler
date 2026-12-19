# ADR 0001 — Prevent double-booking with PostgreSQL exclusion constraints

- **Status:** Accepted
- **Date:** 2026-12-19

## Context

A confirmed appointment reserves one ServiceBay and one qualified Technician for the whole service
duration. Neither resource may hold two active appointments whose time ranges overlap.

Booking requests arrive concurrently, and the API runs as multiple stateless instances. A naive
check-then-insert flow is unsafe:

```
t1  A: query bay 3, 09:00–11:00 → free
t2  B: query bay 3, 09:00–11:00 → free    (A has not inserted yet)
t3  A: insert appointment
t4  B: insert appointment                 → overlapping bookings, both confirmed
```

The brief also describes a synchronous flow: availability is checked *before confirming*, and the
appointment record is created *upon success*. The customer expects an immediate answer.

Time ranges are half-open, `[start, end)`, so back-to-back appointments (`[09:00,10:00)` and
`[10:00,11:00)`) do not conflict.

## Options considered

| Option | Pros | Cons |
|---|---|---|
| Application-level check only | Simple | Race window between check and insert; incorrect under concurrency |
| Message queue, single consumer per resource | Serialises writes; absorbs spikes | Turns booking asynchronous (contradicts confirm-on-request); strict ordering needs a single consumer or partitioning; redelivery requires idempotent handling |
| Redis distributed lock | Fast; works across instances | Extra infrastructure; TTL can expire mid-request; lock and data live in different systems, so the database still does not enforce the rule |
| `SELECT … FOR UPDATE` on bay/technician rows | Well understood | Serialises all bookings for a resource for the whole transaction; easy to deadlock when locking two resources in inconsistent order |
| `SERIALIZABLE` isolation + retry | No schema changes | Aborts can also hit unrelated transactions; every write path must implement retries |
| **Exclusion constraints** | Invariant enforced by the database for every writer; no extra infrastructure; conflicts surface as a specific error code | PostgreSQL-specific; needs the `btree_gist` extension; conflict is detected at insert time, not before |

## Decision

Enforce the invariant in PostgreSQL with two partial exclusion constraints, one per resource:

```sql
CREATE EXTENSION IF NOT EXISTS btree_gist;

ALTER TABLE appointments ADD CONSTRAINT no_bay_overlap
  EXCLUDE USING gist (bay_id WITH =, tstzrange(start_at, end_at, '[)') WITH &&)
  WHERE (status <> 'Cancelled');

ALTER TABLE appointments ADD CONSTRAINT no_technician_overlap
  EXCLUDE USING gist (technician_id WITH =, tstzrange(start_at, end_at, '[)') WITH &&)
  WHERE (status <> 'Cancelled');
```

- Two separate constraints are required: a single combined `(bay_id, technician_id, range)` constraint
  would still allow one technician to be booked in two different bays at the same time.
- Cancellation is a status change, not a delete, so history is kept. The `WHERE` clause frees the slot.

Booking flow:

1. Query availability and build candidate (bay, technician) pairs, ranked by the technician selection rule.
2. Insert the first candidate.
3. On SQLSTATE `23P01` (exclusion violation), another request won the slot: try the next candidate,
   up to a bounded number of attempts.
4. If no candidate succeeds, return `409 Conflict` with the nearest available slots.

The availability query picks the right resources in almost every case. The constraint guarantees
correctness in every case.

## Consequences

- Correct under any number of concurrent requests or API instances.
- Ties the design to PostgreSQL, which is acceptable for this service.
- The insert path must translate `23P01` into a retry or a domain conflict. This is covered by integration tests.
- If write contention becomes high (e.g. a very busy dealership), per-dealership queueing or slot
  holds can be added in front of the constraint without removing it.

## Verification

- Integration test: inserting two overlapping active appointments for the same bay fails with `23P01`.
- Integration test: back-to-back appointments `[09:00,10:00)` and `[10:00,11:00)` both succeed.
- Integration test: a cancelled appointment no longer blocks its slot.
- Concurrency test: N parallel requests for one available bay/technician produce exactly one confirmed booking.
