"""Draws the dune grass textures: grey-green blades arching out of a tight tuft, with straw-coloured tips and, on the
tall one, a few seed heads. Two crossed faces (north, south) for each of the two heights.

Run from the repository root: python3 tools/gen_dune_grass.py
"""
import math
import os
import random
import struct
import zlib

# As large as the game's own tall grass textures.
SIZE = 48
FOLDER = "resources/assets/realisticrivers/textures/block/plant/dunegrass/"

# Not in a source; picked by eye for beach grass: dark at the foot, grey-green blades, straw tips.
FOOT = (104, 110, 74)
BLADES = [(126, 141, 98), (143, 156, 112), (112, 130, 92), (160, 165, 118)]
TIP = (199, 190, 136)
SEED_HEAD = (205, 187, 128)

# Height name: (tallest blade in pixels, number of blades, seed heads).
HEIGHTS = {"short": (21, 26, 0), "tall": (40, 44, 4)}


def chunk(kind, data):
    body = kind + data
    return struct.pack(">I", len(data)) + body + struct.pack(">I", zlib.crc32(body) & 0xFFFFFFFF)


def write_png(path, pixels):
    rows = b"".join(b"\x00" + bytes(v for pixel in row for v in pixel) for row in pixels)
    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", SIZE, SIZE, 8, 6, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(rows, 9))
    png += chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(png)


def mix(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


def put(pixels, x, y, colour):
    if 0 <= x < SIZE and 0 <= y < SIZE:
        pixels[y][x] = colour + (255,)


def blade(pixels, rng, tallest, seed_head):
    lean = rng.uniform(-1, 1)
    foot = SIZE / 2 + lean * 11 + rng.uniform(-4, 4)
    length = tallest * ((0.88 + 0.12 * rng.random()) if seed_head else (1 - 0.35 * abs(lean)) * rng.uniform(0.65, 1))
    reach = 0 if seed_head else lean * length * rng.uniform(0.25, 0.6)
    colour = rng.choice(BLADES)
    droop = 0 if seed_head else abs(lean) * 0.3
    steps = int(length * 2.5)
    for k in range(steps + 1):
        t = k / steps
        # Blades rise straight, then arch over towards their tips.
        x = foot + reach * t ** 1.8 + (2 * lean * t if seed_head else 0)
        y = SIZE - 1 - length * (t - droop * t ** 3)
        shade = mix(FOOT, colour, min(1, 2.2 * t))
        shade = mix(shade, TIP, max(0, (t - 0.72) / 0.28) * 0.85)
        put(pixels, round(x), round(y), shade)
        if seed_head and t > 0.76:
            put(pixels, round(x), round(y), SEED_HEAD)
            if round(y) % 2:
                put(pixels, round(x) + (1 if math.sin(t * 60) > 0 else -1), round(y), mix(SEED_HEAD, FOOT, 0.25))


def main():
    os.makedirs(FOLDER, exist_ok=True)
    for height, (tallest, blades, seed_heads) in HEIGHTS.items():
        for face in ("north", "south"):
            rng = random.Random(f"dunegrass-{height}-{face}")
            pixels = [[(0, 0, 0, 0)] * SIZE for _ in range(SIZE)]
            for k in range(blades):
                blade(pixels, rng, tallest, k < seed_heads)
            write_png(f"{FOLDER}{height}-{face}.png", pixels)


if __name__ == "__main__":
    main()
