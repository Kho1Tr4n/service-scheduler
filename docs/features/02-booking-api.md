# 02 — Booking API

Status: In progress <!-- Spec draft → Spec approved → Plan approved → In progress → In review → Done -->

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
- AC-19: Cancelling an appointment with `start_at <= now` (including a start exactly at now; changed 2026-12-20, see note) → `422 appointment_in_past`; unknown id → `404`. Defense in depth: the database update also requires `start_at > now` (the same "now" the service checked), so the writer refuses a started appointment even if a future caller skips the service check or a future change such as rescheduling moves `start_at`. If the writer refuses and the appointment is still `Confirmed`, the result is `422 appointment_in_past`.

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
- AC-28 (added 2026-12-20; suggested by the reviewer, a separate Claude session; approved by the user): Every `POST /appointments/{id}/cancel` writes exactly one structured log line `CancelAttempt` (EventId 2002) with only `appointmentId`, `outcome` (`cancelled`, `already_cancelled`, `rejected`, `error`), `errorCode` (empty unless rejected or error) and `elapsedMs`. No customer data. A test checks the fields for each outcome and that no other fields are logged.

Concurrency (added 2026-12-20 at the user's request, ADR 0002)
- AC-27: Each insert attempt runs in its own transaction and takes advisory locks on the bay, then the technician. A booking in progress does not block an insert on a different bay and a different technician; an insert sharing the bay or the technician waits, then gets `23P01`. A `40P01` is not retried (AC-14a unchanged).

Cross-cutting
- AC-25: All "now" comes from `TimeProvider` (tests use a fake clock); local↔UTC conversion lives in one Application type with its own unit tests, including a DST-observing timezone.

## Plan

**Approach:**
- Application owns all booking logic as plain service classes (`BookingService`, `AvailabilityService`, `AppointmentService`). No MediatR. They return result types (`Success` / `Rejected(code, status)` / `NotFound` / `Conflict(alternatives)`), not exceptions. The API maps each result to an HTTP response.
- Application defines the data-access ports (`ISchedulingReadStore`, `IAppointmentWriter`). Infrastructure implements them with EF Core. The writer turns PostgreSQL `23P01` into a `SlotTakenException` declared in Application. Every other database exception propagates unchanged and becomes a `500` (AC-14a).
- **Writer and the DbContext after `23P01`:** `EfAppointmentWriter` takes an `IDbContextFactory<SchedulerDbContext>` and creates a **new, short-lived context for each insert** (`await using var db = factory.CreateDbContext()`). A failed insert leaves its entity in a context that is disposed right away, so the next candidate is inserted from a clean change tracker. The alternative was detaching the failed entity (or `ChangeTracker.Clear()`) on the shared request-scoped context. I rejected it because the fix depends on remembering the cleanup in every catch path, and `Clear()` would also drop entities the read store tracks in that scope. Registration: `AddDbContextFactory` (scoped lifetime) alongside the existing `AddDbContext`, so other code keeps the scoped context.
- **Advisory locks (ADR 0002, added after T7):** each insert attempt runs in its own transaction and first calls `pg_advisory_xact_lock(1, fold(bayId))`, then `pg_advisory_xact_lock(2, fold(technicianId))`. This stops concurrent inserts deadlocking inside the exclusion-constraint check (`40P01`, found by the T7 test). The constraints stay the guarantee.
- One type, `DealershipCalendar`, does all local↔UTC conversion: grid check, opening hours, "local day → UTC range", and "local grid slots of a day". Nothing else calls `TimeZoneInfo`. "Now" comes only from an injected `TimeProvider` (`TimeProvider.System` in the API, `FakeTimeProvider` in tests).
- Booking flow (`BookingService.BookAsync`):
  1. Load the dealership, vehicle and service type → `NotFound` if any is missing.
  2. Rules in table order: past → grid → opening hours → vehicle type → skill offered.
  3. Load active bays and active skilled technicians of *this* dealership. Then load the non-cancelled appointments that overlap `[start, end)` for those resources, and the technicians' booked minutes for that local day.
  4. Build candidates with `CandidateRanker`, a pure function: technicians ordered by (booked minutes, id), with bays in id order inside each technician, skipping known-busy resources.
  5. Insert the candidates in order. On `SlotTakenException`, log a warning (`BookingSlotTakenRetry`, EventId 2001) and try the next one, up to 5 attempts. The violated constraint (`no_bay_overlap` or `no_technician_overlap`) marks that bay or technician as taken, and later candidates that use it are skipped.
  6. If nothing succeeds → `Conflict`, with alternatives from `AvailabilityService` (searching from start + 15 min, up to start + 7 days, at most 3).
- Dealership pairing (AC-12) holds by construction: bays and technicians are queried by the requested `dealershipId`. Two tests back this up. In the ranker unit test, the read store fakes resources from another dealership and they are never selected. In an integration test, a second dealership has free resources and the first dealership is full, so the result is `409`, not a cross-dealership pair.
- Availability: for each local grid slot of the day, the slot is free if it is in the future, inside opening hours, and has at least one free bay and at least one free skilled technician. It uses a single query for that day's appointments and computes in memory. Implemented with the same `BookingRules` and `ResourceSchedule` as booking, so availability lists exactly what booking would accept at that moment.
- Cancel: an already-cancelled appointment → current state. Otherwise `start_at <= now` → `422 appointment_in_past`; otherwise status becomes `Cancelled` and `cancelled_at` is set to now. The constraint's `WHERE status <> 'Cancelled'` frees the slot. The cancel `UPDATE` is conditional on `status = 'Confirmed' AND start_at > now`. The status condition handles a concurrent cancel; the start condition is defense in depth only (the service passes the same "now" it checked, so today it cannot fail after the service check passed). If the update changes nothing, the stored state decides: `Cancelled` → current state (already cancelled), still `Confirmed` → `422 appointment_in_past`. One `CancelAttempt` log line (EventId 2002) per cancel request (AC-28).
- Logging (AC-26): the `POST /appointments` endpoint reads and deserializes the body itself, so a malformed body is also a result the endpoint handles. It then writes exactly one line, `BookingAttempt` (EventId 2000, Information; Error for `outcome=error`), with these fields only: `outcome`, `errorCode`, `retries`, `dealershipId`, `vehicleId`, `serviceTypeId`, `startAt`, `appointmentId`, `bayId`, `technicianId`, `elapsedMs`. Ids and times only: **no customer name, phone, email, VIN or plate**. The handler never loads the customer, and a test asserts that the seeded customer's name, phone and email do not appear in any captured log entry.
- OpenAPI: `Microsoft.AspNetCore.OpenApi` (`AddOpenApi` / `MapOpenApi`), mapped in Development only. Errors use `AddProblemDetails()` with a `code` extension.

**Affected layers and files:**
- Domain: no change (entities already exist). Possibly `BookingErrorCodes` constants. Domain stays framework-free, and the existing architecture test guards it.
- Application: `Scheduling/DealershipCalendar.cs`, `CandidateRanker.cs`, `BookingService.cs`, `AvailabilityService.cs`, `AppointmentService.cs`, `Results.cs`, `Ports/ISchedulingReadStore.cs`, `Ports/IAppointmentWriter.cs`, `SlotTakenException.cs`, `DependencyInjection.cs`. Gains a package reference to `Microsoft.Extensions.Logging.Abstractions` (allowed outside Domain).
- Infrastructure: `Scheduling/EfSchedulingReadStore.cs`, `EfAppointmentWriter.cs` (a new context per insert from `IDbContextFactory`; the `23P01` translation, checking `PostgresException.SqlState`); registration in `DependencyInjection.cs` (adds `AddDbContextFactory`).
- Api: `Endpoints/AppointmentEndpoints.cs`, `Endpoints/AvailabilityEndpoints.cs`, `Contracts/*.cs` (request/response DTOs), `ProblemResults.cs` (result → ProblemDetails), `BookingLog.cs` (LoggerMessage source-generated). `Program.cs` gets `TimeProvider.System`, `AddProblemDetails`, `AddOpenApi` and the endpoint mapping.
- Tests: UnitTests gains a `Microsoft.Extensions.TimeProvider.Testing` reference, plus `Scheduling/*Tests.cs` with fake ports. IntegrationTests gets `Api/BookingApiTests.cs`, `Api/CancelApiTests.cs`, `Api/AvailabilityApiTests.cs`, `Api/BookingConcurrencyTests.cs`, `Api/BookingLogTests.cs`, a capturing `ILoggerProvider`, and a fake clock injected through `ApiFactory`.
- Docs: `docs/api/booking.http`, a short "Booking flow" in `docs/system-design.md` §6, and the "Still to come" note in ADR 0001 updated to point at the new tests.

**Data / schema changes:** none. No migration. The `no_bay_overlap` and `no_technician_overlap` exclusion constraints from ADR 0001 are untouched and stay the only guarantee of the invariant. The existing `SchemaTests` keep failing the build if they disappear. Booking still inserts directly, so the constraint is the final check on every write. Cancel is an `UPDATE` of status only, so no constraint is relaxed.

**Risks:**
- **AC-15 might not hit `23P01`.** We release all requests at once from a barrier, but scheduling can still serialize them, so the "≥ 1 retry" assertion could occasionally fail. Default (you did not pick an option; this was my recommendation): no test-only delay hook. If the test turns out flaky, I'll report it rather than retry it silently, and we decide then.
- **DST.** Local grid times that don't exist in the gap are skipped. Ambiguous times in the overlap are listed for both offsets, since both are real instants. Unit tests cover this using `Europe/London` on the last Sunday of March and October. (Demo opening hours don't include 01:00–02:00, so in practice this only matters for the calendar logic.)
- **Stale change tracker after `23P01`.** If the writer reused one context, the failed entity would be sent again on every retry, and we would return a wrong `409` while a slot is still free. Fake-based unit tests and AC-15 (one free pair) cannot catch this. Mitigated by a new context per insert, and proven by the T5 integration test on the real writer.
- **Timezone data in the Linux container.** `TimeZoneInfo.FindSystemTimeZoneById` reads the OS tz database. The API runs in `mcr.microsoft.com/dotnet/aspnet:10.0` on Linux, where missing `tzdata` would make every booking fail with `TimeZoneNotFoundException` (a `500`). Unit and integration tests run the API in-process on the dev machine (Windows), so they cannot catch this. Mitigation: after T6, book one real appointment through `docker compose` (T6c); if it fails, add `tzdata` to the Dockerfile.
- **Ranking under contention** is best effort (see Assumptions). Two winners racing for the same technician just cause a retry onto the next candidate.
- **Performance.** Alternatives search scans up to 7 days in memory, one query per day. That's acceptable for this size; noted for the design doc's future work.
- **Logging PII.** Mitigated by logging only explicit id fields, plus the AC-26 absence test.

