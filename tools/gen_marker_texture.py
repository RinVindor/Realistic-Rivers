"""Writes the river marker block texture: plain high-contrast magenta, so marked rivers stand out on both world map
styles (the default map uses the block's mapColorCode; the colour-accurate map uses the texture's colour).

Run from the repository root: python3 tools/gen_marker_texture.py
"""
import struct
import zlib

SIZE = 32
COLOUR = (255, 0, 220)
OUT = "resources/assets/realisticrivers/textures/block/rivermarker.png"


def chunk(kind, data):
    body = kind + data
    return struct.pack(">I", len(data)) + body + struct.pack(">I", zlib.crc32(body) & 0xFFFFFFFF)


def main():
    row = b"\x00" + bytes(COLOUR) * SIZE
    raw = row * SIZE
    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", SIZE, SIZE, 8, 2, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(raw, 9))
    png += chunk(b"IEND", b"")
    with open(OUT, "wb") as f:
        f.write(png)


if __name__ == "__main__":
    main()
