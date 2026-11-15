"""Export original Fallout 2 AAF glyphs to RGBA atlases and BMFont metadata.

Uses only Python's standard library. It reads the explicitly selected, hashed
vanilla master.dat and never modifies any source file or existing FRM export.
"""
import argparse
import hashlib
import json
from pathlib import Path
import struct
import unicodedata
import zlib

ROOT = Path(__file__).resolve().parents[2]
MASTER_SHA256 = "9b096d3035edafd4077deeb8ee7877a803b9db98497aa4596624b5c058a84711"
REFERENCE = "https://github.com/alexbatalov/fallout2-ce/blob/e97087b9582f37075db347a89898887320753f8b/src/font_manager.cc"


def sha(data):
    return hashlib.sha256(data).hexdigest()


def dat_entries(stream):
    stream.seek(-8, 2)
    index_size, archive_size = struct.unpack("<ii", stream.read(8))
    stream.seek(0, 2)
    length = stream.tell()
    if not 4 <= index_size < archive_size <= length:
        raise ValueError("Invalid DAT footer")
    stream.seek(length - 8 - index_size)
    block, pos = stream.read(index_size), 4
    count = struct.unpack_from("<i", block)[0]
    result = {}
    for _ in range(count):
        name_size = struct.unpack_from("<i", block, pos)[0]
        pos += 4
        name = block[pos:pos + name_size].decode("ascii").replace("\\", "/").lower()
        pos += name_size
        compressed, size, stored, offset = struct.unpack_from("<Biii", block, pos)
        pos += 13
        result[name] = compressed, size, stored, offset + length - archive_size
    if pos != len(block):
        raise ValueError("DAT index length mismatch")
    return result


def read_entry(stream, entries, path):
    compressed, size, stored, offset = entries[path]
    stream.seek(offset)
    raw = stream.read(stored)
    data = zlib.decompress(raw) if compressed else raw
    if len(data) != size:
        raise ValueError("DAT entry length mismatch: " + path)
    return data


def png(width, height, rgba):
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))
    rows = b"".join(b"\0" + rgba[y * width * 4:(y + 1) * width * 4] for y in range(height))
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(rows, 9)) + chunk(b"IEND", b"")


def decode_aaf(data):
    if len(data) < 2060 or data[:4] != b"AAFF":
        raise ValueError("Invalid AAF header")
    height, letter, word, line = struct.unpack_from(">hhhh", data, 4)
    if not 1 <= height <= 128 or not 0 <= letter <= 32 or not 0 <= word <= 128 or not 0 <= line <= 32:
        raise ValueError("Invalid AAF metrics")
    glyphs = [struct.unpack_from(">hhi", data, 12 + i * 8) for i in range(256)]
    for w, h, offset in glyphs:
        if not 0 <= w <= 128 or not 0 <= h <= height or offset < 0 or offset + w * h > len(data) - 2060:
            raise ValueError("Invalid AAF glyph bounds")
    return height, letter, word, line, glyphs


