# Build plan: ReservationIngest

Source of truth for decisions: `NOTES.md` (D# below = Nth bullet under "Decisions", 1-based, in file order) and `SPEC.md`.
Scaffold at start: empty .NET 8 solution, `src/ReservationIngest.Api`, `tests/ReservationIngest.Tests` (xunit 2.5.3).

Each phase ends with `dotnet build` and `dotnet test` green. Run one phase at a time on request. Status: Phase 0 and Phase 1 done.

## New decisions (to be recorded in NOTES.md in Phase 0)

- **N1, wrong-typed field:** body is valid JSON with a well-formed `supplierId`, but another field can't be parsed. It is throttle-counted, returns 400 ProblemDetails and increments `invalid`.
- **N2, id matching:** `supplierId` and `reservationId` are compared exactly: case-sensitive, untrimmed. Blank or whitespace-only ids are invalid.
- **N3, date offsets:** only `Z` or `+00:00` is accepted. Any other offset, or no offset, returns 400.
- **N4, stats shape:** `{ supplierId, ingested, throttled, breakdown: { created, updated, unchanged, stale, conflict, invalid } }`, where `ingested = created + updated`.

## Implementation choices (unless objected to; record in NOTES.md)

- **Test database:** each test gets its own temp SQLite file, deleted afterwards. In-memory SQLite is awkward with several connections, and parallel tests need real write-lock contention.
- **Timestamps:** stored as fixed-width ISO-8601 UTC text (e.g. `2026-07-01T10:15:00.0000000Z`), so comparison is exact.
- **Throttle placement:** the endpoint handler reads the raw body, extracts `supplierId`, throttles, then parses and validates. No middleware (it would need request buffering for no benefit).
- **Schema creation:** at startup with `CREATE TABLE IF NOT EXISTS`, no migrations tool.
- **DB path:** from config (`ConnectionStrings:Default`); tests override it.

---

## Phase 0: Housekeeping and test infrastructure

**Covers:** N1-N4 and the implementation choices above.

**Files:**
- Edit `NOTES.md` (add N1-N4 and the implementation choices).
- Delete `tests/ReservationIngest.Tests/UnitTest1.cs` and the placeholder `MapGet("/")` in `Program.cs`.
- Add `public partial class Program {}` to `Program.cs`.
- Create `tests/ReservationIngest.Tests/Infrastructure/TestApiFactory.cs`: `WebApplicationFactory<Program>` with a temp DB file and `FakeTimeProvider` injection.
- Create `tests/ReservationIngest.Tests/Infrastructure/IngestClientExtensions.cs`: helpers to post raw JSON and build valid bodies.

**Packages:**
- Api: `Microsoft.Data.Sqlite`, `Dapper`.
- Tests: `Microsoft.AspNetCore.Mvc.Testing` (8.x), `Microsoft.Extensions.TimeProvider.Testing`.

**Tests:** one smoke test, that the factory boots.

---

## Phase 1: Data layer and schema

**Covers:** D1 identity, D2 SQLite and Dapper, D19 stats in the DB, D24 transaction mechanics, D26 price storage.

**Files** (`src/ReservationIngest.Api/Data/`):
- `IDbConnectionFactory.cs` / `DbConnectionFactory.cs`: connection factory with WAL mode and a busy timeout.
- `SchemaInitializer.cs`:
  - `Reservations`: primary key `(SupplierId, ReservationId)`; price as integer thousandths; timestamps as UTC text.
  - `SupplierStats`: one row per supplier, a column per counter.
- `ReservationRepository.cs`: insert-on-conflict-do-nothing, select, update.
- `StatsRepository.cs`: increment-on-conflict-update, read.
- `PriceConverter.cs`: `decimal` <-> thousandths; rejects more than 3 decimals.

**Tests** (repository level):
- Composite-key identity: same `reservationId` under two suppliers gives two rows.
- `Ingest_PriceWith3Decimals_RoundTripsExactly` (converter level for now).
- Counter increment creates the row on first use.

---

## Phase 2: Models and validation

**Covers:** D16 validation, D26 more than 3 decimals gives 400, N1, N2, N3, D20 blank id on stats.

**Files:**
- `Models/IngestRequest.cs`
- `Models/IngestResponse.cs` (`status` enum, `reservationId`, `storedUpdatedAtUtc`)
- `Models/StatsResponse.cs` (N4 shape)
- `Validation/IngestRequestValidator.cs`: hand-written, returns a list of errors, no FluentValidation.
- `Validation/RequestParser.cs`: reads the raw JSON, extracts `supplierId`, parses fields strictly. Price is read as raw `decimal` so `400`, `400.0`, `400.00` compare equal; date offsets are checked.

**Tests** (unit):
- One per rule: `BlankSupplierId`, `BlankReservationId`, `BlankRoomId`, `CheckOutNotAfterCheckIn`, `NegativePrice`, `MissingUpdatedAtUtc`.
- `PastCheckIn_IsAccepted`.
- `PriceWithMoreThan3Decimals`.
- Non-UTC offset and offset-less dates.
- Wrong-typed fields.
- Whitespace ids are not trimmed.

---

## Phase 3: Ingest service (dedup and update logic)

**Covers:** D10-D13 out-of-order, equal timestamp, stale and the response contract; D18 counters; D21 concurrent identical requests; D23 "same details"; D24 transaction.

**Files:**
- `Services/IngestService.cs`: `BEGIN IMMEDIATE`, insert-on-conflict-do-nothing; if no row was created, read the stored row and decide `unchanged` / `stale` / `conflict` / `updated` in C#; increment the matching counter; commit, rolling back on exception.
- `Services/IngestOutcome.cs`

**Tests** (service level, real SQLite):
- `Ingest_New_…Created`
- `Ingest_Updated_…`
- `Ingest_Identical_…Unchanged`
- `Ingest_OlderTimestamp_Returns200StaleAndKeepsNewer` (10:00 / 10:10 / delayed 10:05)
- `Ingest_SameTimestampDifferentDetails_Returns409AndKeepsFirst`
- `Ingest_NewerTimestampSameBusinessFields_Returns200UpdatedAndAdvancesTimestamp`
- `Ingest_IdenticalIncludingTimestamp_Returns200Unchanged`
- `Ingest_PriceWrittenAs400_400Point0_400Point00_IsSamePrice`
- `Ingest_Created_IncrementsCreatedAtomicallyWithUpsert` (injected fault proves rollback)
- **Sign-off blocker:** `Ingest_NIdenticalParallelRequests_OneCreatedRestUnchanged` (1 created, N-1 unchanged, 1 row, stats match)

---

## Phase 4: Rate limiter

**Covers:** D3 in-memory state, D4 rejected requests don't count, D22 concurrency, D27 boundaries, D28 `TimeProvider`, D29 `Retry-After`.

**Files:**
- `RateLimiting/SupplierRateLimiter.cs`: per-supplier timestamp queue under a per-supplier lock. Under the lock: prune entries aged 60s or more, reject at 100 or more, otherwise record. Singleton taking `TimeProvider`.
- `RateLimiting/RateLimitResult.cs`: carries `Retry-After` (seconds, rounded up, minimum 1).

**Tests** (unit, `FakeTimeProvider`):
- `Ingest_101stRequestWithin60s_Returns429`
- `Ingest_RequestJustBefore60sBoundary_StillThrottled`
- `Ingest_RequestAtExactly60sBoundary_Passes`
- `Ingest_RequestAfter60sBoundary_Passes`
- `Ingest_Throttled_RetryAfterIsAtLeast1Second`
- Rejected requests don't consume quota.
- Suppliers are isolated from each other.
- **Sign-off blocker:** `Ingest_150ParallelRequestsFromOneSupplier_Exactly100PassAnd50Throttled`

---

## Phase 5: HTTP endpoints and error handling

**Covers:** D13 status codes, D14 rejections as ProblemDetails, D17 pipeline order, D19 throttled and invalid writes, D20 stats endpoint, D25 500 handling.

**Files:**
- `Endpoints/ReservationEndpoints.cs`: `POST /api/reservations/ingest` (throttle, validate, upsert) and `GET /api/reservations/stats/{supplierId}`.
- `Infrastructure/ExceptionHandling.cs`: global handler returning ProblemDetails 500, no stack trace.
- Edit `Program.cs` for DI wiring.

**Tests** (HTTP, `WebApplicationFactory`):
- `Ingest_New_Returns201Created`
- `Ingest_Updated_Returns200Updated`
- `Ingest_Identical_Returns200Unchanged`
- `Ingest_OlderTimestamp_Returns200StaleAndKeepsNewer`
- `Ingest_SameTimestampDifferentDetails_Returns409AndKeepsFirst`
- `Ingest_Throttled_Returns429WithRetryAfterAndProblemDetails`
- `Ingest_InvalidBody_Returns400ProblemDetails`
- `Ingest_MalformedBodyWithoutSupplierId_Returns400AndIsNotThrottled`
- `Ingest_InvalidBodiesWithValidSupplier_CountTowardQuota`
- `Ingest_Throttled_IncrementsThrottledInDb`
- `Stats_SurviveNewLimiterInstance`
- `Stats_UnknownSupplier_Returns200WithAllZeros`
- `Stats_BlankSupplierId_Returns400`
- `Ingest_UnexpectedException_Returns500ProblemDetailsAndRollsBack`
- Stats after a mixed sequence (`ingested = created + updated`).
- Both parallel sign-off blockers re-run through the real HTTP stack.

---

## Phase 6: Wrap-up

**Files:**
- `README.md`: how to run and test and endpoint contract.
- Final pass on `NOTES.md`.

Run the full test suite and run the app once with `curl` against both endpoints.
