#!/usr/bin/env python3
"""Generate RaviaGoldenSans-Regular.ttf (400) and RaviaGoldenSans-Bold.ttf (700).

First-party Apache-2.0 proportional TrueType test fonts embedded strictly inside
Ravia.Testing (0 B impact on production apps) so headless RaviaTestHost golden PNGs,
text wrapping, caret queries, and VisualLinter checks produce identical results across
macOS, Linux, and Windows CI runners.
"""

from __future__ import annotations

import math
import os
import struct
from pathlib import Path

UNITS_PER_EM = 1000
ASCENDER = 800
DESCENDER = -200
CAP_TOP = 700
X_TOP = 510
DESC_BOT = -165

GRID_W = 28
GRID_H = 40
GRID_Y_MIN = -200
GRID_Y_MAX = 800

# Base 5x7 topological templates (stretched proportionally per glyph advance & height band,
# then thickened inBold vs Regular on a 28x40 subgrid into clean merged TrueType contours).
ASCII_GLYPHS: dict[int, tuple[int, int, int, list[str]]] = {
    # cp: (regular_advance, y_bot, y_top, 5x7_or_custom_rows)
    0x20: (250, 0, CAP_TOP, []),
    0x21: (270, 0, CAP_TOP, ["..#..", "..#..", "..#..", "..#..", "..#..", ".....", "..#.."]),
    0x22: (350, 440, CAP_TOP, [".#.#.", ".#.#.", ".#.#."]),
    0x23: (560, 0, CAP_TOP, [".#.#.", "#####", ".#.#.", ".#.#.", "#####", ".#.#."]),
    0x24: (540, -60, 740, ["..#..", ".####", "#.#..", ".###.", "..#.#", "####.", "..#.."]),
    0x25: (660, 0, CAP_TOP, ["##..#", "##.#.", "...#.", "..#..", ".#...", "#..##", "...##"]),
    0x26: (620, 0, CAP_TOP, [".##..", "#..#.", ".##..", "#.#.#", "#..#.", ".##.#"]),
    0x27: (230, 460, CAP_TOP, ["..#..", "..#..", ".#..."]),
    0x28: (330, -100, 730, ["...#.", "..#..", ".#...", ".#...", ".#...", "..#..", "...#."]),
    0x29: (330, -100, 730, [".#...", "..#..", "...#.", "...#.", "...#.", "..#..", ".#..."]),
    0x2A: (390, 340, CAP_TOP, ["..#..", "#.#.#", ".###.", "#.#.#", "..#.."]),
    0x2B: (560, 110, 590, ["..#..", "..#..", "#####", "..#..", "..#.."]),
    0x2C: (260, -120, 150, ["..##.", "..##.", ".##.."]),
    0x2D: (360, 260, 350, ["#####"]),
    0x2E: (260, 0, 120, [".###.", ".###."]),
    0x2F: (350, -40, 720, ["....#", "...#.", "..#..", "..#..", ".#...", "#...."]),
    # Tabular digits 0..9 (540 Regular)
    0x30: (540, 0, CAP_TOP, [".###.", "#..##", "#.#.#", "#.#.#", "##..#", ".###."]),
    0x31: (540, 0, CAP_TOP, ["..#..", ".##..", "..#..", "..#..", "..#..", ".###."]),
    0x32: (540, 0, CAP_TOP, [".###.", "#...#", "....#", "..##.", ".#...", "#####"]),
    0x33: (540, 0, CAP_TOP, [".###.", "#...#", "..##.", "....#", "#...#", ".###."]),
    0x34: (540, 0, CAP_TOP, ["...#.", "..##.", ".#.#.", "#..#.", "#####", "...#."]),
    0x35: (540, 0, CAP_TOP, ["#####", "#....", "####.", "....#", "#...#", ".###."]),
    0x36: (540, 0, CAP_TOP, [".###.", "#....", "####.", "#...#", "#...#", ".###."]),
    0x37: (540, 0, CAP_TOP, ["#####", "....#", "...#.", "..#..", ".#...", ".#..."]),
    0x38: (540, 0, CAP_TOP, [".###.", "#...#", ".###.", "#...#", "#...#", ".###."]),
    0x39: (540, 0, CAP_TOP, [".###.", "#...#", "#...#", ".####", "....#", ".###."]),
    0x3A: (270, 0, X_TOP, ["..##.", "..##.", ".....", ".....", "..##.", "..##."]),
    0x3B: (270, -110, X_TOP, ["..##.", "..##.", ".....", ".....", "..##.", "..##.", ".##.."]),
    0x3C: (560, 100, 600, ["...#.", "..#..", ".#...", "..#..", "...#."]),
    0x3D: (560, 180, 500, ["#####", ".....", "#####"]),
    0x3E: (560, 100, 600, [".#...", "..#..", "...#.", "..#..", ".#..."]),
    0x3F: (480, 0, CAP_TOP, [".###.", "#...#", "...#.", "..#..", "..#..", ".....", "..#.."]),
    0x40: (780, -60, CAP_TOP, [".###.", "#...#", "#.###", "#.#.#", "#.###", "#....", ".###."]),
    # Uppercase A..Z
    0x41: (630, 0, CAP_TOP, [".###.", "#...#", "#...#", "#####", "#...#", "#...#"]),
    0x42: (620, 0, CAP_TOP, ["####.", "#...#", "####.", "#...#", "#...#", "####."]),
    0x43: (640, 0, CAP_TOP, [".###.", "#...#", "#....", "#....", "#...#", ".###."]),
    0x44: (660, 0, CAP_TOP, ["####.", "#...#", "#...#", "#...#", "#...#", "####."]),
    0x45: (580, 0, CAP_TOP, ["#####", "#....", "####.", "#....", "#....", "#####"]),
    0x46: (550, 0, CAP_TOP, ["#####", "#....", "####.", "#....", "#....", "#...."]),
    0x47: (680, 0, CAP_TOP, [".###.", "#...#", "#....", "#.###", "#...#", ".###."]),
    0x48: (660, 0, CAP_TOP, ["#...#", "#...#", "#####", "#...#", "#...#", "#...#"]),
    0x49: (280, 0, CAP_TOP, ["###", ".#.", ".#.", ".#.", ".#.", "###"]),
    0x4A: (470, 0, CAP_TOP, ["..###", "...#.", "...#.", "...#.", "#..#.", ".##.."]),
    0x4B: (620, 0, CAP_TOP, ["#...#", "#..#.", "###..", "#..#.", "#...#", "#...#"]),
    0x4C: (530, 0, CAP_TOP, ["#....", "#....", "#....", "#....", "#....", "#####"]),
    0x4D: (810, 0, CAP_TOP, ["#...#", "##.##", "#.#.#", "#.#.#", "#...#", "#...#"]),
    0x4E: (670, 0, CAP_TOP, ["#...#", "##..#", "#.#.#", "#..##", "#...#", "#...#"]),
    0x4F: (690, 0, CAP_TOP, [".###.", "#...#", "#...#", "#...#", "#...#", ".###."]),
    0x50: (600, 0, CAP_TOP, ["####.", "#...#", "####.", "#....", "#....", "#...."]),
    0x51: (690, -70, CAP_TOP, [".###.", "#...#", "#...#", "#.#.#", "#..#.", ".##.#"]),
    0x52: (630, 0, CAP_TOP, ["####.", "#...#", "####.", "#.#..", "#..#.", "#...#"]),
    0x53: (590, 0, CAP_TOP, [".####", "#....", ".###.", "....#", "#...#", ".###."]),
    0x54: (580, 0, CAP_TOP, ["#####", "..#..", "..#..", "..#..", "..#..", "..#.."]),
    0x55: (660, 0, CAP_TOP, ["#...#", "#...#", "#...#", "#...#", "#...#", ".###."]),
    0x56: (620, 0, CAP_TOP, ["#...#", "#...#", "#...#", ".#.#.", ".#.#.", "..#.."]),
    0x57: (860, 0, CAP_TOP, ["#...#", "#...#", "#.#.#", "#.#.#", "##.##", "#...#"]),
    0x58: (610, 0, CAP_TOP, ["#...#", ".#.#.", "..#..", "..#..", ".#.#.", "#...#"]),
    0x59: (590, 0, CAP_TOP, ["#...#", ".#.#.", "..#..", "..#..", "..#..", "..#.."]),
    0x5A: (580, 0, CAP_TOP, ["#####", "...#.", "..#..", ".#...", "#....", "#####"]),
    0x5B: (330, -100, 730, ["####", "##..", "##..", "##..", "##..", "####"]),
    0x5C: (350, -40, 720, ["#....", ".#...", "..#..", "..#..", "...#.", "....#"]),
    0x5D: (330, -100, 730, ["####", "..##", "..##", "..##", "..##", "####"]),
    0x5E: (480, 380, CAP_TOP, ["..#..", ".#.#.", "#...#"]),
    0x5F: (500, -110, -30, ["#####"]),
    0x60: (300, 550, 720, [".#...", "..#.."]),
    # Lowercase a..z (proportional!)
    0x61: (510, 0, X_TOP, [".###.", "....#", ".####", "#...#", ".####"]),
    0x62: (540, 0, 720, ["#....", "#....", "####.", "#...#", "#...#", "####."]),
    0x63: (480, 0, X_TOP, [".###.", "#...#", "#....", "#...#", ".###."]),
    0x64: (540, 0, 720, ["....#", "....#", ".####", "#...#", "#...#", ".####"]),
    0x65: (515, 0, X_TOP, [".###.", "#...#", "#####", "#....", ".###."]),
    0x66: (330, 0, 720, ["..##", ".#..", "####", ".#..", ".#..", ".#.."]),
    0x67: (540, DESC_BOT, X_TOP, [".####", "#...#", "#...#", ".####", "....#", ".###."]),
    0x68: (535, 0, 720, ["#....", "#....", "####.", "#...#", "#...#", "#...#"]),
    0x69: (250, 0, 710, [".#.", "...", ".#.", ".#.", ".#.", ".#."]),
    0x6A: (265, DESC_BOT, 710, ["..#", "...", "..#", "..#", "..#", "##."]),
    0x6B: (500, 0, 720, ["#....", "#..#.", "#.#..", "##...", "#.#..", "#..#."]),
    0x6C: (250, 0, 720, [".#.", ".#.", ".#.", ".#.", ".#.", ".##"]),
    0x6D: (790, 0, X_TOP, ["##.##.", "#.#..#", "#.#..#", "#.#..#", "#....#"]),
    0x6E: (535, 0, X_TOP, ["####.", "#...#", "#...#", "#...#", "#...#"]),
    0x6F: (535, 0, X_TOP, [".###.", "#...#", "#...#", "#...#", ".###."]),
    0x70: (540, DESC_BOT, X_TOP, ["####.", "#...#", "#...#", "####.", "#....", "#...."]),
    0x71: (540, DESC_BOT, X_TOP, [".####", "#...#", "#...#", ".####", "....#", "....#"]),
    0x72: (360, 0, X_TOP, ["#.##", "##..", "#...", "#...", "#..."]),
    0x73: (475, 0, X_TOP, [".####", "#....", ".###.", "....#", "####."]),
    0x74: (350, 0, 660, [".#..", "####", ".#..", ".#..", ".#..", "..##"]),
    0x75: (535, 0, X_TOP, ["#...#", "#...#", "#...#", "#...#", ".####"]),
    0x76: (495, 0, X_TOP, ["#...#", "#...#", ".#.#.", ".#.#.", "..#.."]),
    0x77: (740, 0, X_TOP, ["#....#", "#.#..#", "#.#..#", "#.#..#", ".#..#."]),
    0x78: (490, 0, X_TOP, ["#...#", ".#.#.", "..#..", ".#.#.", "#...#"]),
    0x79: (495, DESC_BOT, X_TOP, ["#...#", "#...#", ".####", "....#", ".###."]),
    0x7A: (470, 0, X_TOP, ["#####", "...#.", "..#..", ".#...", "#####"]),
    0x7B: (350, -100, 730, ["..##", ".#..", "##..", ".#..", ".#..", "..##"]),
    0x7C: (260, -120, 740, [".#.", ".#.", ".#.", ".#.", ".#.", ".#."]),
    0x7D: (350, -100, 730, ["##..", "..#.", "..##", "..#.", "..#.", "##.."]),
    0x7E: (560, 250, 450, [".##.#", "#..##"]),
}

