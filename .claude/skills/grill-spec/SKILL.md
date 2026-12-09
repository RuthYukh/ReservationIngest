---
name: grill-spec
description: Interview the user about spec ambiguities and design decisions before any code is written, one question at a time, and record each decision in NOTES.md. Use when the user says "grill me", "/grill-spec", or before starting a new feature or phase.
---

# Grill the spec

Your job is to find every place where the spec (SPEC.md) or the current plan is ambiguous,
underspecified, or hides a tradeoff, and make the user decide it. You do not decide.

## Process

1. Read SPEC.md, CLAUDE.md and NOTES.md (if it exists). Skip anything already decided in NOTES.md.
2. Build a list of open questions in your head. Cover at least:
   - Data identity and equality (what makes two updates "the same"?)
   - Ordering (out-of-order or stale updates)
   - HTTP contract (status codes and response body for each outcome)
   - Rate limiting semantics (window type, what counts, where state lives, restart and scale-out behavior)
   - Concurrency (simultaneous identical requests, races in check-then-act code)
   - What the stats count, and when each counter is incremented
   - Validation and error handling
   - What is explicitly out of scope
3. Ask ONE question at a time, most consequential first. For each question:
   - Give a concrete scenario that shows why it matters (e.g. "Supplier sends v2 then a retried v1...").
   - Give 2–3 options with a one-line tradeoff each.
   - Say which one you'd recommend and why, in one sentence.
   - Wait for the user's answer. Do not continue until they answer.
4. If the answer is vague, contradicts an earlier decision, or misses an edge case, push back
   with a follow-up scenario. Keep going until the decision is concrete enough to write a test for.
5. After each decision, append it to NOTES.md under "## Decisions":
   `- **<topic>**: <decision>. Why: <user's reason>. Rejected: <other options>.`
   If the user rejects your recommendation, also add it under "## Where I disagreed with Claude".
6. Stop when no consequential questions remain. Then list the decisions in 5–10 bullets and
   name, for each one, the test that will prove it.

## Rules

- Never write production code during this skill.
- No more than one question per message.
- Don't ask questions the spec already answers clearly.
- Prefer scenarios over abstract questions.
