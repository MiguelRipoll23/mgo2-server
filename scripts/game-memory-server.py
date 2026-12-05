#!/usr/bin/env python3
"""A local HTTP server that reads (and, if allowed, writes) the game's memory.

Run it under sudo — `task_for_pid` needs root — then talk to it with curl:

    sudo python3 scripts/game-memory-server.py                 # attaches to RPCS3
    sudo python3 scripts/game-memory-server.py --target native # the Wine client
    sudo python3 scripts/game-memory-server.py --allow-write   # enables /write

    curl 'localhost:8765/status'
    curl 'localhost:8765/read?addr=0x011A6308&size=0x40'
    curl 'localhost:8765/read?addr=0x011A6308&size=0x40&type=u32'
    curl 'localhost:8765/value?addr=0x011A6308&type=u32'
    curl 'localhost:8765/pointer?addr=0x011A6308&offsets=0x28,0x34&size=0x40'
    curl 'localhost:8765/search?hex=00 00 1a de&start=0x01000000&limit=20'
    curl 'localhost:8765/search?text=Blood Bath'
    curl 'localhost:8765/search?value=2388&type=u16&align=2'
    curl 'localhost:8765/string?addr=0x...'
    curl 'localhost:8765/snapshot?name=a&addr=0x...&size=0x1000' ; curl 'localhost:8765/diff?name=a'
    curl 'localhost:8765/regions' ; curl 'localhost:8765/modules' (native only)
    curl -o dump.bin 'localhost:8765/read?addr=0x...&size=0x100000&format=raw'
    curl 'localhost:8765/write?addr=0x...&type=u32&value=5'  (with --allow-write)
    curl 'localhost:8765/attach?target=native&pid=1234'

Watches (polling; started by default
for rpcs3, every 5 ms, events also appended to .dumps/memory-watch.jsonl):

    curl 'localhost:8765/watch'                     # status + the live P2P slots now
    curl 'localhost:8765/watch/events?since=0&slot=0'
    curl 'localhost:8765/watch/captures'            # list; ?index=N for one in full
    curl 'localhost:8765/watch/add?addr=0x...&size=4&label=x&offsets=0x28'
    curl 'localhost:8765/watch/remove?id=1'  (or all=1)   curl 'localhost:8765/watch/clear'
    curl 'localhost:8765/watch/start?interval_ms=5' ; curl 'localhost:8765/watch/stop'

Addresses are the game's own: guest addresses for RPCS3 (the server adds
g_base_addr from RPCS3.log), process addresses for the native client. Add
`space=host` to pass a raw host address instead. Values are read in the target's
byte order (big for RPCS3, little for native) unless `endian=` says otherwise.

It listens on 127.0.0.1 only and refuses requests a web page could make (a foreign
Host header or any Origin), since it runs as root.
"""

from __future__ import annotations

import argparse
import json
import sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import parse_qs, urlparse

from memory_format_utils import (
    changed_ranges,
    decode_values,
    encode_value,
    hex_dump,
    parse_integer,
    parse_offsets,
    read_c_string,
    search_pattern,
    word_dump,
)
from memory_target_service import MemoryTargetService, TargetError, candidates
from memory_watch_service import MemoryWatchService

MAX_READ = 64 << 20