**Applicable ADRs:** ADR 0001 (exclusion constraints are the guarantee, retry on `23P01` with a bounded number of attempts, `409` with alternatives). No new ADR: there is no MediatR or new infrastructure, and the retry limit of 5 is recorded here.

## Tasks

- [x] T1: `DealershipCalendar`: grid, opening hours, local day ↔ UTC, DST cases; add the `TimeProvider` testing package (AC-5, AC-6, AC-25)
  - Deviation: the `Microsoft.Extensions.TimeProvider.Testing` package is not added yet; `DealershipCalendar` takes no "now", so it moves to T3, where `FakeTimeProvider` is first used.
- [x] T2: Ports, result types, `CandidateRanker`: active only, skill filter, rank by minutes then id, same-dealership only (AC-10, AC-11, AC-12)
  - Note: error codes live in `Application/Scheduling/BookingErrorCodes.cs`, not Domain (the plan said "possibly Domain"; they are API-facing codes). The id tie-break uses .NET `Guid` ordering, done in memory, not PostgreSQL `uuid` ordering.
- [x] T3: `BookingService` rule order and checks with fake ports: 404s, `start_in_past`, grid, hours, vehicle type, `service_not_offered`, first failure wins incl. past+off-grid case, price copied (AC-1, AC-3–AC-9)
  - Note: added `Microsoft.Extensions.TimeProvider.Testing` 10.0.0 (moved here from T1) and `Microsoft.Extensions.Logging.Abstractions` 10.0.0 to Application; both pinned to 10.x after `dotnet add` picked 11.x.
