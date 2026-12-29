"""Writes the C# rows of SneakingSpawnUtils from the client's stages.

Every stage's Sneaking resource (`ComNetPlayerSetArgs -sne_init`) lists the same 32
markers: PRP_SNEAKING_SNA_01-16 for Snake and PRP_SNEAKING_OTA_01-16 for Mk. II. This
reads their position and heading from each stage's GEOM as the client does (ELF
0x1A5E28): the effect index holds the position slot in bits 0-9 and the rotation slot in
bits 10-19, and the heading is the rotation's second 16-bit value.

Usage: python3 tools/extract_sneaking_spawns.py [stage directory]
"""

import glob
import os
import struct
import sys

STAGE_DIRECTORY = "/Users/miguel/Documents/Metal Gear Online 2/game/stage"
PROPS_CHUNK = 6
# Map ids in MatchMapUtils' order.
MAPS = {
    1: "n001a", 2: "n002a", 3: "n003a", 4: "n004a", 5: "n005a", 6: "n006a",
    7: "n007a", 8: "n008a", 9: "n009a", 10: "n010a", 11: "n018a", 12: "n012a",
    13: "n013a", 14: "n014a", 15: "n015a", 17: "sm_dd", 18: "sm_ll", 19: "n024a",
    20: "n022a", 21: "n023a", 22: "n020a", 23: "n025a", 24: "n026a",
    # Added maps, which docs/custom-maps.md of mgo2-patcher makes.
    25: "s01a60l", 26: "s04a70l",
}


def name_hash(name):
    value = 0
    for character in name:
        value = (((value >> 19) | (value << 5)) + ord(character)) & 0xFFFFFF
    return value


def read_markers(path, convert=round):
    """Position and heading of every effect in a GEOM, by name hash."""
    with open(path, "rb") as file:
        data = file.read()
    for index in range(struct.unpack_from("<i", data, 8)[0]):
        entry = 32 + 12 * index
        size, base = struct.unpack_from("<ii", data, entry + 4)
        if struct.unpack_from("<H", data, entry)[0] == PROPS_CHUNK:
            break
    else:
        raise ValueError(f"{path} has no props chunk")

    markers, seen, pending = {}, set(), [0]
    while pending:
        record = pending.pop()
        if record in seen or record < 0 or record + 16 > size:
            continue
        seen.add(record)
        following, child, name, slots = struct.unpack_from("<iiIi", data, base + record)
        position, rotation = slots & 0x3FF, (slots >> 10) & 0x3FF
        if position:
            point = struct.unpack_from("<3f", data, base + record + position * 8)
            # A marker with no rotation faces heading zero, as the client reads it.
            heading = (
                struct.unpack_from("<h", data, base + record + rotation * 8 + 2)[0]
                if rotation else 0)
            markers[name & 0xFFFFFF] = (heading, *(convert(value) for value in point))
        if child > 0:
            pending.append(record + child)
        if following:
            pending.append(record + following)
    return markers


def main():
    directory = sys.argv[1] if len(sys.argv) > 1 else STAGE_DIRECTORY
    for map_id, stage in MAPS.items():
        path = os.path.join(directory, stage, stage + ".geom")
        if not os.path.exists(path):
            path = glob.glob(os.path.join(directory, stage, "*.geom"))[0]
        markers = read_markers(path)
        print(f"        [{map_id}] = // {stage}\n        [")
        for family in ("SNA", "OTA"):
            points = [markers[name_hash(f"PRP_SNEAKING_{family}_{number:02d}")]
                      for number in range(1, 17)]
            for start in range(0, 16, 4):
                print("            " + " ".join(
                    "new({}, {}, {}, {}),".format(*point)
                    for point in points[start:start + 4]))
        print("        ],")


if __name__ == "__main__":
    main()
