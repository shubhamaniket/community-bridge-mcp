# AI-assisted workflow

**Tools:** Claude (chat) and Claude Code.

**How AI was used overall:** Claude drafted a build guide with the specification, code and tests. I then worked through it in small slices with Claude Code, which wrote most of the final code, tests and documents, and checked them by breaking safeguards on purpose to confirm that tests failed. I made the business decisions, reviewed each slice before committing it, and tried the finished server in MCP Inspector and Claude Desktop.

## 1. Requirements analysis and specification: approving against an inactive fund

- **Context:** Reviewing the AI-drafted specification, section by section, before committing it.
- **Prompt (excerpt):** "agree with all decisions, use your inactive fund fix"
- **AI suggestion:** Claude's draft left this case undefined, and its draft code returned a misleading `INSUFFICIENT_FUNDS`. In review, Claude Code flagged the gap and proposed `VALIDATION_ERROR`.
- **What I did:** I decided that inactive funds must block approvals with `VALIDATION_ERROR`, and made it an explicit rule in the specification.
- **Independent evidence:** `ApproveRejectTests.InactiveFund_BlocksApproval_ButNotRejection` passes, and failed when Claude Code temporarily removed the check.

## 2. Implementation planning or coding: blocking duplicate requests

- **Context:** Planning how request creation should behave before writing code.
- **Prompt (excerpt):** "In a single day there should be only one request for that person in single category."
- **AI suggestion:** Claude's draft allowed two identical requests on the same day. Claude Code raised this as an open question without recommending an answer. After my decision, it proposed the details: rejected requests don't count, days are in UTC, and a unique database index backs up the code check.
- **What I did:** I decided that duplicates must be refused with an error, then reviewed and accepted those details. This became rule BR-05.
- **Independent evidence:** `CreateRequestTests.SecondRequest_SamePersonPurposeAndDay_IsADuplicate`, `CreateRequestTests.ParallelDuplicates_CreateOnlyOne` and `DatabaseTests.SecondRequest_SamePersonPurposeAndDay_IsRefused` pass. Claude Code also checked that they fail when the matching safeguard is removed: the code check for the first two, the unique index for the third.

## 3. Debugging or verification: an ignore rule that would have hidden source code

- **Context:** Setting up `.gitignore` before the first commit, so that local SQLite files stay out of the repository.
- **Prompt (excerpt):** "check the references and gitignore"
- **AI suggestion:** The AI-written guide said to add `data/`. When Claude Code checked the result, it found that this pattern matches a folder at any level. With Git's case-insensitive matching on my Mac (`core.ignorecase=true`), it also matched `src/CommunityBridge.Core/Data/`, the planned location of `Database.cs`. The file would have been left out of commits, and a fresh clone would not have built.
- **What I did:** Rejected the guide's pattern and changed it to `/data/`, which matches only at the repository root.
- **Independent evidence:** `git check-ignore -v`, run by Claude Code before and after the change:

  | Path | With `data/` | With `/data/` |
  |---|---|---|
  | `src/CommunityBridge.Core/Data/Database.cs` | ignored (wrong) | not ignored |
  | `data/community-bridge.db` | ignored | ignored |
