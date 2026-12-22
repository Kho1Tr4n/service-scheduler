# System Design — Unified Service Scheduler (Scenario A)

## 1. Problem & Scope
A dealership service department needs to book service appointments for customer vehicles. Each appointment needs a free service bay and a free technician with the right skill for the whole duration. Two appointments must never hold the same bay or technician at the same time.

This is Scenario A of the assessment. The backend is implemented: ASP.NET Core on .NET 10 with PostgreSQL. There is no frontend; clients use the generated OpenAPI document and [`docs/api/booking.http`](api/booking.http).

## 2. Assumptions
- One service type, one bay, one technician and one vehicle per appointment.
- Technicians work all opening hours; no shifts or leave.
- Bookings only in the future and inside the dealership's opening hours.
- Times stored in UTC; each dealership has its own timezone.
- Any bay can handle any service type.
- No authentication; vehicle ownership verification is out of scope.
- Reference data (dealerships, bays, technicians, skills, service types) is seeded; no admin API.
- Customers and vehicles are also seeded; there is no API to create them.
- Opening hours are the same every day; closed days are future work.
- Opening hours never contain a daylight-saving switch (in practice switches happen at night, e.g. 01:00–02:00 in the UK). So a 23- or 25-hour local day does not change the slots: the grid inside opening hours is the same as on any other day, only the UTC offset differs. No availability or booking test is needed for this case, because with real opening hours it cannot occur; the calendar logic that would handle it (skipping non-existent local times, listing repeated ones once per offset) already has its own unit tests in `DealershipCalendarTests`. Nothing enforces this assumption in the data yet: a dealership with hours across a switch would get those calendar rules, untested end to end.
- The 15-minute grid is aligned to the dealership's local time (:00, :15, :30, :45), and opening and closing times are on the grid.
- An appointment has started once `start_at <= now`: the interval is half-open `[start_at, end_at)`, so the start instant belongs to the appointment. The same rule applies to booking (a start at or before now is `start_in_past`) and to cancelling. An appointment that has started cannot be cancelled, because the vehicle is in the bay.
- A single currency is used for all prices.
- Appointment statuses `Completed` and `NoShow` are out of scope.

## 3. Architecture Diagram
```mermaid
flowchart TD
    Client[HTTP client] --> Api
    Api["Api<br/>endpoints, ProblemDetails, logging, /health"] --> Application
    Api --> Infrastructure
    Application["Application<br/>BookingService, AvailabilityService, AppointmentService"] --> Domain
    Infrastructure["Infrastructure<br/>EF Core DbContext, read store, EfAppointmentWriter"] --> Application
    Domain["Domain<br/>entities, no framework dependencies"]
    Infrastructure --> DB[("PostgreSQL<br/>exclusion constraints")]
```

Arrows show project references. Application defines the ports (read store, writer); Infrastructure implements them. An architecture test checks that Domain references no framework assemblies.

## 4. Components
- **Api:** maps HTTP requests to service calls and results to responses, writes the log lines, applies migrations on startup and seeds demo data in Development.
- **Application:** all booking logic as plain service classes, with no MediatR: `BookingService`, `AvailabilityService`, `AppointmentService`, plus `BookingRules` and `ResourceSchedule`. They return result types, not exceptions. "Now" comes from `TimeProvider`.
- **Domain:** plain entity classes.
- **Infrastructure:** EF Core mapping, migrations, the read store and `EfAppointmentWriter`, which turns `23P01` into `SlotTakenException`.

### API
| Method | Path | Purpose |
|---|---|---|
| GET | `/dealerships/{id}/availability?serviceTypeId=&date=` | Free slots for that day; `200` with an empty list if no active technician has the required skill |
| POST | `/appointments` | Book an appointment for a `dealershipId`, `vehicleId`, `serviceTypeId` and start time: `201 Created`, or an error from the table below |
| GET | `/appointments/{id}` | Read one appointment |
| POST | `/appointments/{id}/cancel` | Soft cancel; frees the slot. Already cancelled → `200` with current state; past appointment → `422` `appointment_in_past` |

