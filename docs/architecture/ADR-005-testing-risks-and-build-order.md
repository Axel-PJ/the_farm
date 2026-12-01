# ADR-005 — Testing, Risks & M1 Build Order

> **Status:** Proposed · **Owner:** `tech-lead`

## Testing
- **Sim unit tests** (`dotnet test`, no engine): crop growth, recipes, bill runnable logic, job assignment and reservations, save round-trip and migrations, config parsing.
- **Scenario tests:** scripted headless worlds (e.g. "wheat → flour → tart with 1 Golem, 2 days → expect N tarts"). Golden-file assertions on Ledger output.
- **Offline/sleep tests:** fast-forward N hours; assert calendar frozen, bills stop at target, Ledger correct, same result as a real-time run within tolerance.
- **Net tests:** in-memory transport with simulated latency/loss; 4 fake clients; prediction/reconcile; resync.
- **Soak:** headless server, 4 bot clients, 30 sim-minutes; no leaks, tick time < 25 ms.
- **CI:** build sim + tests on Linux; dedicated-server build smoke test (Windows + Linux) per PR to `main`.

## Review Gates (tech-lead)
Reject PRs that: reference Godot from the sim; mutate world state outside a system/command; add content in code; add non-versioned save fields.

## Risk Register
| # | Risk | Sev | Mitigation |
|---|---|---|---|
| R1 | Job/haul AI becomes the perf and bug sink | High | Reservations from day 1, budgeted pathing, scenario tests, capped M1 scale |
| R2 | Movement prediction/reconciliation feel | Med | Simple input-seq model; only the local player is predicted |
| R3 | Offline/sleep fast-forward diverges from real-time | Med | Single system set + `TimeFlags`; equivalence tests |
| R4 | Save compatibility churn during M1/M2 | Med | `schema_version` + migrations from first commit |
| R5 | Scope: co-op + logistics + 3 crops + merchant in one slice | **High** | Build order below: solo through the server first, logistics after the net layer |
| R6 | NAT/hosting friction for friends | Med | M1 direct IP/LAN; relay later behind `ITransport` |
| R7 | Pixel art and lighting for a meaningful night | Low | Prototype 2D lights with `art-ux` early |
| R8 | Godot/.NET version churn | Med | Pin versions in repo (`global.json`, CI); upgrade only between milestones |

## M1 Build Order (one slice; internal sequence for `pm`)
1. **Repo skeleton:** solution, sim, tests, protocol/net, server, Godot project, CI, `global.json`. *(Includes Spike 0, issue #2.)*
2. **Sim core:** world/chunks/tiles, clock, tick loop, content loader + schemas, save/load.
3. **Farming:** till/plant/water/harvest, 3 crops, day/night growth flags.
4. **Workstations & recipes:** hands-on interaction, mill/press/hearth/infuser/well, inventories.
5. **Net layer + in-memory transport:** commands, snapshots; **solo runs through the server** so nothing is built single-player-only.
6. **Godot client:** tile rendering, player movement + prediction, interaction UI, day/night lighting.
7. **Living logistics:** stockpiles, bills, job system, 3 workers (diurnal, nocturnal, Golem + fuel).
8. **Time systems:** sleep %, offline sim modes, Morning Ledger.
9. **Economy:** merchant, contracts, treasury, Town Ledger unlock gating UI.
10. **Dedicated server + host-from-save + 4-player soak test.**

Steps 1–2 are serial; 3 and 4 can run in parallel; step 5 gates 6–9.

## Needs from Other Roles
- `designer`: day length, work-unit and burn-rate numbers, upkeep and acquisition rules, stockpile/bill UX rules (issue #1).
- `art-ux` (when activated): internal resolution, tile size (**proposal: 16 px**), lighting approach.
- `pm`: convert the build order to issues, labeled by step.
