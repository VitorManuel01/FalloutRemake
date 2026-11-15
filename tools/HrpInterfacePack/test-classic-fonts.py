"""Independent fixture checks for AAF bounds, original coverage and BMFont metrics."""
import importlib.util
import json
from pathlib import Path
import struct
import tempfile
import zlib

spec = importlib.util.spec_from_file_location("classic_fonts", Path(__file__).with_name("export-classic-fonts.py"))
fonts = importlib.util.module_from_spec(spec)
spec.loader.exec_module(fonts)


def fixture():
    data = bytearray(b"AAFF" + struct.pack(">hhhh", 3, 1, 2, 1) + b"\0" * 2048 + bytes((0, 2, 4, 7)))
    struct.pack_into(">hhi", data, 12 + 65 * 8, 2, 2, 0)
    return data


good = fixture()
height, spacing, word, line, glyphs = fonts.decode_aaf(good)
assert (height, spacing, word, line, glyphs[65]) == (3, 1, 2, 1, (2, 2, 0))
print("PASS AAF big-endian metrics, widths, offsets and native line height")

bad_bounds = fixture()
struct.pack_into(">hhi", bad_bounds, 12 + 65 * 8, 2, 2, 20)
for data in (b"BAD!" + good[4:], good[:2059], bad_bounds):
    try:
        fonts.decode_aaf(data)
    except ValueError:
        continue
    raise AssertionError("Corrupt AAF was accepted")
print("PASS corrupt AAF signature, truncation and glyph bounds rejection")

with tempfile.TemporaryDirectory(prefix="fallout-font-test-") as target:
    info = fonts.export_font(good, 3, Path(target))
    png = (Path(target) / "font3.png").read_bytes()
    pos, compressed = 8, b""
    width, height = None, None
    while pos < len(png):
        length = struct.unpack_from(">I", png, pos)[0]
        kind, data = png[pos + 4:pos + 8], png[pos + 8:pos + 8 + length]
        assert zlib.crc32(kind + data) == struct.unpack_from(">I", png, pos + 8 + length)[0]
        if kind == b"IHDR":
            width, height = struct.unpack_from(">II", data)
        if kind == b"IDAT":
            compressed += data
        pos += 12 + length
    rows = zlib.decompress(compressed)
    x, y, w, h = info["glyphs"][65]["atlasRect"]
    alphas = [rows[(y + row) * (width * 4 + 1) + 1 + (x + col) * 4 + 3] for row in range(2) for col in range(2)]
    assert alphas == [0, 73, 146, 255]
    assert info["glyphs"][65]["yOffset"] == 1 and info["glyphs"][65]["xAdvance"] == 3
    assert {"unicode": 193, "sourceByte": 65, "reason": "Missing original glyph; explicit unaccented alias"} in info["unicodeAliases"]
    assert fonts.sha(png) == info["atlas"]["sha256"]
    assert fonts.sha((Path(target) / "font3.bmfont.txt").read_bytes()) == info["bitmapFont"]["sha256"]
    assert {"codepoint": 193, "sourceByte": 65} in info["characters"]
print("PASS independent PNG CRC/zlib, original glyph coverage, baseline/advance, explicit alias and output hashes")
print("CLASSIC_FONT_SELF_TEST_OK: 3 groups")
