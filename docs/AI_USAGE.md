# AI-assisted workflow

**Tools:** Claude (chat) and Claude Code.

**How AI was used overall:** Claude drafted a build guide containing the specification, implementation and tests. I am working through it step by step with Claude Code, which explains each step and checks the result. TODO: finalise at the end.

## 1. Requirements analysis and specification

TODO

## 2. Implementation planning or coding

TODO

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
