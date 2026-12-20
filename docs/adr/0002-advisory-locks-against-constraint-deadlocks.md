# ADR 0002 — Advisory locks to stop concurrent inserts deadlocking on the exclusion constraints

- **Status:** Accepted
- **Date:** 2026-12-20
- **Relates to:** [ADR 0001](0001-prevent-double-booking.md) (exclusion constraints remain the guarantee)

## Context

ADR 0001 enforces "no overlapping non-cancelled appointment per bay or technician" with two exclusion
constraints. Feature 02's concurrency test (20 parallel bookings for the only free bay and technician)
failed in about 1 run in 6: one `201`, nineteen `500`. Every `500` was PostgreSQL `40P01 deadlock detected`,
raised "while checking exclusion constraint" on `appointment`. The failed inserts ended after 1, 2, … 19 s,
one per `deadlock_timeout` (1 s). The invariant held (one row); the responses were wrong and slow.

Why it happens: an insert first adds its entries to the constraint indexes, then checks for conflicting
entries. If it finds one from a transaction that has not finished, it waits for that transaction. Two
inserts for the same bay or technician can each find the other's unfinished entry and wait for each
other. With two constraints and many concurrent inserts, these waits form cycles, and PostgreSQL breaks
each cycle by aborting one transaction with `40P01`.

A `40P01` is deliberately **not** treated as a retry (Feature 02, AC-14a): if one still happens, it must be
visible as a `500` with an error log.

## Options

| Option | Pros | Cons |
|---|---|---|
| Treat `40P01` like `23P01` (next candidate) | Small change | Deadlocks still happen, each costs up to 1 s or more; hides a real problem; changes AC-14a |
| Lower `deadlock_timeout` | No code change | Server-wide setting; only makes the failure faster |
| `SERIALIZABLE` + retry | No locks to manage | Rejected in ADR 0001 for the same reasons |
| **Advisory locks per bay and per technician, taken in a fixed order before the insert** | No deadlocks between bookings; the loser gets a clean `23P01` immediately after the winner commits | One extra statement and an explicit transaction per insert |

## Decision

Each insert attempt runs in its own transaction and, before inserting, takes:

```sql
SELECT pg_advisory_xact_lock(1, <fold(bay_id)>);        -- bay first
SELECT pg_advisory_xact_lock(2, <fold(technician_id)>); -- technician second
INSERT INTO appointment ...;
COMMIT;  -- or ROLLBACK on 23P01; either way the locks are released
```

- `pg_advisory_xact_lock` locks are released automatically when the transaction ends, so a failed or
  crashed request cannot leave a lock behind.
- **Key namespace.** The two-int form `(namespace, key)` is used: namespace `1` for bays, `2` for
  technicians. A bay and a technician therefore never share a lock, even with the same id.
- **Guid → int.** `fold(id)` takes the 16 bytes of `Guid.ToByteArray()` (a fixed, documented layout), reads
  them as four big-endian 32-bit integers and XORs them (`AdvisoryLockKeys.Fold`). It does not use
  `Guid.GetHashCode()`, so every API instance computes the same key. A pinned-value test guards this.
- **Hash collisions.** Two different ids can fold to the same key. The only effect is that two unrelated
  bookings briefly wait for each other; correctness is unaffected, because the locks never decide whether
  a booking is allowed. With 2³² keys per namespace this is rare.

The exclusion constraints stay exactly as in ADR 0001 and remain the only guarantee of the invariant.
The locks only make conflicting inserts take turns. A loser that waited then inserts, hits `23P01` straight
away (the winner has committed), and the booking service moves on as before.

## Why this does not contradict ADR 0001

ADR 0001 rejected `SELECT … FOR UPDATE` on bay and technician rows because it is "easy to deadlock when
locking two resources in inconsistent order", and because the locks would *be* the protection. Neither
applies here:

1. **Consistent order.** Every transaction takes at most one bay lock, then at most one technician lock, and
   nothing else before inserting. Waits can only go from "holds a bay, wants a technician" to a transaction
   that already holds its technician lock, and that transaction waits for no other lock. There is no way to
   form a cycle, so lock waits cannot deadlock.
2. **No exclusion-constraint waits left.** Two transactions whose rows conflict share a bay or a
   technician, so they cannot hold their locks at the same time. When a transaction reaches the insert,
   no other transaction with a conflicting row is in progress. The constraint check therefore never has
   to wait, which was the source of the deadlocks.
3. **The locks are not the guarantee.** If a future write path forgets the locks, the constraints still
   reject overlaps; the worst outcome is the old deadlock-as-`500`, which is logged and visible.

## Consequences

- Concurrent bookings for the same bay or technician are serialized for the duration of one insert
  (milliseconds). Bookings for different bays and technicians do not wait for each other (tested).
- AC-15 now runs in under 1 s (it took up to 19 s when deadlocks occurred). 20 consecutive runs of the
  full integration suite: no `40P01`.
- **Any future write path that inserts or moves an appointment's time, bay or technician (e.g.
  rescheduling) must take the same locks in the same order.** Cancelling only removes conflicts and needs
  no lock.
- A remaining `40P01` would surface as a `500` with an error log line (`BookingAttempt`, outcome `error`).

## Verification

`tests/Scheduler.IntegrationTests/Scheduling/AdvisoryLockTests.cs` (Feature 02, AC-27):
- A booking in progress (locks held, row inserted, not committed) does not block an insert on a
  different bay and a different technician.
- An insert sharing the bay, or sharing the technician, waits for an advisory lock (seen in `pg_locks`),
  then gets `23P01` with the matching constraint name after the first one commits. Without the locks both
  tests failed ("never waited for an advisory lock").
- Locks for a bay and a technician with the same Guid are independent.
- `fold` is pinned to a fixed value.
