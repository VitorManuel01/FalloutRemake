"""Consolidate exported provenance without reading/modifying the original game installation.

Run with Python 3: python tools/HrpInterfacePack/build-interface-catalog.py
Only ui/interface-library/assets.json is written. The per-pack manifests remain canonical.
"""
import hashlib
import json
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]


def read(relative):
    path = ROOT / relative
    return json.loads(path.read_text(encoding="utf-8-sig"))


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def build():
    bindings = read("ui/interface-library/catalog.json")
    all_assets, all_images, asset_ids = [], {}, set()
    sources = []
    for pack in ("hrp", "classic", "classic-cards", "classic-portraits"):
        relative = f"ui/{pack}/manifest.json"
        manifest = read(relative)
        sources.append({"path": "res://" + relative, "sha256": sha(ROOT / relative),
                        "package": manifest["package"], "paletteDependency": manifest["paletteDependency"]})
        for original in manifest["assets"]:
            asset = dict(original)
            # Selection metadata duplicates the canonical per-pack resource inventory.
            # Keep that inventory by reference, while retaining directly exported FIDs,
            # aliases, states, native rectangles, categories and CE evidence here.
            asset.pop("selectionMetadata", None)
            stable_id = asset["stableId"]
            if stable_id in asset_ids:
                raise ValueError("Duplicate stable asset ID: " + stable_id)
            asset_ids.add(stable_id)
            uses = [{"role": role, "status": binding.get("status", "active"), "symbols": binding["uses"]}
                    for role, binding in bindings["roles"].items() if binding["asset"] == stable_id]
            status = "active" if any(use["status"] == "active" for use in uses) else "library-only"
            asset["integration"] = {"status": status, "bindings": uses,
                                    "sourceManifest": "res://" + relative,
                                    "sourceManifestAssetId": stable_id}
            if pack == "hrp" and asset["id"].startswith("hr_iface"):
                asset["integration"]["note"] = "Inventoried HRP expansion reference. Protected modern USE_THIS HUD keeps priority; this art does not replace it."
            asset["replacementKey"] = stable_id
            for direction in asset["directions"]:
                for frame in direction["frames"]:
                    image = frame["image"]
                    path = ROOT / image["png"].removeprefix("res://")
                    if sha(path) != image["pngSha256"]:
                        raise ValueError("Converted PNG differs from canonical manifest: " + str(path))
                    key = image["stableId"]
                    if key in all_images and all_images[key] != image["png"]:
                        raise ValueError("Ambiguous frame ID: " + key)
                    all_images[key] = image["png"]
            all_assets.append(asset)
    result = {
        "schemaVersion": 1,
        "generatedBy": "tools/HrpInterfacePack/build-interface-catalog.py",
        "priority": bindings["priority"],
        "protectedModernHud": bindings["protectedModernHud"],
        "characterPresentation": character_presentation(),
        "approvedCounterAssets": approved_counters(),
        "counts": {"sourceAssets": len(all_assets), "uniquePngs": len(set(all_images.values())),
                   "activeAssets": sum(a["integration"]["status"] == "active" for a in all_assets)},
        "sourceManifests": sources,
        "bindingCatalog": "res://ui/interface-library/catalog.json",
        "overrides": "res://ui/interface-library/overrides.json",
        "replacementContract": {
            "assetKey": "stableId applies to frame zero only",
            "frameKey": "directions[].frames[].image.stableId applies to that image and takes priority over the asset key",
            "value": "res:// texture path, or an object with a path property",
            "layout": "Original logical dimensions, native rectangles, direction/frame offsets and FPS are preserved. Never overwrite the exported PNGs or USE_THIS files.",
        },
        "assets": sorted(all_assets, key=lambda a: a["stableId"]),
        "fontAvailability": font_availability(),
    }
    target = ROOT / "ui/interface-library/assets.json"
    target.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print("INTERFACE_CATALOG_OK:", json.dumps(result["counts"], sort_keys=True))


def character_presentation():
    relative = "ui/characters/manifest.json"
    data = read(relative)
    for key in ("model", "portrait"):
        output = ROOT / data[key].removeprefix("res://")
        expected = next(source["sha256"] for source in data["sources"]
                        if Path(source["source"].replace("\\", "/")).name == output.name)
        if sha(output).lower() != expected.lower():
            raise ValueError("Approved FO4 appearance differs from its registered source: " + str(output))
    return {"sourceManifest": "res://" + relative, "sourceManifestSha256": sha(ROOT / relative),
            "appearanceId": data["appearanceId"], "model": data["model"], "portrait": data["portrait"],
            "geometry": data["geometry"], "sourceRevision": data["sourceRevision"], "limitations": data["limitations"]}


def approved_counters():
    selected = read("ui/hud25d/selected/sources.json")
    counters = []
    for original in selected["Sources"]:
        if not original["File"].startswith("counters/contador_"):
            continue
        path = "res://ui/hud25d/selected/" + original["File"]
        if sha(ROOT / path.removeprefix("res://")) != original["Sha256"]:
            raise ValueError("Approved counter changed: " + path)
        counters.append({"stableId": "use-this:" + original["File"], "sourcePack": "modernized-use-this",
                         "path": path, "sha256": original["Sha256"], "originalPath": original["Source"],
                         "nativeSize": [original["Width"], original["Height"]],
                         "uses": ["ModularHud25D HP/AC", "TemplePreview.OpenHudSkilldex", "SkillSheetWindow SPECIAL/points", "CharacterCreationWindow SPECIAL"],
                         "renderer": "HudDigitCounter", "priority": "absolute"})
    return counters


def font_availability():
    relative = "ui/classic/fonts/manifest.json"
    manifest = read(relative)
    for font in manifest["fonts"]:
        for key in ("atlas", "bitmapFont"):
            output = font[key]
            if sha(ROOT / output["path"].removeprefix("res://")) != output["sha256"]:
                raise ValueError("Original font output differs from its provenance: " + output["path"])
    return {
        "status": "converted-aaf-fon-inventoried",
        "sourcePack": manifest["sourcePack"],
        "sourceArchive": manifest["sourceArchive"],
        "sourceArchiveSha256": manifest["sourceArchiveSha256"],
        "sourceManifest": "res://" + relative,
        "sourceManifestSha256": sha(ROOT / relative),
        "fonts": [{k: font[k] for k in ("stableId", "sourceResource", "sourceSha256", "ceFontId", "nativeFontSize", "lineHeight", "atlas", "bitmapFont")} for font in manifest["fonts"]],
        "unconvertedResources": manifest["unconvertedInventoriedResources"],
        "note": "Five original AAF fonts are converted to hashed bitmap atlases/BMFont resources. FON sources remain inventoried only. These font PNGs are separate from the FRM sprite counts. Modern USE_THIS counters retain priority over vanilla number sprites.",
    }


if __name__ == "__main__":
    build()
