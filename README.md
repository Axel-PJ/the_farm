# the_farm

*(Working title — untitled game project.)*

## Multi-Agent Workflow

This repository is set up to work collaboratively with **Antigravity (`agy`)** and **Claude (`claude`)** via `agent-board` and GitHub Issues.

```bash
# Check environment & GitHub connection
agent-board doctor

# Initialize status/agent/priority labels on GitHub (run once after linking a GitHub remote)
agent-board labels init

# Launch the interactive terminal board
agent-board
```

## Development

Pinned toolchain: .NET SDK 10.0.404 (`global.json`), Godot 4.7.2 .NET (see [ADR-001](docs/architecture/ADR-001-engine-and-language.md)).

```
dotnet build                    # whole solution (TheFarm.slnx)
dotnet test                     # Farm.Sim.Tests
dotnet run --project src/Farm.Dedicated -- --config server.toml   # dedicated server (see server.example.toml; or just --port 7777 --save DIR)
# Godot client: `-- --host [--host-save DIR] [--port N]` hosts your save for LAN/direct-IP friends; `-- --connect IP[:port] [--password pw]` joins
GODOT=/path/to/godot-mono tools/godot-interop.sh          # Godot client <-> dedicated ENet check
```

Layout: `src/Farm.Sim` (pure sim), `src/Farm.Protocol` (MessagePack messages), `src/Farm.Server` (server host, ENet transport), `src/Farm.Client` (Godot project), `src/Farm.Dedicated` (console host), `tests/`, `content/` (JSON defs). `Farm.Sim`, `Farm.Protocol` and `Farm.Server` must never reference Godot (enforced by `ArchitectureTests`).

## Running the Godot client (M1 Step 6)

```bash
godot --path src/Farm.Client                            # solo: integrated Farm.Server over the in-memory transport
godot --path src/Farm.Client -- --dev                   # solo with extra starting goods (craft immediately)
godot --path src/Farm.Client -- --connect 127.0.0.1:7777 [--password pw]   # network (Godot ENet)
```

Controls: WASD move; 1 Till, 2 Plant, 3 Water, 4 Harvest, 5 Place station, 6 Place stockpile, 7 Build blueprint; Q/E cycle seed (or sapling)/station/building; click uses the tool, or chops/mines a clicked tree or rock; F or right-click opens a station, stockpile, bed, construction site or landmark NPC panel (F again moves to the next one in reach); clicking an NPC opens their shop and favor card; H returns to your bed; M merchant (buy, hire, contracts). The per-install client secret lives in Godot's user dir (`client_id.secret`).
