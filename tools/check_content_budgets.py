#!/usr/bin/env python3
"""Check generated content against docs/design/content-budgets.md (guard-rails, not final balance).

Usage: tools/check_content_budgets.py [content_dir]   Exit 1 on errors; warnings are printed but do not fail.
Run by authoring workers before opening a content PR.
"""
import json
import sys
from pathlib import Path

ORGANIC = {"work_speed": (0.9, 1.5), "move_speed": (3.0, 4.4), "carry": (2, 9)}
CONSTRUCT = {"work_speed": (0.5, 0.9), "move_speed": (1.8, 2.6), "carry": (6, 13)}
MAX_CAP = 1.5
MAX_CAPS_PER_SPECIES = {"organic": 4, "construct": 6}
RECIPE_RATIO = (1.0, 2.2)  # output value / input value
WORK_UNITS = (15, 130)
KEEPSAKE_MULT = (1.0, 1.15)  # keepsake stat_mods: one stat, strictly above 1, at most +15%


def load(d: Path, name: str):
    return json.loads((d / f"{name}.json").read_text(encoding="utf-8"))


def check(d: Path) -> tuple[list[str], list[str]]:
    errors: list[str] = []
    warns: list[str] = []
    items = {i["id"]: i for i in load(d, "items")}
    for sp in load(d, "species"):
        sid = sp["id"]
        ranges = CONSTRUCT if sp.get("kind") != "organic" else ORGANIC
        for stat, (lo, hi) in ranges.items():
            v = sp.get("stats", {}).get(stat)
            if v is None or not lo <= v <= hi:
                errors.append(f"species {sid}: {stat}={v} outside {lo}-{hi} for kind {sp.get('kind')}")
        caps = sp.get("capabilities", {})
        cap_limit = MAX_CAPS_PER_SPECIES["organic" if sp.get("kind") == "organic" else "construct"]
        if not 1 <= len(caps) <= cap_limit:
            errors.append(f"species {sid}: {len(caps)} capabilities (allowed 1-{cap_limit})")
        if any(v > MAX_CAP for v in caps.values()):
            errors.append(f"species {sid}: capability above {MAX_CAP}")
        if sum(1 for v in caps.values() if v >= 1.1) == len(caps) and len(caps) > 2:
            warns.append(f"species {sid}: strong at everything, needs a clear weakness")
        if "keepsake" in sp:
            mods = sp["keepsake"].get("stat_mods", {})
            if len(mods) != 1:
                errors.append(f"species {sid}: keepsake must boost exactly one stat (has {len(mods)})")
            for stat, mult in mods.items():
                if not KEEPSAKE_MULT[0] < mult <= KEEPSAKE_MULT[1]:
                    errors.append(f"species {sid}: keepsake {stat}={mult} outside ]{KEEPSAKE_MULT[0]} ; {KEEPSAKE_MULT[1]}]")
    for r in load(d, "recipes"):
        rid = r["id"]
        if not WORK_UNITS[0] <= r["work_units"] <= WORK_UNITS[1]:
            errors.append(f"recipe {rid}: work_units {r['work_units']} outside {WORK_UNITS}")
        try:
            vin = sum(items[s["item"]]["value"] * s["n"] for s in r["inputs"])
            vout = sum(items[s["item"]]["value"] * s["n"] for s in r["outputs"])
        except KeyError as e:
            errors.append(f"recipe {rid}: unknown item {e}")
            continue
        if vin > 0:
            ratio = vout / vin
            if not RECIPE_RATIO[0] <= ratio <= RECIPE_RATIO[1]:
                warns.append(f"recipe {rid}: output/input value ratio {ratio:.2f} outside {RECIPE_RATIO} (fine for fuel, treats and parts if intended)")
    for it in items.values():
        if it.get("value", 0) < 0:
            errors.append(f"item {it['id']}: negative value")
    return errors, warns


if __name__ == "__main__":
    base = Path(sys.argv[1] if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "content")
    errs, warns = check(base)
    for w in warns:
        print("warn :", w)
    for e in errs:
        print("ERROR:", e)
    print(f"{len(errs)} error(s), {len(warns)} warning(s)")
    sys.exit(1 if errs else 0)
