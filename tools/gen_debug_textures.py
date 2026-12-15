"""Writes the mod's two debug textures, both a plain high-contrast magenta so rivers stand out:

- rivermarker.png: the opaque marker block that older test worlds were topped with.
- rivertint.png: a 30 % magenta layer laid over vanilla's water texture for the tinted river water, so the river is
  easy to spot while the water still shows its flow.

Run from the repository root: python3 tools/gen_debug_textures.py
"""
import struct
import zlib

SIZE = 32
MAGENTA = (255, 0, 220)
# Not in a source; 30 % cover chosen so the water's own texture and flow stay visible under the tint.
TINT_ALPHA = 77
FOLDER = "resources/assets/realisticrivers/textures/block/"


def chunk(kind, data):
    body = kind + data
    return struct.pack(">I", len(data)) + body + struct.pack(">I", zlib.crc32(body) & 0xFFFFFFFF)


def write_png(path, pixel, colour_type):
    row = b"\x00" + bytes(pixel) * SIZE
    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", SIZE, SIZE, 8, colour_type, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(row * SIZE, 9))
    png += chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(png)


def main():
    write_png(FOLDER + "rivermarker.png", MAGENTA, 2)
    write_png(FOLDER + "rivertint.png", MAGENTA + (TINT_ALPHA,), 6)


if __name__ == "__main__":
    main()