EXTRA_SYMBOLS: dict[int, tuple[int, int, int, list[str]]] = {
    0xA0: (250, 0, CAP_TOP, []),  # NBSP
    0xA1: (270, -100, 560, ["..#..", ".....", "..#..", "..#..", "..#..", "..#.."]),
    0xA2: (520, -60, 620, ["..#..", ".###.", "#.#..", "#.#..", ".###.", "..#.."]),
    0xA3: (540, 0, CAP_TOP, ["..##.", ".#..#", ".#...", "####.", ".#...", "#####"]),
    0xA4: (540, 120, 580, ["#...#", ".###.", "#...#", ".###.", "#...#"]),
    0xA5: (560, 0, CAP_TOP, ["#...#", ".#.#.", "#####", "..#..", "#####", "..#.."]),
    0xA6: (260, -120, 740, [".#.", ".#.", "...", ".#.", ".#."]),
    0xA7: (500, -90, CAP_TOP, [".###.", "#....", ".###.", "#...#", ".###.", "....#", ".###."]),
    0xA8: (360, 580, 700, [".#.#."]),
    0xA9: (720, 0, CAP_TOP, [".###.", "#...#", "#.##.", "#.#..", "#.##.", "#...#", ".###."]),
    0xAA: (370, 380, CAP_TOP, [".###.", "....#", ".####", ".###."]),
    0xAB: (520, 120, 540, ["..#..#", ".#..#.", "#..#..", ".#..#.", "..#..#"]),
    0xAC: (560, 200, 450, ["#####", "....#", "....#"]),
    0xAD: (360, 260, 350, ["#####"]),
    0xAE: (720, 0, CAP_TOP, [".###.", "#...#", "#.##.", "#.##.", "#.#.#", "#...#", ".###."]),
    0xAF: (460, 650, 730, ["#####"]),
    0xB0: (380, 440, CAP_TOP, [".##.", "#..#", "#..#", ".##."]),
    0xB1: (560, 40, 620, ["..#..", "#####", "..#..", ".....", "#####"]),
    0xB2: (360, 350, CAP_TOP, [".##.", "...#", "..#.", ".###"]),
    0xB3: (360, 350, CAP_TOP, [".##.", "...#", ".##.", ".##."]),
    0xB4: (300, 550, 720, ["..#.", ".#.."]),
    0xB5: (550, DESC_BOT, X_TOP, ["#...#", "#...#", "#...#", "####.", "#....", "#...."]),
    0xB6: (540, -80, CAP_TOP, [".####", "#.#.#", ".##.#", "..#.#", "..#.#", "..#.#"]),
    0xB7: (280, 230, 410, [".###.", ".###."]),  # Middle dot (password mask!)
    0xB8: (300, -140, 0, ["..#.", "...#", ".##."]),
    0xB9: (340, 350, CAP_TOP, [".##.", "..#.", "..#.", ".###"]),
    0xBA: (370, 380, CAP_TOP, [".##.", "#..#", ".##.", "####"]),
    0xBB: (520, 120, 540, ["#..#..", ".#..#.", "..#..#", ".#..#.", "#..#.."]),
    0xBC: (720, 0, CAP_TOP, ["#...#", "#..#.", "..#..", ".#.##", "#...#"]),
    0xBD: (720, 0, CAP_TOP, ["#...#", "#..#.", "..#..", ".#.##", "...##"]),
    0xBE: (720, 0, CAP_TOP, ["##..#", ".#.#.", "..#..", ".#.##", "...##"]),
    0xBF: (480, -100, 580, ["..#..", ".....", "..#..", "..#..", ".#...", "#...#", ".###."]),
    0xC6: (820, 0, CAP_TOP, [".#####", "#..#..", "######", "#..#..", "#..###"]),
    0xD0: (660, 0, CAP_TOP, ["####.", "#...#", "###.#", "#...#", "####."]),
    0xD7: (560, 110, 580, ["#...#", ".#.#.", "..#..", ".#.#.", "#...#"]),
    0xD8: (690, -40, 730, [".###.#", "#..##.", "#.#.#.", "##..#.", "#.###."]),
    0xDE: (600, 0, CAP_TOP, ["#....", "####.", "#...#", "####.", "#...."]),
    0xDF: (560, 0, 720, [".###.", "#...#", "#.##.", "#...#", "#.##.", "#...."]),
    0xE6: (760, 0, X_TOP, [".##.##.", "...#..#", ".######", "#..#...", ".##.###"]),
    0xF0: (540, 0, 720, [".##.#", "..##.", ".###.", "#...#", ".###."]),
    0xF7: (560, 80, 600, ["..#..", ".....", "#####", ".....", "..#.."]),
    0xF8: (535, -30, 540, [".###.#", "#..##.", "#.#.#.", "##..#.", "#.###."]),
    0xFE: (540, DESC_BOT, 720, ["#....", "####.", "#...#", "####.", "#....", "#...."]),
    # General Punctuation, Currency, Arrows, Checks
    0x2013: (500, 260, 340, ["#####"]),  # en-dash
    0x2014: (780, 260, 340, ["#######"]),  # em-dash
    0x2018: (250, 460, CAP_TOP, ["..#.", ".#..", ".##."]),
    0x2019: (250, 460, CAP_TOP, [".##.", "..#.", ".#.."]),
    0x201C: (390, 460, CAP_TOP, [".#..#", "#..#.", "##.##"]),
    0x201D: (390, 460, CAP_TOP, ["##.##", ".#..#", "#..#."]),
    0x2022: (360, 200, 440, [".###.", "#####", ".###."]),  # bullet
    0x2026: (740, 0, 120, ["##..##..##", "##..##..##"]),  # horizontal ellipsis
    0x20AC: (560, 0, CAP_TOP, ["..###", ".#...", "####.", "####.", ".#...", "..###"]),  # Euro
    0x2190: (620, 120, 560, ["..#..", ".#...", "#####", ".#...", "..#.."]),
    0x2191: (540, 40, 680, ["..#..", ".###.", "#.#.#", "..#..", "..#.."]),
    0x2192: (620, 120, 560, ["..#..", "...#.", "#####", "...#.", "..#.."]),
    0x2193: (540, 40, 680, ["..#..", "..#..", "#.#.#", ".###.", "..#.."]),
    0x2212: (560, 260, 350, ["#####"]),  # minus
    0x2713: (600, 30, 660, ["....#", "...#.", "#..#.", ".#.#.", "..#.."]),  # checkmark
    0x2715: (560, 80, 610, ["#...#", ".#.#.", "..#..", ".#.#.", "#...#"]),  # cross
}

