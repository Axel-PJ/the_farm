# Architecture Docs — `the_farm`

> **Owner:** `tech-lead` · **Source:** [GDD](../design/GDD.md)

| Doc | Contents |
|---|---|
| [ADR-001](./ADR-001-engine-and-language.md) | Godot 4 (.NET) + C#, layout, alternatives, risks |
| [ADR-002](./ADR-002-client-server-model.md) | Authoritative client/server, transport, identity, saves, config |
| [ADR-003](./ADR-003-workstation-bill-worker-schema.md) | Content/runtime schemas: items, crops, stations, recipes, species, bills |
| [ADR-004](./ADR-004-simulation-and-logistics.md) | Tick loop, job engine, sleep and offline sim |
| [ADR-005](./ADR-005-testing-risks-and-build-order.md) | Testing, risk register, M1 build order |

## Guiding principles
1. **Sim is a pure C# library** with zero Godot references. Godot is the view/input layer.
2. **Server is the only truth.** Solo = in-process server, same code path as dedicated.
3. **Everything content-like is data** (JSON in `content/`), validated at load.
4. **Fixed tick, not lockstep.** No cross-platform float determinism required.
5. **Co-op is never a retrofit.** World state changes only through validated commands.
