# Community Bridge MCP

- `docs/SPEC.md` is the source of truth. If code and spec disagree, stop and ask.
- Work on one slice at a time, and name the requirement and AC IDs it covers.
- Money is `long` cents, never `double`.
- Every query on business data filters by the caller's nonprofit.
- Every write uses one transaction, with conditional updates and checked row counts.
- Never write to stdout in the Server project.
- Show documentation changes for approval before writing them.
