# 02 — Booking API

Status: Spec draft <!-- Spec draft → Spec approved → Plan approved → In progress → In review → Done -->

## Spec

**Requirement (user's words):**
> Feature 02: booking API. Follow docs/system-design.md (booking rules, error table, API) and ADR 0001.
>
> 1. POST /appointments with dealershipId, vehicleId, serviceTypeId and startAt. Check the booking rules in the order the design doc lists them, and return the first failure as ProblemDetails with its error code. Pick candidates: active bays and active technicians at that dealership, technicians must have the required skill. Rank technicians by least booked minutes that day, ties broken by id. Insert the first candidate. On 23P01, try the next one, with a limit on attempts. When nothing works, return 409 no_availability. Copy the price from the service type.
> 2. GET /appointments/{id} and POST /appointments/{id}/cancel, with the rules from the doc.
> 3. GET /dealerships/{id}/availability: free start times for one day, on the 15 minute grid, in the dealership's local time.
> 4. Alternative start times in the 409 response: up to 3, searching at most 7 days ahead.
> 5. A .http file in docs/api/ with a request for every endpoint and every error case, using the demo seed ids. OpenAPI generated from the code.
>
> Booking logic lives in Application; the API layer only maps requests and results. Use TimeProvider for "now". Convert between dealership local time and UTC in one place.
> If time runs short, items 4 and 5 can move to a later feature. Items 1 to 3 and the concurrency test cannot be cut. Do not add an Idempotency-Key in this feature.

**Assumptions:**
- `startAt` in the request is an ISO-8601 instant with an offset (e.g. `2026-12-21T09:00:00Z` or `+07:00`); a value without an offset is a `400`. Responses return UTC instants plus the dealership-local time for readability.
- "Booked minutes that day" = sum of durations of the technician's non-cancelled appointments whose `start_at` falls on the requested day in the dealership's local date.
- Bays have no ranking rule in the doc; candidate bays are taken in id order.
- Candidate order is technicians (ranked) outer, bays (id order) inner; pairs where the bay or technician is already known busy at that interval are skipped before inserting.
- Retry limit on `23P01`: 5 insert attempts per request (constant in Application, recorded in the plan). Exhausting the limit or the candidates → `409 no_availability`.
- Only `23P01` (exclusion violation) triggers a retry. Any other database error is not retried and returns `500` ProblemDetails.
- Under concurrent requests, ranking by least booked minutes is best effort: two requests can read the same counts and pick the same technician. Correctness comes from the exclusion constraints, not from the ranking.
- Availability: a start time is listed when it is in the future, on the grid, `[start, end)` fits in opening hours, and at least one active bay and one active, skilled technician of that dealership are both free for the whole interval. `date` is a local date (`YYYY-MM-DD`); missing/unparseable `date` or `serviceTypeId` → `400`; unknown dealership or service type → `404`; no skilled active technician → `200` with an empty list (per the API table). A past date returns an empty list.
- Alternatives (item 4): the earliest free start times after the requested start, across days, at most 7 days ahead of the requested start; up to 3; empty list if none.
- Cancel of an already-cancelled appointment returns `200` with current state, even if it has started (the "already cancelled" check comes first).
- `404` responses also carry a ProblemDetails body; the doc gives them no `code`, so none is added.

**Out of scope:**
- `Idempotency-Key` on `POST /appointments` (explicitly deferred by the user, although CLAUDE.md lists it; to be done in a later feature).
- Rescheduling, `Completed`/`NoShow` statuses, auth, admin APIs.
- A database constraint tying bay and technician to the same dealership (doc rule 3: application-enforced only).

**Acceptance criteria:**

POST /appointments
- AC-1: Given a free slot, when a valid booking is posted, then `201 Created` with a `Location` header, status `Confirmed`, `end_at = start_at + duration`, and `price` equal to the service type's price at that time.
- AC-2: Given a body with a missing or unparseable field (incl. `startAt` without offset), then `400` ProblemDetails.
- AC-3: Given an unknown dealership, vehicle or service type id, then `404` ProblemDetails.
- AC-4: Given `startAt <= now` (per `TimeProvider`), then `422 start_in_past`.
- AC-5: Given a start not on the dealership-local 15-minute grid, then `422 off_grid_start_time`.
- AC-6: Given `[start, end)` not inside local opening hours, then `422 outside_opening_hours`.
- AC-7: Given a vehicle type not supported by the service type, then `422 vehicle_type_not_supported`.
- AC-8: Given a dealership with no active technician holding the required skill, then `422 service_not_offered`.
- AC-9: Given a request that fails several rules, then only the first failure in the order 400 → 404 → 422 (table order) → 409 is returned. Concrete case: a `startAt` that is both in the past and off the grid returns `422 start_in_past`.
- AC-10: Inactive bays/technicians and technicians without the skill are never assigned (unit + integration).
- AC-11: Technicians are ranked by least booked minutes that local day, ties by id; the booking gets the top-ranked free technician.
- AC-12: A booking never pairs a bay and a technician from different dealerships, nor from a dealership other than the requested one.
- AC-13: Given every candidate busy, then `409 no_availability`.
- AC-14: When an insert fails with `23P01`, the next candidate is tried; after at most 5 attempts the result is `409 no_availability` (unit test with a fake repository).
- AC-14a: When an insert fails with any database error other than `23P01`, it is not retried and the response is `500` ProblemDetails (unit test with a fake repository).
- AC-15 (ADR 0001): 20 requests for a slot with exactly one free bay and technician are released at the same moment (all held at a barrier, then started together). The result is exactly one `201` and nineteen `409 no_availability`, the database holds exactly one non-cancelled appointment for that slot, and at least one request hit `23P01`: each `23P01` retry writes a log entry, and the test counts those entries and asserts the count is ≥ 1. This proves the constraint, not the availability query, decided at least one loser.

Reading and cancelling
- AC-16: GET `/appointments/{id}` returns `200` with the appointment; unknown id → `404`.
- AC-17: POST `/appointments/{id}/cancel` on a future confirmed appointment → `200`, status `Cancelled`, `cancelled_at` set; the slot can then be booked again.
- AC-18: Cancelling an already-cancelled appointment → `200` with unchanged state.
- AC-19: Cancelling an appointment with `start_at < now` → `422 appointment_in_past`; unknown id → `404`.

Availability
- AC-20: GET `/dealerships/{id}/availability?serviceTypeId=&date=` returns the free start times of that local day on the 15-minute grid, in dealership-local time (with offset), excluding past times, times whose interval leaves opening hours, and times with no free bay+technician pair.
- AC-21: Unknown dealership/service type → `404`; missing/invalid query → `400`; no skilled active technician → `200` with an empty list.

Alternatives (item 4, may be deferred)
- AC-22: A `409 no_availability` response includes up to 3 alternative start times, earliest first, all within 7 days of the requested start; empty list if none.

Docs (item 5, may be deferred)
- AC-23: `docs/api/booking.http` has a request for every endpoint and every error-table row, using the demo seed ids.
- AC-24: OpenAPI document is generated from code and served in Development; no hand-written OpenAPI file.

Observability
- AC-26: Every `POST /appointments` writes exactly one structured log line with at least `outcome` (`booked`, `rejected`, `conflict`, `error`), `errorCode` (empty when booked), and `retries` (number of `23P01` retries). A test captures the logs and checks these fields for a success, a `422` and a `409`.

Cross-cutting
- AC-25: All "now" comes from `TimeProvider` (tests use a fake clock); local↔UTC conversion lives in one Application type with its own unit tests, including a DST-observing timezone.

## Plan

_Not started — waits for Spec approval._

## Tasks

_Not started._

## Verification

_Filled in at the end._
