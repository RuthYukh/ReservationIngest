# Spec (as given)

We receive reservation updates from several external suppliers through a webhook-style feed.
Suppliers sometimes resend the same update more than once (network retries, bugs on their end), and some suppliers send far more traffic than they should.
We need a small service that sits in front of our reservations table and handles both problems.

## What to build

An ASP.NET Core Web API (.NET 8+) backed by SQL (SQLite or LocalDB — your choice, either is fine) using Dapper for data access.

### 1. POST /api/reservations/ingest

Request body:

```json
{
  "supplierId": "string",
  "reservationId": "string",
  "roomId": "string",
  "checkIn": "2026-08-01T00:00:00Z",
  "checkOut": "2026-08-03T00:00:00Z",
  "price": 450.00,
  "updatedAtUtc": "2026-07-01T10:15:00Z"
}
```

- Save the reservation.
- If this exact reservation was already saved with the same details, don't write it again — respond in a way that makes clear nothing changed.
- If the same reservationId arrives again but with different details, update the existing record.
- If a supplier sends more than 100 requests within any rolling 60-second window, reject that supplier's further requests until the window clears.

### 2. GET /api/reservations/stats/{supplierId}

Return how many reservations were ingested vs. how many requests were throttled for that supplier.

## Baseline expectations

A clean project structure, reasonable error handling, and enough tests to give us confidence the dedup and throttle logic actually work.
We don't expect production-level hardening (auth, observability, etc.) — this is a scoped exercise.

Real feature requests are rarely fully specified — if something's unclear, handle it the way you would on the job.