class MemoryRequestHandler(BaseHTTPRequestHandler):
    """Maps each path to one call on the target service."""

    service: MemoryTargetService
    watcher: MemoryWatchService

    def log_message(self, format: str, *args) -> None:  # noqa: A002 - base signature
        sys.stderr.write(f"{self.address_string()} {format % args}\n")

    # -- plumbing ------------------------------------------------------------

    def do_GET(self) -> None:  # noqa: N802 - http.server naming
        self.dispatch()

    def do_POST(self) -> None:  # noqa: N802 - http.server naming
        self.dispatch()

    def dispatch(self) -> None:
        host = (self.headers.get("Host") or "").split(":")[0]
        if host not in ("127.0.0.1", "localhost", "[::1]") or self.headers.get("Origin"):
            return self.send(403, "forbidden: local tools only\n")
        url = urlparse(self.path)
        self.query = {key: values[-1] for key, values in parse_qs(url.query).items()}
        name = url.path.strip("/").replace("-", "_").replace("/", "_") or "help"
        route = getattr(self, "route_" + name, None)
        if route is None:
            return self.send(404, f"no route {url.path}; see /help\n")
        try:
            route()
        except (TargetError, ValueError, KeyError, StubError, RuntimeError) as error:
            self.send(400, f"error: {error}\n")

    def send(self, code: int, body: str | bytes | dict | list, content_type: str = "") -> None:
        if isinstance(body, (dict, list)):
            body, content_type = json.dumps(body, indent=2) + "\n", "application/json"
        data = body.encode() if isinstance(body, str) else body
        self.send_response(code)
        self.send_header("Content-Type", content_type or "text/plain; charset=utf-8")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def number(self, key: str, default: int | None = None) -> int:
        return parse_integer(self.query.get(key), default)

    def optional_number(self, key: str) -> int | None:
        return parse_integer(self.query[key]) if self.query.get(key) else None

    def space(self) -> str:
        return self.query.get("space", "guest")

    def endian(self) -> str:
        self.service.ensure()
        return self.query.get("endian", self.service.endian())

    def size(self, default: int = 0x100) -> int:
        size = self.number("size", default)
        if not 0 < size <= MAX_READ:
            raise ValueError(f"size must be between 1 and {MAX_READ:#x}")
        return size

    def render(self, address: int, block: bytes) -> None:
        """A block as format=hex (default), raw, json, or typed rows via type=."""
        fmt, kind = self.query.get("format", "hex"), self.query.get("type")
        if fmt == "raw":
            return self.send(200, block, "application/octet-stream")
        if fmt == "json":
            return self.send(200, {"address": f"{address:#x}", "hex": block.hex()})
        if kind:
            return self.send(200, word_dump(block, address, kind, self.endian(), self.number("per_line", 4)))
        self.send(200, hex_dump(block, address))

    # -- routes --------------------------------------------------------------

    def route_help(self) -> None:
        self.send(200, __doc__ or "")

    def route_status(self) -> None:
        self.service.ensure()
        self.send(200, self.service.status())

    def route_processes(self) -> None:
        self.send(200, {kind: [{"pid": pid, "command": command} for pid, command in candidates(kind)]
                        for kind in ("rpcs3", "native")})

    def route_attach(self) -> None:
        self.send(200, self.service.attach(
            self.query.get("target", "rpcs3"), self.optional_number("pid"), self.optional_number("base")))

    def route_read(self) -> None:
        address = self.number("addr")
        self.render(address, self.service.read(address, self.size(), self.space()))

    def route_value(self) -> None:
        address, kind = self.number("addr"), self.query.get("type", "u32")
        count = self.number("count", 1)
        width = int(kind[1:]) // 8
        values = decode_values(self.service.read(address, width * count, self.space()), kind, self.endian())
        shown = [value if kind.startswith("f") else f"{value:#x} ({value})" for value in values]
        self.send(200, {"address": f"{address:#x}", "type": kind, "values": shown})

    def route_pointer(self) -> None:
        hops = self.service.follow(self.number("addr"), parse_offsets(self.query.get("offsets")))
        if "size" not in self.query:
            return self.send(200, hops)
        address = int(hops[-1]["address"], 16)
        block = self.service.read(address, self.size())
        self.send(200, json.dumps(hops) + "\n" + (
            word_dump(block, address, self.query["type"], self.endian()) if self.query.get("type")
            else hex_dump(block, address)))

    def route_string(self) -> None:
        address, utf16 = self.number("addr"), self.query.get("utf16") == "1"
        block = self.service.read(address, self.number("max", 0x200), self.space())
        self.send(200, {"address": f"{address:#x}", "string": read_c_string(block, utf16, self.endian())})

    def route_search(self) -> None:
        pattern = search_pattern(
            self.query.get("hex"), self.query.get("text"), self.query.get("value"),
            self.query.get("type", "u32"), self.endian(), self.query.get("utf16") == "1")
        hits = self.service.search(
            pattern, self.optional_number("start"), self.optional_number("end"),
            self.number("limit", 100), self.number("align", 1))
        context = self.number("context", 0)
        if not context:
            return self.send(200, {"count": len(hits), "hits": [f"{hit:#x}" for hit in hits]})
        dumps = [hex_dump(self.service.read(max(0, hit - context), 2 * context), max(0, hit - context))
                 for hit in hits]
        self.send(200, "\n".join(dumps))

    def route_regions(self) -> None:
        self.send(200, self.service.region_list())

    def route_modules(self) -> None:
        self.send(200, self.service.modules())

    def route_snapshot(self) -> None:
        name, address, size = self.query.get("name", "default"), self.number("addr"), self.size()
        self.service.snapshots[name] = (address, self.service.read(address, size, self.space()))
        self.send(200, {"name": name, "address": f"{address:#x}", "size": f"{size:#x}"})

    def route_diff(self) -> None:
        name = self.query.get("name", "default")
        if name not in self.service.snapshots:
            raise ValueError(f"no snapshot named {name!r}")
        address, before = self.service.snapshots[name]
        after = self.service.read(address, len(before), self.space())
        changes = [
            {"address": f"{address + offset:#x}", "before": before[offset:offset + length].hex(),
             "after": after[offset:offset + length].hex()}
            for offset, length in changed_ranges(before, after)
        ]
        if self.query.get("update") == "1":
            self.service.snapshots[name] = (address, after)
        self.send(200, {"name": name, "changes": changes})

    def route_write(self) -> None:
        address = self.number("addr")
        if self.query.get("hex"):
            data = bytes.fromhex(self.query["hex"].replace(" ", ""))
        else:
            data = encode_value(self.query["value"], self.query.get("type", "u32"), self.endian())
        self.service.write(address, data, self.space())
        self.send(200, {"address": f"{address:#x}", "wrote": data.hex()})

    # -- watches -------------------------------------------------------------

    def route_watch(self) -> None:
        self.send(200, self.watcher.status())

    def route_watch_start(self) -> None:
        self.send(200, self.watcher.start(float(self.query.get("interval_ms", "5"))))

    def route_watch_stop(self) -> None:
        self.send(200, self.watcher.stop())

    def route_watch_events(self) -> None:
        self.send(200, self.watcher.events_since(
            self.number("since", 0), self.number("limit", 200), self.optional_number("slot")))

    def route_watch_captures(self) -> None:
        self.send(200, self.watcher.capture_list(self.optional_number("index")))

    def route_watch_add(self) -> None:
        self.send(200, self.watcher.add_raw(self.number("addr"), self.number("size", 4),
                                            self.query.get("label", ""), parse_offsets(self.query.get("offsets"))))

    def route_watch_remove(self) -> None:
        if self.query.get("all") != "1" and "id" not in self.query:
            raise ValueError("remove wants id= or all=1")
        self.send(200, {"removed": self.watcher.remove_raw(self.optional_number("id"))})

    def route_watch_clear(self) -> None:
        self.watcher.clear()
        self.send(200, {"cleared": True})


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--port", type=int, default=8765)
    parser.add_argument("--target", choices=("rpcs3", "native"), default="rpcs3")
    parser.add_argument("--pid", type=int, help="attach to this pid instead of the newest match")
    parser.add_argument("--base", type=lambda text: int(text, 0), help="RPCS3 guest base; read from RPCS3.log otherwise")
    parser.add_argument("--allow-write", action="store_true", help="enable /write")
    parser.add_argument("--no-watch", action="store_true", help="do not start the memory watch")
    parser.add_argument("--watch-interval-ms", type=float, default=5.0)
    parser.add_argument("--watch-log", default=".dumps/memory-watch.jsonl", help="'' to keep events in memory only")
    arguments = parser.parse_args()

    service = MemoryTargetService(arguments.allow_write)
    try:
        print(json.dumps(service.attach(arguments.target, arguments.pid, arguments.base), indent=2))
    except TargetError as error:
        print(f"not attached yet: {error} (use /attach once the game runs)", file=sys.stderr)

    MemoryRequestHandler.service = service
    log = Path(arguments.watch_log) if arguments.watch_log else None
    if log is not None:
        log.parent.mkdir(parents=True, exist_ok=True)
    MemoryRequestHandler.watcher = MemoryWatchService(service, log)
    if arguments.target == "rpcs3" and not arguments.no_watch:
        MemoryRequestHandler.watcher.start(arguments.watch_interval_ms)
    server = ThreadingHTTPServer(("127.0.0.1", arguments.port), MemoryRequestHandler)
    print(f"listening on http://127.0.0.1:{arguments.port}/ — /help lists the routes", file=sys.stderr)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
