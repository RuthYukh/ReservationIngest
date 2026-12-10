# ReservationIngest

## Run

```sh
dotnet run --project src/ReservationIngest.Api
```

Listens on `http://localhost:5276`. The SQLite DB path comes from `ConnectionStrings:Default`.

## Test

```sh
dotnet test
```

## Where I disagreed with Claude

- **`now < checkIn` validation**: Claude leaned towards applying it on create only (option B) and asked which the user wanted. User chose to drop the `now` check entirely (option C): a past check-in is valid. Why: updates, corrections and backfills for reservations already in progress or finished must be accepted.
- **Stats for unknown supplier**: Claude recommended `200` with zeros and no input check (option A). User chose `200` with zeros plus `400` for a blank supplierId (option C). Why: blank ids are still invalid input.
- **Claude was wrong: single atomic upsert**: Claude claimed a single `INSERT ... ON CONFLICT DO UPDATE ... WHERE` plus `changes()` could report created/updated/unchanged/stale/conflict. User questioned it, and it can't. Replaced by the "Ingest transaction" decision.
- **Claude's miscounts and repeats**: Claude said there were 4 ingest outcomes (really 5, plus throttled and invalid as rejections), left "same details" unspecified about `updatedAtUtc`, and asked the rate limiter concurrency question that the in-memory-with-lock decision had already answered. All corrected in the decisions above.
- **Process**: the user also split Claude's combined rate-limit option (state location plus whether rejected requests count) into two separate decisions.

## Assumptions
- Reservation identity - made by both supplierId and reservationId, since Im not sure how different suppliers set reservation IDs.
- Time fields are sent in UTC, otherwise invalid.
- Latest update wins.
- 'Same details' include updatedAt, so same timestamp with different prices are conflict.
- Prices up to 3 decimals, not rounding.
- 'Ingested' == created+updated, stale/unchanged are not ingested.

## With more time
- Each `429` costs one DB write (throttled counter); a flood would hit SQLite's single-writer limit. Fix later by batching the throttled counter in memory and flushing periodically.
- Monitor request rates per supplier and consider adjusting the rate limit (the fixed 100 requests per 60s), for example per-supplier limits driven by observed traffic. The limit is currently a single fixed value. 