# ADR-001 — Engine & Language

> **Status:** Accepted (pending Spike 0 verification) · **Owner:** `tech-lead`

## Decisions
| Area | Decision |
|---|---|
| Engine | Godot 4.x **.NET build**. Fits 2D top-down tiles, cross-platform desktop (Windows primary; Linux/macOS secondary), headless server export. |
| Language | **C# for all game code** (sim, networking, UI glue). GDScript only for trivial scene-local scripts. |
| Version policy | **Pin** the latest stable Godot + .NET version at Spike 0 in the repo; upgrade only deliberately between milestones. |
| Data defs | **JSON files** in `content/` (crops, items, recipes, species, workstations). Loaded by the sim with no Godot dependency; diff-friendly and agent-editable. |
| Tile rendering | **Godot `TileMapLayer`** for M1. The sim owns tile data; the layer only renders it. Revisit a custom chunk renderer only if maps outgrow it. |
| Testing | `dotnet test` on `Farm.Sim` (no engine needed). CI runs sim tests on every PR. |

## Rationale
- One language across server and client; shared types.
- Sim core is a plain C# library with **no Godot dependency** → unit-testable and runnable headless.
- Performance headroom for many workers and pathfinding.

## Solution Layout
```
src/Farm.Sim/        # pure C#: tiles, crops, workstations, bills, workers, clock
src/Farm.Protocol/   # shared messages, DTOs, versioning
src/Farm.Server/     # server host, tick loop, save/load, replication (no Godot)
src/Farm.Client/     # Godot project: rendering, input, UI
src/Farm.Dedicated/  # thin Godot headless entry point hosting Farm.Server
tests/Farm.Sim.Tests/
content/             # JSON defs
```

## Alternatives Considered
- **Unity:** capable, but licensing/trust risk and heavier for 2D pixel art, with no upside over Godot here.
- **Bevy/Rust:** strong sim/ECS fit, but editor/UI/tooling cost is too high for a small AI-assisted studio.
- **Custom (MonoGame etc.):** full control, but we'd rebuild tilemap, UI, audio and export.

## Risks
- Pixel-perfect rendering on mixed DPI → decide fixed internal resolution + integer scaling with `art-ux` before art starts.
- Version churn → pin Godot + .NET in repo (`global.json`, CI).
- Crops, items and tiles are **sim data, not Nodes**; render by chunk (many entities hurt Godot node counts).

## To Verify in Spike 0
- Headless dedicated-server export on Windows + Linux works with the .NET build.
- macOS client export works.
- Godot .NET web export is unsupported (acceptable: no web target).
- Chosen Godot/.NET version recorded here once pinned.

## Open Questions for Studio Director
1. **M1 hosting = direct IP/LAN only** (relay/Steam deferred behind `ITransport`)? Recommended: yes.
2. **Dedicated server as a plain .NET console app** (sim and protocol have no Godot dependency) instead of a headless Godot export? Simpler and lighter, but needs a non-Godot ENet library on the server. Spike 0 compares both; recommended to prefer the console app if ENet-CSharp (or similar) works.

## Out of Scope Here
Networking → ADR-002. Data schema → ADR-003.
