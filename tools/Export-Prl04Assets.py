"""PRL-04 Asset Pipeline (FO4 / FNV34 / FNV -> Blender 5.2 + PyNifly -> Godot 4 GLB).

Produces ONLY new assets without touching any existing GLB/.import in Assets/:
  - Assets/Creatures/Brahmin.glb (+ Brahmin_FO4_Anims.animlib.json)
  - Assets/Creatures/Dog.glb     (+ Dog_FO4_Anims.animlib.json)
  - Assets/Creatures/SporePlant.glb (+ SporePlant_FO4_Anims.animlib.json)
  - Assets/Arroyo/Arroyo*.glb (yurts, well, campfire, fences, rope bridge, crops, cacti, totems, cart, rug, bedroll)

Usage:
  1) python tools/Export-Prl04Assets.py --extract
  2) "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b --factory-startup --python tools/Export-Prl04Assets.py -- --blender --only creatures
  3) "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b --factory-startup --python tools/Export-Prl04Assets.py -- --blender --only scenery
"""
from __future__ import annotations

import argparse
import json
import math
import os
import struct
import sys
import zlib
from pathlib import Path
from typing import Any

PROJECT_ROOT = Path(__file__).resolve().parent.parent
WORK_ROOT = PROJECT_ROOT / "work" / "prl04_pipeline"
FO4_EXTRACTED = WORK_ROOT / "fo4_extracted"
FNV_EXTRACTED = WORK_ROOT / "fnv_extracted"
PBR_TEX_DIR = WORK_ROOT / "pbr_textures"
PIPELINE_SRC = Path(r"C:\Users\VITOR\.gemini\antigravity\worktrees\FalloutAssetPipeline\prl04_village_ui_audio")
FO4_DATA = Path(r"D:\SteamLibrary\steamapps\common\Fallout 4\Data")
FNV_DATA = Path(r"D:\SteamLibrary\steamapps\common\Fallout New Vegas\Data")
PYNIFLY_DIR = Path(r"C:\Users\VITOR\AppData\Roaming\Blender Foundation\Blender\5.2\scripts\addons\io_scene_nifly")

CREATURES_OUT = PROJECT_ROOT / "Assets" / "Creatures"
CREATURE_FILTER: str | None = None
ARROYO_OUT = PROJECT_ROOT / "Assets" / "Arroyo"
ARROYO_TERRAIN_OUT = ARROYO_OUT / "Terrain"

# Seamless Mojave / Zion PBR ground texture triplets for shaded Arroyo exterior terrain (Maps 4, 5, 35)
ARROYO_TERRAIN_TEXTURES: list[tuple[str, str, str, str]] = [
    (
        "ArroyoTerrain_Desert",
        "textures/fnv/landscape/dirtwasteland01.dds",
        "textures/fnv/landscape/dirtwasteland01_n.dds",
        "textures/fnv/landscape/dirtwasteland01_s.dds",
    ),
    (
        "ArroyoTerrain_Path",
        "textures/fnv/landscape/dirtpebblescanyon01.dds",
        "textures/fnv/landscape/dirtpebblescanyon01_n.dds",
        "textures/fnv/landscape/dirtpebblescanyon01_s.dds",
    ),
    (
        "ArroyoTerrain_Garden",
        "textures/fnv/landscape/muddirtwasteland01.dds",
        "textures/fnv/landscape/muddirtwasteland01_n.dds",
        "textures/fnv/landscape/muddirtwasteland01_s.dds",
    ),
    (
        "ArroyoTerrain_Rocky",
        "textures/fnv/nvdlc02/landscape/terrain/nvdlc02_rockyground.dds",
        "textures/fnv/nvdlc02/landscape/terrain/nvdlc02_rockyground_n.dds",
        "textures/fnv/nvdlc02/landscape/terrain/nvdlc02_rockyground_s.dds",
    ),
    (
        "ArroyoTerrain_Chasm",
        "textures/fnv/nvdlc02/landscape/cliffs/nvdlc02canyoncliffrock.dds",
        "textures/fnv/nvdlc02/landscape/cliffs/nvdlc02canyoncliffrock_n.dds",
        "textures/fnv/nvdlc02/landscape/cliffs/nvdlc02canyoncliffrock_s.dds",
    ),
]

# Carved Vault Dweller stone head monument for Arroyo Village central plaza (head1..3.frm)
ARROYO_MONUMENT_SPECS: list[tuple[str, str, str]] = [
    ("ArroyoMonumentHead", "meshes/fnv/architecture/statues/head03shade.nif", "landscape_rock"),
]

# Static FO4 / FNV34 Arroyo scenery props -> (output_stem, nif_path_in_ba2, category_hint)
ARROYO_SCENERY_SPECS: list[tuple[str, str, str]] = [
    ("ArroyoYurtSmall", "meshes/fnv/architecture/generic/nvgreatkhantent01.nif", "default"),
    ("ArroyoYurtMed", "meshes/fnv/architecture/generic/nvgreatkhantent02.nif", "default"),
    ("ArroyoYurtLarge", "meshes/fnv/architecture/generic/nvgreatkhantent03.nif", "default"),
    ("ArroyoWell", "meshes/fnv/dlc04/architecture/dlc04well01.nif", "landscape_rock"),
    ("ArroyoCampfire", "meshes/fnv/nvdlc02/clutter/nvdlc02campfire01.nif", "wood"),
    ("ArroyoWoodFence", "meshes/setdressing/fencesgrates/wood/fencewoodstr01.nif", "wood"),
    ("ArroyoWoodFencePost", "meshes/setdressing/fencesgrates/wood/fencewoodpost01.nif", "wood"),
    ("ArroyoCorralFence", "meshes/fnv/clutter/bwfence/bwfence01.nif", "wood"),
    ("ArroyoRopeBridge01", "meshes/fnv/nvdlc02/architecture/nvdlc02ropebridge01.nif", "wood"),
    ("ArroyoRopeBridge02", "meshes/fnv/nvdlc02/architecture/nvdlc02ropebridge02.nif", "wood"),
    ("ArroyoWoodBridge", "meshes/fnv/nvdlc02/architecture/woodbridge/nvdlc02wbridge01.nif", "wood"),
    ("ArroyoCorn", "meshes/landscape/plants/razorgrainplant01.nif", "default"),
    ("ArroyoCabbage", "meshes/landscape/plants/gourdvine01.nif", "default"),
    ("ArroyoPlant", "meshes/landscape/plants/tatoplant01.nif", "default"),
    ("ArroyoCactusBarrel", "meshes/fnv/trees/barrel_cactus/nv_barrelcactus01.nif", "default"),
    ("ArroyoCactusPear", "meshes/fnv/trees/prickly_pear_cactus/nv_pricklypearcactus01.nif", "default"),
    ("ArroyoSkullPole", "meshes/fnv/clutter/signnv/nv_totemkhan.nif", "wood"),
    ("ArroyoCart", "meshes/fnv/dlc04/clutter/dlc04cart.nif", "wood"),
    ("ArroyoRug", "meshes/fnv/clutter/nvkhanrugs/nvkhanrug01.nif", "default"),
    ("ArroyoBedroll", "meshes/fnv/nvdlc04/clutter/nvdlc04roughinitbedroll.nif", "default"),
]

