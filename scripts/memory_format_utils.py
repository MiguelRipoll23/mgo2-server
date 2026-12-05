#!/usr/bin/env python3
"""Turning bytes into the shapes the memory server answers with, and back.

The server's routes take addresses, sizes and patterns as query text and answer
with hex dumps, typed values and strings; every conversion between the two lives
here so the routes stay a list of what to read and the service a list of how.
"""

from __future__ import annotations

import re
import struct

VALUE_FORMATS = {
    "u8": "B",
    "i8": "b",
    "u16": "H",
    "i16": "h",
    "u32": "I",
    "i32": "i",
    "u64": "Q",
    "i64": "q",
    "f32": "f",
    "f64": "d",
}


def parse_integer(text: str | None, default: int | None = None) -> int:
    """`0x`-prefixed hex, plain decimal, or a bare run of hex digits with a letter."""
    if text is None or text == "":
        if default is None:
            raise ValueError("a required number is missing")
        return default
    text = text.strip().replace("_", "")
    if re.fullmatch(r"-?\d+", text):
        return int(text, 10)
    if re.fullmatch(r"[0-9a-fA-F]+", text):
        return int(text, 16)
    return int(text, 0)


def parse_offsets(text: str | None) -> list[int]:
    """A comma-separated pointer chain, `0x28,0x34,-8`."""
    if not text:
        return []
    return [parse_integer(part) for part in text.split(",") if part.strip()]


def value_struct(kind: str, endian: str) -> struct.Struct:
    """The struct for one value of `kind` in the target's byte order."""
    if kind not in VALUE_FORMATS:
        raise ValueError(f"type must be one of {', '.join(VALUE_FORMATS)}, not {kind!r}")
    return struct.Struct(("<" if endian == "little" else ">") + VALUE_FORMATS[kind])


def decode_values(block: bytes, kind: str, endian: str) -> list[int | float]:
    """Every whole value of `kind` in `block`."""
    layout = value_struct(kind, endian)
    count = len(block) // layout.size
    return [layout.unpack_from(block, index * layout.size)[0] for index in range(count)]


def encode_value(text: str, kind: str, endian: str) -> bytes:
    """One value of `kind` from its query text."""
    layout = value_struct(kind, endian)
    if kind.startswith("f"):
        return layout.pack(float(text))
    value = parse_integer(text)
    bits = layout.size * 8
    if value < 0 and kind.startswith("u"):
        value &= (1 << bits) - 1
    return layout.pack(value)


def hex_dump(block: bytes, address: int, width: int = 16) -> str:
    """A classic `address  bytes  |ascii|` dump."""
    lines = []
    for offset in range(0, len(block), width):
        row = block[offset : offset + width]
        groups = " ".join(
            row[group : group + 4].hex() for group in range(0, len(row), 4)
        )
        text = "".join(chr(byte) if 32 <= byte < 127 else "." for byte in row)
        lines.append(f"{address + offset:016x}  {groups:<{width * 2 + width // 4}} |{text}|")
    return "\n".join(lines) + "\n"


def word_dump(block: bytes, address: int, kind: str, endian: str, per_line: int = 4) -> str:
    """The block as typed values, `per_line` to a row, each row with its address."""
    layout = value_struct(kind, endian)
    values = decode_values(block, kind, endian)
    lines = []
    for index in range(0, len(values), per_line):
        row = values[index : index + per_line]
        if kind.startswith("f"):
            cells = " ".join(f"{value:>14.6g}" for value in row)
        else:
            cells = " ".join(f"{value & ((1 << layout.size * 8) - 1):0{layout.size * 2}x}" for value in row)
        lines.append(f"{address + index * layout.size:016x}  {cells}")
    return "\n".join(lines) + "\n"


def search_pattern(
    hex_text: str | None,
    text: str | None,
    value_text: str | None,
    kind: str,
    endian: str,
    utf16: bool,
) -> re.Pattern[bytes]:
    """A byte regex for one of: hex with `??` wildcards, text, or a typed value."""
    if hex_text:
        compact = re.sub(r"\s+", "", hex_text)
        if len(compact) % 2:
            raise ValueError("hex wants whole bytes")
        parts = []
        for index in range(0, len(compact), 2):
            pair = compact[index : index + 2]
            parts.append(b"." if pair == "??" else re.escape(bytes.fromhex(pair)))
        return re.compile(b"".join(parts), re.DOTALL)
    if text is not None:
        encoded = text.encode("utf-16-be" if endian == "big" else "utf-16-le") if utf16 else text.encode()
        return re.compile(re.escape(encoded), re.DOTALL)
    if value_text is not None:
        return re.compile(re.escape(encode_value(value_text, kind, endian)), re.DOTALL)
    raise ValueError("search wants one of hex, text or value")


def read_c_string(block: bytes, utf16: bool, endian: str) -> str:
    """The string at the start of `block`, up to its terminator."""
    if utf16:
        codec = "utf-16-be" if endian == "big" else "utf-16-le"
        for index in range(0, len(block) - 1, 2):
            if block[index : index + 2] == b"\0\0":
                return block[:index].decode(codec, "replace")
        return block.decode(codec, "replace")
    end = block.find(b"\0")
    return block[: end if end >= 0 else len(block)].decode("latin-1")


def changed_ranges(before: bytes, after: bytes, merge_gap: int = 4) -> list[tuple[int, int]]:
    """The (offset, length) runs where `after` differs from `before`."""
    ranges: list[tuple[int, int]] = []
    start = None
    last = -merge_gap - 1
    for index in range(min(len(before), len(after))):
        if before[index] != after[index]:
            if start is not None and index - last > merge_gap:
                ranges.append((start, last - start + 1))
                start = None
            if start is None:
                start = index
            last = index
    if start is not None:
        ranges.append((start, last - start + 1))
    return ranges