- [x] T4: `BookingService` insert loop: retry only on `SlotTakenException`, limit 5, other errors propagate, `409` when exhausted, retry warning log (AC-13, AC-14, AC-14a)
  - Note: of the 8 new tests, the AC-13 test and the first AC-14a test passed before the loop was written, because the T3 code already behaved that way; the other 6 failed for the expected reason (unhandled `SlotTakenException`).
  - Fix after review (finding from the reviewer, a separate Claude session; fix decided by the user): the loop skipped only the failed pair, so a taken technician could use up all 5 attempts on other bays and return 409 while another technician was free. Now the violated constraint marks the bay or technician as taken and later candidates using it are skipped; unknown constraint names fall back to the next candidate. Constraint names are constants in `Application/Scheduling/ExclusionConstraints.cs`. 3 new tests (technician taken with 6 bays → booked on technician B after 1 retry; bay taken; unknown name).
- [x] T5: Infrastructure read store + writer (new context per insert) with `23P01` translation. Integration tests on the real writer: (a) a real overlap raises `SlotTakenException`; (b) **the same writer instance** then inserts a free slot and succeeds, and exactly one row exists for it; (c) a non-`23P01` error is not turned into `SlotTakenException` (AC-14, AC-14a)
  - Red step: with a writer that reused one context, test (b) failed with `23P01 no_bay_overlap` on the free pair (stale entity resent); it passes with a context per insert.
  - Deviations: the shared `TestDealership` helper now also links both technicians to the skill and the service type to the vehicle type, and exposes `DealershipId`, `SkillId` and `VehicleTypeId` (Feature 01 tests still pass). Added 3 read-store integration tests (dealership, active and skill filters; half-open overlap; cancelled excluded). DI registration of the ports and `AddDbContextFactory` is not exercised by any test until T6.
