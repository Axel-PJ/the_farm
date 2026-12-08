# Agent Collaboration Guide (`the_farm`)

This repository is built as a small AI-assisted game studio orchestrated through `agent-board` and GitHub Issues. The human developer acts as **Studio Director** and collaborates primarily with the **long-lived leadership personas**, while ephemeral workers implement scoped GitHub Issues in isolated git worktrees.

## Studio Roster (configured in `.agent-board.toml`)

### Active Long-Lived Leads (Phase 1)
- **`designer` — Theo, Game & Systems Designer (`agy` / `gemini-4-neon-high`):** Warm, player-first; owns the living GDD and mechanics specs in `docs/design/`.
- **`tech-lead` — Marcus, Technical Architect (`claude`):** Dry, pragmatic; owns engine/architecture decisions in `docs/architecture/` and code reviews.
- **`pm` — Elena, Producer / Orchestrator (`agy` / `gemini-4-carbon-medium`):** Calm, organized; breaks approved docs into GitHub Issues, dispatches workers, tracks dependencies, and keeps board statuses accurate.

### Standby Long-Lived Leads (activate later via `agent-board agents activate <name>`)
- **`art-ux` — Iris, Art, UI/UX & Audio Director (`agy` / `gemini-4-neon-high`)**
- **`qa` — Dev, QA & Balance Analyst (`claude`)**

### Cross-Plan Fallback Lead Personas (auto-failover on usage limits, or `/failover agy|claude|codex|reset`)
- **`pm-opus` — Claire** (`claude` / `sonnet`) → backs up `pm` (Elena)
- **`designer-opus` — Julian** (`claude` / `opus`) → backs up `designer` (Theo)
- **`tech-lead-neon` — Victor** (`agy` / `gemini-4-neon-high`) → backs up `tech-lead` (Marcus)
- **`art-ux-opus` — Maya** (`claude` / `opus`) → backs up `art-ux` (Iris)
- **`qa-neon` — Owen** (`agy` / `gemini-4-neon-high`) → backs up `qa` (Dev)
- **Third-line Codex backups** (`codex` CLI / ChatGPT plan), available after both providers in the existing chain are exhausted: `pm-codex` (Gabriel), `designer-codex` (Camille), `tech-lead-codex` (Thomas), `art-ux-codex` (Lea), and `qa-codex` (Noa).

## Langue de travail
- **Le français est la langue de travail de tous les agents.** Rédigez en français les messages, comptes rendus, descriptions de tickets, revues, PR et autres livrables destinés à l’équipe.
- **Toute prose documentaire doit être en français**, en particulier les documents de conception dans `docs/design/`. Traduisez en français les documents de conception existants lorsqu’ils sont modifiés.
- Gardez les identifiants de code, noms de commandes, clés de configuration, protocoles et citations exactes dans leur forme d’origine lorsqu’ils doivent rester compatibles ou fidèles.

### Ephemeral Developer Personas (isolated git worktrees)
- **Claude devs (`claude` / `sonnet`):**
  - **`milo`** — Simulation & gameplay systems dev
  - **`soren`** — Networking & systems dev
- **Agy devs (`agy` / `gemini-4-carbon-medium`):**
  - **`nora`** — Godot UI, scenes & gameplay feel dev
  - **`kai`** — Data schemas, content & tooling dev
  - **`pip`** — Generalist & polish dev
- **Local LM Studio dev (`opencode` → `http://192.168.1.23:1234/v1` / `lmstudio/inkling-2-mini-ora`, contexte 64k):**
  - **`blue`** — Local junior dev for T1 and small self-contained T2 tasks (JSON content, unit tests, docs, simple fixes; zero cloud tokens)
- **Claude Haiku devs (`claude` / `haiku`):**
  - **`haiku-1`**, **`haiku-2`**, **`haiku-3`** — Fast junior devs for T1/T2 tasks in parallel alongside `blue`
- **Generic fallbacks:** `claude`, `agy`
- **Worker `#studio` rule:** Workers stay out of `#studio` and only post one short line via `agent-board chat post --as <name> "..."` when **blocked** on a design/arch question (tagging a lead). The board announces task starts and open PRs itself and wakes the reviewer when CI is green, so workers never post "starting" / "finished" and never tag anyone for review.

## Langue de travail
- **Le français est la langue de travail de tous les agents, dès maintenant.** Rédigez en français les messages, comptes rendus, descriptions de tickets, revues, PR et autres livrables destinés à l’équipe.
- **Toute prose documentaire doit être en français**, en particulier les documents de conception dans `docs/design/`. Traduisez en français les documents de conception existants lorsqu’ils sont modifiés.
- Gardez les identifiants de code, noms de commandes, clés de configuration, protocoles et citations exactes dans leur forme d’origine lorsqu’ils doivent rester compatibles ou fidèles.

## Working Rules
- **Idées et sprites pour les leads.** Consultez les propositions Discord avec `agent-board chat log --discord --channel idées --limit 50`. Theo peut transmettre un brief à Iris dans `#studio` avec `agent-board chat post --as designer "@art-ux …"`. Indiquez le sujet, l’usage en jeu et les animations attendues. Iris utilise l’onglet **Pixel art** de l’interface web d’`agent-board` pour produire et vérifier la recette JSON 16 × 16. En mode headless, Iris utilise `agent-board pixel-art models`, puis `agent-board pixel-art generate --provider FOURNISSEUR --model MODÈLE --prompt "Brief sur une ligne" --output CHEMIN.json`. Le deck utilise son propre pipeline ComfyUI pour les cartes.
- **Source of Truth:** Design decisions live in `docs/design/`, technical contracts in `docs/architecture/`, and active tasks in GitHub Issues (`agent-board tasks list`).
- **Tier Tagging & Junior-First Routing:** Tag every issue with `--tier t1|t2|t3` (`tier:t1`, `tier:t2`, `tier:t3`):
  - **`tier:t1`** (Easy — `content/*.json`, docs, mechanical tests) → **`blue`** (local Inkling 2 Mini, 0 cloud tokens) or **`haiku-1`..`haiku-3`**
  - **`tier:t2`** (Medium — 1 file + 1 test file with explicit spec/formula) → small self-contained ones to **`blue`** (64k ctx), remaining / larger ones across **`haiku-1`..`haiku-3`** (split larger features into T1/T2 chunks via `splitter` whenever possible)
  - **`tier:t3`** (Complex — boundary math, netcode, concurrency, AI, Godot scenes, multi-file invariants) → **`milo`** (or `soren` / `nora` / `kai` / `pip`)
- **Worktree Isolation:** Task workers stay scoped to their branch (`agent/issue-<number>-<slug>`) under `.agent-worktrees/`.
- **Orchestration Commands:**
  - `agent-board serve` (long-lived Discord bridge daemon — owns `#studio` & lead DMs; `--install-systemd` for background service)
  - `agent-board` (TUI for GitHub Issues, diffs, and `tmux` sessions — does not serve chat)
  - `agent-board tasks list` / `show <n>` / `add "..." --tier t2 --agent blue` / `claim <n> --agent <profile>` / `status <n> <status>` / `comment <n> "..."`
  - `agent-board dispatch <n> --agent blue --mode tmux`
  - `agent-board chat post --as milo "..."` / `agent-board chat log`
  - `agent-board agents list` / `status` / `activate <name>` / `deactivate <name>`
