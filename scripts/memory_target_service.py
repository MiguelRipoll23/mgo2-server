#!/usr/bin/env python3
"""The process the memory server reads: which one, where its memory starts, and how.

Two targets are understood:

* `rpcs3` — MGO2.ELF under the emulator. Guest addresses are big-endian PS3
  addresses; the host address is `g_base_addr + guest`, and the base moves from
  run to run, so it is read from the newest `vm::g_base_addr` line of RPCS3.log.
* `native` — the Windows client run under Wine. Addresses are the process's own,
  little-endian, and PE images are found by their `MZ` headers.

Every address a caller passes is in the target's own space ("guest" for rpcs3)
unless it asks for `space=host`.
"""

from __future__ import annotations

import ctypes
import os
import re
import struct
import subprocess
import threading
from pathlib import Path

from process_memory_utils import (
    KERN_SUCCESS,
    libc,
    mach_port_t,
    mach_vm_address_t,
    read_memory,
    regions,
)

GUEST_SPAN = 1 << 32
# Under sudo the home that holds RPCS3's log is the invoking user's, not root's.
RPCS3_LOG = Path(os.path.expanduser("~" + os.environ.get("SUDO_USER", ""))) / "Library/Caches/rpcs3/RPCS3.log"
BASE_LINE = re.compile(rb"vm::g_base_addr = ([0-9a-fA-F]+)")
RPCS3_PATTERN = re.compile(r"/rpcs3(\s|$)", re.IGNORECASE)
NATIVE_PATTERN = re.compile(r"mgo.*\.exe|\.exe.*mgo", re.IGNORECASE)
SEARCH_CHUNK = 16 << 20

libc.mach_vm_write.argtypes = [mach_port_t, mach_vm_address_t, ctypes.c_void_p, ctypes.c_uint32]
libc.mach_vm_write.restype = ctypes.c_int


class TargetError(Exception):
    """A request the attached target cannot answer, with why."""


def list_processes() -> list[tuple[int, str]]:
    """Every process as (pid, command line)."""
    output = subprocess.run(
        ["ps", "-axo", "pid=,command="], capture_output=True, text=True, check=False
    ).stdout
    processes = []
    for line in output.splitlines():
        pid, _, command = line.strip().partition(" ")
        if pid.isdigit():
            processes.append((int(pid), command.strip()))
    return processes


def candidates(kind: str) -> list[tuple[int, str]]:
    """Processes that look like the `kind` target, newest pid last."""
    pattern = RPCS3_PATTERN if kind == "rpcs3" else NATIVE_PATTERN
    own = os.getpid()
    return [(pid, command) for pid, command in list_processes() if pid != own and pattern.search(command)]


def rpcs3_base(log: Path = RPCS3_LOG) -> int:
    """The guest base of the newest emulator run, from the tail of RPCS3.log."""
    try:
        with log.open("rb") as handle:
            data = handle.read()
    except OSError as error:
        raise TargetError(f"cannot read {log}: {error}; pass base= to attach") from error
    found = BASE_LINE.findall(data)
    if not found:
        raise TargetError(f"no vm::g_base_addr line in {log}; pass base= to attach")
    return int(found[-1], 16)