- [x] T6: API `POST /appointments` + `GET /appointments/{id}`: ProblemDetails mapping, `TimeProvider`; integration tests for every error-table row for booking, plus cross-dealership and inactive/unskilled not assigned (AC-1–AC-13, AC-16)
  - Notes: `AppointmentService` (GET) and `GetDealershipOfBayAsync` on the read store added so responses can show dealership-local times; `BookingResult.Booked` now also carries the dealership. Services are registered in `Program.cs` (no `Application/DependencyInjection.cs`, which would need a DI package in Application). `ApiFactory` gained optional fake clock, log sink and service overrides. Malformed GET id returns 400 (the route takes a string). Red step: all 29 new tests failed with 404 (no endpoints).
- [x] T6b: `BookingAttempt` log line (one per POST, incl. malformed body) with the id-only field list; capturing logger provider; tests for success, `422` and `409` fields and for the absence of customer name/phone/email (AC-26)
  - Red step: 6 tests failed (no log entry). Extra test `BookingErrorTests` (writer throws a non-23P01 error → 500 ProblemDetails, writer called once, one `error` log line with ids): written after a bug was found in review of my own code (the error line had no ids); confirmed red by removing the fix.
- [x] T6c: Smoke check in the Linux container: `docker compose up`, book one demo appointment (Europe/London dealership) and read it back; on `TimeZoneNotFoundException`, add `tzdata` to the runtime stage of the Dockerfile and repeat (AC-1, AC-25)
  - Done manually by the user: POST returned 201 and the GET read back returned 200 with the correct UTC and London local times (see Verification). No Dockerfile change needed.
