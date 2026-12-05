#!/usr/bin/env python3
"""Where MGO2.ELF keeps its peer-to-peer state, and how to read one frame of it.

Every offset is the image's own (Ghidra names in brackets):

* `0x011A6308` holds the P2P instance pointer (docs/analysis/udp-record-dispatch.md §2).
* `instance + 0x28` points at 24 session slots, `0x6D8` apart. A session's byte `+4` is
  its state (0 free, 1 closed by `P2P_Session_Close` when a queue append does not fit —
  the state `Supervisor_ClientTick_CheckHostLink` turns into error 0x2001), `+0x34/+0x38/
  +0x3c` point at its record queues (halfwords: capacity at `+0`, used at `+2`), and `+0x58`
  is the timebase stamp of the last accepted datagram (`P2P_Session_IsAliveWithin`).
* The match object is a separate allocation: `0x011A6378` holds a pointer to the word that
  holds it (`P2P_LeaveSessionNotifyingPeers`, `P2P_PhaseTick_SendOperations` 0x2729d8).
  It is all zeros in the lobby.
* `match + 0xd4` holds 24 player entries, `0x74` apart (`P2P_ChannelEntry_Tick`):
  `+0` slot byte, `+2` entry state halfword (0x202, 0x217, 0x303 …), `+4` session pointer,
  `+8` flags — `0x8000` is the red CONNECTION NOT STABLE text, set when the session was
  not alive within timing(8); `0x1000` when not alive within 30 s.
* `match + 0xc0` session state (`0x300` once `P2P_LeaveSessionNotifyingPeers` ran),
  `+0xbcc` flags (`0x200000`: a peer late beyond timing(9) was counted), `+0xc06` that count.
* `0x011A6504` holds the pointer to the ten u32 timing settings (`P2P_GetTimingSetting`).
"""

from __future__ import annotations

import struct

INSTANCE_STATIC = 0x011A6308
MATCH_STATIC = 0x011A6378
TIMING_STATIC = 0x011A6504
SLOTS = 24
SESSION_STRIDE = 0x6D8
ENTRY_BASE = 0xD4
ENTRY_STRIDE = 0x74
QUEUE_NAMES = ("queue_34", "queue_38", "queue_3c")
QUEUE_OFFSETS = (0x34, 0x38, 0x3C)
NEVER_STAMPED = 0x0100000000000000

ENTRY_FLAG_NAMES = {
    0x8000: "NOT_STABLE",
    0x1000: "DEAD_30S",
    0x0800: "0x800",
    0x0400: "0x400",
    0x0080: "0x80",
    0x0040: "0x40",
    0x0010: "0x10",
    0x0002: "0x2",
    0x0001: "0x1",
}


def u16(block: bytes, offset: int) -> int:
    return struct.unpack_from(">H", block, offset)[0]


def u32(block: bytes, offset: int) -> int:
    return struct.unpack_from(">I", block, offset)[0]


def u64(block: bytes, offset: int) -> int:
    return struct.unpack_from(">Q", block, offset)[0]


def flag_names(flags: int) -> list[str]:
    """The named bits of an entry's flags, then any others as hex."""
    names = [name for bit, name in ENTRY_FLAG_NAMES.items() if flags & bit]
    rest = flags & ~sum(ENTRY_FLAG_NAMES)
    if rest:
        names.append(f"{rest:#x}")
    return names


def decode_entry(block: bytes, slot: int) -> dict:
    offset = slot * ENTRY_STRIDE
    return {
        "slot_byte": block[offset],
        "state": u16(block, offset + 2),
        "session": u32(block, offset + 4),
        "flags": u32(block, offset + 8),
    }


def decode_session(block: bytes, slot: int) -> dict:
    offset = slot * SESSION_STRIDE
    return {
        "state": block[offset + 4],
        "queues": [u32(block, offset + queue) for queue in QUEUE_OFFSETS],
        "last_heard": u64(block, offset + 0x58),
    }


def decode_match(block: bytes) -> dict:
    """The match object's fields, from its first 0xc10 bytes."""
    return {
        "session_state": u32(block, 0xC0),
        "flags": u32(block, 0xBCC),
        "late_count": block[0xC06],
    }


INSTANCE_SPAN = 0x30
MATCH_SPAN = 0xC10
ENTRY_SPAN = SLOTS * ENTRY_STRIDE
SESSION_SPAN = SLOTS * SESSION_STRIDE