# FO4 animated creature specs
FO4_CREATURE_SPECS: dict[str, dict[str, Any]] = {
    "Brahmin": {
        "skeleton_nif": "meshes/actors/brahmin/characterassets/skeleton.nif",
        "skeleton_hkx": "meshes/actors/brahmin/characterassets/skeleton.hkx",
        "mesh_nifs": [
            "meshes/actors/brahmin/characterassets/brahmin.nif",
            "meshes/actors/brahmin/characterassets/lbrahminhorns01.nif",
            "meshes/actors/brahmin/characterassets/rbrahminhorns01.nif",
        ],
        "animations": [
            ("Idle", "meshes/actors/brahmin/animations/idle.hkx", True),
            ("IdleCombat", "meshes/actors/brahmin/animations/idle.hkx", True),
            ("WalkForward", "meshes/actors/brahmin/animations/walkforward.hkx", True),
            ("RunForward", "meshes/actors/brahmin/animations/runforward.hkx", True),
            ("Attack1", "meshes/actors/brahmin/animations/attack1.hkx", False),
            ("Attack2", "meshes/actors/brahmin/animations/attack2.hkx", False),
            ("Attack3", "meshes/actors/brahmin/animations/attack3.hkx", False),
            ("Hit_React", "meshes/actors/brahmin/animations/recoil1.hkx", False),
            ("Hit_Stagger_Back", "meshes/actors/brahmin/animations/staggermedium.hkx", False),
            ("Death1", "meshes/actors/brahmin/animations/death1.hkx", False),
            ("Death2", "meshes/actors/brahmin/animations/death2.hkx", False),
            # 01/12/2026, at the user's request: acbrahmn use_obj_on_p_proc (given alcohol, it staggers and lies down) and the
            # RPU map_enter_p_proc's stand-up.
            ("LayDown", "meshes/actors/brahmin/animations/dynamicanimation/idlelayingenter.hkx", False),
            ("LayIdle", "meshes/actors/brahmin/animations/dynamicanimation/idlelayingloop1.hkx", True),
            ("StandUp", "meshes/actors/brahmin/animations/dynamicanimation/idlelayingexit.hkx", False),
        ],
    },
    "Dog": {
        "skeleton_nif": "meshes/actors/dogmeat/characterassets/skeleton.nif",
        "skeleton_hkx": "meshes/actors/dogmeat/characterassets/skeleton.hkx",
        "mesh_nifs": [
            "meshes/actors/dogmeat/characterassets/dogmeat.nif",
        ],
        "animations": [
            ("Idle", "meshes/actors/dogmeat/animations/default/neutral/posea_idle1.hkx", True),
            ("Combat_Idle", "meshes/actors/dogmeat/animations/attackidle.hkx", True),
            ("WalkForward", "meshes/actors/dogmeat/animations/default/neutral/walkforward.hkx", True),
            ("RunForward", "meshes/actors/dogmeat/animations/default/neutral/runforward.hkx", True),
            ("Attack1", "meshes/actors/viciousdog/animations/attack1.hkx", False),
            ("Attack2", "meshes/actors/viciousdog/animations/attack2.hkx", False),
            ("Attack3", "meshes/actors/viciousdog/animations/attackpowerstanding.hkx", False),
            ("Bark", "meshes/actors/dogmeat/animations/warning1.hkx", False),
            ("Hit_React", "meshes/actors/dogmeat/animations/stagger_medium.hkx", False),
            ("Hit_Stagger_Back", "meshes/actors/dogmeat/animations/stagger_large.hkx", False),
            ("Death1", "meshes/actors/dogmeat/animations/deathstanding1.hkx", False),
            ("Death2", "meshes/actors/dogmeat/animations/deathstanding2.hkx", False),
        ],
    },
}

FNV_SPOREPLANT_FILES = [
    ("Fallout - Meshes.bsa", "meshes/creatures/nvsporeplant/nvsporeplant.nif"),
    ("Fallout - Meshes.bsa", "meshes/creatures/nvsporeplant/skeleton.nif"),
    ("Fallout - Meshes.bsa", "meshes/creatures/nvsporeplant/mtidle.kf"),
    ("Fallout - Meshes.bsa", "meshes/creatures/nvsporeplant/h2haim.kf"),
    ("Fallout - Meshes.bsa", "meshes/creatures/nvsporeplant/2hraim.kf"),
    ("Fallout - Meshes.bsa", "meshes/creatures/nvsporeplant/h2hattackright.kf"),
    ("Fallout - Meshes.bsa", "meshes/creatures/nvsporeplant/2hrattackleft.kf"),
    ("Fallout - Meshes.bsa", "meshes/creatures/nvsporeplant/2hrequip.kf"),
    ("Fallout - Meshes.bsa", "meshes/creatures/nvsporeplant/2hrunequip.kf"),
    ("Fallout - Textures.bsa", "textures/creatures/sporeplant/sporepant.dds"),
    ("Fallout - Textures.bsa", "textures/creatures/sporeplant/sporepant_n.dds"),
]

# ---------------------------------------------------------------------------
# Archive extraction (plain Python mode)
# ---------------------------------------------------------------------------