class MemoryTargetService:
    """One attached process and everything the routes read from or write to it."""

    def __init__(self, allow_write: bool) -> None:
        self.allow_write = allow_write
        self.lock = threading.Lock()
        self.kind: str | None = None
        self.pid: int | None = None
        self.task = mach_port_t(0)
        self.base = 0
        self.wanted: str | None = None
        self.snapshots: dict[str, tuple[int, bytes]] = {}

    # -- attaching -----------------------------------------------------------

    def attach(self, kind: str, pid: int | None = None, base: int | None = None) -> dict:
        """Open the task of the `kind` process, the newest one unless `pid` is given."""
        if kind not in ("rpcs3", "native"):
            raise TargetError("target must be rpcs3 or native")
        self.wanted = kind
        if pid is None:
            found = candidates(kind)
            if not found:
                raise TargetError(f"no {kind} process is running")
            pid = found[-1][0]
        task = mach_port_t(0)
        result = libc.task_for_pid(libc.mach_task_self(), pid, ctypes.byref(task))
        if result != KERN_SUCCESS:
            raise TargetError(
                f"task_for_pid({pid}) failed ({result}); the server must run under sudo"
            )
        resolved = (base if base is not None else rpcs3_base()) if kind == "rpcs3" else 0
        with self.lock:
            self.kind, self.pid, self.task, self.base = kind, pid, task, resolved
            self.snapshots.clear()
        return self.status()

    def ensure(self) -> None:
        """Fail unless a live process is attached; re-attach if it restarted."""
        if self.kind is None or self.pid is None:
            if self.wanted is None:
                raise TargetError("nothing attached: call /attach?target=rpcs3 or target=native")
            self.attach(self.wanted)  # the game was not up yet when the server started
            return
        try:
            os.kill(self.pid, 0)
        except ProcessLookupError:
            stale = self.kind
            self.kind = None
            self.attach(stale)

    def status(self) -> dict:
        """What is attached, and whether its first guest page reads."""
        info: dict = {
            "target": self.kind,
            "pid": self.pid,
            "base": f"{self.base:#x}",
            "endian": self.endian(),
            "address_space": "guest" if self.kind == "rpcs3" else "host",
            "writes": self.allow_write,
            "snapshots": sorted(self.snapshots),
        }
        if self.kind == "rpcs3":
            header = read_memory(self.task, self.base + 0x10000, 4)
            info["guest_0x10000"] = header.hex()
        return info

    def endian(self) -> str:
        return "big" if self.kind == "rpcs3" else "little"

    # -- addresses -----------------------------------------------------------

    def host_address(self, address: int, space: str = "guest") -> int:
        """The host address of `address` in the given space."""
        if space == "host" or self.kind != "rpcs3":
            return address
        if not 0 <= address < GUEST_SPAN:
            raise TargetError(f"guest address {address:#x} is outside the 4 GiB guest space")
        return self.base + address

    def target_address(self, host: int) -> int:
        """`host` in the target's own space (guest for rpcs3)."""
        return host - self.base if self.kind == "rpcs3" else host

    def span(self) -> tuple[int, int]:
        """The host range searches walk by default."""
        if self.kind == "rpcs3":
            return self.base, self.base + GUEST_SPAN
        return 0, 1 << 47

    # -- reading and writing -------------------------------------------------

    def read(self, address: int, size: int, space: str = "guest") -> bytes:
        self.ensure()
        return read_memory(self.task, self.host_address(address, space), size)

    def write(self, address: int, data: bytes, space: str = "guest") -> None:
        if not self.allow_write:
            raise TargetError("writes are off; restart the server with --allow-write")
        self.ensure()
        buffer = ctypes.create_string_buffer(data, len(data))
        result = libc.mach_vm_write(
            self.task, self.host_address(address, space), ctypes.addressof(buffer), len(data)
        )
        if result != KERN_SUCCESS:
            raise TargetError(f"mach_vm_write failed ({result}); the page may be read-only")

    def pointer(self, address: int) -> int:
        """The pointer stored at `address`: 32-bit for both games."""
        return struct.unpack(">I" if self.endian() == "big" else "<I", self.read(address, 4))[0]

    def follow(self, address: int, offsets: list[int]) -> list[dict]:
        """Walk `[[address] + o1] + o2 ...`, reporting every hop."""
        hops = [{"address": f"{address:#x}"}]
        current = address
        for offset in offsets:
            value = self.pointer(current)
            current = value + offset
            hops.append({"pointer": f"{value:#x}", "offset": f"{offset:#x}", "address": f"{current:#x}"})
        return hops

    def region_list(self) -> list[dict]:
        """The readable regions inside the target's span, in its own addresses."""
        self.ensure()
        low, high = self.span()
        out = []
        for address, size, protection in regions(self.task):
            if address + size <= low or address >= high:
                continue
            out.append(
                {
                    "address": f"{self.target_address(address):#x}",
                    "size": f"{size:#x}",
                    "protection": "".join(
                        flag if protection & bit else "-"
                        for flag, bit in (("r", 1), ("w", 2), ("x", 4))
                    ),
                }
            )
        return out

    def search(
        self, pattern: re.Pattern[bytes], start: int | None, end: int | None, limit: int, align: int
    ) -> list[int]:
        """Target addresses where `pattern` matches, region by region."""
        self.ensure()
        low, high = self.span()
        if start is not None:
            low = max(low, self.host_address(start))
        if end is not None:
            high = min(high, self.host_address(end))
        hits: list[int] = []
        overlap = 256
        for address, size, _ in regions(self.task):
            region_low, region_high = max(address, low), min(address + size, high)
            if region_low >= region_high:
                continue
            cursor = region_low
            while cursor < region_high and len(hits) < limit:
                length = min(SEARCH_CHUNK + overlap, region_high - cursor)
                block = read_memory(self.task, cursor, length)
                for match in pattern.finditer(block):
                    if match.start() >= SEARCH_CHUNK and cursor + length < region_high:
                        break
                    host = cursor + match.start()
                    if host % align == 0:
                        hits.append(self.target_address(host))
                        if len(hits) >= limit:
                            break
                cursor += SEARCH_CHUNK
            if len(hits) >= limit:
                break
        return hits

    def modules(self) -> list[dict]:
        """PE images mapped in the native client: base, size and export name."""
        self.ensure()
        if self.kind != "native":
            raise TargetError("modules are listed for the native client only")
        found = []
        for address, size, _ in regions(self.task):
            header = read_memory(self.task, address, 0x400)
            if header[:2] != b"MZ":
                continue
            pe_offset = struct.unpack_from("<I", header, 0x3C)[0]
            if pe_offset + 0x100 > len(header) or header[pe_offset : pe_offset + 4] != b"PE\0\0":
                continue
            optional = pe_offset + 24
            is_64 = struct.unpack_from("<H", header, optional)[0] == 0x20B
            image_size = struct.unpack_from("<I", header, optional + 56)[0]
            export_rva = struct.unpack_from("<I", header, optional + (112 if is_64 else 96))[0]
            name = ""
            if export_rva:
                name_rva = struct.unpack("<I", read_memory(self.task, address + export_rva + 12, 4))[0]
                name = read_memory(self.task, address + name_rva, 64).split(b"\0")[0].decode("latin-1")
            found.append({"base": f"{address:#x}", "size": f"{image_size:#x}", "name": name, "pe64": is_64})
        return found