# Latin-1 accented letters mapped to (base_ascii_cp, accent_kind)
ACCENTED_LATIN1: dict[int, tuple[int, str]] = {
    0xC0: (0x41, "grave"), 0xC1: (0x41, "acute"), 0xC2: (0x41, "circ"),
    0xC3: (0x41, "tilde"), 0xC4: (0x41, "umlaut"), 0xC5: (0x41, "ring"),
    0xC7: (0x43, "cedilla"),
    0xC8: (0x45, "grave"), 0xC9: (0x45, "acute"), 0xCA: (0x45, "circ"), 0xCB: (0x45, "umlaut"),
    0xCC: (0x49, "grave"), 0xCD: (0x49, "acute"), 0xCE: (0x49, "circ"), 0xCF: (0x49, "umlaut"),
    0xD1: (0x4E, "tilde"),
    0xD2: (0x4F, "grave"), 0xD3: (0x4F, "acute"), 0xD4: (0x4F, "circ"),
    0xD5: (0x4F, "tilde"), 0xD6: (0x4F, "umlaut"),
    0xD9: (0x55, "grave"), 0xDA: (0x55, "acute"), 0xDB: (0x55, "circ"), 0xDC: (0x55, "umlaut"),
    0xDD: (0x59, "acute"),
    0xE0: (0x61, "grave"), 0xE1: (0x61, "acute"), 0xE2: (0x61, "circ"),
    0xE3: (0x61, "tilde"), 0xE4: (0x61, "umlaut"), 0xE5: (0x61, "ring"),
    0xE7: (0x63, "cedilla"),
    0xE8: (0x65, "grave"), 0xE9: (0x65, "acute"), 0xEA: (0x65, "circ"), 0xEB: (0x65, "umlaut"),
    0xEC: (0x69, "grave"), 0xED: (0x69, "acute"), 0xEE: (0x69, "circ"), 0xEF: (0x69, "umlaut"),
    0xF1: (0x6E, "tilde"),
    0xF2: (0x6F, "grave"), 0xF3: (0x6F, "acute"), 0xF4: (0x6F, "circ"),
    0xF5: (0x6F, "tilde"), 0xF6: (0x6F, "umlaut"),
    0xF9: (0x75, "grave"), 0xFA: (0x75, "acute"), 0xFB: (0x75, "circ"), 0xFC: (0x75, "umlaut"),
    0xFD: (0x79, "acute"), 0xFF: (0x79, "umlaut"),
}

