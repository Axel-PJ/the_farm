#!/usr/bin/env bash
# Spike 0 regression check: a headless Godot client (Godot's own ENet) must complete a
# MessagePack Hello -> Reject round-trip against the plain .NET Farm.Dedicated server.
# Usage: GODOT=/path/to/Godot_..._mono_linux.x86_64 tools/godot-interop.sh
set -euo pipefail
cd "$(dirname "$0")/.."
: "${GODOT:?set GODOT to the Godot 4.x .NET editor binary}"
PORT="${PORT:-27800}"

dotnet build src/Farm.Dedicated -c Release -v q
dotnet src/Farm.Dedicated/bin/Release/net10.0/Farm.Dedicated.dll --port "$PORT" > /tmp/farm-dedicated.log 2>&1 &
SERVER=$!
trap 'kill $SERVER 2>/dev/null || true' EXIT
sleep 2

"$GODOT" --headless --path src/Farm.Client --build-solutions --quit > /dev/null
OUT=$(timeout 60 "$GODOT" --headless --path src/Farm.Client -- --spike-connect "127.0.0.1:$PORT" 2>&1) || true
echo "$OUT" | grep SPIKE
echo "$OUT" | grep -q "SPIKE OK"
grep -q "hello from" /tmp/farm-dedicated.log
echo "Godot <-> Farm.Dedicated ENet interop OK"
