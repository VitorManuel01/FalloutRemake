"""Independent checks of the original premade portrait PNGs and their character mapping."""
import binascii
import hashlib
import json
from pathlib import Path
import struct
import zlib

ROOT = Path(__file__).resolve().parents[2]
manifest = json.loads((ROOT / "ui/classic-portraits/manifest.json").read_text())
images = {}
assert {a["characterName"]: a["originalFidIndex"] for a in manifest["assets"]} == {"Mingan": 202, "Chitsa": 203}
for asset in manifest["assets"]:
    assert asset["sourcePack"] == "Fallout2Vanilla" and asset["originalFid"] >> 24 == 6
    assert asset["nativeRect"] == [27, 23, 592, 260]
    assert asset["framesPerDirection"] == 1 and asset["fps"] == 0
    for direction in asset["directions"]:
        for frame in direction["frames"]:
            image = frame["image"]
            images[image["png"]] = image
for path, image in images.items():
    raw = (ROOT / path.removeprefix("res://")).read_bytes()
    assert hashlib.sha256(raw).hexdigest() == image["pngSha256"]
    assert raw[:8] == b"\x89PNG\r\n\x1a\n"
    cursor, payload, header = 8, bytearray(), None
    while cursor < len(raw):
        length, = struct.unpack_from(">I", raw, cursor)
        kind, data = raw[cursor + 4:cursor + 8], raw[cursor + 8:cursor + 8 + length]
        crc, = struct.unpack_from(">I", raw, cursor + 8 + length)
        assert binascii.crc32(kind + data) & 0xFFFFFFFF == crc
        if kind == b"IHDR": header = struct.unpack(">IIBBBBB", data)
        if kind == b"IDAT": payload.extend(data)
        cursor += length + 12
        if kind == b"IEND": break
    assert cursor == len(raw) and header == (592, 260, 8, 6, 0, 0, 0)
    decoded, stride = zlib.decompress(payload), 592 * 4 + 1
    assert len(decoded) == stride * 260
    assert all(decoded[y * stride] == 0 for y in range(260))
    assert sum(decoded[y * stride + 1 + x * 4 + 3] == 0 for y in range(260) for x in range(592)) == image["transparentPixels"]
assert len(images) == 2
print("CHARACTER_PORTRAITS_PNG_OK: Mingan/Chitsa, 2 FRMs/PNGs, original CRT bounds, hashes, CRC/zlib, alpha and character/FID mapping verified.")