ACCENT_BITMAPS: dict[str, list[str]] = {
    "grave": [".#...", "..#.."],
    "acute": ["...#.", "..#.."],
    "circ": ["..#..", ".#.#."],
    "tilde": [".##.#", "#..##"],
    "umlaut": [".#.#.", ".#.#."],
    "ring": [".###.", ".#.#.", ".###."],
    "cedilla": ["..#..", "...#.", ".##.."],
}


def rasterize_template_rects(
    rows: list[str],
    x_left: int,
    x_right: int,
    y_bot: int,
    y_top: int,
    is_bold: bool,
) -> list[tuple[int, int, int, int]]:
    """Convert a character template into crisp proportional TrueType run rectangles."""
    if not rows or x_right <= x_left or y_top <= y_bot:
        return []

    # Map template onto a fine subgrid so Regular vs Bold has distinct stroke thickness
    # while keeping strictly non-overlapping horizontal run contours.
    sub_cols = max(12, len(rows[0]) * 4)
    sub_rows = max(12, len(rows) * 4)
    grid = [[False] * sub_cols for _ in range(sub_rows)]

    n_r = len(rows)
    n_c = len(rows[0])
    extra_x = 1 if is_bold else 0

    for r_i, row in enumerate(rows):
        gy0 = (r_i * sub_rows) // n_r
        gy1 = max(gy0 + 1, ((r_i + 1) * sub_rows) // n_r)
        for c_i, ch in enumerate(row):
            if ch != "#":
                continue
            gx0 = max(0, ((c_i * sub_cols) // n_c) - extra_x)
            gx1 = min(sub_cols, max(gx0 + 1, (((c_i + 1) * sub_cols) // n_c) + extra_x))
            for sr in range(gy0, gy1):
                for sc in range(gx0, gx1):
                    grid[sr][sc] = True

    span_w = x_right - x_left
    span_h = y_top - y_bot
    rects: list[tuple[int, int, int, int]] = []
    for sr in range(sub_rows):
        ry0 = y_bot + ((sub_rows - 1 - sr) * span_h) // sub_rows
        ry1 = y_bot + ((sub_rows - sr) * span_h) // sub_rows
        if ry1 <= ry0:
            continue
        sc = 0
        while sc < sub_cols:
            if grid[sr][sc]:
                start = sc
                while sc < sub_cols and grid[sr][sc]:
                    sc += 1
                rx0 = x_left + (start * span_w) // sub_cols
                rx1 = x_left + (sc * span_w) // sub_cols
                if rx1 > rx0:
                    rects.append((rx0, ry0, rx1, ry1))
            else:
                sc += 1

    return coalesce_vertical_rects(rects)


def coalesce_vertical_rects(rects: list[tuple[int, int, int, int]]) -> list[tuple[int, int, int, int]]:
    """Coalesce vertically adjacent rectangles sharing identical (x0, x1) bounds."""
    if not rects:
        return []
    by_x: dict[tuple[int, int], list[tuple[int, int]]] = {}
    for x0, y0, x1, y1 in rects:
        by_x.setdefault((x0, x1), []).append((y0, y1))

    merged: list[tuple[int, int, int, int]] = []
    for (x0, x1), spans in sorted(by_x.items()):
        spans.sort()
        cur_y0, cur_y1 = spans[0]
        for ny0, ny1 in spans[1:]:
            if ny0 <= cur_y1:
                cur_y1 = max(cur_y1, ny1)
            else:
                merged.append((x0, cur_y0, x1, cur_y1))
                cur_y0, cur_y1 = ny0, ny1
        merged.append((x0, cur_y0, x1, cur_y1))
    return merged


def build_glyph_for_codepoint(cp: int, is_bold: bool) -> tuple[int, list[tuple[int, int, int, int]]]:
    """Return (advance_width, rects) for codepoint cp in Regular (400) or Bold (700)."""
    scale = 1.075 if is_bold else 1.0

    def resolve_base(base_cp: int) -> tuple[int, int, int, list[str]]:
        if base_cp in ASCII_GLYPHS:
            return ASCII_GLYPHS[base_cp]
        return EXTRA_SYMBOLS[base_cp]

    if cp in ACCENTED_LATIN1:
        base_cp, accent = ACCENTED_LATIN1[cp]
        reg_adv, y_bot, y_top, base_rows = resolve_base(base_cp)
        # Dotless 'i' when accented
        if base_cp == 0x69:
            base_rows = [".#.", ".#.", ".#.", ".#."]
            y_top = X_TOP
        adv = int(round(reg_adv * scale))
        margin = max(28, int(round(adv * (0.09 if is_bold else 0.12))))
        x0 = margin
        x1 = max(x0 + 60, adv - margin)
        # Compress uppercase height slightly so cap accents stay <= ASCENDER (800)
        eff_top = 615 if y_top >= CAP_TOP and accent != "cedilla" else y_top
        rects = rasterize_template_rects(base_rows, x0, x1, y_bot, eff_top, is_bold)
        acc_rows = ACCENT_BITMAPS[accent]
        acc_w = min(280, max(150, x1 - x0))
        ax0 = (adv - acc_w) // 2
        ax1 = ax0 + acc_w
        if accent == "cedilla":
            rects.extend(rasterize_template_rects(acc_rows, ax0, ax1, -155, -10, is_bold))
        else:
            ay0 = eff_top + 35
            ay1 = min(ASCENDER - 5, ay0 + 130)
            rects.extend(rasterize_template_rects(acc_rows, ax0, ax1, ay0, ay1, is_bold))
        return adv, coalesce_vertical_rects(rects)

    reg_adv, y_bot, y_top, rows = resolve_base(cp)
    adv = int(round(reg_adv * scale))
    if not rows:
        return adv, []

    margin = max(24, int(round(adv * (0.085 if is_bold else 0.115))))
    if adv <= 300:
        bar_w = int(round(adv * (0.48 if is_bold else 0.36)))
        x0 = (adv - bar_w) // 2
        x1 = x0 + bar_w
    else:
        x0 = margin
        x1 = max(x0 + 60, adv - margin)
    return adv, rasterize_template_rects(rows, x0, x1, y_bot, y_top, is_bold)


def encode_simple_glyph(rects: list[tuple[int, int, int, int]]) -> tuple[bytes, tuple[int, int, int, int], int, int]:
    """Encode clockwise rectangles as a TrueType simple glyph."""
    if not rects:
        return b"", (0, 0, 0, 0), 0, 0

    xmin = min(r[0] for r in rects)
    ymin = min(r[1] for r in rects)
    xmax = max(r[2] for r in rects)
    ymax = max(r[3] for r in rects)

    points: list[tuple[int, int]] = []
    end_pts: list[int] = []
    for x0, y0, x1, y1 in rects:
        points.extend([(x0, y0), (x0, y1), (x1, y1), (x1, y0)])
        end_pts.append(len(points) - 1)

    header = struct.pack(">hhhhh", len(rects), xmin, ymin, xmax, ymax)
    end_pts_bytes = b"".join(struct.pack(">H", e) for e in end_pts)
    instr_len = struct.pack(">H", 0)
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
    """Build Unicode (0,3) and Windows BMP (3,1) cmap format 4 subtables."""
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
    entry_selector = int(math.floor(math.log2(seg_count)))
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


def build_name_table(is_bold: bool) -> bytes:
    """Build OpenType name table grouping Regular (400) and Bold (700) under 'RaviaGoldenSans'."""
    subfamily = "Bold" if is_bold else "Regular"
    entries = [
        (0, "Copyright Ravia UI Contributors (Apache-2.0)"),
        (1, "RaviaGoldenSans"),
        (2, subfamily),
        (3, f"RaviaGoldenSans-{subfamily}-1.0"),
        (4, f"RaviaGoldenSans {subfamily}"),
        (5, "Version 1.000"),
        (6, f"RaviaGoldenSans-{subfamily}"),
        (13, "Licensed under the Apache License, Version 2.0"),
        (16, "RaviaGoldenSans"),
        (17, subfamily),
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
    padded = data + (b"\x00" * ((-len(data)) % 4))
    total = 0
    for i in range(0, len(padded), 4):
        total = (total + struct.unpack(">I", padded[i : i + 4])[0]) & 0xFFFFFFFF
    return total


def build_ttf(is_bold: bool) -> bytes:
    """Build RaviaGoldenSans-Regular.ttf (False) or RaviaGoldenSans-Bold.ttf (True)."""
    all_cps = sorted(set(ASCII_GLYPHS.keys()) | set(EXTRA_SYMBOLS.keys()) | set(ACCENTED_LATIN1.keys()))

    notdef_adv = 560 if not is_bold else 600
    notdef_rects = [
        (60, 0, notdef_adv - 60, 70),
        (60, 630, notdef_adv - 60, 700),
        (60, 70, 130, 630),
        (notdef_adv - 130, 70, notdef_adv - 60, 630),
    ]
    glyph_records: list[tuple[int, bytes, tuple[int, int, int, int], int, int]] = []
    g0_bytes, g0_bbox, g0_pts, g0_cnt = encode_simple_glyph(notdef_rects)
    glyph_records.append((notdef_adv, g0_bytes, g0_bbox, g0_pts, g0_cnt))

    for cp in all_cps:
        adv, rects = build_glyph_for_codepoint(cp, is_bold)
        g_bytes, bbox, n_pts, n_cnt = encode_simple_glyph(rects)
        glyph_records.append((adv, g_bytes, bbox, n_pts, n_cnt))

    num_glyphs = len(glyph_records)
    glyf = bytearray()
    loca = bytearray()
    hmtx = bytearray()

    font_xmin = 0
    font_ymin = 0
    font_xmax = 0
    font_ymax = ASCENDER
    adv_max = 0
    adv_sum = 0
    max_points = 0
    max_contours = 0
    min_lsb = 1000
    min_rsb = 1000
    max_extent = 0

    for adv, g_bytes, (xmin, ymin, xmax, ymax), n_pts, n_cnt in glyph_records:
        loca.extend(struct.pack(">I", len(glyf)))
        glyf.extend(g_bytes)
        lsb = xmin if g_bytes else 0
        hmtx.extend(struct.pack(">Hh", adv, lsb))
        adv_max = max(adv_max, adv)
        adv_sum += adv
        if g_bytes:
            font_xmin = min(font_xmin, xmin)
            font_ymin = min(font_ymin, ymin)
            font_xmax = max(font_xmax, xmax)
            font_ymax = max(font_ymax, ymax)
            max_points = max(max_points, n_pts)
            max_contours = max(max_contours, n_cnt)
            min_lsb = min(min_lsb, lsb)
            min_rsb = min(min_rsb, adv - xmax)
            max_extent = max(max_extent, xmax)
    loca.extend(struct.pack(">I", len(glyf)))

    avg_width = int(round(adv_sum / max(1, num_glyphs)))
    mac_style = 0x0001 if is_bold else 0x0000
    weight_class = 700 if is_bold else 400
    fs_selection = 0x0020 if is_bold else 0x0040
    panose_weight = 8 if is_bold else 5
    panose = bytes([2, 11, panose_weight, 3, 2, 2, 2, 2, 2, 4])

    head = struct.pack(
        ">IIIIHHQQhhhhHHhhh",
        0x00010000,
        0x00010000,
        0,
        0x5F0F3CF5,
        0x000B,
        UNITS_PER_EM,
        0,
        0,
        font_xmin,
        font_ymin,
        font_xmax,
        font_ymax,
        mac_style,
        8,
        2,
        1,  # long loca (32-bit)
        0,
    )

    hhea = struct.pack(
        ">IhhhHhhhhhhhhhhhH",
        0x00010000,
        ASCENDER,
        DESCENDER,
        0,
        adv_max,
        min_lsb,
        min_rsb,
        max_extent,
        1,
        0,
        0,
        0, 0, 0, 0,
        0,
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
        4,
        avg_width,
        weight_class,
        5,
        0,
        600, 650, 0, 140,
        600, 650, 0, 480,
        50, 250,
        0,
        panose,
        0x80000003, 0x00000044, 0, 0,
        b"RAVA",
        fs_selection,
        all_cps[0],
        min(0xFFFF, all_cps[-1]),
        ASCENDER,
        DESCENDER,
        0,
        ASCENDER,
        abs(DESCENDER),
        0x00000001, 0,
        X_TOP,
        CAP_TOP,
        0,
        0x20,
        1,
    )

    post = struct.pack(
        ">IIhhIIIII",
        0x00030000,
        0,
        -100,
        50,
        0,  # isFixedPitch = 0 (proportional UI sans-serif!)
        0, 0, 0, 0,
    )

    tables: dict[bytes, bytes] = {
        b"OS/2": os2,
        b"cmap": build_cmap_format4(all_cps),
        b"glyf": bytes(glyf),
        b"head": head,
        b"hhea": hhea,
        b"hmtx": bytes(hmtx),
        b"loca": bytes(loca),
        b"maxp": maxp,
        b"name": build_name_table(is_bold),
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
    out_dir = repo_root / "src" / "Ravia.Testing" / "Assets"
    os.makedirs(out_dir, exist_ok=True)
    for is_bold, filename in [(False, "RaviaGoldenSans-Regular.ttf"), (True, "RaviaGoldenSans-Bold.ttf")]:
        ttf = build_ttf(is_bold)
        out_path = out_dir / filename
        out_path.write_bytes(ttf)
        print(f"Wrote {out_path} ({len(ttf)} bytes)")


if __name__ == "__main__":
    main()
