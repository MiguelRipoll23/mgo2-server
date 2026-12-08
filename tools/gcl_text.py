#!/usr/bin/env python3
"""Print the six translations of a string resource from a decompiled resources.gcl.

The client resolves text with StringResource_Resolve(tag, id) (ELF 0x23EBD8): `id` is the
position of a record among the registered set's records, counted from the set's first record.
Each record holds six pool-relative values (JP, EN, FR, DE, IT, ES); the string's index is
`pool_start - 1 + value`, where the pool starts right after the set's last record.

    python3 tools/gcl_text.py lobby 0x366            # lobby modal text (tag 0xF914BF)
    python3 tools/gcl_text.py hud 0xEB               # in-game HUD notice (tag 0x86202D)
    python3 tools/gcl_text.py hud 0xEB --stage n010a

`lobby` uses stage/lobby, set [2f0293] (records 13376..14640).
`hud` uses a gameplay stage (default n001a), set [a2e0fe] (records 2338..2859); every gameplay
stage declares it at the same records. Point MGO2_GAME at the game folder if it is elsewhere.
"""
import os
import re
import sys

GAME = os.environ.get("MGO2_GAME", os.path.expanduser("~/Documents/Metal Gear Online 2/game"))
SETS = {"lobby": ("[2f0293]", "lobby"), "hud": ("[a2e0fe]", None)}
LANGUAGES = ("JP", "EN", "FR", "DE", "IT", "ES")


def load(stage):
    folder = os.path.join(GAME, "stage", stage, "scenerio")
    rows = {}
    with open(os.path.join(folder, "resources.gcl"), encoding="utf-8", errors="replace") as handle:
        for line in handle:
            match = re.match(r"^(\d+) (\w) (.*)$", line.rstrip("\n"))
            if match:
                rows[int(match.group(1))] = (match.group(2), match.group(3))
    with open(os.path.join(folder, "script.gcl"), encoding="utf-8", errors="replace") as handle:
        script = handle.read()
    return rows, script


def set_range(script, set_name):
    match = re.search(re.escape(f"-set {set_name}") + r" \$res:(\d+) \$res:(\d+)", script)
    if not match:
        raise SystemExit(f"set {set_name} is not declared by this stage")
    return int(match.group(1)), int(match.group(2))


def main():
    args = sys.argv[1:]
    if len(args) < 2 or args[0] not in SETS:
        print(__doc__)
        raise SystemExit(1)
    stage = "lobby" if args[0] == "lobby" else "n001a"
    if "--stage" in args:
        stage = args[args.index("--stage") + 1]
    set_name, _ = SETS[args[0]]
    rows, script = load(stage)
    first, last = set_range(script, set_name)
    identifier = int(args[1], 0)
    kind, body = rows[first + identifier]
    values = [int(part) for part in body.split() if part.isdigit()][-6:]
    print(f"id 0x{identifier:X} -> record {first + identifier}: {body}")
    for language, value in zip(LANGUAGES, values):
        text = rows.get(last + value, ("", ""))[1] if value else "(none)"
        print(f"  {language}: {text}")


if __name__ == "__main__":
    main()
