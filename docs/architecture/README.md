# Architecture Docs — `the_farm`

> **Owner:** `tech-lead` · **Source:** [GDD](../design/GDD.md)

| Doc | Contents |
|---|---|
| [ADR-001](./ADR-001-engine-and-language.md) | Godot 4 (.NET) + C#, layout, alternatives, risks |
| [ADR-002](./ADR-002-client-server-model.md) | Authoritative client/server, transport, identity, saves, config |
| [ADR-003](./ADR-003-workstation-bill-worker-schema.md) | Content/runtime schemas: items, crops, stations, recipes, species, bills |
| [ADR-004](./ADR-004-simulation-and-logistics.md) | Tick loop, job engine, sleep and offline sim |
| [ADR-005](./ADR-005-testing-risks-and-build-order.md) | Testing, risk register, M1 build order |
| [ADR-006](./ADR-006-m2-schema-and-build-order.md) | M2 schema and build order |
| [ADR-007](./ADR-007-species-keepsakes.md) | M2.5 species keepsakes |
| [ADR-008](./ADR-008-m3a.md) | M3a: fluidity and rendering, Island 1, cave light, routes, errands, masteries |
| [ADR-009](./ADR-009-m3b.md) | M3b: fishing, livestock, mounts, museum |
| [ADR-010](./ADR-010-m3c.md) | M3c: zones, Island 2, combat, companion |
| [ADR-011](./ADR-011-m4.md) | M4 (provisional): caravans, weather, festivals, networking |
| [ADR-012](./ADR-012-m5.md) | M5 (provisional): tavern, archipelago, dungeons, barges |
| [ADR-013](./ADR-013-m6.md) | M6 (provisional): megaprojects, Golems, lineages |
| [ADR-014](./ADR-014-m7.md) | M7 (provisional): mods, events, new charter |

## Save compatibility
Until the director declares the game stable, saves may break: **no migrations are written**. An older save is refused with a clear message, never modified or deleted.

## Guiding principles
1. **Sim is a pure C# library** with zero Godot references. Godot is the view/input layer.
2. **Server is the only truth.** Solo = in-process server, same code path as dedicated.
3. **Everything content-like is data** (JSON in `content/`), validated at load.
4. **Fixed tick, not lockstep.** No cross-platform float determinism required.
5. **Co-op is never a retrofit.** World state changes only through validated commands.
