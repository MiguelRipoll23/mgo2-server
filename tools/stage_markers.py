"""Reads the markers of the client's stages, for the tools that write the host's stage data.

A marker's position and heading come from the stage's GEOM as the client reads them (ELF
0x1A5E28): the effect index holds the position slot in bits 0-9 and the rotation slot in
bits 10-19, and the heading is the rotation's second 16-bit value.
"""

import glob
import os
import struct
import sys

STAGE_DIRECTORY = "/Users/miguel/Documents/Metal Gear Online 2/game/stage"
PROPS_CHUNK = 6
MAGIC = 0x0BF68BFE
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


def byte_order(data, path):
    """The byte order of a GEOM: little-endian on the PC, big-endian on the PS3."""
    for order in "<>":
        if len(data) >= 4 and struct.unpack_from(order + "I", data)[0] == MAGIC:
            return order
    raise ValueError(
        f"{path} is no GEOM, or a PS3 stage that is still encrypted. "
        "Write that one for the Arcade version first, with Export to another game in Haven.")


def read_markers(path, convert=round):
    """Position and heading of every effect in a GEOM, by name hash.

    A name can have several places, as Haven lets a marker be copied: they are all kept, and
    find_marker refuses such a name.
    """
    with open(path, "rb") as file:
        data = file.read()
    order = byte_order(data, path)

    def read(layout, offset):
        return struct.unpack_from(order + layout, data, offset)

    for index in range(read("i", 8)[0]):
        entry = 32 + 12 * index
        size, base = read("ii", entry + 4)
        if read("H", entry)[0] == PROPS_CHUNK:
            break
    else:
        raise ValueError(f"{path} has no props chunk")

    markers, seen, pending = {}, set(), [0]
    while pending:
        record = pending.pop()
        if record in seen or record < 0 or record + 16 > size:
            continue
        seen.add(record)
        following, child, name, slots = read("iiIi", base + record)
        position, rotation = slots & 0x3FF, (slots >> 10) & 0x3FF
        if position:
            point = read("3f", base + record + position * 8)
            # A marker with no rotation faces heading zero, as the client reads it.
            heading = read("h", base + record + rotation * 8 + 2)[0] if rotation else 0
            markers.setdefault(name & 0xFFFFFF, set()).add((heading, *map(convert, point)))
        if child > 0:
            pending.append(record + child)
        if following:
            pending.append(record + following)
    return markers


def find_marker(markers, name):
    """The one place of a marker."""
    places = markers.get(name_hash(name), ())
    if len(places) != 1:
        raise ValueError(f"{name} is {'missing' if not places else f'in {len(places)} places'}")
    return next(iter(places))


def stage_path(directory, stage):
    """The GEOM the stage's script loads: named after the stage, or the folder's only one.

    sm_dd has n021a.geom. n007a has an n007b.geom beside its own, which its script never
    names (`GM_COM_GeoSetMainGeom -geom n007a`) but Haven opens first.
    """
    path = os.path.join(directory, stage, stage + ".geom")
    found = sorted(glob.glob(os.path.join(directory, stage, "*.geom")))
    if path in found:
        for other in found:
            if other != path:
                print(f"{stage}: the game reads {stage}.geom, so edits in {os.path.basename(other)} are ignored",
                      file=sys.stderr)
        return path
    if len(found) != 1:
        raise ValueError(f"{os.path.join(directory, stage)} has no {stage}.geom")
    return found[0]
