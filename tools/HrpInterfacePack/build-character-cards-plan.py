"""Select character illustrations from verified original list/CE mappings; never modify game data.

python tools/HrpInterfacePack/build-character-cards-plan.py --archive PATH/master.dat
Then run tools/CharacterCardsPack with the resulting explicit plan.
"""
import argparse
import hashlib
import json
import re
import struct
import zlib
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
ARCHIVE_HASH = "9b096d3035edafd4077deeb8ee7877a803b9db98497aa4596624b5c058a84711"


class Dat:
    def __init__(self, path):
        self.path, self.entries = path, {}
        with path.open("rb") as stream:
            stream.seek(-8, 2)
            tree_size, archive_size = struct.unpack("<II", stream.read(8))
            file_size = path.stat().st_size
            if archive_size > file_size or tree_size >= archive_size:
                raise ValueError("Invalid DAT footer")
            stream.seek(file_size - tree_size - 8)
            count, = struct.unpack("<I", stream.read(4))
            for _ in range(count):
                length, = struct.unpack("<I", stream.read(4))
                if not 0 < length <= 1024:
                    raise ValueError("Invalid DAT name")
                name = stream.read(length).decode("ascii").lower().replace("\\", "/")
                compressed, size, stored_size, offset = struct.unpack("<BIII", stream.read(13))
                self.entries[name] = compressed, size, stored_size, file_size - archive_size + offset

    def read(self, resource):
        compressed, size, stored_size, offset = self.entries[resource]
        with self.path.open("rb") as stream:
            stream.seek(offset)
            raw = stream.read(stored_size)
        result = zlib.decompress(raw) if compressed else raw
        if len(result) != size:
            raise ValueError("DAT resource length mismatch")
        return result


def digest(data):
    return hashlib.sha256(data).hexdigest()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--archive", required=True, type=Path)
    args = parser.parse_args()
    archive = args.archive.resolve()
    with archive.open("rb") as stream:
        archive_hash = hashlib.file_digest(stream, "sha256").hexdigest()
    if archive_hash != ARCHIVE_HASH:
        raise ValueError("Original master.dat differs from inventoried source")
    data = Dat(archive)
    listing = data.read("art/skilldex/skilldex.lst")
    # Engine db line reading normalizes CRCRLF; Python splitlines alone creates spurious empty FIDs.
    lines = listing.decode("latin1").replace("\r\r\n", "\n").replace("\r\n", "\n").split("\n")
    names = [line.split(";", 1)[0].strip().split(",", 1)[0].lower() for line in lines]
    bindings = {}
    def bind(fid, value):
        bindings.setdefault(fid, []).append(value)
    for stat in range(7): bind(stat, {"family": "special", "index": stat})
    for skill in range(18): bind(28 + skill, {"family": "skill", "index": skill})
    for trait, fid in enumerate(list(range(55, 68)) + [94, 69, 70]): bind(fid, {"family": "trait", "index": trait})
    for name, fid in {"perks": 71, "karma": 47, "kills": 46, "reputation": 48, "traits": 54, "skills": 27}.items(): bind(fid, {"family": "folder", "name": name})
    for name, fid in {"level": 7, "experience": 8, "next-level": 9, "hit-points": 10, "poison": 11, "radiation": 12,
                      "eye-damage": 13, "right-arm": 14, "left-arm": 15, "right-leg": 16, "left-leg": 17}.items(): bind(fid, {"family": "status", "name": name})
    for index, fid in enumerate([18, 19, 20, 21, 22, 23, 83, 24, 25, 26]): bind(fid, {"family": "derived-stat", "index": index})
    references = [
        {"revision": "e97087b", "source": "https://github.com/alexbatalov/fallout2-ce/blob/e97087b/src/skill.cc", "symbol": "gSkillDescriptions / skillGetFrmId", "mapping": "skill 0..17 -> art index 28..45"},
        {"revision": "e97087b", "source": "https://github.com/alexbatalov/fallout2-ce/blob/e97087b/src/stat.cc", "symbol": "gStatDescriptions / statGetFrmId", "mapping": "SPECIAL 0..6 -> art index 0..6"},
        {"revision": "e97087b", "source": "https://github.com/alexbatalov/fallout2-ce/blob/e97087b/src/trait.cc", "symbol": "gTraitDescriptions / traitGetFrmId"},
        {"revision": "e97087b", "source": "https://github.com/alexbatalov/fallout2-ce/blob/e97087b/src/character_editor.cc", "symbol": "characterEditorDrawCardWithOptions / characterEditorDrawPerksFolder / characterEditorDrawKillsFolder / gCharacterEditorDerivedStatFrmIds"},
    ]
    selected = []
    for fid, logical in sorted(bindings.items()):
        name = names[fid]
        if not re.fullmatch(r"[a-z0-9_]+\.frm", name): raise ValueError("Bad list resource: " + name)
        resource = "art/skilldex/" + name
        aliases = [i for i, value in enumerate(names) if value == name]
        selected.append({"id": name[:-4], "resource": resource, "archive": str(archive), "expectedArchiveSha256": archive_hash,
                         "sourceResourceSha256": digest(data.read(resource)), "originalFid": (10 << 24) | fid,
                         "originalFidIndex": fid, "originalFidAliases": [(10 << 24) | i for i in aliases],
                         "aliases": aliases, "logicalBindings": logical, "categories": ["character-sheet-illustration"], "references": references})
    plan = {"schemaVersion": 1, "archiveSha256": archive_hash,
            "listDependency": {"resource": "art/skilldex/skilldex.lst", "sha256": digest(listing), "linePolicy": "Normalize CRCRLF before indexing (engine db line convention)."},
            "assets": selected}
    output = ROOT / "tools/HrpInterfacePack/character-cards-source-plan.json"
    output.write_text(json.dumps(plan, indent=2) + "\n", encoding="utf-8")
    resolved = {}
    for asset in selected:
        for binding in asset["logicalBindings"]:
            key = str(binding.get("index", binding.get("name")))
            resolved.setdefault(binding["family"], {})[key] = "vanilla:" + asset["resource"][:-4]
    binding_path = ROOT / "ui/classic-cards/bindings.json"
    binding_path.parent.mkdir(parents=True, exist_ok=True)
    binding_path.write_text(json.dumps({"schemaVersion": 1, "sourcePlan": "res://tools/HrpInterfacePack/character-cards-source-plan.json", "families": resolved}, indent=2) + "\n", encoding="utf-8")
    print("CHARACTER_CARDS_PLAN_OK:", len(selected), "resources selected from original FIDs.")


if __name__ == "__main__": main()
