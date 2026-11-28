#!/usr/bin/env python3
"""Generate RaviaFallback-Regular.ttf (Apache-2.0 first-party TrueType fallback font).

Deterministic, dependency-free generator producing a minimal OpenType/TrueType
font covering printable ASCII (0x20..0x7E) and middle dot (U+00B7, '·').
"""

from __future__ import annotations

import os
import struct
from pathlib import Path

UNITS_PER_EM = 1000
ASCENDER = 800
DESCENDER = -200
ADVANCE_WIDTH = 600
CELL_W = 90
CELL_H = 100
ORIGIN_X = 75
ORIGIN_Y = 0

# Clean 5x7 geometric sans-serif bitmaps (top row first, 5 columns wide).
GLYPH_BITMAPS: dict[int, list[str]] = {
    0x20: [".....", ".....", ".....", ".....", ".....", ".....", "....."],
    0x21: ["..#..", "..#..", "..#..", "..#..", "..#..", ".....", "..#.."],
    0x22: [".#.#.", ".#.#.", ".#.#.", ".....", ".....", ".....", "....."],
    0x23: [".#.#.", "#####", ".#.#.", ".#.#.", "#####", ".#.#.", "....."],
    0x24: ["..#..", ".####", "#.#..", ".###.", "..#.#", "####.", "..#.."],
    0x25: ["##..#", "##.#.", "..#..", ".#...", "#..##", "...##", "....."],
    0x26: [".##..", "#..#.", ".##..", "#.#.#", "#..#.", ".##.#", "....."],
    0x27: ["..#..", "..#..", ".#...", ".....", ".....", ".....", "....."],
    0x28: ["...#.", "..#..", ".#...", ".#...", ".#...", "..#..", "...#."],
    0x29: [".#...", "..#..", "...#.", "...#.", "...#.", "..#..", ".#..."],
    0x2A: ["..#..", "#.#.#", ".###.", "#.#.#", "..#..", ".....", "....."],
    0x2B: [".....", "..#..", "..#..", "#####", "..#..", "..#..", "....."],
    0x2C: [".....", ".....", ".....", ".....", "..#..", "..#..", ".#..."],
    0x2D: [".....", ".....", ".....", "#####", ".....", ".....", "....."],
    0x2E: [".....", ".....", ".....", ".....", ".....", ".##..", ".##.."],
    0x2F: ["....#", "...#.", "..#..", "..#..", ".#...", "#....", "....."],
    0x30: [".###.", "#..##", "#.#.#", "#.#.#", "##..#", ".###.", "....."],
    0x31: ["..#..", ".##..", "..#..", "..#..", "..#..", ".###.", "....."],
    0x32: [".###.", "#...#", "...#.", "..#..", ".#...", "#####", "....."],
    0x33: [".###.", "#...#", "..##.", "....#", "#...#", ".###.", "....."],
    0x34: ["...#.", "..##.", ".#.#.", "#..#.", "#####", "...#.", "....."],
    0x35: ["#####", "#....", "####.", "....#", "#...#", ".###.", "....."],
    0x36: [".###.", "#....", "####.", "#...#", "#...#", ".###.", "....."],
    0x37: ["#####", "....#", "...#.", "..#..", ".#...", ".#...", "....."],
    0x38: [".###.", "#...#", ".###.", "#...#", "#...#", ".###.", "....."],
    0x39: [".###.", "#...#", ".####", "....#", "...#.", ".##..", "....."],
    0x3A: [".....", "..#..", ".....", ".....", "..#..", ".....", "....."],
    0x3B: [".....", "..#..", ".....", ".....", "..#..", "..#..", ".#..."],
    0x3C: ["...#.", "..#..", ".#...", "..#..", "...#.", ".....", "....."],
    0x3D: [".....", ".....", "#####", ".....", "#####", ".....", "....."],
    0x3E: [".#...", "..#..", "...#.", "..#..", ".#...", ".....", "....."],
    0x3F: [".###.", "#...#", "...#.", "..#..", "..#..", ".....", "..#.."],
    0x40: [".###.", "#...#", "#.###", "#.#.#", "#.##.", "#....", ".###."],
    0x41: [".###.", "#...#", "#...#", "#####", "#...#", "#...#", "....."],
    0x42: ["####.", "#...#", "####.", "#...#", "#...#", "####.", "....."],
    0x43: [".###.", "#...#", "#....", "#....", "#...#", ".###.", "....."],
    0x44: ["####.", "#...#", "#...#", "#...#", "#...#", "####.", "....."],
    0x45: ["#####", "#....", "####.", "#....", "#....", "#####", "....."],
    0x46: ["#####", "#....", "####.", "#....", "#....", "#....", "....."],
    0x47: [".###.", "#...#", "#....", "#.###", "#...#", ".###.", "....."],
    0x48: ["#...#", "#...#", "#####", "#...#", "#...#", "#...#", "....."],
    0x49: [".###.", "..#..", "..#..", "..#..", "..#..", ".###.", "....."],
    0x4A: ["..###", "...#.", "...#.", "...#.", "#..#.", ".##..", "....."],
    0x4B: ["#...#", "#..#.", "###..", "#..#.", "#...#", "#...#", "....."],
    0x4C: ["#....", "#....", "#....", "#....", "#....", "#####", "....."],
    0x4D: ["#...#", "##.##", "#.#.#", "#...#", "#...#", "#...#", "....."],
    0x4E: ["#...#", "##..#", "#.#.#", "#..##", "#...#", "#...#", "....."],
    0x4F: [".###.", "#...#", "#...#", "#...#", "#...#", ".###.", "....."],
    0x50: ["####.", "#...#", "####.", "#....", "#....", "#....", "....."],
    0x51: [".###.", "#...#", "#...#", "#.#.#", "#..#.", ".##.#", "....."],
    0x52: ["####.", "#...#", "####.", "#.#..", "#..#.", "#...#", "....."],
    0x53: [".####", "#....", ".###.", "....#", "....#", "####.", "....."],
    0x54: ["#####", "..#..", "..#..", "..#..", "..#..", "..#..", "....."],
    0x55: ["#...#", "#...#", "#...#", "#...#", "#...#", ".###.", "....."],
    0x56: ["#...#", "#...#", "#...#", "#...#", ".#.#.", "..#..", "....."],
    0x57: ["#...#", "#...#", "#...#", "#.#.#", "##.##", "#...#", "....."],
    0x58: ["#...#", ".#.#.", "..#..", ".#.#.", "#...#", "#...#", "....."],
    0x59: ["#...#", ".#.#.", "..#..", "..#..", "..#..", "..#..", "....."],
    0x5A: ["#####", "...#.", "..#..", ".#...", "#....", "#####", "....."],
    0x5B: [".###.", ".#...", ".#...", ".#...", ".#...", ".###.", "....."],
    0x5C: ["#....", ".#...", "..#..", "..#..", "...#.", "....#", "....."],
    0x5D: [".###.", "...#.", "...#.", "...#.", "...#.", ".###.", "....."],
    0x5E: ["..#..", ".#.#.", "#...#", ".....", ".....", ".....", "....."],
    0x5F: [".....", ".....", ".....", ".....", ".....", "#####", "....."],
    0x60: [".#...", "..#..", ".....", ".....", ".....", ".....", "....."],
    0x61: [".....", ".###.", "....#", ".####", "#...#", ".####", "....."],
    0x62: ["#....", "#....", "####.", "#...#", "#...#", "####.", "....."],
    0x63: [".....", ".###.", "#....", "#....", "#....", ".###.", "....."],
    0x64: ["....#", "....#", ".####", "#...#", "#...#", ".####", "....."],
    0x65: [".....", ".###.", "#...#", "#####", "#....", ".###.", "....."],
    0x66: ["..##.", ".#...", "####.", ".#...", ".#...", ".#...", "....."],
    0x67: [".....", ".####", "#...#", "#...#", ".####", "....#", ".###."],
    0x68: ["#....", "#....", "####.", "#...#", "#...#", "#...#", "....."],
    0x69: ["..#..", ".....", ".##..", "..#..", "..#..", ".###.", "....."],
    0x6A: ["...#.", ".....", "..##.", "...#.", "...#.", "#..#.", ".##.."],
    0x6B: ["#....", "#..#.", "#.#..", "##...", "#.#..", "#..#.", "....."],
    0x6C: [".##..", "..#..", "..#..", "..#..", "..#..", ".###.", "....."],
    0x6D: [".....", "##.#.", "#.#.#", "#.#.#", "#.#.#", "#...#", "....."],
    0x6E: [".....", "####.", "#...#", "#...#", "#...#", "#...#", "....."],
    0x6F: [".....", ".###.", "#...#", "#...#", "#...#", ".###.", "....."],
    0x70: [".....", "####.", "#...#", "#...#", "####.", "#....", "#...."],
    0x71: [".....", ".####", "#...#", "#...#", ".####", "....#", "....#"],
    0x72: [".....", "#.##.", "##..#", "#....", "#....", "#....", "....."],
    0x73: [".....", ".####", "#....", ".###.", "....#", "####.", "....."],
    0x74: [".#...", "####.", ".#...", ".#...", ".#..#", "..##.", "....."],
    0x75: [".....", "#...#", "#...#", "#...#", "#...#", ".####", "....."],
    0x76: [".....", "#...#", "#...#", "#...#", ".#.#.", "..#..", "....."],
    0x77: [".....", "#...#", "#...#", "#.#.#", "#.#.#", ".#.#.", "....."],
    0x78: [".....", "#...#", ".#.#.", "..#..", ".#.#.", "#...#", "....."],
    0x79: [".....", "#...#", "#...#", "#...#", ".####", "....#", ".###."],
    0x7A: [".....", "#####", "...#.", "..#..", ".#...", "#####", "....."],
    0x7B: ["..##.", ".#...", "#....", ".#...", ".#...", "..##.", "....."],
    0x7C: ["..#..", "..#..", "..#..", "..#..", "..#..", "..#..", "....."],
    0x7D: [".##..", "...#.", "....#", "...#.", "...#.", ".##..", "....."],
    0x7E: [".....", ".##.#", "#..##", ".....", ".....", ".....", "....."],
    0xB7: [".....", ".....", "..#..", ".###.", "..#..", ".....", "....."],
}


