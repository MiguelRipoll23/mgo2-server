"""Prints the rows of the gameplay host's stage tables for maps that are not in them yet.

Every row is read from the stage's own props and script, as the remarks of each table and
docs/protocol/RULE_HOST_OBJECTIVES.md section 6 say. The spawns have tools of their own
(extract_spawn_points.py, extract_sneaking_spawns.py).

Usage: python3 tools/extract_stage_tables.py <stage directory> <map id>=<stage>=<script.gcl> ...
"""

import os
import re
import sys

from extract_sneaking_spawns import name_hash, read_markers

GATES = ["PRP_HOMEGATE_A", "PRP_HOMEGATE_B"] + [f"PRP_GATE{number:02d}" for number in range(1, 11)]
BASES = [f"PRP_BASE{number:02d}" for number in range(1, 6)]
SUPPLY_BASES = [f"PRP_{rule}_SUPBASE_{side}" for rule in ("TDM", "CAP", "BOMB", "CT") for side in "AB"]
SUPPLY_BASES += ["PRP_DM_SUPBASE", "PRP_SCAP_SUPBASE"]


def truncate(value):
    """Toward zero; a value within a hundredth of a whole number is that number (4999.999 is 5000)."""
    nearest = round(value)
    return nearest if abs(value - nearest) < 0.01 else int(value)


class Stage:
    def __init__(self, directory, name, script):
        self.markers = read_markers(os.path.join(directory, name, name + ".geom"), float)
        with open(script, encoding="utf-8") as file:
            self.script = file.read()

    def point(self, prop):
        return tuple(map(truncate, self.markers[name_hash(prop)][1:]))

    def positions(self, props):
        return ", ".join(f"new({x}, {y}, {z})" for x, y, z in map(self.point, props))

    def areas(self, props):
        """Each prop with its four corners: PRP_GATE01 has PRP_RES_GATE01_01, PRP_HOMEGATE_A has PRP_RES_HOMEGATE_A01."""
        names = []
        for prop in props:
            corner = prop.replace("PRP_", "PRP_RES_") + ("" if prop[-1].isalpha() else "_")
            names += [prop] + [f"{corner}{number:02d}" for number in range(1, 5)]
        return self.numbers(names)

    def numbers(self, props):
        return ", ".join(str(value) for prop in props for value in self.point(prop))

    def scaled(self, prop, lift):
        """A point as the wire has it: x and z in tenths."""
        x, y, z = self.point(prop)
        return f"new({int(x / 10)}, {y + lift}, {int(z / 10)})"

    def race(self):
        first = re.search(r"\[e1a01c\][\s\\]*-goalA (\d+)[\s\\]*-goalB (\d+)", self.script).groups()
        links = {}
        for base, others in re.findall(r"\[a52c7f\][\s\\]*-base (\d+)[\s\\]*-link ([\d ]+)", self.script):
            links[int(base)] = sum(1 << number for number in {int(base), *map(int, others.split())})
        return first, ", ".join(f"0x{links[number]:03x}" for number in range(len(GATES)))

    def reset_time(self):
        return re.search(r"-resettime (\d+)", self.script).group(1)


def print_rows(map_id, stage):
    def scaled(props, lift=900):
        return "[" + ", ".join(stage.scaled(prop, lift) for prop in props) + "]"

    print(f"""CustomPointTableUtils
        [{map_id}] = new(
            Capture: {scaled(["PRP_RUGBY_TGT_01", "PRP_RUGBY_TGT_02"])},
            Rescue: {scaled(["PRP_RES_TGT_01"])},
            TeamSneaking: {scaled(["PRP_TEAM_SNEAKING_TGT_01", "PRP_TEAM_SNEAKING_TGT_02"])},
            Bomb: {scaled(["PRP_TGT_BOMB"])},
            SneakingCapture: {scaled(["PRP_SCAP_TGT_00"])},
            Race: {scaled(["PRP_TRACE_TGT_A", "PRP_TRACE_TGT_B"])}),
StageAreaTableUtils
        [{map_id}] = new(
            [{stage.numbers(SUPPLY_BASES)}],
            [{stage.areas(["PRP_HOMEBASE_A", "PRP_HOMEBASE_B"])}],
            [{stage.areas(BASES)}],
            [{stage.numbers(["PRP_BOMB_AREA01", "PRP_BOMB_AREA02"])}]),
StageRaceAreaTableUtils
        [{map_id}] =
        [{stage.areas(GATES)}],
ItemBoxPlacementUtils
        [{map_id}] = (
            {scaled([f"PRP_ENVG{number:02d}" for number in range(1, 5)], 250)},
            {scaled([f"PRP_DRUM{number:02d}" for number in range(1, 5)], 250)}),
RuleRacePointTableUtils
        [{map_id}] = new(
            [{stage.positions(GATES)}],
            {stage.race()[0][0]},
            {stage.race()[0][1]},
            [{stage.race()[1]}]),
RuleStagePointTableUtils
        [{map_id}] = new(
            {stage.positions(["PRP_RUGBY_GOAL_A0"])},
            {stage.positions(["PRP_RUGBY_GOAL_B0"])},
            {stage.positions(["PRP_RES_GOAL_00"])},
            {stage.positions(["PRP_TEAM_SNEAKING_GOAL_01"])},
            [{stage.positions(["PRP_BOMB_AREA01", "PRP_BOMB_AREA02"])}],
            [{stage.positions(BASES)}],
            {stage.reset_time()}),
""")


def main():
    directory, *maps = sys.argv[1:]
    for entry in maps:
        map_id, name, script = entry.split("=")
        print_rows(int(map_id), Stage(directory, name, script))


if __name__ == "__main__":
    main()