def _extract_all() -> None:
    sys.path.insert(0, str(PIPELINE_SRC))
    from src.archive.ba2_extractor import read_ba2_index, extract_ba2_entry_bytes, Ba2FileEntry
    from src.discovery.nif_scanner import scan_nif
    from src.discovery.bgsm_parser import parse_material_file
    from src.discovery.path_normalizer import normalize_bethesda_path

    FO4_EXTRACTED.mkdir(parents=True, exist_ok=True)
    FNV_EXTRACTED.mkdir(parents=True, exist_ok=True)

    # Index FO4 + FNV34 + FO34 BA2 archives (vanilla first, then DLC/FNV34 overlays)
    ba2_order = [
        "Fallout4 - Meshes.ba2",
        "Fallout4 - MeshesExtra.ba2",
        "Fallout4 - Materials.ba2",
        "Fallout4 - Animations.ba2",
        "Fallout4 - Textures1.ba2",
        "Fallout4 - Textures2.ba2",
        "Fallout4 - Textures3.ba2",
        "Fallout4 - Textures4.ba2",
        "Fallout4 - Textures5.ba2",
        "Fallout4 - Textures6.ba2",
        "Fallout4 - Textures7.ba2",
        "Fallout4 - Textures8.ba2",
        "Fallout4 - Textures9.ba2",
        "Fallout4 - TexturesPatch.ba2",
        "Fallout34 - Main.ba2",
        "Fallout34 - Textures.ba2",
        "FalloutNV34 - Main.ba2",
        "FalloutNV34_2 - Main.ba2",
        "FalloutNV34 - Textures.ba2",
        "FalloutNV34_2 - Textures.ba2",
        "FalloutNV34_3 - Textures.ba2",
        "FalloutNV34_4 - Textures.ba2",
        "FalloutNV34_5 - Textures.ba2",
    ]
    index: dict[str, Ba2FileEntry] = {}
    for name in ba2_order:
        p = FO4_DATA / name
        if not p.exists():
            continue
        try:
            idx = read_ba2_index(p)
            index.update(idx)
        except Exception as e:
            print(f"[WARN] Failed indexing {name}: {e}")
    print(f"[extract] Indexed {len(index)} BA2 entries across FO4/FNV34 archives.")

    def extract_ba2(rel_path: str) -> Path | None:
        norm = normalize_bethesda_path(rel_path, asset_kind="auto")
        if not norm:
            return None
        entry = index.get(norm)
        if entry is None:
            # Try adding textures/ or materials/ prefix if stripped
            for prefix in ("", "textures/", "materials/", "meshes/"):
                entry = index.get(prefix + norm)
                if entry is not None:
                    break
        if entry is None:
            return None
        rel_clean = entry.original_name.replace("\\", "/").lstrip("/")
        parts = rel_clean.split("/")
        if parts[0].lower() in ("meshes", "materials", "textures"):
            parts[0] = parts[0].capitalize()
        dest = FO4_EXTRACTED / Path(*parts)
        if not dest.exists():
            dest.parent.mkdir(parents=True, exist_ok=True)
            dest.write_bytes(extract_ba2_entry_bytes(entry))
        return dest

    def extract_nif_with_deps(nif_rel: str) -> dict[str, Any]:
        nif_disk = extract_ba2(nif_rel)
        if nif_disk is None:
            print(f"[MISS NIF] {nif_rel}")
            return {"nif": None, "materials": [], "textures": []}
        scan = scan_nif(nif_disk, pynifly_addon_dir=PYNIFLY_DIR)
        mats_out: list[str] = []
        tex_out: list[str] = []
        seen_mat: set[str] = set()
        seen_tex: set[str] = set()
        for shape in scan.shapes:
            for m_norm in (shape.shader_name_normalized, shape.embedded_root_material_normalized):
                if not m_norm or not m_norm.endswith((".bgsm", ".bgem")) or m_norm in seen_mat:
                    continue
                seen_mat.add(m_norm)
                m_disk = extract_ba2(m_norm)
                if m_disk is not None:
                    mats_out.append(str(m_disk))
                    try:
                        parsed = parse_material_file(m_disk)
                        for t_norm in parsed.textures_normalized.values():
                            if t_norm and t_norm not in seen_tex:
                                seen_tex.add(t_norm)
                                t_disk = extract_ba2(t_norm)
                                if t_disk:
                                    tex_out.append(str(t_disk))
                    except Exception as e:
                        print(f"[WARN] BGSM parse failed {m_disk.name}: {e}")
            for t_norm in shape.embedded_textures_normalized.values():
                if t_norm and t_norm not in seen_tex:
                    seen_tex.add(t_norm)
                    t_disk = extract_ba2(t_norm)
                    if t_disk:
                        tex_out.append(str(t_disk))
        return {"nif": str(nif_disk), "materials": mats_out, "textures": tex_out}

    manifest: dict[str, Any] = {"creatures": {}, "scenery": {}, "monuments": {}, "terrain_textures": {}, "fnv_sporeplant": {}}

    # 1) FO4 Creatures
    for cname, spec in FO4_CREATURE_SPECS.items():
        skel_nif = extract_ba2(spec["skeleton_nif"])
        skel_hkx = extract_ba2(spec["skeleton_hkx"])
        meshes = [extract_nif_with_deps(m) for m in spec["mesh_nifs"]]
        anims = []
        for clip_name, hkx_rel, loop in spec["animations"]:
            hkx_disk = extract_ba2(hkx_rel)
            anims.append({"clip": clip_name, "source_hkx": hkx_rel, "path": str(hkx_disk) if hkx_disk else None, "loop": loop})
        manifest["creatures"][cname] = {
            "skeleton_nif": str(skel_nif) if skel_nif else None,
            "skeleton_hkx": str(skel_hkx) if skel_hkx else None,
            "meshes": meshes,
            "animations": anims,
        }
        ok_anims = sum(1 for a in anims if a["path"])
        print(f"[extract] Creature {cname}: skel={bool(skel_nif and skel_hkx)}, meshes={len(meshes)}, anims={ok_anims}/{len(anims)}")

    # 2) Arroyo static scenery
    for stem, nif_rel, cat in ARROYO_SCENERY_SPECS:
        info = extract_nif_with_deps(nif_rel)
        info["category"] = cat
        info["source_nif"] = nif_rel
        manifest["scenery"][stem] = info
        print(f"[extract] Scenery {stem}: nif={bool(info['nif'])}, mats={len(info['materials'])}, tex={len(info['textures'])}")

    # 2b) Arroyo carved monument statues
    for stem, nif_rel, cat in ARROYO_MONUMENT_SPECS:
        info = extract_nif_with_deps(nif_rel)
        info["category"] = cat
        info["source_nif"] = nif_rel
        manifest["monuments"][stem] = info
        print(f"[extract] Monument {stem}: nif={bool(info['nif'])}, mats={len(info['materials'])}, tex={len(info['textures'])}")

    # 2c) Seamless Mojave PBR terrain textures
    for stem, diff_rel, norm_rel, spec_rel in ARROYO_TERRAIN_TEXTURES:
        d_disk = extract_ba2(diff_rel)
        n_disk = extract_ba2(norm_rel)
        s_disk = extract_ba2(spec_rel)
        manifest["terrain_textures"][stem] = {
            "diffuse": str(d_disk) if d_disk else None,
            "normal": str(n_disk) if n_disk else None,
            "specular": str(s_disk) if s_disk else None,
        }
        print(f"[extract] Terrain {stem}: d={bool(d_disk)}, n={bool(n_disk)}, s={bool(s_disk)}")

    # 3) FNV SporePlant from BSA
    bsa_cache: dict[str, dict[str, tuple[int, int, bool]]] = {}

    def load_bsa_table(bsa_path: Path) -> tuple[dict[str, tuple[int, int, bool]], bool]:
        with open(bsa_path, "rb") as f:
            magic = f.read(4)
            if magic != b"BSA\x00":
                raise ValueError(f"Not a BSA: {bsa_path}")
            ver, off, aflags, fc, fcnt, tfnl, tfil, fflags = struct.unpack("<8I", f.read(32))
            default_comp = bool(aflags & 0x4)
            embed_names = bool(aflags & 0x100)
            f.seek(off)
            folders = [struct.unpack("<QII", f.read(16)) for _ in range(fc)]
            f.seek(off + fc * 16)
            folder_entries: list[tuple[str, list[tuple[int, int]]]] = []
            for _h, cnt, _foff in folders:
                ln = struct.unpack("<B", f.read(1))[0]
                fname = f.read(ln).rstrip(b"\x00").decode("latin1").replace("\\", "/")
                recs = []
                for _ in range(cnt):
                    _fh, fsize, foffset = struct.unpack("<QII", f.read(16))
                    recs.append((fsize, foffset))
                folder_entries.append((fname, recs))
            raw_names = f.read(tfil).split(b"\x00")
            idx = 0
            table: dict[str, tuple[int, int, bool]] = {}
            for fname, recs in folder_entries:
                for fsize, foffset in recs:
                    name = raw_names[idx].decode("latin1")
                    idx += 1
                    toggle = bool(fsize & (1 << 30))
                    size_clean = fsize & 0x3FFFFFFF
                    is_comp = default_comp ^ toggle
                    full = f"{fname}/{name}".lower().replace("\\", "/")
                    table[full] = (foffset, size_clean, is_comp)
            return table, embed_names

    bsa_loaded: dict[str, tuple[dict[str, tuple[int, int, bool]], bool]] = {}
    for bsa_name, rel in FNV_SPOREPLANT_FILES:
        bsa_path = FNV_DATA / bsa_name
        if not bsa_path.exists():
            print(f"[MISS BSA] {bsa_path}")
            continue
        if bsa_name not in bsa_loaded:
            bsa_loaded[bsa_name] = load_bsa_table(bsa_path)
        table, embed_names = bsa_loaded[bsa_name]
        key = rel.lower()
        if key not in table:
            print(f"[MISS FNV] {key} in {bsa_name}")
            continue
        foffset, size_clean, is_comp = table[key]
        with open(bsa_path, "rb") as f:
            f.seek(foffset)
            raw = f.read(size_clean)
        if embed_names:
            nlen = raw[0]
            raw = raw[1 + nlen:]
        if is_comp:
            _unpacked_len = struct.unpack("<I", raw[:4])[0]
            data = zlib.decompress(raw[4:])
        else:
            data = raw
        dest = FNV_EXTRACTED / Path(*key.split("/"))
        dest.parent.mkdir(parents=True, exist_ok=True)
        dest.write_bytes(data)
        manifest["fnv_sporeplant"][key] = str(dest)
    print(f"[extract] FNV SporePlant extracted {len(manifest['fnv_sporeplant'])}/{len(FNV_SPOREPLANT_FILES)} files.")

    WORK_ROOT.mkdir(parents=True, exist_ok=True)
    (WORK_ROOT / "extract_manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    print("[extract] Done ->", WORK_ROOT / "extract_manifest.json")


# ---------------------------------------------------------------------------
# Blender 5.2 headless conversion (creatures + scenery)
# ---------------------------------------------------------------------------

def _run_blender(only: str) -> None:
    import bpy  # type: ignore
    from mathutils import Matrix, Quaternion, Vector  # type: ignore

    for p in (str(PIPELINE_SRC), str(PYNIFLY_DIR.parent), str(PYNIFLY_DIR / "hkx"), r"D:\FalloutRemakeAssets\Characters\BaseHumanMale\tools"):
        if p not in sys.path:
            sys.path.insert(0, p)

    import anim_fo4  # type: ignore
    from src.blender.worker_convert_nif import (  # type: ignore
        _clear_scene,
        _enable_pynifly,
        _is_auxiliary_object,
        _load_or_find_image,
        _generate_opengl_normal_image,
        _generate_orm_image_from_smooth_spec,
        _rebuild_material_as_gltf_pbr,
    )
    from src.config_loader import PipelineConfig  # type: ignore
    from src.discovery.nif_scanner import scan_nif  # type: ignore
    from src.discovery.bgsm_parser import parse_material_file  # type: ignore
    from src.discovery.path_normalizer import ExtractedDirectoryIndex  # type: ignore
    from src.materials.pbr_converter import build_pbr_material_plan  # type: ignore

    manifest = json.loads((WORK_ROOT / "extract_manifest.json").read_text(encoding="utf-8"))
    cfg = PipelineConfig.load(PIPELINE_SRC / "config" / "pipeline_config.json")
    fo4_index = ExtractedDirectoryIndex(FO4_EXTRACTED)
    PBR_TEX_DIR.mkdir(parents=True, exist_ok=True)
    CREATURES_OUT.mkdir(parents=True, exist_ok=True)
    ARROYO_OUT.mkdir(parents=True, exist_ok=True)

    def _bone_rest_local(bone) -> tuple[Quaternion, Vector]:
        if bone.parent is None:
            m = bone.matrix_local
        else:
            m = bone.parent.matrix_local.inverted() @ bone.matrix_local
        loc, rot, _ = m.decompose()
        return rot, loc

    def _pbr_rebuild_for_nifs(nif_paths: list[Path], category_hint: str = "default") -> None:
        plans_by_key: dict[str, dict[str, Any]] = {}
        fallback_plan: dict[str, Any] | None = None
        for nif_p in nif_paths:
            scan = scan_nif(nif_p, pynifly_addon_dir=PYNIFLY_DIR)
            for shape in scan.shapes:
                bgsm = None
                m_norm = shape.shader_name_normalized or shape.embedded_root_material_normalized
                if m_norm and m_norm.endswith((".bgsm", ".bgem")):
                    m_disk = fo4_index.resolve(m_norm, asset_kind="material")
                    if m_disk:
                        try:
                            bgsm = parse_material_file(m_disk)
                        except Exception as e:
                            print(f"[WARN] BGSM parse failed {m_disk.name}: {e}")
                resolved_tex: dict[str, str] = {}
                tex_source = bgsm.textures_normalized if bgsm is not None else shape.embedded_textures_normalized
                for slot, t_norm in tex_source.items():
                    t_disk = fo4_index.resolve(t_norm, asset_kind="texture")
                    if t_disk:
                        resolved_tex[slot] = str(t_disk)
                try:
                    plan_obj = build_pbr_material_plan(shape, bgsm, resolved_tex, cfg)
                    pdict = plan_obj.to_dict()
                    plans_by_key[shape.name.lower()] = pdict
                    if m_norm:
                        plans_by_key[Path(m_norm).stem.lower()] = pdict
                        plans_by_key[m_norm.lower()] = pdict
                    if fallback_plan is None:
                        fallback_plan = pdict
                except Exception as e:
                    print(f"[WARN] PBR plan failed for {shape.name}: {e}")

        image_cache: dict[str, Any] = {}
        mat_cache: dict[str, Any] = {}
        for obj in bpy.data.objects:
            if obj.type != "MESH" or not obj.data:
                continue
            ol = obj.name.lower()
            for slot_idx, mat in enumerate(obj.data.materials):
                if mat is None:
                    continue
                ml = mat.name.lower()
                plan = plans_by_key.get(ol) or plans_by_key.get(ol.split(":")[0])
                if plan is None:
                    for k, p in plans_by_key.items():
                        if k and (k in ml or k in ol):
                            plan = p
                            break
                if plan is None:
                    plan = fallback_plan
                if plan is None:
                    continue
                cache_key = json.dumps(
                    [plan.get("diffuse_texture_path"), plan.get("normal_texture_path"), plan.get("smooth_spec_texture_path"), plan.get("alpha_mode")],
                    sort_keys=True,
                )
                if cache_key in mat_cache:
                    obj.data.materials[slot_idx] = mat_cache[cache_key]
                    continue
                try:
                    _rebuild_material_as_gltf_pbr(
                        mat,
                        plan,
                        str(PBR_TEX_DIR),
                        {"image_format": "AUTO", "webp_quality": 90, "max_texture_size": 1024},
                        image_cache,
                    )
                    mat_cache[cache_key] = mat
                except Exception as e:
                    print(f"[WARN] PBR rebuild failed on {mat.name}: {e}")

    def _build_fo4_unified_armature(cname: str, skel_hkx_path: Path, skel_nif_path: Path):
        from io_scene_nifly.pyn.pynifly import NifFile  # type: ignore
        from io_scene_nifly import blender_defs as BD  # type: ignore
        from io_scene_nifly.hkx.import_hkx import (  # type: ignore
            PYN_HKX_BONES_PROP,
            PYN_HKX_GAME_PROP,
            PYN_HKX_LOCK_TRANSLATION_PROP,
            PYN_HKX_FLOAT_SLOTS_PROP,
            PYN_HKX_REFERENCE_FLOATS_PROP,
        )
        from io_scene_nifly.util.settings import (  # type: ignore
            PYN_RENAME_BONES_PROP,
            PYN_RENAME_BONES_NIFTOOLS_PROP,
            PYN_BLENDER_XF_PROP,
            PYN_ROTATE_BONES_PRETTY_PROP,
        )

        skel_hkx = anim_fo4.load_fo4_skeleton(str(skel_hkx_path))
        skel_nif = NifFile(str(skel_nif_path))
        BD.game_rotations = BD.game_rotations_none

        arm_data = bpy.data.armatures.new(f"{cname}Armature")
        arma = bpy.data.objects.new(f"{cname}Armature", arm_data)
        bpy.context.scene.collection.objects.link(arma)
        bpy.context.view_layer.objects.active = arma
        arma.select_set(True)

        arma[PYN_RENAME_BONES_PROP] = False
        arma[PYN_RENAME_BONES_NIFTOOLS_PROP] = False
        arma[PYN_ROTATE_BONES_PRETTY_PROP] = False
        arma[PYN_BLENDER_XF_PROP] = False
        arma[PYN_HKX_BONES_PROP] = ";".join(skel_hkx.bones)
        arma[PYN_HKX_GAME_PROP] = "FO4"
        if skel_hkx.float_slots:
            arma[PYN_HKX_FLOAT_SLOTS_PROP] = ";".join(skel_hkx.float_slots)
        if skel_hkx.reference_floats:
            arma[PYN_HKX_REFERENCE_FLOATS_PROP] = list(skel_hkx.reference_floats)

        hkx_global_xfs: list[Matrix] = []
        for i, pose in enumerate(skel_hkx.reference_pose):
            q = Quaternion((pose.rotation[3], pose.rotation[0], pose.rotation[1], pose.rotation[2]))
            t = Vector(pose.translation)
            s = Vector(pose.scale)
            local_mx = Matrix.Translation(t) @ q.to_matrix().to_4x4()
            for axis in range(3):
                local_mx[axis][0] *= s[axis]
                local_mx[axis][1] *= s[axis]
                local_mx[axis][2] *= s[axis]
            p_idx = skel_hkx.parents[i] if i < len(skel_hkx.parents) else -1
            global_mx = (hkx_global_xfs[p_idx] @ local_mx) if (0 <= p_idx < len(hkx_global_xfs)) else local_mx
            hkx_global_xfs.append(global_mx)

        hkx_lower_map = {b.lower(): b for b in skel_hkx.bones}
        root_name = skel_hkx.bones[0] if skel_hkx.bones else "Root"

        extra_nif_bones: list[tuple[str, str, Matrix]] = []
        for node_name, node in skel_nif.nodes.items():
            low = node_name.lower()
            if low in ("skeleton.nif", "characterbumper") or low in hkx_lower_map:
                continue
            raw_parent = node.parent.name if node.parent else root_name
            if raw_parent.lower() == "skeleton.nif":
                raw_parent = root_name
            mapped_parent = hkx_lower_map.get(raw_parent.lower(), raw_parent)
            g_mx = BD.transform_to_matrix(node.global_transform)
            extra_nif_bones.append((node_name, mapped_parent, g_mx))

        bpy.ops.object.mode_set(mode="EDIT")
        try:
            for i, bname in enumerate(skel_hkx.bones):
                BD.create_bone(arm_data, bname, hkx_global_xfs[i], "FO4", 1.0, 0)
            for bname, _, g_mx in extra_nif_bones:
                BD.create_bone(arm_data, bname, g_mx, "FO4", 1.0, 0)
            for i, bname in enumerate(skel_hkx.bones):
                p_idx = skel_hkx.parents[i] if i < len(skel_hkx.parents) else -1
                if 0 <= p_idx < len(skel_hkx.bones):
                    eb = arm_data.edit_bones.get(bname)
                    pb = arm_data.edit_bones.get(skel_hkx.bones[p_idx])
                    if eb and pb:
                        eb.parent = pb
            for bname, parent_name, _ in extra_nif_bones:
                eb = arm_data.edit_bones.get(bname)
                pb = arm_data.edit_bones.get(parent_name)
                if eb and pb:
                    eb.parent = pb
        finally:
            bpy.ops.object.mode_set(mode="OBJECT")

        for i, bname in enumerate(skel_hkx.bones):
            bone = arm_data.bones.get(bname)
            if bone is not None and i < len(skel_hkx.lock_translation):
                bone[PYN_HKX_LOCK_TRANSLATION_PROP] = bool(skel_hkx.lock_translation[i])
        for pb in arma.pose.bones:
            pb.rotation_mode = "QUATERNION"
        return arma, skel_hkx, hkx_lower_map

    def _export_fo4_creature(cname: str, cinfo: dict[str, Any]) -> None:
        print(f"\n[blender] === Exporting FO4 Creature: {cname} ===")
        _clear_scene()
        _enable_pynifly(str(PYNIFLY_DIR), str(FO4_EXTRACTED))
        bpy.context.scene.render.fps = 30
        bpy.context.scene.render.fps_base = 1.0

        skel_nif = Path(cinfo["skeleton_nif"])
        skel_hkx_path = Path(cinfo["skeleton_hkx"])
        mesh_nifs = [Path(m["nif"]) for m in cinfo["meshes"] if m.get("nif")]

        arma, skel_hkx, hkx_lower_map = _build_fo4_unified_armature(cname, skel_hkx_path, skel_nif)

        # Import meshes bound to unified armature
        for mnif in mesh_nifs:
            bpy.ops.object.select_all(action="DESELECT")
            arma.select_set(True)
            bpy.context.view_layer.objects.active = arma
            bpy.ops.import_scene.pynifly(
                filepath=str(mnif),
                create_bones=False,
                rename_bones=False,
                rename_bones_niftools=False,
                rotate_bones_pretty=False,
                blender_xf=False,
                import_tris=False,
                import_animations=False,
                import_collisions=False,
                reference_skel=str(skel_nif),
            )

        # FO4 matches bone names without case: the Brahmin's skin names SPINE1/SPINE2 where the HKX skeleton has
        # Spine1/Spine2, and the NIF import adds them as separate, unanimated bones at the standing rest (the back stayed
        # up, a hump, whenever the body went down). Their weights go to the HKX bone and the duplicates are removed.
        hkx_names = set(skel_hkx.bones)
        canonical = {b.lower(): b for b in arma.data.bones.keys() if b in hkx_names}
        duplicates = [b for b in arma.data.bones.keys() if b not in hkx_names and canonical.get(b.lower(), b) != b]
        for obj in [o for o in bpy.data.objects if o.type == "MESH"]:
            for vg in list(obj.vertex_groups):
                target = canonical.get(vg.name.lower())
                if target is None or target == vg.name:
                    continue
                dst = obj.vertex_groups.get(target) or obj.vertex_groups.new(name=target)
                moved = 0
                for v in obj.data.vertices:
                    for g in v.groups:
                        if g.group == vg.index and g.weight > 0:
                            dst.add([v.index], g.weight, "ADD")
                            moved += 1
                print(f"[blender] {cname}: {obj.name} vertex group {vg.name} -> {target} ({moved} vertices)")
                obj.vertex_groups.remove(vg)
        if duplicates:
            bpy.ops.object.select_all(action="DESELECT")
            bpy.context.view_layer.objects.active = arma
            bpy.ops.object.mode_set(mode="EDIT")
            try:
                for name in duplicates:
                    eb = arma.data.edit_bones.get(name)
                    if eb is not None:
                        for child in list(eb.children):
                            child.parent = arma.data.edit_bones.get(canonical[name.lower()])
                        arma.data.edit_bones.remove(eb)
            finally:
                bpy.ops.object.mode_set(mode="OBJECT")
            print(f"[blender] {cname}: removed case-duplicate bones {duplicates}")

        # Remove duplicate armatures / non-visual meshes; ensure all visual meshes bind cleanly to primary arma
        bone_set = set(arma.data.bones.keys())
        bone_lower = {b.lower(): b for b in bone_set}
        visual_meshes = []
        for obj in list(bpy.data.objects):
            if obj is arma:
                continue
            if obj.type == "ARMATURE":
                bpy.data.objects.remove(obj, do_unlink=True)
                continue
            excl, _ = _is_auxiliary_object(obj, {"exclude_collision_meshes": True, "exclude_editor_markers": True, "exclude_connect_points": True, "exclude_cameras_and_lights": True})
            low_name = obj.name.lower()
            is_gore_cap = low_name.startswith(("bodycap", "headcap", "legcap", "armcap", "gore"))
            if excl or is_gore_cap or obj.type != "MESH":
                bpy.data.objects.remove(obj, do_unlink=True)
                continue
            # Bake any mesh local/world transform into vertices so mesh sits identically in armature space
            if obj.matrix_world != Matrix.Identity(4):
                obj.data.transform(obj.matrix_world)
                obj.data.update()
            obj.parent = arma
            obj.matrix_parent_inverse = Matrix.Identity(4)
            obj.matrix_local = Matrix.Identity(4)
            for vg in list(obj.vertex_groups):
                if vg.name in bone_set:
                    continue
                if vg.name.lower() in bone_lower:
                    vg.name = bone_lower[vg.name.lower()]
                else:
                    obj.vertex_groups.remove(vg)
            arm_mods = [m for m in obj.modifiers if m.type == "ARMATURE"]
            if arm_mods:
                arm_mods[0].object = arma
            else:
                m = obj.modifiers.new("Armature", "ARMATURE")
                m.object = arma
            visual_meshes.append(obj)

        # Rebuild materials to clean glTF 2.0 PBR
        _pbr_rebuild_for_nifs(mesh_nifs, category_hint="default")

        # Print mesh bounds vs skeleton bounds for verification
        verts = [v.co for m in visual_meshes for v in m.data.vertices]
        if verts:
            vmin = Vector((min(v.x for v in verts), min(v.y for v in verts), min(v.z for v in verts)))
            vmax = Vector((max(v.x for v in verts), max(v.y for v in verts), max(v.z for v in verts)))
            print(f"[blender] {cname} mesh bounds: min={[round(c,1) for c in vmin]} max={[round(c,1) for c in vmax]} size={[round(c,1) for c in (vmax-vmin)]}")
        bheads = [b.head_local for b in arma.data.bones]
        if bheads:
            bmin = Vector((min(v.x for v in bheads), min(v.y for v in bheads), min(v.z for v in bheads)))
            bmax = Vector((max(v.x for v in bheads), max(v.y for v in bheads), max(v.z for v in bheads)))
            print(f"[blender] {cname} bone bounds: min={[round(c,1) for c in bmin]} max={[round(c,1) for c in bmax]}")

        if not arma.animation_data:
            arma.animation_data_create()

        pose_bones = arma.pose.bones
        rest_locals: dict[str, tuple[Quaternion, Vector, Quaternion]] = {}
        for bname in skel_hkx.bones:
            if bname in arma.data.bones:
                rq, rt = _bone_rest_local(arma.data.bones[bname])
                rest_locals[bname] = (rq, rt, rq.inverted())

        clips_meta: dict[str, Any] = {}
        exported_clip_names: list[str] = []

        for ainfo in cinfo["animations"]:
            clip_name = ainfo["clip"]
            hkx_str = ainfo.get("path")
            if not hkx_str or not Path(hkx_str).exists():
                continue
            try:
                anim_data = anim_fo4.load_fo4_animation(hkx_str)
            except Exception as e:
                print(f"[WARN] {cname} skip {clip_name}: {e}")
                continue
            if anim_data.num_frames <= 0:
                continue

            indices = anim_data.track_to_bone_indices
            if indices:
                track_bone_names = [skel_hkx.bones[i] if 0 <= i < len(skel_hkx.bones) else "" for i in indices]
            else:
                track_bone_names = skel_hkx.bones[: anim_data.num_tracks]

            action = bpy.data.actions.new(clip_name)
            action.frame_start = 1
            action.frame_end = anim_data.num_frames
            action.use_frame_range = True
            action.use_fake_user = True
            arma.animation_data.action = action

            keyed_bones = 0
            for t_idx, track in enumerate(anim_data.tracks):
                bname = track_bone_names[t_idx] if t_idx < len(track_bone_names) else ""
                if not bname or bname not in pose_bones or bname not in rest_locals:
                    continue
                pb = pose_bones[bname]
                pb.rotation_mode = "QUATERNION"
                path_prefix = f'pose.bones["{bname}"].'
                rest_q, rest_t, rest_q_inv = rest_locals[bname]
                is_root = bname.lower() in ("root", "com")
                keyed_bones += 1

                if track.rotations:
                    rc = [action.fcurve_ensure_for_datablock(arma, path_prefix + "rotation_quaternion", index=j) for j in range(4)]
                    prev_q = None
                    for f, quat in enumerate(track.rotations):
                        q_anim = Quaternion((quat[3], quat[0], quat[1], quat[2]))
                        q_delta = rest_q_inv @ q_anim
                        if prev_q is not None and q_delta.dot(prev_q) < 0.0:
                            q_delta = -q_delta
                        prev_q = q_delta
                        for j in range(4):
                            kfp = rc[j].keyframe_points.insert(f + 1, q_delta[j])
                            kfp.interpolation = "LINEAR"

                if track.translations and not (is_root and bname.lower() == "root"):
                    lc = [action.fcurve_ensure_for_datablock(arma, path_prefix + "location", index=j) for j in range(3)]
                    for f, loc in enumerate(track.translations):
                        v_delta = rest_q_inv @ (Vector(loc) - rest_t)
                        for j in range(3):
                            kfp = lc[j].keyframe_points.insert(f + 1, v_delta[j])
                            kfp.interpolation = "LINEAR"

            if keyed_bones == 0:
                bpy.data.actions.remove(action)
                continue

            track_nla = arma.animation_data.nla_tracks.new()
            track_nla.name = clip_name
            strip = track_nla.strips.new(clip_name, 1, action)
            strip.name = clip_name
            if hasattr(arma.animation_data, "action_slot") and arma.animation_data.action_slot:
                try:
                    strip.action_slot = arma.animation_data.action_slot
                except Exception:
                    pass
            track_nla.mute = True

            events = []
            for ann in getattr(anim_data, "annotations", []) or []:
                ev_time = float(getattr(ann, "time", ann[0] if isinstance(ann, (tuple, list)) else 0.0))
                ev_text = str(getattr(ann, "text", ann[1] if isinstance(ann, (tuple, list)) else ""))
                if ev_text:
                    events.append({"name": ev_text, "time_sec": round(ev_time, 4)})
            clips_meta[clip_name] = {
                "source_hkx": Path(ainfo["source_hkx"]).name,
                "frames": int(anim_data.num_frames),
                "duration_sec": round(float(anim_data.duration), 4),
                "loop": bool(ainfo["loop"]),
                "events": events,
            }
            exported_clip_names.append(clip_name)

        arma.animation_data.action = None
        for pb in arma.pose.bones:
            pb.matrix_basis = Matrix.Identity(4)

        out_glb = CREATURES_OUT / f"{cname}.glb"
        out_json = CREATURES_OUT / f"{cname}_FO4_Anims.animlib.json"
        bpy.ops.object.select_all(action="DESELECT")
        arma.select_set(True)
        for m in visual_meshes:
            m.select_set(True)
        bpy.context.view_layer.objects.active = arma
        bpy.ops.export_scene.gltf(
            filepath=str(out_glb),
            export_format="GLB",
            use_selection=True,
            export_apply=False,
            export_yup=True,
            export_skins=True,
            export_def_bones=False,
            export_hierarchy_flatten_bones=False,
            export_leaf_bone=False,
            export_morph=False,
            export_animations=True,
            export_animation_mode="NLA_TRACKS",
            export_frame_range=False,
            export_frame_step=1,
            export_bake_animation=False,
            export_anim_slide_to_zero=True,
            export_optimize_animation_size=False,
            export_reset_pose_bones=True,
            export_image_format="WEBP",
            export_image_quality=90,
        )
        meta_doc = {
            "creature": cname,
            "bones_count": len(arma.data.bones),
            "meshes": [m.name for m in visual_meshes],
            "animations": exported_clip_names,
            "clips": clips_meta,
        }
        out_json.write_text(json.dumps(meta_doc, indent=2), encoding="utf-8")
        print(f"[blender] Exported {out_glb.name} ({out_glb.stat().st_size // 1024} KB), bones={len(arma.data.bones)}, meshes={len(visual_meshes)}, clips={exported_clip_names}")

    def _export_fnv_sporeplant(sinfo: dict[str, str]) -> None:
        print("\n[blender] === Exporting FNV Creature: SporePlant ===")
        _clear_scene()
        _enable_pynifly(str(PYNIFLY_DIR), str(FNV_EXTRACTED))
        bpy.context.scene.render.fps = 30
        bpy.context.scene.render.fps_base = 1.0

        skel_nif = Path(sinfo["meshes/creatures/nvsporeplant/skeleton.nif"])
        body_nif = Path(sinfo["meshes/creatures/nvsporeplant/nvsporeplant.nif"])
        diff_dds = Path(sinfo["textures/creatures/sporeplant/sporepant.dds"])
        norm_dds = Path(sinfo["textures/creatures/sporeplant/sporepant_n.dds"])

        # Import FNV skeleton then mesh
        bpy.ops.import_scene.pynifly(
            filepath=str(skel_nif),
            create_bones=True,
            rename_bones=False,
            rename_bones_niftools=False,
            rotate_bones_pretty=False,
            blender_xf=False,
            import_animations=False,
            import_collisions=False,
        )
        armatures = [o for o in bpy.data.objects if o.type == "ARMATURE"]
        if not armatures:
            raise RuntimeError("No armature imported for SporePlant")
        arma = armatures[0]
        arma.name = "SporePlantArmature"

        bpy.ops.object.select_all(action="DESELECT")
        arma.select_set(True)
        bpy.context.view_layer.objects.active = arma
        bpy.ops.import_scene.pynifly(
            filepath=str(body_nif),
            create_bones=False,
            rename_bones=False,
            rename_bones_niftools=False,
            rotate_bones_pretty=False,
            blender_xf=False,
            import_animations=False,
            import_collisions=False,
            reference_skel=str(skel_nif),
        )

        visual_meshes = []
        bone_set = set(arma.data.bones.keys())
        for obj in list(bpy.data.objects):
            if obj is arma:
                continue
            if obj.type == "ARMATURE":
                bpy.data.objects.remove(obj, do_unlink=True)
                continue
            excl, _ = _is_auxiliary_object(obj, {"exclude_collision_meshes": True, "exclude_editor_markers": True, "exclude_connect_points": True, "exclude_cameras_and_lights": True})
            low_name = obj.name.lower()
            is_gore_cap = low_name.startswith(("bodycap", "headcap", "legcap", "armcap", "gore"))
            if excl or is_gore_cap or obj.type != "MESH":
                bpy.data.objects.remove(obj, do_unlink=True)
                continue
            obj.parent = arma
            obj.matrix_parent_inverse = Matrix.Identity(4)
            for vg in list(obj.vertex_groups):
                if vg.name not in bone_set:
                    obj.vertex_groups.remove(vg)
            arm_mods = [m for m in obj.modifiers if m.type == "ARMATURE"]
            if arm_mods:
                arm_mods[0].object = arma
            else:
                m = obj.modifiers.new("Armature", "ARMATURE")
                m.object = arma
            visual_meshes.append(obj)

        # Build clean glTF PBR material from FNV sporepant.dds + sporepant_n.dds
        image_cache: dict[str, Any] = {}
        plan = {
            "mat_name": "FNV_SporePlant",
            "category": "default",
            "alpha_mode": "MASK",
            "alpha_cutoff": 0.45,
            "diffuse_texture_path": str(diff_dds),
            "normal_texture_path": str(norm_dds),
            "smooth_spec_texture_path": "",
            "smoothness_scale": 0.4,
            "roughness_min": 0.52,
            "roughness_max": 0.90,
            "metallic_mode": "fixed",
            "metallic_factor": 0.0,
            "specular_ior_level": 0.35,
            "normal_flip_green": True,
        }
        for obj in visual_meshes:
            if not obj.data.materials:
                mat = bpy.data.materials.new("FNV_SporePlant")
                obj.data.materials.append(mat)
            for mat in obj.data.materials:
                if mat:
                    _rebuild_material_as_gltf_pbr(
                        mat, plan, str(PBR_TEX_DIR),
                        {"image_format": "AUTO", "webp_quality": 90, "max_texture_size": 1024},
                        image_cache,
                    )

        # FNV sporeplant .kf files store NiBSplineCompTransformInterpolator blocks which PyNifly skips,
        # so author clean, articulated skeletal animations directly on the authentic 58-bone FNV SporePlant rig.
        if not arma.animation_data:
            arma.animation_data_create()
        for pb in arma.pose.bones:
            pb.rotation_mode = "QUATERNION"

        def _make_spore_clip(
            clip_name: str,
            num_frames: int,
            loop: bool,
            pose_fn,
            hit_ratio: float | None = None,
        ) -> None:
            action = bpy.data.actions.new(clip_name)
            action.frame_start = 1
            action.frame_end = num_frames
            action.use_frame_range = True
            action.use_fake_user = True
            arma.animation_data.action = action

            target_bones = [
                "Bip01 Spine01", "Bip01 Spine02", "Bip01 Spine03", "Bip01 Spine04",
                "Bip01 Neck01", "Bip01 Neck02", "Bip01 Neck03", "Bip01 Neck04",
                "Bip01 Pitch", "Bip01 Yaw", "Bip01 Sack",
                "Bip01 JawU01", "Bip01 JawUL01", "Bip01 JawUR01",
                "Bip01 JawD01", "Bip01 JawDL01", "Bip01 JawDR01",
                "Bip01 LeafR1 01", "Bip01 LeafR1 02", "Bip01 LeafL2 01", "Bip01 LeafL2 02",
            ]
            active_bones = [b for b in target_bones if b in arma.pose.bones]
            curves: dict[str, list[Any]] = {}
            for bname in active_bones:
                path = f'pose.bones["{bname}"].rotation_quaternion'
                curves[bname] = [action.fcurve_ensure_for_datablock(arma, path, index=j) for j in range(4)]

            for f in range(num_frames):
                t = f / max(1, num_frames - 1)
                eulers = pose_fn(t)
                for bname in active_bones:
                    rx, ry, rz = eulers.get(bname, (0.0, 0.0, 0.0))
                    q = Quaternion((1.0, 0.0, 0.0), rx) @ Quaternion((0.0, 1.0, 0.0), ry) @ Quaternion((0.0, 0.0, 1.0), rz)
                    for j in range(4):
                        kfp = curves[bname][j].keyframe_points.insert(f + 1, q[j])
                        kfp.interpolation = "LINEAR"

            track_nla = arma.animation_data.nla_tracks.new()
            track_nla.name = clip_name
            strip = track_nla.strips.new(clip_name, 1, action)
            strip.name = clip_name
            if hasattr(arma.animation_data, "action_slot") and arma.animation_data.action_slot:
                try:
                    strip.action_slot = arma.animation_data.action_slot
                except Exception:
                    pass
            track_nla.mute = True
            dur = round((num_frames - 1) / 30.0, 4)
            events = [{"name": "HitFrame", "time_sec": round(dur * hit_ratio, 4)}] if hit_ratio is not None else []
            clips_meta[clip_name] = {
                "source_kf": "authored_fnv_rig",
                "frames": num_frames,
                "duration_sec": dur,
                "loop": loop,
                "events": events,
            }
            exported_clips.append(clip_name)

        def _idle_pose(t: float) -> dict[str, tuple[float, float, float]]:
            s = math.sin(t * math.tau)
            c = math.cos(t * math.tau)
            jaw = 0.10 + 0.08 * s
            return {
                "Bip01 Spine01": (0.05 * s, 0.0, 0.04 * c),
                "Bip01 Spine02": (0.06 * s, 0.0, 0.05 * c),
                "Bip01 Spine03": (0.05 * c, 0.0, -0.04 * s),
                "Bip01 Neck01": (-0.06 * s, 0.0, 0.03 * c),
                "Bip01 Neck02": (0.04 * c, 0.0, -0.04 * s),
                "Bip01 Yaw": (0.0, 0.0, 0.10 * s),
                "Bip01 JawU01": (-jaw, 0.0, 0.0), "Bip01 JawUL01": (-jaw, 0.0, 0.0), "Bip01 JawUR01": (-jaw, 0.0, 0.0),
                "Bip01 JawD01": (jaw, 0.0, 0.0), "Bip01 JawDL01": (jaw, 0.0, 0.0), "Bip01 JawDR01": (jaw, 0.0, 0.0),
                "Bip01 LeafR1 01": (0.0, 0.06 * s, 0.0), "Bip01 LeafL2 01": (0.0, -0.06 * s, 0.0),
            }

        def _combat_idle_pose(t: float) -> dict[str, tuple[float, float, float]]:
            s = math.sin(t * math.tau)
            jaw = 0.24 + 0.12 * s
            return {
                "Bip01 Spine01": (-0.12 + 0.05 * s, 0.0, 0.0),
                "Bip01 Spine02": (-0.10 + 0.06 * s, 0.0, 0.06 * math.cos(t * math.tau)),
                "Bip01 Spine03": (0.12, 0.0, 0.0),
                "Bip01 Neck01": (0.14 - 0.05 * s, 0.0, 0.0),
                "Bip01 Pitch": (0.10 * s, 0.0, 0.0),
                "Bip01 JawU01": (-jaw, 0.0, 0.0), "Bip01 JawUL01": (-jaw, 0.0, 0.0), "Bip01 JawUR01": (-jaw, 0.0, 0.0),
                "Bip01 JawD01": (jaw, 0.0, 0.0), "Bip01 JawDL01": (jaw, 0.0, 0.0), "Bip01 JawDR01": (jaw, 0.0, 0.0),
                "Bip01 LeafR1 01": (0.0, 0.14 * s, 0.0), "Bip01 LeafL2 01": (0.0, -0.14 * s, 0.0),
            }

        def _attack_bite_pose(t: float) -> dict[str, tuple[float, float, float]]:
            # Windup 0..0.35 -> Lunge & snap 0.35..0.55 -> Recover 0.55..1.0
            if t < 0.35:
                k = t / 0.35
                bend = -0.35 * k
                jaw = 0.55 * k
            elif t < 0.55:
                k = (t - 0.35) / 0.20
                bend = -0.35 + 0.85 * k
                jaw = 0.55 * (1.0 - k) - 0.12 * k
            else:
                k = (t - 0.55) / 0.45
                bend = 0.50 * (1.0 - k)
                jaw = -0.12 * (1.0 - k)
            return {
                "Bip01 Spine01": (bend * 0.45, 0.0, 0.0),
                "Bip01 Spine02": (bend * 0.55, 0.0, 0.0),
                "Bip01 Spine03": (bend * 0.50, 0.0, 0.0),
                "Bip01 Neck01": (bend * 0.45, 0.0, 0.0),
                "Bip01 Neck02": (bend * 0.35, 0.0, 0.0),
                "Bip01 JawU01": (-jaw, 0.0, 0.0), "Bip01 JawUL01": (-jaw, 0.0, 0.0), "Bip01 JawUR01": (-jaw, 0.0, 0.0),
                "Bip01 JawD01": (jaw, 0.0, 0.0), "Bip01 JawDL01": (jaw, 0.0, 0.0), "Bip01 JawDR01": (jaw, 0.0, 0.0),
            }

        def _attack_spit_pose(t: float) -> dict[str, tuple[float, float, float]]:
            # Coil back -> explosive spit -> recover
            if t < 0.40:
                k = t / 0.40
                bend = -0.42 * k
                jaw = 0.15 * k
            elif t < 0.58:
                k = (t - 0.40) / 0.18
                bend = -0.42 + 0.72 * k
                jaw = 0.15 + 0.55 * k
            else:
                k = (t - 0.58) / 0.42
                bend = 0.30 * (1.0 - k)
                jaw = 0.70 * (1.0 - k)
            return {
                "Bip01 Spine01": (bend * 0.5, 0.0, 0.0),
                "Bip01 Spine02": (bend * 0.5, 0.0, 0.0),
                "Bip01 Neck01": (bend * 0.4, 0.0, 0.0),
                "Bip01 Pitch": (bend * 0.35, 0.0, 0.0),
                "Bip01 Sack": (0.25 * math.sin(t * math.pi), 0.0, 0.0),
                "Bip01 JawU01": (-jaw, 0.0, 0.0), "Bip01 JawUL01": (-jaw, 0.0, 0.0), "Bip01 JawUR01": (-jaw, 0.0, 0.0),
                "Bip01 JawD01": (jaw, 0.0, 0.0), "Bip01 JawDL01": (jaw, 0.0, 0.0), "Bip01 JawDR01": (jaw, 0.0, 0.0),
            }

        def _hit_react_pose(t: float) -> dict[str, tuple[float, float, float]]:
            w = math.sin(t * math.pi)
            return {
                "Bip01 Spine01": (-0.32 * w, 0.0, 0.18 * w),
                "Bip01 Spine02": (-0.28 * w, 0.0, -0.15 * w),
                "Bip01 Neck01": (-0.25 * w, 0.0, 0.22 * w),
                "Bip01 LeafR1 01": (0.0, -0.35 * w, 0.0), "Bip01 LeafL2 01": (0.0, 0.35 * w, 0.0),
            }

        def _death_wilt_pose(t: float) -> dict[str, tuple[float, float, float]]:
            # Smooth wilting collapse onto the dirt, remaining collapsed on the final frame.
            e = t * t * (3.0 - 2.0 * t)
            return {
                "Bip01 Spine01": (0.55 * e, 0.0, 0.18 * e),
                "Bip01 Spine02": (0.52 * e, 0.0, 0.14 * e),
                "Bip01 Spine03": (0.48 * e, 0.0, -0.12 * e),
                "Bip01 Spine04": (0.42 * e, 0.0, 0.0),
                "Bip01 Neck01": (0.35 * e, 0.0, 0.0),
                "Bip01 Neck02": (0.28 * e, 0.0, 0.0),
                "Bip01 JawU01": (0.18 * e, 0.0, 0.0), "Bip01 JawD01": (-0.18 * e, 0.0, 0.0),
                "Bip01 LeafR1 01": (0.0, 0.45 * e, 0.0), "Bip01 LeafL2 01": (0.0, -0.45 * e, 0.0),
            }

        clips_meta: dict[str, Any] = {}
        exported_clips: list[str] = []
        _make_spore_clip("Idle", 61, True, _idle_pose)
        _make_spore_clip("IdleCombat", 45, True, _combat_idle_pose)
        _make_spore_clip("Attack1", 31, False, _attack_bite_pose, hit_ratio=0.48)
        _make_spore_clip("Attack2", 33, False, _attack_spit_pose, hit_ratio=0.50)
        _make_spore_clip("Hit_React", 19, False, _hit_react_pose)
        _make_spore_clip("Death1", 36, False, _death_wilt_pose)

        arma.animation_data.action = None
        for pb in arma.pose.bones:
            pb.matrix_basis = Matrix.Identity(4)

        out_glb = CREATURES_OUT / "SporePlant.glb"
        out_json = CREATURES_OUT / "SporePlant_FO4_Anims.animlib.json"
        bpy.ops.object.select_all(action="DESELECT")
        arma.select_set(True)
        for m in visual_meshes:
            m.select_set(True)
        bpy.context.view_layer.objects.active = arma
        bpy.ops.export_scene.gltf(
            filepath=str(out_glb),
            export_format="GLB",
            use_selection=True,
            export_apply=False,
            export_yup=True,
            export_skins=True,
            export_def_bones=False,
            export_hierarchy_flatten_bones=False,
            export_leaf_bone=False,
            export_morph=False,
            export_animations=True,
            export_animation_mode="NLA_TRACKS",
            export_frame_range=False,
            export_frame_step=1,
            export_bake_animation=False,
            export_anim_slide_to_zero=True,
            export_optimize_animation_size=False,
            export_reset_pose_bones=True,
            export_image_format="WEBP",
            export_image_quality=90,
        )
        out_json.write_text(
            json.dumps(
                {
                    "creature": "SporePlant",
                    "bones_count": len(arma.data.bones),
                    "meshes": [m.name for m in visual_meshes],
                    "animations": exported_clips,
                    "clips": clips_meta,
                },
                indent=2,
            ),
            encoding="utf-8",
        )
        print(f"[blender] Exported SporePlant.glb ({out_glb.stat().st_size // 1024} KB), bones={len(arma.data.bones)}, meshes={len(visual_meshes)}, clips={exported_clips}")

    def _export_static_scenery(stem: str, sinfo: dict[str, Any]) -> None:
        nif_str = sinfo.get("nif")
        if not nif_str or not Path(nif_str).exists():
            print(f"[SKIP] Missing NIF for {stem}")
            return
        _clear_scene()
        _enable_pynifly(str(PYNIFLY_DIR), str(FO4_EXTRACTED))
        nif_path = Path(nif_str)
        bpy.ops.import_scene.pynifly(
            filepath=str(nif_path),
            rename_bones=False,
            rename_bones_niftools=False,
            rotate_bones_pretty=False,
            blender_xf=False,
            import_animations=False,
            import_collisions=False,
        )
        visual_meshes = []
        for obj in list(bpy.data.objects):
            excl, _ = _is_auxiliary_object(obj, {"exclude_collision_meshes": True, "exclude_editor_markers": True, "exclude_connect_points": True, "exclude_cameras_and_lights": True})
            low_name = obj.name.lower()
            is_gore_cap = low_name.startswith(("bodycap", "headcap", "legcap", "armcap", "gore"))
            is_shade_helper = low_name.endswith(":1") and "head03shade" in low_name
            if excl or is_gore_cap or is_shade_helper or obj.type != "MESH":
                bpy.data.objects.remove(obj, do_unlink=True)
                continue
            # Bake world transform into flat root object
            wm = obj.matrix_world.copy()
            obj.parent = None
            obj.matrix_world = wm
            visual_meshes.append(obj)
        if not visual_meshes:
            print(f"[WARN] No visual meshes in {stem}")
            return
        _pbr_rebuild_for_nifs([nif_path], category_hint=sinfo.get("category", "default"))
        out_glb = ARROYO_OUT / f"{stem}.glb"
        bpy.ops.object.select_all(action="DESELECT")
        for m in visual_meshes:
            m.select_set(True)
        bpy.context.view_layer.objects.active = visual_meshes[0]
        bpy.ops.export_scene.gltf(
            filepath=str(out_glb),
            export_format="GLB",
            use_selection=True,
            export_apply=True,
            export_yup=True,
            export_animations=False,
            export_image_format="WEBP",
            export_image_quality=88,
        )
        print(f"[blender] Scenery {out_glb.name}: {out_glb.stat().st_size // 1024} KB ({len(visual_meshes)} meshes)")

    def _export_terrain_textures() -> None:
        import numpy as np  # type: ignore

        ARROYO_TERRAIN_OUT.mkdir(parents=True, exist_ok=True)
        terrain_map = manifest.get("terrain_textures") or {}
        norm_cache: dict[str, Any] = {}
        orm_cache: dict[str, Any] = {}

        def _save_png(img: Any, out_path: Path, color_space: str, max_size: int = 512) -> None:
            _ = len(img.pixels)
            w, h = img.size[:]
            if w <= 0 or h <= 0:
                raise RuntimeError(f"Empty DDS image: {img.filepath}")
            raw = np.empty(w * h * 4, dtype=np.float32)
            img.pixels.foreach_get(raw)
            tmp = bpy.data.images.new(name=f"_exp_{out_path.stem}", width=w, height=h, alpha=False)
            tmp.colorspace_settings.name = color_space
            tmp.pixels.foreach_set(raw)
            if w > max_size or h > max_size:
                scale = min(max_size / float(w), max_size / float(h))
                tmp.scale(max(1, int(round(w * scale))), max(1, int(round(h * scale))))
            tmp.filepath_raw = str(out_path)
            tmp.file_format = "PNG"
            tmp.save()
            bpy.data.images.remove(tmp, do_unlink=True)

        for stem, info in terrain_map.items():
            d_path = info.get("diffuse")
            n_path = info.get("normal")
            s_path = info.get("specular")
            if not d_path or not Path(d_path).exists():
                print(f"[SKIP] Missing diffuse for {stem}")
                continue
            _clear_scene()
            d_img = _load_or_find_image(d_path)
            _save_png(d_img, ARROYO_TERRAIN_OUT / f"{stem}_albedo.png", "sRGB")

            if n_path and Path(n_path).exists():
                n_raw = _load_or_find_image(n_path)
                n_gl, _ = _generate_opengl_normal_image(
                    n_raw,
                    str(PBR_TEX_DIR),
                    stem,
                    norm_cache,
                    flip_green=True,
                    max_texture_size=1024,
                )
                _save_png(n_gl, ARROYO_TERRAIN_OUT / f"{stem}_normal.png", "Non-Color")

            if s_path and Path(s_path).exists():
                s_raw = _load_or_find_image(s_path)
                _ = len(s_raw.pixels)
                sw, sh = s_raw.size[:]
                if sw > 0 and sh > 0:
                    s_arr = np.empty(sw * sh * 4, dtype=np.float32)
                    s_raw.pixels.foreach_get(s_arr)
                    s_px = s_arr.reshape((sh, sw, 4))
                    # FO4/FNV34 _s.dds stores specular/gloss in R/G; invert gently for natural matte desert terrain (0.74..0.96).
                    gloss = np.clip(0.5 * (s_px[:, :, 0] + s_px[:, :, 1]), 0.0, 1.0)
                    rough = np.clip(0.96 - gloss * 0.24, 0.72, 0.96)
                    ao = np.clip(0.86 + 0.14 * s_px[:, :, 0], 0.78, 1.0)
                    orm = np.ones((sh, sw, 4), dtype=np.float32)
                    orm[:, :, 0] = ao
                    orm[:, :, 1] = rough
                    orm[:, :, 2] = 0.0
                    orm_img = bpy.data.images.new(name=f"_orm_{stem}", width=sw, height=sh, alpha=False)
                    orm_img.colorspace_settings.name = "Non-Color"
                    orm_img.pixels.foreach_set(orm.ravel())
                    _save_png(orm_img, ARROYO_TERRAIN_OUT / f"{stem}_orm.png", "Non-Color")
                    bpy.data.images.remove(orm_img, do_unlink=True)

            print(f"[blender] Terrain PBR set exported: {stem} ({d_img.size[0]}x{d_img.size[1]})")

    if only in ("all", "creatures"):
        for cname, cinfo in manifest["creatures"].items():
            if CREATURE_FILTER is None or cname == CREATURE_FILTER:
                _export_fo4_creature(cname, cinfo)
    if only in ("all", "creatures", "sporeplant") and CREATURE_FILTER is None:
        if manifest.get("fnv_sporeplant"):
            _export_fnv_sporeplant(manifest["fnv_sporeplant"])

    if only in ("all", "scenery"):
        for stem, sinfo in manifest["scenery"].items():
            try:
                _export_static_scenery(stem, sinfo)
            except Exception as e:
                print(f"[ERR] Scenery {stem}: {e}")

    if only in ("all", "monument"):
        for stem, sinfo in (manifest.get("monuments") or {}).items():
            try:
                _export_static_scenery(stem, sinfo)
            except Exception as e:
                print(f"[ERR] Monument {stem}: {e}")

    if only in ("all", "terrain"):
        _export_terrain_textures()


def main() -> None:
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    ap = argparse.ArgumentParser()
    ap.add_argument("--extract", action="store_true")
    ap.add_argument("--blender", action="store_true")
    ap.add_argument("--only", choices=["all", "creatures", "scenery", "sporeplant", "monument", "terrain"], default="all")
    # One FO4 creature only (e.g. Brahmin), written to --out instead of Assets/Creatures (a trial export to compare first).
    ap.add_argument("--creature")
    ap.add_argument("--out")
    args = ap.parse_args(argv)
    global CREATURES_OUT, CREATURE_FILTER
    if args.out:
        CREATURES_OUT = Path(args.out)
    CREATURE_FILTER = args.creature
    if args.extract:
        _extract_all()
    if args.blender:
        _run_blender(args.only)


if __name__ == "__main__":
    main()
