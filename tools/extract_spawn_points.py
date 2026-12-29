"""Writes the spawn points the gameplay host embeds, one JSON file per client stage.

Every stage's script hands `ComNetPlayerSetArgs` (ELF 0x759558) one marker list per rule
and side: `-off_init`/`-def_init` for a round's first spawn, `-off_resp`/`-def_resp` for a
respawn, and `-sne_init` for Sneaking's Snake and Mk. II. The lists name the same marker
families on every stage, so the families are stated here and their points are read from
each stage's GEOM, in the script's order.

A rule with no `respawn` comes back on its `initial` points. The host's reader is
StageSpawnFileUtils, which refuses a file that does not have this shape.

Stages saved by the Haven editor are read as they are: a marker moved, turned or added
there comes with the next run. A marker that is gone or is in two places stops the run,
because the game's script still names it once.

Usage: python3 tools/extract_spawn_points.py [--stages <directory>] [--output <directory>] [stage ...]
With no stage named, every stage is written.
"""

import argparse
import json
import sys
from pathlib import Path

from stage_markers import MAPS, STAGE_DIRECTORY, find_marker, read_markers, stage_path

OUTPUT = Path(__file__).parent.parent / "src/GameplayServer/Match/Data/Spawns"
SIDE_POINTS = 16
# The rules both sides share the points of: JSON name, marker prefix, number of points.
SHARED_RULES = {
    "deathmatch": ("DEATHMATCH_", 32),
    "stealthDeathmatch": ("SDM_", 32),
    "sneakingCapture": ("SCAP_", 32),
}
# The rules with sides: JSON name, marker family, number of respawn points.
SIDE_RULES = {
    "teamDeathmatch": ("TEAM_DEATHMATCH", 16),
    "rescue": ("RESCUE", 0),
    "capture": ("KEROTAN_RUGBY", 16),
    "base": ("HOMEBASE", 4),
    "bomb": ("BOMB", 16),
    "teamSneaking": ("TEAM_SNEAKING", 0),
    "interval": ("COMBAT_TRAINING", 16),
    "race": ("HOMEGATE", 4),
}


def spawns(map_id, stage, markers):
    """A stage's document, or a ValueError with every marker that has not one place."""
    faults = []

    def points(prefix, count):
        found = []
        for number in range(1, count + 1):
            try:
                found.append(find_marker(markers, f"PRP_{prefix}{number:02d}"))
            except ValueError as fault:
                faults.append(str(fault))
        return [dict(zip(("heading", "x", "y", "z"), point)) for point in found]

    def side(family, letter, respawns):
        lists = {"initial": points(f"{family}_{letter}", SIDE_POINTS)}
        if respawns:
            lists["respawn"] = points(f"RES_{family}_{letter}", respawns)
        return lists

    document = {
        "map": map_id,
        "stage": stage,
        **{rule: points(*shared) for rule, shared in SHARED_RULES.items()},
        **{
            rule: {"sideA": side(family, "A", respawns), "sideB": side(family, "B", respawns)}
            for rule, (family, respawns) in SIDE_RULES.items()
        },
        "sneaking": {
            "snake": points("SNEAKING_SNA_", SIDE_POINTS),
            "markTwo": points("SNEAKING_OTA_", SIDE_POINTS),
        },
    }
    if faults:
        raise ValueError("\n  ".join([f"{stage} cannot be written:", *faults]))
    return document


def render(value, indent=""):
    """JSON with one point per line, so a moved marker is a one-line diff."""
    if not isinstance(value, (dict, list)):
        return json.dumps(value)
    if isinstance(value, dict) and "heading" in value:
        return "{ " + ", ".join(f"{json.dumps(key)}: {number}" for key, number in value.items()) + " }"
    inner = indent + "  "
    if isinstance(value, dict):
        lines = [f"{json.dumps(key)}: {render(item, inner)}" for key, item in value.items()]
        opening, closing = "{}"
    else:
        lines = [render(item, inner) for item in value]
        opening, closing = "[]"
    return f"{opening}\n{inner}" + f",\n{inner}".join(lines) + f"\n{indent}{closing}"


def main():
    parser = argparse.ArgumentParser(description="Writes the host's spawn points from the client's stages.")
    parser.add_argument("--stages", default=STAGE_DIRECTORY, help="the client's stage directory")
    parser.add_argument("--output", type=Path, default=OUTPUT, help="where to write the files")
    parser.add_argument("stage", nargs="*", help="stages to write, such as n007a; all when none is named")
    arguments = parser.parse_args()
    unknown = set(arguments.stage) - set(MAPS.values())
    if unknown:
        parser.error(f"no map uses {', '.join(sorted(unknown))}")

    # Every stage is read before one is written, so a fault leaves the files as they were.
    try:
        documents = [
            spawns(map_id, stage, read_markers(stage_path(arguments.stages, stage)))
            for map_id, stage in MAPS.items()
            if not arguments.stage or stage in arguments.stage
        ]
    except ValueError as fault:
        sys.exit(str(fault))

    arguments.output.mkdir(parents=True, exist_ok=True)
    for document in documents:
        path = arguments.output / f"{document['stage']}.json"
        path.write_text(render(document) + "\n", encoding="utf-8")
        print(path)


if __name__ == "__main__":
    main()
