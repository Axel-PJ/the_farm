# Agent Collaboration Guide (`the_farm`)

This repository is built as a small AI-assisted game studio orchestrated through `agent-board` and GitHub Issues. The human developer acts as **Studio Director** and collaborates primarily with the **long-lived leadership personas**, while ephemeral workers implement scoped GitHub Issues in isolated git worktrees.

## Studio Roster (configured in `.agent-board.toml`)

### Active Long-Lived Leads (Phase 1)
- **`designer` — Game & Systems Designer (`agy` / `gemini-4-neon-high`):** Owns the living GDD and mechanics specs in `docs/design/`.
- **`tech-lead` — Technical Architect (`claude`):** Owns engine/architecture decisions in `docs/architecture/` and code reviews.
- **`pm` — Producer / Orchestrator (`agy` / `gemini-4-neon-high`):** Breaks approved docs into GitHub Issues, dispatches workers, tracks dependencies, and keeps board statuses accurate.

### Standby Long-Lived Leads (activate later via `agent-board agents activate <name>`)
- **`art-ux` — Art, UI/UX & Audio Director (`agy` / `gemini-4-neon-high`)**
- **`qa` — QA & Balance Analyst (`claude`)**

### Ephemeral Task Workers (isolated git worktrees)
- **`claude` — Claude Dev Worker**
- **`agy` — Antigravity Dev Worker**

## Working Rules
- **Source of Truth:** Design decisions live in `docs/design/`, technical contracts in `docs/architecture/`, and active tasks in GitHub Issues (`agent-board tasks list`).
- **Worktree Isolation:** Task workers stay scoped to their branch (`agent/issue-<number>-<slug>`) under `.agent-worktrees/`.
- **Orchestration Commands:**
  - `agent-board tasks list` / `show <n>` / `add "..."` / `claim <n> --agent <profile>` / `status <n> <status>` / `comment <n> "..."`
  - `agent-board dispatch <n> --agent claude --mode tmux`
  - `agent-board agents list` / `status` / `activate <name>` / `deactivate <name>`
