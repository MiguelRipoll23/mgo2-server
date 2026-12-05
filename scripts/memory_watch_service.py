#!/usr/bin/env python3
"""Polls the game's memory and records every change worth knowing, with timestamps.

MGO2 Emu runs LLVM-only, so a breakpoint can never fire there; what can be done is
reading guest memory from outside, often enough that no transition is missed. Each
tick reads the P2P instance (its 24 player entries included), the 24 sessions and the
queue headers of every live one, compares them with the previous tick, and turns each
difference into an event. A transition the red text or a disconnect is made of —
`0x8000` set on an entry, a session going to state 1, the module leaving its session —
also takes a capture: that slot's whole entry and session, its queue history over the
last ten seconds and the events that led up to it.

Raw watches (any address, optionally through a pointer chain) ride the same tick.
"""

from __future__ import annotations

import json
import os
import threading
import time
from collections import deque
from pathlib import Path

import p2p_layout_utils as layout
from memory_target_service import MemoryTargetService, TargetError

SILENCE_MARKS = (1000, 2000, 5000, 10000, 20000, 30000)
QUEUE_BANDS = (50, 75, 90, 100)
HISTORY_SECONDS = 10.0
HISTORY_STEP = 0.1


def queue_band(used: int, capacity: int) -> int:
    """Which quarter-ish band a queue's fill is in: 0 below half, 4 when full."""
    if not capacity:
        return 0
    percent = used * 100 // capacity
    return sum(percent >= mark for mark in QUEUE_BANDS)


