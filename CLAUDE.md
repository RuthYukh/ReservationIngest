# ReservationIngest

- Source of Truth: Read `NOTES.md` for design decisions.
- Read `PLAN.md` for the implementation phases.

## Testing rules

- In tests, use `TimeProvider` (e.g. `FakeTimeProvider`) for time. Never use `Thread.Sleep`.
- Do not use threads to wait on time-based behavior; advance the fake clock instead.

## Phase workflow

- Every phase must end with a green `dotnet build` and `dotnet test` before it is considered done.