- [x] T7: Concurrency tests: 20 requests held at a barrier after the availability read → 1×201, 19×409, 1 row, exactly 19 logged `23P01` retries; plus 20 requests released at once → 1×201, 19×409, 1 row (AC-15). Advisory locks against deadlocks, ADR 0002 (AC-27)
  - First attempt (release at once only): passed 5/5 alone, but failed 8/8 in the full suite on the 23P01 assertion. Every loser was rejected by the availability read, so the constraint was never exercised; outcomes (1×201, 19×409, 1 row) held every time.
  - Decision (user, option 1 with changes): two tests in `Api/BookingConcurrencyTests.cs`.
    - `AC15_TwentyRequestsAllPastTheAvailabilityRead_...`: a test-only `ISchedulingReadStore` wrapper (registered via `ConfigureTestServices`; no production change) holds each request after its availability read until all 20 have read, with a 10 s timeout. Asserts all 20 arrived (clear failure message otherwise), 1×201, 19×409, 1 row, and exactly 19 logged `23P01` retries.
    - `AC15_TwentyParallelRequestsReleasedAtOnce_...`: no wrapper; asserts only 1×201, 19×409, 1 row.
  - Checks: full integration suite 5/5 green. Timeout path forced (barrier expecting 21): fails after the wait with "Only 20 of 20 requests reached the availability read within 10 s…", does not hang.
  - **Reopened (the reviewer, a separate Claude session, found a flaky failure and asked for diagnostics, not a retry; approved by the user).** Diagnostics added: on a wrong outcome the test prints every status and body plus errors the API logged. 12 full-suite runs: 10 green, 2 red (run 3: barrier test; run 12: release-at-once test). Both red runs: 1×201 and 19×500, each 500 a PostgreSQL `40P01 deadlock detected` "while checking exclusion constraint" on `appointment`; inserts failed after 1, 2, … 19 s (one victim per `deadlock_timeout` = 1 s). No pool or connection timeouts, so the connection-exhaustion guess is ruled out. Invariant held (1 row).
  - Fix (user decision: option 1 only, ADR 0002): `EfAppointmentWriter` runs each insert in its own transaction and takes `pg_advisory_xact_lock` on the bay, then the technician, in separate key namespaces. `40P01` is still not retried. New `Scheduling/AdvisoryLockTests.cs` (AC-27, 5 tests). Red step: the two shared-resource tests failed without the locks ("never waited for an advisory lock"); the different-resources test passes with or without locks, so it proves only that unrelated bookings share no lock.
  - Result: 20 consecutive full integration-suite runs, 75/75 passed each time, no `40P01` in any output. AC-15 durations over those runs: barrier test 670–988 ms, release-at-once test 479–826 ms (the failing runs before the fix took up to 19 s).
