"""Independent standard-library verification of every exported character-card PNG."""
import binascii
import hashlib
import json
import struct
import zlib
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
manifest = json.loads((ROOT / "ui/classic-cards/manifest.json").read_text())
images = {}
for asset in manifest["assets"]:
    assert asset["sourcePack"] == "Fallout2Vanilla"
    assert asset["originalFid"] >> 24 == 10
    assert asset["sourceResource"].startswith("art/skilldex/")
    for direction in asset["directions"]:
        for frame in direction["frames"]:
            item = frame["image"]
            images[item["png"]] = item
for name, metadata in images.items():
    raw = (ROOT / name.removeprefix("res://")).read_bytes()
    assert hashlib.sha256(raw).hexdigest() == metadata["pngSha256"], name
    assert raw[:8] == b"\x89PNG\r\n\x1a\n", name
    cursor, payload, ihdr = 8, bytearray(), None
    while cursor < len(raw):
        length, = struct.unpack_from(">I", raw, cursor)
        kind = raw[cursor + 4:cursor + 8]
        chunk = raw[cursor + 8:cursor + 8 + length]
        crc, = struct.unpack_from(">I", raw, cursor + 8 + length)
        assert binascii.crc32(kind + chunk) & 0xFFFFFFFF == crc, (name, kind)
        if kind == b"IHDR": ihdr = struct.unpack(">IIBBBBB", chunk)
        if kind == b"IDAT": payload.extend(chunk)
        cursor += length + 12
        if kind == b"IEND": break
    assert cursor == len(raw)
    assert ihdr == (metadata["width"], metadata["height"], 8, 6, 0, 0, 0), name
    decoded = zlib.decompress(payload)
    stride = metadata["width"] * 4 + 1
    assert len(decoded) == stride * metadata["height"], name
    assert all(decoded[y * stride] == 0 for y in range(metadata["height"])), name
    alpha_zero = sum(decoded[y * stride + 1 + x * 4 + 3] == 0 for y in range(metadata["height"]) for x in range(metadata["width"]))
    assert alpha_zero == metadata["transparentPixels"], name
assert len(images) == len(manifest["assets"]) == 68
bindings = json.loads((ROOT / "ui/classic-cards/bindings.json").read_text())["families"]
assert len(bindings["skill"]) == 18 and len(bindings["special"]) == 7 and len(bindings["trait"]) == 16
assert bindings["skill"]["13"] == "vanilla:art/skilldex/repair"
print("CHARACTER_CARDS_PNG_OK: 68 unique FRMs/PNGs; SHA256, all chunk CRCs, RGBA8, zlib, native dimensions, transparent counts and logical bindings verified.")
