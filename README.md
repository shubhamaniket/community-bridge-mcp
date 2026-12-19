# Community Bridge MCP Server

A headless MCP server for a nonprofit's emergency assistance funding. Case workers request help for participants, program managers approve or reject, finance records simulated payments, and everyone can see what each fund has committed, paid and available.

C# / .NET 10 · official MCP C# SDK · stdio · SQLite · NUnit

| Document | Contents |
|---|---|
| [docs/SPEC.md](docs/SPEC.md) | Specification (committed before the code), plan, production security, open questions, revision log |
| [docs/TRACEABILITY.md](docs/TRACEABILITY.md) | Each requirement, its code and its tests |
| [docs/AI_USAGE.md](docs/AI_USAGE.md) | How AI was used, with evidence |
| [docs/TIME_LOG.md](docs/TIME_LOG.md) | Time spent |

## Quick start

Requires the .NET 10 SDK (built with 10.0.403). Package versions are pinned in the `.csproj` files. Run from the repository root:

```bash
dotnet build
dotnet run --project src/CommunityBridge.Server -- --reset   # create or reset the local database
dotnet test                                                  # 99 tests
dotnet run --project src/CommunityBridge.Demo                # full flow over MCP, no AI model needed
```

## Use it from an MCP client

Example for Claude Desktop (`claude_desktop_config.json`), using absolute paths:

```json
{
  "mcpServers": {
    "bridge-caseworker": {
      "command": "dotnet",
      "args": ["/ABSOLUTE/PATH/src/CommunityBridge.Server/bin/Debug/net10.0/CommunityBridge.Server.dll"],
      "env": {
        "CB_STAFF_ID": "cw-cb-1",
        "CB_DB_PATH": "/ABSOLUTE/PATH/data/community-bridge.db"
      }
    }
  }
}
```

If the client cannot find `dotnet`, use its full path. Add one entry per role to try the whole flow.

| Variable | Meaning | Default |
|---|---|---|
| `CB_STAFF_ID` | The staff member this process acts as | none: every call is rejected |
| `CB_DB_PATH` | SQLite file | `data/community-bridge.db` |

| Nonprofit | CaseWorker | ProgramManager | Finance |
|---|---|---|---|
| Community Bridge | `cw-cb-1` | `pm-cb-1` | `fin-cb-1` |
| Harbor Help | `cw-hh-1` | `pm-hh-1` | `fin-hh-1` |

All data is synthetic. The 10 tools and the error codes are in section 7 of the spec.

## Design decisions

- **Money is whole cents** inside the system and a string such as `"300.00"` at the edges, so it is never floating point.
- **Approval is atomic.** One `BEGIN IMMEDIATE` transaction marks the request and reserves the money, with the balance check inside the `UPDATE`. A `CHECK` constraint is the last safeguard.
- **One request per person, purpose and UTC day,** whichever fund it uses, to prevent double payment. A unique index backs up the code.
- **Identity comes from the server, never from tool input.** Role and nonprofit are looked up on every call.
- **Other nonprofits' records look like they don't exist** (`NOT_FOUND`).
- **Plain SQL instead of an ORM,** so the transactions are easy to review.

## How concurrency was verified

`ParallelApprovals_NeverOverspend` runs 20 approvals of $1,000 at once against a $10,000 fund, five times. Exactly 10 succeed each time. With the balance condition removed, the test fails and the database `CHECK` refuses the overspend. Similar tests cover parallel payments and duplicate requests.

## Limitations

- `CB_STAFF_ID` is a trusted test identity, not real authentication. Section 11 of the spec describes OAuth for a hosted version.
- One bill cannot be split across two funds on the same day. Repeats on different days are allowed and left to the manager.
- SQLite allows one writer at a time, which suits this scope but not a large deployment.
- There is no full audit history, and no tool to deactivate a fund.

## Next steps

1. HTTP transport with OAuth
2. An audit table for every change
3. PostgreSQL or SQL Server, with the same tests