- [x] T8: Cancel: service unit tests + endpoint + integration tests (re-book after cancel, already cancelled, in past, 404); started rule also in the database UPDATE; `CancelAttempt` log line (AC-17, AC-18, AC-19, AC-28)
  - Spec change (user, 2026-12-20): the design doc said an appointment is in the past when `start_at < now`, while booking (AC-4) rejected `startAt <= now`. One rule now for both: started means `start_at <= now`, matching the half-open interval. Design doc (assumptions and error table) and AC-19 updated; the cancel test for a start exactly at now expects `422 appointment_in_past`.
  - Red step: 8 unit tests failed at the `CancelAsync` stub (`NotImplementedException`); 6 integration tests failed (5 API tests with 500, or 409 on re-booking because the cancel never freed the slot; 1 writer test with `NotImplementedException`). The malformed-id test passed already, because the endpoint mapping written for the red step parses the id.
  - Implementation: `AppointmentService.CancelAsync` checks unknown → already cancelled → started (`start_at <= now`) → cancel; `EfAppointmentWriter.CancelAsync` is one conditional `UPDATE ... WHERE status = 'Confirmed'` with no advisory locks (cancelling only frees a slot); if it changes nothing (a concurrent cancel won), the stored state is returned. Unit 79/79, integration 82/82.
  - Review changes (suggested by the reviewer, a separate Claude session; approved by the user): (a) the cancel `UPDATE` also checks `start_at > now`; when it changes nothing and the appointment is still `Confirmed`, the result is `422 appointment_in_past`, not the stored state. Defense in depth only: the service passes the same "now" to the update that it checked, so with today's callers the path "update refused and still `Confirmed`" cannot be reached at all (a concurrent cancel leaves the status `Cancelled` and takes the 200 path); the condition protects against future callers that skip the service check or change `start_at`. (First written as protection against "an appointment that starts between read and update", which cannot happen; corrected in review, see ai-log.) Red first: 1 unit test (got `Cancelled`) and 2 writer tests (start exactly at now, and 15 min after start: the update cancelled them). (b) `CancelAttempt` log line, EventId 2002, fields `appointmentId`, `outcome` (`cancelled`, `already_cancelled`, `rejected`, `error`), `errorCode`, `elapsedMs` only (AC-28); `CancelResult.Cancelled` gained `WasAlreadyCancelled` to tell the first two apart. Red first: 6 `CancelLogTests` with no entry logged.
  - Result: unit 80/80, integration 90/90, 0 skipped, 0 warnings.
- [x] T9: Availability: service unit tests + endpoint + integration tests (AC-20, AC-21)
  - Response (proposed, not objected to): `dealershipId`, `serviceTypeId`, `date`, `timezone`, `startTimes` (dealership-local with offset).
  - Shared with booking, not duplicated (user request): `BookingRules.FirstTimeViolation` (started, grid, opening hours, in table order) and `ResourceSchedule` (active bays, active skilled technicians of this dealership, appointments, pairs via `CandidateRanker`). `BookingService` was refactored to use both; its tests stayed green.
  - Extra tests (user request): `AC20_AvailabilityAndBookingAgree_ForEveryQuarterHourOfTheDay` (96 starts, 5 existing bookings incl. a cancelled one, clock at 08:30: listed ⇔ booked, unlisted ⇔ 422/409); `AC12_AC20_OtherDealershipFreeAt10_ThisDealershipBusy_10IsNotListed`. Mutation check: with the free-pair filter removed from availability, the agreement test failed listing 09:45, 10:00, … (`listed=True, booking=Conflict`); restored.
  - Design doc: new assumption that opening hours never contain a DST switch, and why no test is needed.
  - Red step: 14 unit tests failed at the stub (`NotImplementedException`); 7 API tests failed with 500; 6 API tests (400 cases) passed already because the endpoint parses the query. Result: unit 94/94, integration 103/103.
- [ ] T10: Alternatives in `409` (unit + integration) (AC-22) — *deferrable*
- [x] T11: OpenAPI in Development + `docs/api/booking.http` covering every endpoint and error row with demo ids; design doc §6 and ADR 0001 note (AC-23, AC-24) — *deferrable*
  - Done: OpenAPI in Development only, with the `code` extension and its values on `ProblemDetails` (document transformer `ProblemCodeSchema`); `OpenApiTests` (6). `BookingErrorCodes.All` is a hand-written list; `BookingErrorCodesTests` checks by reflection that it holds exactly the public const codes (red first with `AppointmentInPast` removed from `All`: expected 7, got 6). Red step: 4 document tests failed with 404 before `MapOpenApi`; the `code` test failed (no property) before the transformer. `booking.http` run against compose, see Verification. `appointment_in_past` is not in the file as a request: it cannot be produced through the API (booking only accepts future starts); the file points to `AC19_CancelStartedAppointment_Returns422AppointmentInPast_AndKeepsIt` (user decision, no seed data). README: clone → compose → first booking, with a PowerShell variant (tried with Windows PowerShell 5.1: 201). The ADR 0001 note already pointed at the concurrency tests; unchanged.

