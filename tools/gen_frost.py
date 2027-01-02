"""Draws frost.png, the layer laid over the game's soil texture for frozen soil: pale grey rime in patches, as the game
itself draws frost on open ground in winter, and a few thin veins of ice. The game's own frost is a light effect that
shows only under the open sky while it freezes; this one stays in summer and underground.

Run from the repository root: python3 tools/gen_frost.py
"""
import math
import os
import random
import struct
import zlib

# As large as the game's own soil textures.
SIZE = 32
PATH = "resources/assets/realisticrivers/textures/block/soil/frost.png"

# Not in a source; picked by eye: the game's frost greys the ground and lifts it a little, veins are clear ice.
RIME = (196, 205, 212)
VEIN = (214, 230, 240)
LEAST_ALPHA = 45
MOST_ALPHA = 165
VEIN_ALPHA = 125
VEINS = 3


def chunk(kind, data):
    body = kind + data
    return struct.pack(">I", len(data)) + body + struct.pack(">I", zlib.crc32(body) & 0xFFFFFFFF)


def write_png(path, pixels):
    rows = b"".join(b"\x00" + bytes(v for pixel in row for v in pixel) for row in pixels)
    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", SIZE, SIZE, 8, 6, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(rows, 9))
    png += chunk(b"IEND", b"")
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(png)


def noise(grid, x, y, cells):
    """Value noise that meets itself at the texture's edges."""
    gx, gy = x * cells / SIZE, y * cells / SIZE
    x0, y0 = int(gx), int(gy)
    tx, ty = gx - x0, gy - y0
    tx, ty = tx * tx * (3 - 2 * tx), ty * ty * (3 - 2 * ty)

    def at(i, j):
        return grid[j % cells][i % cells]

    return ((at(x0, y0) * (1 - tx) + at(x0 + 1, y0) * tx) * (1 - ty)
            + (at(x0, y0 + 1) * (1 - tx) + at(x0 + 1, y0 + 1) * tx) * ty)


def main():
    rng = random.Random(7)
    coarse = [[rng.random() for _ in range(4)] for _ in range(4)]
    fine = [[rng.random() for _ in range(16)] for _ in range(16)]
    pixels = []
    for y in range(SIZE):
        row = []
        for x in range(SIZE):
            v = 0.55 * noise(coarse, x, y, 4) + 0.45 * noise(fine, x, y, 16)
            share = min(1, max(0, (v - 0.25) / 0.5))
            row.append(RIME + (round(LEAST_ALPHA + (MOST_ALPHA - LEAST_ALPHA) * share),))
        pixels.append(row)

    for _ in range(VEINS):
        x, y, turn = rng.uniform(0, SIZE), rng.uniform(0, SIZE), rng.uniform(-0.5, 0.5)
        for _ in range(rng.randint(9, 15)):
            pixels[int(y) % SIZE][int(x) % SIZE] = VEIN + (VEIN_ALPHA,)
            turn += rng.uniform(-0.4, 0.4)
            x += math.cos(turn)
            y += math.sin(turn)

    write_png(PATH, pixels)


if __name__ == "__main__":
    main()
