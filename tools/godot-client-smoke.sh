#!/usr/bin/env bash
# Headless Godot client smoke test: boots the real Main scene solo (integrated server), moves, tills, and must print
# SMOKE OK. Fails on timeout, or if the output contains SCRIPT ERROR / Unhandled exception / ERROR:.
# Usage: GODOT=/path/to/Godot_..._mono_linux.x86_64 tools/godot-client-smoke.sh
set -euo pipefail
cd "$(dirname "$0")/.."
: "${GODOT:?set GODOT to the Godot 4.x .NET editor binary}"

"$GODOT" --headless --path src/Farm.Client --build-solutions --quit > /dev/null
set +e
OUT=$(timeout 120 "$GODOT" --headless --path src/Farm.Client -- --smoke --no-save 2>&1)
STATUS=$?
set -e
echo "$OUT"
if echo "$OUT" | grep -E "SCRIPT ERROR|Unhandled exception|ERROR:"; then
    echo "Godot client smoke FAILED: error output above" >&2
    exit 1
fi
if [ "$STATUS" -ne 0 ]; then echo "Godot client smoke FAILED: exit status $STATUS" >&2; exit 1; fi
echo "$OUT" | grep -q "SMOKE OK" || { echo "Godot client smoke FAILED: no SMOKE OK" >&2; exit 1; }
echo "Godot client smoke OK"