AC coverage check: AC-1–AC-14a in T2–T6; AC-15 in T7; AC-16 in T6; AC-17–AC-19 in T8; AC-20–AC-21 in T9; AC-22 in T10; AC-23–AC-24 in T11; AC-25 in T1 (and every service test uses `FakeTimeProvider`); AC-26 in T6b; AC-27 in T7; AC-28 in T8.

## Verification

_In progress; completed at the end._

**Availability check alone is not enough (2026-12-20).** The release-at-once concurrency test was run once with both exclusion constraints (`no_bay_overlap`, `no_technician_overlap`) dropped in the throwaway test container: **20 × 201**, i.e. twenty overlapping bookings for one bay and one technician. With the constraints in place the same test gives 1 × 201 and 19 × 409. This is the evidence for ADR 0001: the application's availability check cannot prevent double-booking under concurrency; the database constraints do.

**Deadlock fix (ADR 0002), 2026-12-20.** Before: 2 of 12 full-suite runs failed with 1 × 201 and 19 × 500 (`40P01`, up to 19 s). After ordered advisory locks: 20 of 20 consecutive full integration-suite runs passed (75/75 each), no `40P01` logged; AC-15 tests take 479–988 ms.

**T6c — timezone data in the Linux container (manual check by the user).** Through `docker compose`, a booking at a summer date, `2027-07-06T07:30:00Z` (08:30 London time, BST), returned `201` from the container. Booking needs `TimeZoneInfo.FindSystemTimeZoneById("Europe/London")`, and the BST offset was applied correctly, so the runtime image has working tzdata. No Dockerfile change was needed. Read back: `GET /appointments/01a29325-ec57-7506-8210-f7de08e73c19` returned `200` with `startAt` `2027-07-06T07:30:00+00:00`, `localStartAt` `2027-07-06T08:30:00+01:00`, status `Confirmed`, price `89.00`. The container converts London summer time correctly in both directions (local → UTC on booking, UTC → local on reading).

**T11 — `docs/api/booking.http` against `docker compose` (2026-12-20).** Stack rebuilt with `docker compose up -d --build` (Development, existing demo volume). Every request in the file was run in order by a curl script that reads the file (variables, `# @name book`, `{{book.response.body.$.id}}`) and compares the status with the `# Expect:` comment. 21 requests, 0 mismatches:

| # | Request | Expected | Actual |
|---|---|---|---|
| 1 | Availability, Northside, EV battery check, 2027-09-14 (08:00–16:00 listed, incl. 10:00) | 200 | 200 |
| 2 | Book 10:00 for customer one's EV (Ana, Bay 1) | 201 | 201 |
| 3 | Read it back | 200 | 200 |
| 4 | Same start for customer two's EV (Ana busy) | 409 `no_availability` | 409 |
| 5 | Availability (08:15–11:45 gone) | 200 | 200 |
| 6 | Cancel | 200 | 200 |
| 7 | Cancel again | 200 | 200 |
| 8 | Availability (10:00 back) | 200 | 200 |
| 9–12 | Invalid JSON; `startAt` without offset; id not a GUID; availability without date | 400 | 400 ×4 |
| 13–16 | Unknown vehicle; unknown appointment (GET, cancel); unknown dealership (availability) | 404 | 404 ×4 |
| 17 | `start_in_past` | 422 | 422 |
| 18 | `off_grid_start_time` | 422 | 422 |
| 19 | `outside_opening_hours` | 422 | 422 |
| 20 | `vehicle_type_not_supported` | 422 | 422 |
| 21 | `service_not_offered` (Riverside, EV) | 422 | 422 |

`422 appointment_in_past` is not a request in the file: it cannot be produced through the API, so the file points to its integration test. Re-run after adding the `code` extension: 21 requests, 0 mismatches; the container's `/openapi/v1.json` lists `code` with all 7 values. The `409` has `alternatives: []` because T10 is not done. `GET /openapi/v1.json` returned `200` from the container.