- `date` is interpreted in the dealership's timezone.
- A slot is a start time on a 15-minute grid. The client does not choose a bay or technician; they are assigned at booking.
- Availability does not take a vehicle. A listed start can still give `422` `vehicle_type_not_supported` at booking time; vehicle checks belong to booking.
- Availability is a snapshot. A listed start can be taken before the customer books it, and then booking returns `409`. The exclusion constraints (ADR 0001) are what make that safe.

#### Errors
Every error is an RFC 7807 ProblemDetails response with a machine-readable `code`.

| Status | Code | When |
|---|---|---|
| `400` | | Malformed request (missing or unparseable fields) |
| `404` | | Unknown id (dealership, vehicle, service type, appointment) |
| `422` | `start_in_past` | Booking start time is not in the future (`start_at <= now`) |
| `422` | `off_grid_start_time` | Start time is not on the 15-minute grid |
| `422` | `outside_opening_hours` | `[start_at, end_at)` is not inside the dealership's opening hours |
| `422` | `vehicle_type_not_supported` | The vehicle's type is not supported by the service type |
| `422` | `service_not_offered` | The dealership has no active technician with the required skill |
| `409` | `no_availability` | No free bay and technician pair at the requested start; no alternative start times yet ([Future Work](#12-future-work)) |
| `422` | `appointment_in_past` | Cancelling an appointment that has already started (`start_at <= now`) |

Checks run in a fixed order and only the first failure is returned: `400`, then `404`, then the `422` rules in the order of the table, then `409`.

The `409 no_availability` response has no alternative start times yet; see [Future Work](#12-future-work). Its body already has an `alternatives` field, which is always an empty list for now, so the response shape will not change when T10 is added. Inactive bays and technicians are not candidates; they never produce an error of their own.

No OpenAPI file is written by hand. The document is generated from the endpoints and served in Development only, at `/openapi/v1.json`; every operation lists its status codes, with errors as `application/problem+json` ProblemDetails. The `ProblemDetails` schema has the `code` extension with every code in this table as its values (added by a document transformer, `ProblemCodeSchema`).

[`docs/api/booking.http`](api/booking.http) has a request for every endpoint and every row of this table, using the demo seed ids, ordered as a walkthrough: availability, book, read back, book the same slot again (`409`), cancel, availability again.

### Booking rules
1. The start time is in the future, on the 15-minute grid, and `[start_at, end_at)` falls inside the dealership's opening hours.
2. The vehicle's type must be supported by the service type (`service_type_vehicle_type`); otherwise `422` `vehicle_type_not_supported`.
3. The system picks the bay and technician, always from the requested dealership. This is enforced in the application, with a test; there is no database constraint for now.
4. Only active bays and active technicians are candidates.
5. Technicians without the service type's required skill are never candidates. If the dealership has no active technician with that skill, booking returns `422` with code `service_not_offered`.
6. A bay or technician never holds two overlapping non-cancelled appointments (database exclusion constraints, [ADR 0001](adr/0001-prevent-double-booking.md)). If no bay and technician pair is free, the response is `409`, with no alternative start times yet ([Future Work](#12-future-work)).
7. `price` is copied from `service_type.price` when the appointment is booked.

## 5. Data Model
```mermaid
erDiagram
    dealership ||--o{ bay : has
    dealership ||--o{ technician : employs
    technician ||--o{ technician_skill : has
    skill ||--o{ technician_skill : "held by"
    skill ||--o{ service_type : "required by"
    service_type ||--o{ service_type_vehicle_type : "applies to"
    vehicle_type ||--o{ service_type_vehicle_type : supports
    customer ||--o{ vehicle : owns
    vehicle_type ||--o{ vehicle : classifies
    vehicle ||--o{ appointment : "booked for"
    service_type ||--o{ appointment : "performed in"
    bay ||--o{ appointment : hosts
    technician ||--o{ appointment : "assigned to"

    dealership {
        uuid id PK
        text name
        text phone
        text timezone
        time opening_time
        time closing_time
    }
    bay {
        uuid id PK
        uuid dealership_id FK
        text name
        bool is_active
    }
    technician {
        uuid id PK
        uuid dealership_id FK
        text name
        text phone
        bool is_active
    }
    skill {
        uuid id PK
        text name
        text description
    }
    technician_skill {
        uuid technician_id PK,FK
        uuid skill_id PK,FK
    }
    vehicle_type {
        uuid id PK
        text name
        text description
    }
    service_type {
        uuid id PK
        text name
        text description
        int duration_minutes
        uuid required_skill_id FK
        numeric price
    }
    service_type_vehicle_type {
        uuid service_type_id PK,FK
        uuid vehicle_type_id PK,FK
    }
    customer {
        uuid id PK
        text name
        text phone
        text email
    }
    vehicle {
        uuid id PK
        uuid customer_id FK
        uuid vehicle_type_id FK
        text vin
        text plate
        text make
        text model
    }
    appointment {
        uuid id PK
        uuid vehicle_id FK
        uuid service_type_id FK
        uuid bay_id FK
        uuid technician_id FK
        timestamptz start_at
        timestamptz end_at
        numeric price
        text status
        timestamptz created_at
        timestamptz cancelled_at
    }
```

| Table | Purpose |
|---|---|
| `dealership` | A service location, with its timezone and daily opening hours. |
| `bay` | A physical service bay at a dealership; inactive bays are not bookable. |
| `technician` | A technician who works at a dealership; inactive technicians are not bookable. |
| `skill` | A qualification that a service type may require. |
| `technician_skill` | Which skills each technician holds. |
| `vehicle_type` | A category of vehicle, used to check which service types apply. |
| `service_type` | A bookable service: its duration, list price and required skill. |
| `service_type_vehicle_type` | Which vehicle types each service type can be performed on. |
| `customer` | A vehicle owner's contact details. |
| `vehicle` | A customer's vehicle and its type. |
| `appointment` | A booking that pairs a vehicle, service type, bay and technician over `[start_at, end_at)`. |

Notes:
- The customer and dealership of an appointment are derived from its vehicle and bay; they are not stored on `appointment`.
- `end_at = start_at + service_type.duration_minutes`. It is stored because the exclusion constraints need it (see [ADR 0001](adr/0001-prevent-double-booking.md)).
- Both `price` columns are `numeric(12,2)`. `appointment.price` is copied from `service_type.price` at booking time. `status` is `Confirmed` or `Cancelled`.
- Bays and technicians are independent resources, paired only per appointment.

## 6. Data Flow (booking request)
1. `POST /appointments`: the endpoint parses the body (`400` on bad input) and calls `BookingService`. It does no booking logic itself.
2. `BookingService` loads the dealership, vehicle and service type (`404`), then checks the time rules in `BookingRules` and the vehicle type (`422`, in error-table order).
3. `ResourceSchedule` loads the dealership's active bays, active technicians with the required skill and that day's appointments (`422 service_not_offered` if there is no such technician), and ranks the free bay and technician pairs: technician with the fewest booked minutes that local day first, ties by id.
4. `EfAppointmentWriter` inserts the first pair in its own transaction, after advisory locks on the bay and then the technician ([ADR 0002](adr/0002-advisory-locks-against-constraint-deadlocks.md)). The exclusion constraints decide ([ADR 0001](adr/0001-prevent-double-booking.md)): on `23P01` the next pair that avoids the taken bay or technician is tried, at most 5 attempts.
5. `201` with the appointment, its price copied from the service type; `409 no_availability` when no pair is left. One structured log line is written per request.

`GET /dealerships/{id}/availability` uses the same `BookingRules` and `ResourceSchedule`, so a listed start is bookable at the moment it is listed.

## 7. Concurrency & Consistency
- **Exclusion constraints** (`no_bay_overlap`, `no_technician_overlap`) are the guarantee: PostgreSQL rejects any non-cancelled appointment whose `[start_at, end_at)` overlaps another on the same bay or technician. See [ADR 0001](adr/0001-prevent-double-booking.md).
- **Advisory locks:** each insert runs in its own transaction and first takes `pg_advisory_xact_lock` on the bay, then on the technician. Requests for the same resource wait in turn instead of deadlocking (`40P01`) inside the constraint check. The locks are not the guarantee. See [ADR 0002](adr/0002-advisory-locks-against-constraint-deadlocks.md).
- **Retry rule:** only `23P01` is retried. The next candidate that avoids the taken bay or technician is tried, at most 5 attempts in total, then `409 no_availability`. Every other database error, including `40P01`, gives `500`.
- Each insert uses a new `DbContext`, so a failed insert leaves no tracked entity behind for the next attempt.
- Cancel is one conditional `UPDATE` and takes no advisory locks, because it only frees a slot.

## 8. Technology Choices
- ASP.NET Core minimal APIs on .NET 10.
- PostgreSQL 17, chosen for exclusion constraints over `tstzrange` (with `btree_gist`).
- EF Core with Npgsql and `EFCore.NamingConventions` (snake_case); Fluent mapping in Infrastructure only.
- Built-in OpenAPI generation (`Microsoft.AspNetCore.OpenApi`), served in Development.
- Tests: xUnit; Testcontainers for integration tests against a real PostgreSQL; `FakeTimeProvider` for time.
- Docker Compose for local run: PostgreSQL with a health check and the API.

## 9. Scalability, Performance, Reliability
- The constraints hold with any number of API instances, because the database decides.
- Migrations run on API startup. With more than one instance this can race; see Future Work.
- `GET /health` returns `200` when the database is reachable and `503` when it is not. In Docker Compose the API waits for a healthy database and restarts on failure.
- The concurrency tests send 20 requests for one slot and expect one `201` and nineteen `409`. After the advisory locks, 20 consecutive full integration-suite runs passed, with these tests under one second.

## 10. Observability
Structured log lines with fixed fields. Ids, times and outcomes only: no customer name, phone, email, VIN or plate. Tests check the fields and that no customer data appears.

| Event | EventId | When | Fields |
|---|---|---|---|
| `BookingAttempt` | 2000 | Once per `POST /appointments`, including a malformed body | `outcome` (`booked`, `rejected`, `conflict`, `error`), `errorCode`, `retries`, `dealershipId`, `vehicleId`, `serviceTypeId`, `startAt`, `appointmentId`, `bayId`, `technicianId`, `elapsedMs` |
| `BookingSlotTakenRetry` | 2001 | Warning on each `23P01` retry | constraint, `bayId`, `technicianId`, `startAt`, `dealershipId`, attempt |
| `CancelAttempt` | 2002 | Once per `POST /appointments/{id}/cancel` | `appointmentId`, `outcome` (`cancelled`, `already_cancelled`, `rejected`, `error`), `errorCode`, `elapsedMs` |

Level is Information, or Error when `outcome` is `error`.

## 11. Use of GenAI in the Design Phase
Claude helped with specs, tests and code, and an independent Claude session reviewed the design and the code. I made the decisions. Corrections are recorded in [`docs/ai-log.md`](ai-log.md). The full account is in the [AI Collaboration Narrative](../README.md#ai-collaboration-narrative).

## 12. Future Work
- `Idempotency-Key` on `POST /appointments`. Without it, a client that retries after a timeout can book a second appointment, because the constraints stop overlapping resources, not repeated requests. Deferred to keep the scope on booking correctness.
- Alternative start times in the `409` response (Feature 02, T10). The plan is up to 3 start times within the next 7 days, searched in memory with one query per day, which is acceptable at this size.
- Run migrations as a separate deploy step when there is more than one API instance.
- Closed days, technician shifts and leave.
- Enforce the daylight-saving assumption in the data.
- Reschedule, which must lock both the old and the new resources.
- Buffer time between appointments.
- `Completed` and `NoShow` statuses, an admin API, authentication.
- A database constraint that the bay and technician belong to the same dealership (now enforced in the application only).
- An API to create customers and vehicles (now seeded only), and vehicle ownership checks.
- A small frontend.