class MemoryWatchService:
    """The polling thread, its events and captures, and the raw watches it carries."""

    def __init__(self, target: MemoryTargetService, log_path: Path | None) -> None:
        self.target = target
        self.log_path = log_path
        self.lock = threading.Lock()
        self.events: deque[dict] = deque(maxlen=5000)
        self.captures: deque[dict] = deque(maxlen=50)
        self.history: deque[dict] = deque(maxlen=int(HISTORY_SECONDS / HISTORY_STEP))
        self.raw: dict[int, dict] = {}
        self.next_raw = 1
        self.sequence = 0
        self.interval = 0.005
        self.thread: threading.Thread | None = None
        self.running = False
        self.previous: dict | None = None
        self.heard: dict[int, tuple[int, float, int]] = {}
        self.timing: list[int] = []
        self.ticks = 0
        self.slowest = 0.0
        self.error: str | None = None
        self.frame: dict | None = None

    # -- control -------------------------------------------------------------

    def start(self, interval_ms: float) -> dict:
        self.interval = max(interval_ms, 1) / 1000
        if not self.running:
            self.running = True
            self.thread = threading.Thread(target=self.loop, name="memory-watch", daemon=True)
            self.thread.start()
        return self.status()

    def stop(self) -> dict:
        self.running = False
        return self.status()

    def status(self) -> dict:
        return {
            "running": self.running, "interval_ms": self.interval * 1000, "ticks": self.ticks,
            "slowest_tick_ms": round(self.slowest * 1000, 2), "error": self.error,
            "timing_settings_ms": self.timing, "events": self.sequence,
            "captures": len(self.captures), "raw_watches": list(self.raw.values()),
            "now": self.frame,
        }

    def add_raw(self, address: int, size: int, label: str, offsets: list[int]) -> dict:
        with self.lock:
            watch = {"id": self.next_raw, "address": f"{address:#x}", "size": size,
                     "label": label, "offsets": [f"{offset:#x}" for offset in offsets]}
            self.raw[self.next_raw] = {**watch, "_address": address, "_offsets": offsets, "_last": None}
            self.next_raw += 1
            return watch

    def remove_raw(self, watch_id: int | None) -> int:
        with self.lock:
            gone = list(self.raw) if watch_id is None else [watch_id] if watch_id in self.raw else []
            for key in gone:
                del self.raw[key]
            return len(gone)

    def events_since(self, sequence: int, limit: int, slot: int | None) -> list[dict]:
        with self.lock:
            rows = [event for event in self.events
                    if event["sequence"] > sequence and (slot is None or event.get("slot") == slot)]
        return rows[-limit:]

    def capture_list(self, index: int | None) -> list[dict] | dict:
        with self.lock:
            if index is not None:
                return self.captures[index]
            return [{"index": number, "time": capture["time"], "reason": capture["reason"],
                     "slot": capture.get("slot")} for number, capture in enumerate(self.captures)]

    def clear(self) -> None:
        with self.lock:
            self.events.clear()
            self.captures.clear()

    # -- the tick ------------------------------------------------------------

    def loop(self) -> None:
        last_history = 0.0
        while self.running:
            started = time.monotonic()
            try:
                frame = self.read_frame()
                self.error = None
                self.compare(frame)
                self.watch_raw()
                if started - last_history >= HISTORY_STEP:
                    self.history.append(self.summary(frame))
                    last_history = started
                self.frame = self.summary(frame)
            except (TargetError, OSError, ValueError) as error:
                self.error = str(error)
                time.sleep(0.5)
            elapsed = time.monotonic() - started
            self.slowest = max(self.slowest, elapsed)
            self.ticks += 1
            time.sleep(max(0.0, self.interval - elapsed))

    def read_frame(self) -> dict:
        read = self.target.read
        instance = layout.u32(read(layout.INSTANCE_STATIC, 4), 0)
        frame: dict = {"time": time.time(), "instance": instance, "match": 0, "slots": {}}
        if not instance:
            return frame
        sessions_base = layout.u32(read(instance, layout.INSTANCE_SPAN), 0x28)
        sessions = read(sessions_base, layout.SESSION_SPAN) if sessions_base else b""
        holder = layout.u32(read(layout.MATCH_STATIC, 4), 0)
        match = layout.u32(read(holder, 4), 0) if holder else 0
        frame["match"] = match
        entries = b"\0" * layout.ENTRY_SPAN
        if match:
            block = read(match, layout.MATCH_SPAN)
            frame["fields"] = layout.decode_match(block)
            entries = block[layout.ENTRY_BASE : layout.ENTRY_BASE + layout.ENTRY_SPAN]
        if not self.timing:
            table = layout.u32(read(layout.TIMING_STATIC, 4), 0)
            if table:
                raw = read(table, 40)
                self.timing = [layout.u32(raw, index * 4) for index in range(10)]
        for slot in range(layout.SLOTS):
            entry = layout.decode_entry(entries, slot)
            session = layout.decode_session(sessions, slot) if sessions else None
            if not entry["state"] and not entry["flags"] and not (session and session["state"]):
                continue
            queues = []
            if session and session["state"]:
                for pointer in session["queues"]:
                    header = read(pointer, 4) if pointer else b"\0\0\0\0"
                    queues.append((layout.u16(header, 2), layout.u16(header, 0)))
            frame["slots"][slot] = {"entry": entry, "session": session, "queues": queues,
                                    "entry_address": match + layout.ENTRY_BASE + slot * layout.ENTRY_STRIDE,
                                    "session_address": sessions_base + slot * layout.SESSION_STRIDE}
        return frame

    def compare(self, frame: dict) -> None:
        previous, self.previous = self.previous, frame
        if previous is None:
            self.emit("watch started", None, {"instance": f"{frame['instance']:#x}"})
            return
        if frame["instance"] != previous["instance"]:
            self.emit("instance changed", None, {"before": f"{previous['instance']:#x}",
                                                 "after": f"{frame['instance']:#x}"})
            self.timing = []
        before, after = previous.get("fields", {}), frame.get("fields", {})
        if frame["match"] != previous["match"]:
            self.emit("match object", None, {"before": f"{previous['match']:#x}", "after": f"{frame['match']:#x}"})
        for name in ("session_state", "flags", "late_count"):
            if before.get(name) != after.get(name) and name in after:
                self.emit(f"match {name}", None, {"before": hex(before.get(name) or 0), "after": hex(after[name])})
                if name == "session_state" and after[name] == 0x300:
                    self.capture("module left its session (0x300)", None, frame)
        for slot in sorted(set(previous["slots"]) | set(frame["slots"])):
            self.compare_slot(slot, previous["slots"].get(slot), frame["slots"].get(slot), frame)

    def compare_slot(self, slot: int, old: dict | None, new: dict | None, frame: dict) -> None:
        if new is None:
            self.emit("slot cleared", slot, {})
            self.heard.pop(slot, None)
            return
        old_entry = old["entry"] if old else {"state": 0, "flags": 0, "session": 0}
        entry = new["entry"]
        if entry["state"] != old_entry["state"]:
            self.emit("entry state", slot, {"before": hex(old_entry["state"]), "after": hex(entry["state"])})
        if entry["flags"] != old_entry["flags"]:
            gained, lost = entry["flags"] & ~old_entry["flags"], old_entry["flags"] & ~entry["flags"]
            self.emit("entry flags", slot, {"set": layout.flag_names(gained), "cleared": layout.flag_names(lost),
                                            "now": hex(entry["flags"])})
            if gained & 0x8000:
                self.capture("CONNECTION NOT STABLE (entry flag 0x8000 set)", slot, frame)
        session, old_session = new["session"], old["session"] if old else None
        if session:
            old_state = old_session["state"] if old_session else 0
            if session["state"] != old_state:
                self.emit("session state", slot, {"before": old_state, "after": session["state"]})
                if session["state"] == 1:
                    self.capture("session closed (state 1: a queue append did not fit)", slot, frame)
            self.compare_queues(slot, old["queues"] if old else [], new["queues"])
            if session["state"]:
                self.compare_heard(slot, session["last_heard"], frame["time"])
            else:
                self.heard.pop(slot, None)

    def compare_queues(self, slot: int, old: list, new: list) -> None:
        for index, (used, capacity) in enumerate(new):
            old_used, old_capacity = old[index] if index < len(old) else (0, capacity)
            band, old_band = queue_band(used, capacity), queue_band(old_used, old_capacity)
            if band != old_band:
                self.emit(f"{layout.QUEUE_NAMES[index]} fill", slot,
                          {"used": used, "capacity": capacity, "percent": used * 100 // capacity if capacity else 0,
                           "rising": band > old_band})

    def compare_heard(self, slot: int, stamp: int, now: float) -> None:
        if stamp & layout.NEVER_STAMPED:
            return
        known = self.heard.get(slot)
        if known is None or known[0] != stamp:
            if known is not None and known[2] > 0:
                self.emit("heard again", slot, {"silent_ms": int((now - known[1]) * 1000)})
            self.heard[slot] = (stamp, now, 0)
            return
        silent = (now - known[1]) * 1000
        marks = [mark for mark in SILENCE_MARKS if mark <= silent]
        if len(marks) > known[2]:
            self.heard[slot] = (stamp, known[1], len(marks))
            self.emit("silent", slot, {"silent_ms": int(silent), "timing_8_ms": self.timing[8] if self.timing else None})

    def watch_raw(self) -> None:
        with self.lock:
            watches = list(self.raw.values())
        for watch in watches:
            address = watch["_address"]
            for offset in watch["_offsets"]:
                address = layout.u32(self.target.read(address, 4), 0) + offset
            value = self.target.read(address, watch["size"])
            if watch["_last"] is not None and value != watch["_last"]:
                self.emit(f"raw {watch['label'] or watch['id']}", None,
                          {"address": f"{address:#x}", "before": watch["_last"].hex(), "after": value.hex()})
            watch["_last"] = value

    # -- records -------------------------------------------------------------

    def emit(self, kind: str, slot: int | None, detail: dict) -> None:
        now = time.time()
        with self.lock:
            self.sequence += 1
            event = {"sequence": self.sequence, "time": stamp(now), "kind": kind, "slot": slot, **detail}
            self.events.append(event)
        self.persist(event)

    def capture(self, reason: str, slot: int | None, frame: dict) -> None:
        raw = {}
        if slot is not None and slot in frame["slots"]:
            state = frame["slots"][slot]
            raw["session_hex"] = self.target.read(state["session_address"], layout.SESSION_STRIDE).hex()
            if frame["match"]:
                raw["entry_hex"] = self.target.read(state["entry_address"], layout.ENTRY_STRIDE).hex()
        with self.lock:
            capture = {"time": stamp(time.time()), "reason": reason, "slot": slot,
                       "frame": self.summary(frame), "timing_settings_ms": self.timing,
                       "history": list(self.history), "recent_events": list(self.events)[-60:], **raw}
            self.captures.append(capture)
        self.emit("capture", slot, {"reason": reason, "index": len(self.captures) - 1})

    def summary(self, frame: dict) -> dict:
        slots = {}
        for slot, state in frame["slots"].items():
            entry, session = state["entry"], state["session"]
            heard = self.heard.get(slot)
            slots[slot] = {
                "entry_state": hex(entry["state"]), "flags": layout.flag_names(entry["flags"]),
                "session_state": session["state"] if session else None,
                "queues": {name: f"{used}/{capacity}" for name, (used, capacity) in zip(layout.QUEUE_NAMES, state["queues"])},
                "silent_ms": int((frame["time"] - heard[1]) * 1000) if heard else None,
            }
        fields = frame.get("fields", {})
        return {"time": stamp(frame["time"]), "instance": hex(frame["instance"]), "match": hex(frame["match"]),
                **{name: hex(value) for name, value in fields.items()}, "slots": slots}

    def persist(self, event: dict) -> None:
        if self.log_path is None:
            return
        try:
            new = not self.log_path.exists()
            with self.log_path.open("a") as handle:
                handle.write(json.dumps(event) + "\n")
            if new and os.environ.get("SUDO_UID"):
                os.chown(self.log_path, int(os.environ["SUDO_UID"]), int(os.environ.get("SUDO_GID", "20")))
        except OSError:
            self.log_path = None


def stamp(moment: float) -> str:
    return time.strftime("%H:%M:%S", time.localtime(moment)) + f".{int(moment * 1000) % 1000:03d}"
