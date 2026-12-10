# ReservationIngest

## Run

```sh
dotnet run --project src/ReservationIngest.Api
```

Body for testing:

```json
{
  "supplierId": "S1",
  "reservationId": "R1",
  "roomId": "101",
  "checkIn": "2026-08-01T00:00:00Z",
  "checkOut": "2026-08-03T00:00:00Z",
  "price": 480.00,
  "updatedAtUtc": "2026-07-02T10:15:00Z"
}
```

Listens on `http://localhost:5276`. The SQLite DB path comes from `ConnectionStrings:Default`.

## Test

```sh
dotnet test
```

## Where I disagreed with Claude

- Claude recommended B while defining "same details" without updatedAtUtc (which is C). That would apply stale data (450 → 450 → delayed 500).
- Claude added IDbConnectionFactory with one implementation and no test using it.
- The code review: I accepted 4 fixes, dissmissed the rest.
- Stats for unknown supplier: Claude recommended `200` with zeros and no input check (option A). I chose `200` with zeros plus `400` for a blank supplierId (option C), becuase blank ids are still invalid input.
- Single atomic upsert: Claude claimed a single `INSERT ... ON CONFLICT DO UPDATE ... WHERE` plus `changes()` could report created/updated/unchanged/stale/conflict. I questioned it, and it can't. Replaced by the "Ingest transaction" decision.
- Claude's miscounts and repeats: Claude said there were 4 ingest outcomes (really 5, plus throttled and invalid as rejections), left "same details" unspecified about `updatedAtUtc`, and asked the rate limiter concurrency question that the in-memory-with-lock decision had already answered. All corrected in the decisions above.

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