def bitmap_to_rects(rows: list[str]) -> list[tuple[int, int, int, int]]:
    """Convert a 5x7 bitmap into horizontal run rectangles in font coordinates."""
    rects: list[tuple[int, int, int, int]] = []
    num_rows = len(rows)
    for r_idx, row in enumerate(rows):
        y0 = ORIGIN_Y + (num_rows - 1 - r_idx) * CELL_H
        y1 = y0 + CELL_H
        col = 0
        while col < len(row):
            if row[col] == "#":
                start = col
                while col < len(row) and row[col] == "#":
                    col += 1
                x0 = ORIGIN_X + start * CELL_W
                x1 = ORIGIN_X + col * CELL_W
                rects.append((x0, y0, x1, y1))
            else:
                col += 1
    return rects


def encode_simple_glyph(rects: list[tuple[int, int, int, int]]) -> tuple[bytes, tuple[int, int, int, int], int, int]:
    """Encode a list of clockwise rectangles as a TrueType simple glyph."""
    if not rects:
        return b"", (0, 0, 0, 0), 0, 0

    xmin = min(r[0] for r in rects)
    ymin = min(r[1] for r in rects)
    xmax = max(r[2] for r in rects)
    ymax = max(r[3] for r in rects)

    points: list[tuple[int, int]] = []
    end_pts: list[int] = []
    for x0, y0, x1, y1 in rects:
        # Clockwise winding in Y-up TrueType coordinates => solid fill.
        points.extend([(x0, y0), (x0, y1), (x1, y1), (x1, y0)])
        end_pts.append(len(points) - 1)

    header = struct.pack(">hhhhh", len(rects), xmin, ymin, xmax, ymax)
    end_pts_bytes = b"".join(struct.pack(">H", e) for e in end_pts)
    instr_len = struct.pack(">H", 0)

    # All points on-curve with 16-bit signed delta coordinates (flag = 0x01).
    flags = bytes([0x01] * len(points))
    xs = bytearray()
    ys = bytearray()
    prev_x = 0
    prev_y = 0
    for px, py in points:
        xs.extend(struct.pack(">h", px - prev_x))
        ys.extend(struct.pack(">h", py - prev_y))
        prev_x = px
        prev_y = py

    raw = header + end_pts_bytes + instr_len + flags + bytes(xs) + bytes(ys)
    pad = (-len(raw)) % 4
    return raw + (b"\x00" * pad), (xmin, ymin, xmax, ymax), len(points), len(rects)


