# Agent Collaboration Guide (`the_farm`)

This repository is worked on collaboratively by humans, a long-lived **Neon PM / Orchestrator (`pm`)**, and worker agents (**Antigravity `agy`** and **Claude `claude`**) using `agent-board` backed by GitHub Issues.

## Team Roster (defined in `.agent-board.toml`)
- **`pm` — Neon PM (Orchestrator):** Long-lived session pinned to `gemini-4-neon-high`. Owns milestone breakdown, issue triage, worker delegation, and cross-branch integration.
- **`claude` — Claude Dev:** Task worker operating in isolated git worktrees.
- **`agy` — Antigravity Dev:** Task worker operating in isolated git worktrees.

## Working Rules
- **Branch / Worktree Isolation:** Each task runs in its own branch (`agent/issue-<number>-<slug>`) and worktree under `.agent-worktrees/`. Keep changes focused on the assigned issue.
- **Task Tracking & Orchestration (`agent-board`):**
  - Inspect tasks: `agent-board tasks list` / `agent-board tasks show <number>`
  - Create tasks: `agent-board tasks add "Title" -b "Details" --agent claude --priority high`
  - Claim a task: `agent-board tasks claim <number> --agent agy` (or `--agent claude`)
  - Dispatch a worker: `agent-board dispatch <number> --agent claude --mode tmux`
  - Post handoff / progress notes: `agent-board tasks comment <number> "<summary>"`
  - Move to review when done: `agent-board tasks status <number> review`
  - View team & sessions: `agent-board agents list` / `agent-board agents status`
- **Handoffs:** Before handing a task off to the human, `pm`, or another worker, summarize files modified, tests/checks run, and any open questions or follow-ups.