def export_font(data, index, output):
    height, letter, word, line, glyphs = decode_aaf(data)
    cell_w, cell_h = max(g[0] for g in glyphs) + 2, height + 2
    atlas_w, atlas_h = cell_w * 16, cell_h * 16
    atlas = bytearray(atlas_w * atlas_h * 4)
    characters, records = {}, []
    for code, (width, glyph_h, offset) in enumerate(glyphs):
        x, y = code % 16 * cell_w + 1, code // 16 * cell_h + 1
        pixels = data[2060 + offset:2060 + offset + width * glyph_h]
        if any(p > 8 for p in pixels):
            raise ValueError("Unexpected AAF blend level")
        for py in range(glyph_h):
            for px in range(width):
                alpha = min(255, round(pixels[py * width + px] * 255 / 7))
                target = ((y + py) * atlas_w + x + px) * 4
                atlas[target:target + 4] = bytes((255, 255, 255, alpha))
        record = {"sourceByte": code, "width": width, "height": glyph_h, "dataOffset": offset,
                  "atlasRect": [x, y, width, glyph_h], "xAdvance": (word if code == 32 else width) + letter,
                  "yOffset": height - glyph_h}
        records.append(record)
        if code >= 32 and (width or code == 32):
            try:
                unicode = ord(bytes((code,)).decode("cp1252"))
            except UnicodeDecodeError:
                continue
            characters[unicode] = record
    # All aliases are explicitly listed, never synthesized glyph artwork.
    aliases = []
    for code in range(160, 384):
        if code in characters:
            continue
        base = "".join(c for c in unicodedata.normalize("NFD", chr(code)) if unicodedata.category(c) != "Mn")
        if len(base) == 1 and ord(base) in characters:
            characters[code] = characters[ord(base)]
            aliases.append({"unicode": code, "sourceByte": characters[code]["sourceByte"], "reason": "Missing original glyph; explicit unaccented alias"})
    for code, fallback in {0x2010: "-", 0x2011: "-", 0x2013: "-", 0x2014: "-", 0x2192: ">", 0x2212: "-", 0x2026: "."}.items():
        if code not in characters and ord(fallback) in characters:
            characters[code] = characters[ord(fallback)]
            aliases.append({"unicode": code, "sourceByte": characters[code]["sourceByte"], "reason": "Explicit punctuation alias"})
    lines = [f'info face="Fallout 2 font{index}.aaf" size={height} bold=0 italic=0 charset="" unicode=1 stretchH=100 smooth=0 aa=1 padding=0,0,0,0 spacing=0,0',
             f"common lineHeight={height + line} base={height} scaleW={atlas_w} scaleH={atlas_h} pages=1 packed=0 alphaChnl=0 redChnl=4 greenChnl=4 blueChnl=4",
             f'page id=0 file="font{index}.png"', f"chars count={len(characters)}"]
    for code, record in sorted(characters.items()):
        x, y, w, h = record["atlasRect"]
        lines.append(f'char id={code} x={x} y={y} width={w} height={h} xoffset=0 yoffset={record["yOffset"]} xadvance={record["xAdvance"]} page=0 chnl=8')
    atlas_bytes, fnt_bytes = png(atlas_w, atlas_h, atlas), ("\n".join(lines) + "\n").encode()
    (output / f"font{index}.png").write_bytes(atlas_bytes)
    # Godot 4.7.2's BMFont importer crashes while serializing these bitmap caches.
    # Keep the interoperable text metadata as documentation; runtime uses the
    # same manifest glyph map and atlas through FontFile's public cache API.
    (output / f"font{index}.bmfont.txt").write_bytes(fnt_bytes)
    return {"stableId": f"vanilla:font{index}.aaf", "sourceResource": f"font{index}.aaf", "sourceSha256": sha(data),
            "ceFontId": 100 + index, "nativeFontSize": height, "letterSpacing": letter, "wordSpacing": word,
            "lineSpacing": line, "lineHeight": height + line, "glyphCount": 256,
            "atlas": {"path": f"res://ui/classic/fonts/font{index}.png", "sha256": sha(atlas_bytes), "width": atlas_w, "height": atlas_h},
            "bitmapFont": {"path": f"res://ui/classic/fonts/font{index}.bmfont.txt", "sha256": sha(fnt_bytes)},
            "glyphs": records, "characters": [{"codepoint": code, "sourceByte": record["sourceByte"]} for code, record in sorted(characters.items())], "unicodeAliases": aliases}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--archive", type=Path, required=True)
    args = parser.parse_args()
    archive_hash = hashlib.file_digest(args.archive.open("rb"), "sha256").hexdigest()
    if archive_hash != MASTER_SHA256:
        raise ValueError("Refusing unverified or mislabeled vanilla master.dat")
    output = ROOT / "ui/classic/fonts"
    output.mkdir(parents=True, exist_ok=True)
    with args.archive.open("rb") as stream:
        entries = dat_entries(stream)
        fonts = [export_font(read_entry(stream, entries, f"font{i}.aaf"), i, output) for i in range(5)]
        palette = read_entry(stream, entries, "color.pal")
    def color(table_index):
        palette_index = palette[768 + table_index]
        components = palette[palette_index * 3:palette_index * 3 + 3]
        return {"colorTableIndex": table_index, "paletteIndex": palette_index, "rgbHex": "".join(f"{min(255, c * 4):02x}" for c in components)}
    manifest = {"schemaVersion": 1, "sourcePack": "Fallout2Vanilla", "sourceArchive": args.archive.name,
                "sourceArchivePath": str(args.archive.resolve()), "sourceArchiveSha256": archive_hash,
                "paletteDependency": {"sourceResource": "color.pal", "sha256": sha(palette)},
                "decoderEvidence": REFERENCE, "generatedBy": "tools/HrpInterfacePack/export-classic-fonts.py",
                "encoding": "Original glyph byte interpreted as Windows-1252; explicit Unicode aliases listed per font",
                "pixelConversion": "Source AAF blend levels 0..7 map to white RGBA alpha level/7; level8 clamps opaque. Shape/metrics preserved; runtime color blending uses Godot rather than CE indexed palette quantization.",
                "referenceColors": {"gold": color(18979), "pressedGold": color(14723), "green": color(992)}, "fonts": fonts,
                "unconvertedInventoriedResources": ["font0.fon", "font1.fon", "font2.fon", "font3.fon", "font5.fon"]}
    (output / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print("CLASSIC_FONTS_EXPORTED: 5 original AAFs / 5 RGBA atlases / 5 BMFont resources; source/outputs individually hashed")
    print("REFERENCE_COLORS:", json.dumps(manifest["referenceColors"]))


if __name__ == "__main__":
    main()