def build_cmap_format4(codepoints: list[int]) -> bytes:
    """Build a cmap table with Unicode (0,3) and Windows BMP (3,1) format 4 subtables."""
    # Group contiguous codepoints into segments (glyph IDs start at 1).
    segments: list[tuple[int, int, int]] = []
    gid = 1
    idx = 0
    while idx < len(codepoints):
        start = codepoints[idx]
        end = start
        start_gid = gid
        while idx + 1 < len(codepoints) and codepoints[idx + 1] == end + 1:
            idx += 1
            end = codepoints[idx]
            gid += 1
        delta = (start_gid - start) & 0xFFFF
        segments.append((start, end, delta))
        idx += 1
        gid += 1
    segments.append((0xFFFF, 0xFFFF, 1))

    seg_count = len(segments)
    seg_count_x2 = seg_count * 2
    entry_selector = (seg_count.bit_length() - 1)
    search_range = (1 << entry_selector) * 2
    range_shift = seg_count_x2 - search_range

    end_codes = b"".join(struct.pack(">H", s[1]) for s in segments)
    start_codes = b"".join(struct.pack(">H", s[0]) for s in segments)
    id_deltas = b"".join(struct.pack(">H", s[2]) for s in segments)
    id_range_offsets = b"".join(struct.pack(">H", 0) for _ in segments)

    subtable_len = 14 + 2 + len(end_codes) + len(start_codes) + len(id_deltas) + len(id_range_offsets)
    subtable = (
        struct.pack(">HHHHHHH", 4, subtable_len, 0, seg_count_x2, search_range, entry_selector, range_shift)
        + end_codes
        + struct.pack(">H", 0)
        + start_codes
        + id_deltas
        + id_range_offsets
    )

    header_len = 4 + 2 * 8
    header = struct.pack(">HH", 0, 2)
    rec_unicode = struct.pack(">HHI", 0, 3, header_len)
    rec_windows = struct.pack(">HHI", 3, 1, header_len)
    return header + rec_unicode + rec_windows + subtable


