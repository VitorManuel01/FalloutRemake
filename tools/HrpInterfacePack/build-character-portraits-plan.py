"""Explicit vanilla fallback portraits for Mingan/Chitsa, identified by GCD and CE FIDs.

Only reads the selected master.dat; does not extract or replace the approved FO4 Narg.
"""
import argparse
import json
from pathlib import Path
import runpy

ROOT = Path(__file__).resolve().parents[2]
CORE = runpy.run_path(str(Path(__file__).with_name("export-classic-fonts.py")))
CE = "https://github.com/alexbatalov/fallout2-ce/blob/e97087b9582f37075db347a89898887320753f8b/src/character_selector.cc"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--archive", required=True)
    args = parser.parse_args()
    archive = Path(args.archive).resolve()
    if archive.name.lower() != "master.dat" or CORE["sha"](archive.read_bytes()) != CORE["MASTER_SHA256"]:
        raise ValueError("Portrait extraction requires the verified, explicitly authorized vanilla master.dat.")
    assets = []
    with archive.open("rb") as stream:
        entries = CORE["dat_entries"](stream)
        names = CORE["read_entry"](stream, entries, "art/intrface/intrface.lst").decode("latin1").replace("\r", "").split("\n")
        for index, stem, expected in ((202, "stealth", "Mingan"), (203, "diplomat", "Chitsa")):
            if names[index].split(";")[0].strip().lower() != stem + ".frm":
                raise ValueError("Portrait FID/list mismatch")
            resource = "art/intrface/" + stem + ".frm"
            gcd = "premade/" + stem + ".gcd"
            character = CORE["read_entry"](stream, entries, gcd)
            # CharacterFile.cs: flags + 35 base + 35 bonus + 18 skills + four trailing integers = 372 bytes.
            name = character[372:404].split(b"\0", 1)[0].decode("latin1")
            if name != expected:
                raise ValueError("Portrait GCD/name mismatch: " + name)
            assets.append({"id": stem, "resource": resource, "sourceResourceSha256": CORE["sha"](CORE["read_entry"](stream, entries, resource)),
                           "characterName": name, "characterSource": gcd, "characterSourceSha256": CORE["sha"](character),
                           "originalFid": (6 << 24) | index, "originalFidIndex": index, "nativeRect": [27, 23, 592, 260],
                           "references": [{"file": "character_selector.cc", "symbol": "gPremadeCharacterDescriptions / characterSelectorWindowRenderFace", "lines": [89, 92, 549, 559], "url": CE}],
                           "selectionReason": "Verified HRP has no premade portrait counterpart; explicitly authorized vanilla fallback for this character only. Approved FO4 Narg face stays separate and wins."})
    output = ROOT / "tools/HrpInterfacePack/character-portraits-source-plan.json"
    output.write_text(json.dumps({"schemaVersion": 1, "archive": str(archive), "archiveSha256": CORE["MASTER_SHA256"], "assets": assets}, indent=2) + "\n", encoding="utf-8")
    print("CHARACTER_PORTRAIT_PLAN_OK: Mingan/Chitsa validated against original GCD names and CE interface FIDs 202/203.")


if __name__ == "__main__":
    main()
