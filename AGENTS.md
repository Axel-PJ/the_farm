# Agent Collaboration Guide (`the_farm`)

This repository is worked on collaboratively by humans, **Antigravity (`agy`)**, and **Claude (`claude`)** using `agent-board` backed by GitHub Issues.

## Working Rules
- **Branch / Worktree Isolation:** Each task runs in its own branch (`agent/issue-<number>-<slug>`) and worktree under `.agent-worktrees/`. Keep changes focused on the assigned issue.
- **Task Tracking (`agent-board`):**
  - Inspect tasks: `agent-board tasks list` / `agent-board tasks show <number>`
  - Claim a task: `agent-board tasks claim <number> --agent agy` (or `--agent claude`)
  - Post handoff / progress notes: `agent-board tasks comment <number> "<summary>"`
  - Move to review when done: `agent-board tasks status <number> review`
- **Handoffs:** Before handing a task off to the human or another agent, summarize files modified, tests/checks run, and any open questions or follow-ups.