def build_name_table() -> bytes:
    """Build a minimal OpenType name table (Windows UTF-16BE)."""
    entries = [
        (0, "Copyright Ravia UI Contributors (Apache-2.0)"),
        (1, "RaviaFallback"),
        (2, "Regular"),
        (3, "RaviaFallback-Regular-1.0"),
        (4, "RaviaFallback Regular"),
        (5, "Version 1.000"),
        (6, "RaviaFallback-Regular"),
    ]
    records = bytearray()
    storage = bytearray()
    for name_id, text in entries:
        encoded = text.encode("utf-16-be")
        records.extend(struct.pack(">HHHHHH", 3, 1, 0x0409, name_id, len(encoded), len(storage)))
        storage.extend(encoded)
    string_offset = 6 + len(records)
    return struct.pack(">HHH", 0, len(entries), string_offset) + bytes(records) + bytes(storage)


def table_checksum(data: bytes) -> int:
    """Compute OpenType uint32 big-endian table checksum."""
    padded = data + (b"\x00" * ((-len(data)) % 4))
    total = 0
    for i in range(0, len(padded), 4):
        total = (total + struct.unpack(">I", padded[i : i + 4])[0]) & 0xFFFFFFFF
    return total


def build_ttf() -> bytes:
    """Build the complete RaviaFallback-Regular.ttf binary."""
    codepoints = sorted(GLYPH_BITMAPS.keys())

    # Glyph 0: .notdef hollow box (outer clockwise rect minus inner bar strokes).
    notdef_rects = [
        (80, 0, 520, 70),
        (80, 630, 520, 700),
        (80, 70, 150, 630),
        (450, 70, 520, 630),
    ]
    glyph_records: list[tuple[bytes, tuple[int, int, int, int], int, int]] = [
        encode_simple_glyph(notdef_rects)
    ]
    for cp in codepoints:
        rects = bitmap_to_rects(GLYPH_BITMAPS[cp])
        glyph_records.append(encode_simple_glyph(rects))

    num_glyphs = len(glyph_records)
    glyf = bytearray()
    loca = bytearray()
    hmtx = bytearray()

    font_xmin = 0
    font_ymin = 0
    font_xmax = ADVANCE_WIDTH
    font_ymax = ASCENDER
    max_points = 0
    max_contours = 0
    min_lsb = ADVANCE_WIDTH
    min_rsb = ADVANCE_WIDTH
    max_extent = 0

    for g_bytes, (xmin, ymin, xmax, ymax), n_pts, n_cnt in glyph_records:
        loca.extend(struct.pack(">I", len(glyf)))
        glyf.extend(g_bytes)
        lsb = xmin if g_bytes else 0
        hmtx.extend(struct.pack(">Hh", ADVANCE_WIDTH, lsb))
        if g_bytes:
            font_xmin = min(font_xmin, xmin)
            font_ymin = min(font_ymin, ymin)
            font_xmax = max(font_xmax, xmax)
            font_ymax = max(font_ymax, ymax)
            max_points = max(max_points, n_pts)
            max_contours = max(max_contours, n_cnt)
            min_lsb = min(min_lsb, lsb)
            min_rsb = min(min_rsb, ADVANCE_WIDTH - xmax)
            max_extent = max(max_extent, xmax)
    loca.extend(struct.pack(">I", len(glyf)))

    head = struct.pack(
        ">IIIIHHQQhhhhHHhhh",
        0x00010000,  # majorVersion.minorVersion = 1.0
        0x00010000,  # fontRevision = 1.0
        0,           # checkSumAdjustment (patched after assembly)
        0x5F0F3CF5,  # magicNumber
        0x000B,      # flags (baseline at y=0, lsb at x=0, integer ppem)
        UNITS_PER_EM,
        0,           # created (deterministic epoch)
        0,           # modified (deterministic epoch)
        font_xmin,
        font_ymin,
        font_xmax,
        font_ymax,
        0,           # macStyle
        8,           # lowestRecPPEM
        2,           # fontDirectionHint
        1,           # indexToLocFormat = long (32-bit)
        0,           # glyphDataFormat
    )

    hhea = struct.pack(
        ">IhhhHhhhhhhhhhhhH",
        0x00010000,
        ASCENDER,
        DESCENDER,
        0,              # lineGap
        ADVANCE_WIDTH,  # advanceWidthMax
        min_lsb,
        min_rsb,
        max_extent,
        1,              # caretSlopeRise
        0,              # caretSlopeRun
        0,              # caretOffset
        0, 0, 0, 0,     # reserved
        0,              # metricDataFormat
        num_glyphs,
    )

    maxp = struct.pack(
        ">IHHHHHHHHHHHHHH",
        0x00010000,
        num_glyphs,
        max_points,
        max_contours,
        0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0,
    )

    os2 = struct.pack(
        ">HhHHHhhhhhhhhhhh10sIIII4sHHHhhhHHIIhhHHH",
        4,              # version
        ADVANCE_WIDTH,  # xAvgCharWidth
        400,            # usWeightClass (Regular)
        5,              # usWidthClass (Medium)
        0,              # fsType (installable)
        600, 650, 0, 140,
        600, 650, 0, 480,
        50, 250,
        0,              # sFamilyClass
        b"\x02\x0B\x05\x09\x02\x02\x02\x02\x02\x04",  # PANOSE monospace sans
        0x00000003, 0, 0, 0,  # Basic Latin + Latin-1 Supplement
        b"RAVA",        # achVendID
        0x0040,         # fsSelection (REGULAR)
        codepoints[0],
        codepoints[-1],
        ASCENDER,
        DESCENDER,
        0,
        ASCENDER,
        abs(DESCENDER),
        0x00000001, 0,  # Latin 1 code page
        500,            # sxHeight
        700,            # sCapHeight
        0,              # usDefaultChar
        0x20,           # usBreakChar
        1,              # usMaxContext
    )

    post = struct.pack(
        ">IIhhIIIII",
        0x00030000,  # version 3.0 (no glyph names)
        0,           # italicAngle
        -100,        # underlinePosition
        50,          # underlineThickness
        1,           # isFixedPitch
        0, 0, 0, 0,
    )

    tables: dict[bytes, bytes] = {
        b"OS/2": os2,
        b"cmap": build_cmap_format4(codepoints),
        b"glyf": bytes(glyf),
        b"head": head,
        b"hhea": hhea,
        b"hmtx": bytes(hmtx),
        b"loca": bytes(loca),
        b"maxp": maxp,
        b"name": build_name_table(),
        b"post": post,
    }

    sorted_tags = sorted(tables.keys())
    num_tables = len(sorted_tags)
    entry_selector = num_tables.bit_length() - 1
    search_range = (1 << entry_selector) * 16
    range_shift = num_tables * 16 - search_range

    offset = 12 + num_tables * 16
    directory = bytearray()
    body = bytearray()
    head_offset = 0

    for tag in sorted_tags:
        data = tables[tag]
        if tag == b"head":
            head_offset = offset
        csum = table_checksum(data)
        directory.extend(struct.pack(">4sIII", tag, csum, offset, len(data)))
        padded = data + (b"\x00" * ((-len(data)) % 4))
        body.extend(padded)
        offset += len(padded)

    sfnt_header = struct.pack(">IHHHH", 0x00010000, num_tables, search_range, entry_selector, range_shift)
    font = bytearray(sfnt_header + directory + body)

    whole_checksum = table_checksum(bytes(font))
    adjustment = (0xB1B0AFBA - whole_checksum) & 0xFFFFFFFF
    struct.pack_into(">I", font, head_offset + 8, adjustment)
    return bytes(font)


def main() -> None:
    repo_root = Path(__file__).resolve().parent.parent
    out_path = repo_root / "native" / "ravia_native" / "assets" / "RaviaFallback-Regular.ttf"
    os.makedirs(out_path.parent, exist_ok=True)
    ttf = build_ttf()
    out_path.write_bytes(ttf)
    print(f"Wrote {out_path} ({len(ttf)} bytes)")


if __name__ == "__main__":
    main()
