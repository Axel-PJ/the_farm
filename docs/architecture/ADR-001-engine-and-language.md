# ADR-001 — Engine & Language

> **Status:** Accepted · Spike 0 verified (see below) · **Owner:** `tech-lead`

## Decisions
| Area | Decision |
|---|---|
| Engine | Godot 4.x **.NET build**. Fits 2D top-down tiles, cross-platform desktop (Windows primary; Linux/macOS secondary), dedicated server as a .NET console app (or headless export as fallback). |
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
src/Farm.Dedicated/  # plain .NET console entry point hosting Farm.Server (fallback: headless Godot)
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

## Pinned Versions (Spike 0, 2026-12-02)
| Component | Version | Where pinned |
|---|---|---|
| Godot (.NET build) | **4.7.2-stable** | `src/Farm.Client/Farm.Client.csproj` (`Godot.NET.Sdk/4.7.2`), `.github/workflows/ci.yml` (`GODOT_VERSION`) |
| .NET SDK | **10.0.404** (LTS), `rollForward: latestPatch` | `global.json` |
| Target framework | **net10.0** for every project (client included) | `*.csproj` |
| MessagePack-CSharp | 3.1.12 | `Farm.Protocol.csproj` |
| ENet (server) | **xENet 1.3.4** (MIT, pure managed port of upstream ENet 1.3.x) | `Farm.Server.csproj` |

Upgrade only deliberately between milestones, updating all rows together.

## Spike 0 Results
- **Plain .NET dedicated server: PASS (no Godot fallback needed).** `Farm.Dedicated` is a console app on `Farm.Server`; a headless Godot 4.7.2 client using Godot's own `ENetConnection` connected, sent a MessagePack `Hello` (reliable, channel 0) and received the echo. Re-run with `tools/godot-interop.sh`; CI runs it on every PR.
- **ENet library choice matters.** `ENet-CSharp` (nxrighthere fork, 2.4.8) is **not wire-compatible** with Godot's ENet: in both directions the handshake never completes. `ENet.Managed` 4.2.6 fails to load on current glibc (`libdl.so`) and is unmaintained. **xENet** is a faithful port of upstream ENet, needs no native binaries (so Windows/Linux/macOS are identical) and interoperates with Godot. Server code must not use ENet-CSharp.
- **Windows:** `dotnet publish -r win-x64` of `Farm.Dedicated` builds and smoke-runs in CI (`windows-latest`). Not hand-tested against a Windows Godot client; the managed library has no platform-specific code.
- **Channel convention:** channel 0 = reliable ordered, channel 1 = unreliable (xENet's `Packet` flags are not exposed on receive, so reliability is derived from the channel).
- **Godot client csproj** targets `net10.0` and builds with `dotnet build` and `godot --build-solutions`.

## Still To Verify (not blocking M1 Step 2)
- macOS client export (needs a Mac runner or hardware; secondary platform).
- Godot .NET web export is unsupported (acceptable: no web target).
- Real Windows client ↔ Linux dedicated session, and bandwidth/latency behaviour over WAN (M1 is direct IP/LAN).

## Studio Director Decisions
1. **M1 hosting = direct IP/LAN only.** Relay/Steam deferred behind `ITransport`.
2. **Dedicated server = plain .NET console app** hosting `Farm.Server` (no Godot). Spike 0 confirmed this is viable using xENet; the headless Godot fallback is **not** needed. The client still uses Godot's ENet through an `ITransport` adapter.

## Out of Scope Here
Networking → ADR-002. Data schema → ADR-003.
