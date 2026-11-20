"""Arroyo Visual Overhaul Asset Pipeline (STRICTLY Fallout 4 / Fallout34 / FalloutNV34 / DLCNukaWorld BA2s -> Godot 4 GLB).

NEVER reads from Fallout New Vegas\\Data. All assets originate exclusively from:
  D:\\SteamLibrary\\steamapps\\common\\Fallout 4\\Data\\*.ba2

Outputs ONLY into new directories (never modifying pre-existing Assets/ files):
  - Assets/Arroyo/Overhaul/*.glb
  - Assets/Arroyo/Overhaul/Terrain/ArroyoPbr_*_{albedo,normal,orm}.png

Usage:
  1) python tools/Export-ArroyoOverhaulAssets.py --extract
  2) "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b --factory-startup --python tools/Export-ArroyoOverhaulAssets.py -- --blender
"""
from __future__ import annotations

import argparse
import json
import math
import os
import re
import sys
from pathlib import Path
from typing import Any

PROJECT_ROOT = Path(__file__).resolve().parent.parent
WORK_ROOT = PROJECT_ROOT / "work" / "arroyo_overhaul_pipeline"
FO4_EXTRACTED = WORK_ROOT / "fo4_extracted"
PBR_TEX_DIR = WORK_ROOT / "pbr_textures"
PIPELINE_SRC = Path(r"C:\Users\VITOR\.gemini\antigravity\worktrees\FalloutAssetPipeline\prl04_village_ui_audio")
FO4_DATA = Path(r"D:\SteamLibrary\steamapps\common\Fallout 4\Data")
PYNIFLY_DIR = Path(r"C:\Users\VITOR\AppData\Roaming\Blender Foundation\Blender\5.2\scripts\addons\io_scene_nifly")

OUT_DIR = PROJECT_ROOT / "Assets" / "Arroyo" / "Overhaul"
TERRAIN_OUT_DIR = OUT_DIR / "Terrain"

# Strictly Fallout 4 / DLC / Fallout34 / FalloutNV34 BA2 archives inside Fallout 4\Data
BA2_ORDER = [
    "Fallout4 - Meshes.ba2",
    "Fallout4 - MeshesExtra.ba2",
    "Fallout4 - Materials.ba2",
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
    "DLCCoast - Main.ba2",
    "DLCCoast - Textures.ba2",
    "DLCNukaWorld - Main.ba2",
    "DLCNukaWorld - Textures.ba2",
    "Fallout34 - Main.ba2",
    "Fallout34 - Textures.ba2",
    "F34_Settlements - Main.ba2",
    "F34_Settlements - Textures.ba2",
    "FalloutNV34 - Main.ba2",
    "FalloutNV34_2 - Main.ba2",
    "FalloutNV34 - Textures.ba2",
    "FalloutNV34_2 - Textures.ba2",
    "FalloutNV34_3 - Textures.ba2",
    "FalloutNV34_4 - Textures.ba2",
    "FalloutNV34_5 - Textures.ba2",
]

# 5 Crisp 1024x1024 PBR Ground Layers (NukaWorld + Zion Canyon — strictly from Fallout 4\Data)
TERRAIN_TEXTURES: list[tuple[str, str, str, str]] = [
    (
        "ArroyoPbr_Desert",
        "textures/dlc04/landscape/ground/dlc04valleydirt01_d.dds",
        "textures/dlc04/landscape/ground/dlc04valleydirt01_n.dds",
        "textures/dlc04/landscape/ground/dlc04valleydirt01_s.dds",
    ),
    (
        "ArroyoPbr_Path",
        "textures/dlc04/landscape/ground/dlc04hillpath01_d.dds",
        "textures/dlc04/landscape/ground/dlc04hillpath01_n.dds",
        "textures/dlc04/landscape/ground/dlc04hillpath01_s.dds",
    ),
    (
        "ArroyoPbr_Garden",
        "textures/dlc04/landscape/ground/dlc04wetmud01_d.dds",
        "textures/dlc04/landscape/ground/dlc04wetmud01_n.dds",
        "textures/dlc04/landscape/ground/dlc04wetmud01_s.dds",
    ),
    (
        "ArroyoPbr_Rocky",
        "textures/fnv/nvdlc02/landscape/terrain/nvdlc02_rockyground.dds",
        "textures/fnv/nvdlc02/landscape/terrain/nvdlc02_rockyground_n.dds",
        "textures/fnv/nvdlc02/landscape/terrain/nvdlc02_rockyground_s.dds",
    ),
    (
        "ArroyoPbr_Chasm",
        "textures/fnv/nvdlc02/landscape/cliffs/nvdlc02canyoncliffrock.dds",
        "textures/fnv/nvdlc02/landscape/cliffs/nvdlc02canyoncliffrock_n.dds",
        "textures/fnv/nvdlc02/landscape/cliffs/nvdlc02canyoncliffrock_s.dds",
    ),
]

# (output_stem, nif_path, mode_tag)
# mode_tag controls optional post-processing:
#   "tribal_yurt" -> weather bright white canvas into sun-baked stitched rawhide/earth hide matching FO2 yar1*.frm
#   "stone_well"  -> lift dark stone brightness slightly so masonry reads crisply in desert sunlight
#   "foliage"     -> double-sided alpha-clip leaves with subtle roughness
#   "default"     -> clean PBR conversion as-is
OVERHAUL_SPECS: list[tuple[str, str, str]] = [
    # --- Tribal Lodges & Hide Shelters ---
    ("ArroyoLodgeSmall", "meshes/fnv/architecture/generic/nvgreatkhantent01.nif", "tribal_yurt"),
    ("ArroyoLodgeMed", "meshes/fnv/architecture/generic/nvgreatkhantent02.nif", "tribal_yurt"),
    ("ArroyoLodgeLarge", "meshes/fnv/architecture/generic/nvgreatkhantent03.nif", "tribal_yurt"),
    ("ArroyoHideShelterA", "meshes/fnv/nvdlc02/architecture/sorrows/nvdlc01sshelter01.nif", "default"),
    ("ArroyoHideShelterB", "meshes/fnv/nvdlc02/architecture/sorrows/nvdlc01sshelterhides02.nif", "default"),
    ("ArroyoLeanToHide", "meshes/fnv/nvdlc02/clutter/deadhorses/nvdlc02_deadhorsesleantohide_b.nif", "default"),
    # --- Village Well (dlc04well01 keeps Z=0 at rim base, removing underground cistern!) ---
    ("ArroyoVillageWell", "meshes/fnv/dlc04/architecture/dlc04well01.nif", "stone_well"),
    # --- Rustic Ranch Corral Fence & Trough (replacing white picket fence!) ---
    ("ArroyoCorralRail01", "meshes/fnv/clutter/bwfence/bwfence01.nif", "default"),
    ("ArroyoCorralRail02", "meshes/fnv/clutter/bwfence/bwfence02.nif", "default"),
    ("ArroyoCorralRail03", "meshes/fnv/clutter/bwfence/bwfence03.nif", "default"),
    ("ArroyoCorralPost", "meshes/fnv/clutter/bwfence/bwpost01.nif", "default"),
    ("ArroyoWaterTrough", "meshes/dlc04/architecture/nukaworld/wildwest/dlc04ww_trough01.nif", "default"),
    # --- Arroyo Containers (100% eliminating white/teal prototype boxes!) ---
    ("ArroyoWoodShelf", "meshes/fnv/clutter/office/officeshelfwoodsolid128a.nif", "default"),
    ("ArroyoClayPot01", "meshes/fnv/nvdlc02/clutter/junk/nvdlc02claypot01.nif", "default"),
    ("ArroyoClayPot02", "meshes/fnv/nvdlc02/clutter/junk/nvdlc02claypot02.nif", "default"),
    ("ArroyoClayPot03", "meshes/fnv/nvdlc02/clutter/junk/nvdlc02claypot02b.nif", "default"),
    ("ArroyoBasket01", "meshes/dlc04/setdressing/nukamarket/basketmarket01.nif", "default"),
    ("ArroyoBasket02", "meshes/dlc04/setdressing/nukamarket/basketmarket02.nif", "default"),
    ("ArroyoWoodCrate", "meshes/fnv/nvdlc02/clutter/nvdlc02_crateempty/nvdlc02_crateempty.nif", "default"),
    ("ArroyoWoodBarrel", "meshes/setdressing/concmuseum/woodbarrel01.nif", "default"),
    # --- Tribal Village Clutter & Campfire Props ---
    ("ArroyoCampfire01", "meshes/fnv/nvdlc02/clutter/nvdlc02campfire01.nif", "default"),
    ("ArroyoCampfire02", "meshes/fnv/nvdlc02/clutter/nvdlc02campfire02.nif", "default"),
    ("ArroyoSpittedGecko", "meshes/fnv/nvdlc02/clutter/nvdlc02_spittedgecko/nvdlc02_spittedgecko.nif", "default"),
    ("ArroyoFirewood", "meshes/f34settlements/lift/fnv/dlc04/clutter/dlc04firewood01.nif", "default"),
    ("ArroyoHideRackBighorn", "meshes/fnv/nvdlc02/clutter/nvdlc02_stretchedhide/nvdlc02_stretchedhidebighorn01.nif", "tanned_hide"),
    ("ArroyoHideRackGecko", "meshes/fnv/nvdlc02/clutter/nvdlc02_stretchedhide/nvdlc02_stretchedhidegecko01.nif", "tanned_hide"),
    ("ArroyoHideBed", "meshes/fnv/nvdlc02/clutter/nvdlc02_bighornerhidebed.nif", "default"),
    ("ArroyoWeaponRack", "meshes/fnv/nvdlc02/clutter/nvdlc02_weaponrack/nvdlc02_weaponrack01.nif", "default"),
    ("ArroyoTotem", "meshes/fnv/nvdlc02/clutter/nvdlc02_totemwhitelegs/nvdlc02_totemwhitelegs.nif", "default"),
    ("ArroyoBrahminSkull", "meshes/fnv/nvdlc02/clutter/skeleton/nvdlc02paintedbrahminskull.nif", "default"),
    ("ArroyoRug01", "meshes/fnv/clutter/nvkhanrugs/nvkhanrug01.nif", "default"),
    ("ArroyoRug02", "meshes/fnv/clutter/nvkhanrugs/nvkhanrug02.nif", "default"),
    # --- Great Bridge & Zion Canyon Gorge ---
    ("ArroyoRopeBridgeSpan", "meshes/fnv/nvdlc02/architecture/nvdlc02ropebridge01.nif", "default"),
    ("ArroyoRopeBridgeSpanB", "meshes/fnv/nvdlc02/architecture/nvdlc02ropebridge02.nif", "default"),
    ("ArroyoWoodBridgeDeck", "meshes/fnv/nvdlc02/architecture/woodbridge/nvdlc02wbridge01.nif", "default"),
    ("ArroyoBridgeEnd", "meshes/fnv/nvdlc02/architecture/woodbridge/nvdlc02wbridgeend01.nif", "default"),
    ("ArroyoBridgePylon", "meshes/fnv/nvdlc02/architecture/woodbridge/nvdlc02wbridgesup01.nif", "default"),
    # --- Vault Dweller Monument & Weathered Desert Canyon Sandstone ---
    ("ArroyoMonumentHeadV2", "meshes/fnv/architecture/statues/head03shade.nif", "default"),
    ("ArroyoMonumentStele", "meshes/fnv/nvdlc02/landscape/rocks/canyonrockspire/nvdlc02_canyonrockspire_01.nif", "desert_stone"),
    ("ArroyoRubblePile01", "meshes/fnv/nvdlc02/landscape/rocks/nvdlc02_rockcanyonrubblepile01.nif", "desert_stone"),
    ("ArroyoRubblePile02", "meshes/fnv/nvdlc02/landscape/rocks/nvdlc02_rockcanyonrubblepile02.nif", "desert_stone"),
    ("ArroyoCanyonWall01", "meshes/fnv/nvdlc02/landscape/cliffs/nvdlc02_cliffcanyonl01.nif", "desert_stone"),
    ("ArroyoCanyonWall02", "meshes/fnv/nvdlc02/landscape/cliffs/nvdlc02_cliffcanyonl02.nif", "desert_stone"),
    ("ArroyoZionCliff01", "meshes/fnv/nvdlc02/landscape/cliffs/nvdlc02zcliff01.nif", "desert_stone"),
    ("ArroyoZionCliff02", "meshes/fnv/nvdlc02/landscape/cliffs/nvdlc02zcliff02.nif", "desert_stone"),
    ("ArroyoZionCliffMural", "meshes/fnv/nvdlc02/landscape/cliffs/nvdlc02zcliff06bsmural.nif", "desert_stone"),
    ("ArroyoBoulder01", "meshes/fnv/nvdlc02/landscape/rocks/nvdlc02_rockcanyon01.nif", "desert_stone"),
    ("ArroyoBoulder02", "meshes/fnv/nvdlc02/landscape/rocks/nvdlc02_rockcanyon03.nif", "desert_stone"),
    ("ArroyoBoulder03", "meshes/fnv/nvdlc02/landscape/rocks/nvdlc02_rockcanyon05.nif", "desert_stone"),
    ("ArroyoBoulder04", "meshes/fnv/nvdlc02/landscape/rocks/nvdlc02_rockcanyon12.nif", "desert_stone"),
    # --- Authentic Crops & Varied Desert Flora / Trees ---
    ("ArroyoMaizeHealthy", "meshes/f34settlements/edit/fnv/landscape/plants/maize_healthyp_group1.nif", "foliage"),
    ("ArroyoMaizeWithered", "meshes/f34settlements/edit/fnv/landscape/plants/maize_withered_group1.nif", "foliage"),
    ("ArroyoGourd", "meshes/f34settlements/fx/fnv_nvbuffalogourd_fruited.nif", "foliage"),
    ("ArroyoDatura", "meshes/fnv/nvdlc02/landscape/plants/nvdlc02_sacreddatura.nif", "foliage_herb"),
    ("ArroyoDaturaBig", "meshes/fnv/nvdlc02/landscape/plants/nvdlc02_sacreddatura_big.nif", "foliage_herb"),
    ("ArroyoCreosoteSm", "meshes/fnv/nvdlc02/clutter/nvdlc02_creosotebush/nvdlc02creosotebushsmzv.nif", "foliage"),
    ("ArroyoCreosoteLg", "meshes/fnv/nvdlc02/clutter/nvdlc02_creosotebush/nvdlc02creosotebushlgzv.nif", "foliage"),
    ("ArroyoSagebrush", "meshes/fnv/landscape/plants/nvsagebrush.nif", "foliage"),
    ("ArroyoTumbleweed", "meshes/fnv/clutter/tumbleweednv.nif", "foliage"),
    ("ArroyoGrassCluster01", "meshes/dlc04/landscape/grass/dlc04_largegrasscluster01.nif", "foliage"),
    ("ArroyoGrassCluster02", "meshes/dlc04/landscape/grass/dlc04_largegrasscluster02.nif", "foliage"),
    ("ArroyoTreeCanyonA", "meshes/fnv/nvdlc02/landscape/trees/nvdlc02treezva1.nif", "foliage_drought"),
    ("ArroyoTreeCanyonB", "meshes/fnv/nvdlc02/landscape/trees/nvdlc02treezvb1.nif", "foliage_drought"),
    ("ArroyoTreeCedarA", "meshes/fnv/nvdlc02/landscape/trees/nvdlc02_redcedzv01.nif", "foliage"),
    ("ArroyoTreeDeadA", "meshes/fnv/landscape/trees/vurt_branchydeadpine.nif", "foliage"),
    ("ArroyoTreeYuccaA", "meshes/fnv/landscape/trees/vurt_branchyyucca01.nif", "foliage"),
    # --- Phase 2 Refinements: Open-Awning Rectangular-Fitted Tribal Lodges (NO wooden doors or hinged door leaves!), Cave Entrance, Wooden Handcart & Shovel ---
    ("ArroyoLodgeOpenEnd", "meshes/fnv/architecture/generic/nvgreatkhantent03.nif", "tribal_yurt_end_b"),
    ("ArroyoLodgeOpenEndB", "meshes/fnv/architecture/generic/nvgreatkhantent03.nif", "tribal_yurt_end_b"),
    ("ArroyoLodgeOpenSide", "meshes/fnv/architecture/generic/nvgreatkhantent03.nif", "tribal_yurt_side"),
    ("ArroyoCaveEntrance", "meshes/fnv/nvdlc02/landscape/cliffs/nvdlc02canyoncavesentrance03.nif", "cave_entrance"),
    ("ArroyoWoodCart", "meshes/fnv/vehicles/nv_woodcart.nif", "default"),
    ("ArroyoShovel", "meshes/setdressing/shovel01.nif", "ground_flat"),
]


def _clean_bethesda_rel(raw: str | None) -> str:
    if not raw:
        return ""
    s = raw.replace("\\", "/").strip()
    # Strip hardcoded Bethesda build-machine prefixes like C:/Projects/Fallout4/Build/PC/Data/...
    m = re.search(r"(?i)(?:^|/)data/(materials/|textures/|meshes/)(.+)$", s)
    if m:
        return (m.group(1) + m.group(2)).lower()
    return s.lstrip("/").lower()


def _extract_all() -> None:
    sys.path.insert(0, str(PIPELINE_SRC))
    from src.archive.ba2_extractor import read_ba2_index, extract_ba2_entry_bytes, Ba2FileEntry
    from src.discovery.nif_scanner import scan_nif
    from src.discovery.bgsm_parser import parse_material_file
    from src.discovery.path_normalizer import normalize_bethesda_path

    FO4_EXTRACTED.mkdir(parents=True, exist_ok=True)

    index: dict[str, Ba2FileEntry] = {}
    for name in BA2_ORDER:
        p = FO4_DATA / name
        if not p.exists():
            continue
        try:
            idx = read_ba2_index(p)
            index.update(idx)
        except Exception as e:
            print(f"[WARN] Failed indexing {name}: {e}")
    print(f"[extract] Indexed {len(index)} BA2 entries strictly from {FO4_DATA}.")

    def extract_ba2(rel_path: str) -> Path | None:
        cleaned = _clean_bethesda_rel(rel_path)
        norm = normalize_bethesda_path(cleaned, asset_kind="auto") or cleaned
        entry = index.get(norm) or index.get(cleaned)
        if entry is None:
            for prefix in ("", "textures/", "materials/", "meshes/"):
                entry = index.get(prefix + norm) or index.get(prefix + cleaned)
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
            # Check raw shader_name too (handles C:\Projects\Fallout4\Build\PC\Data\... BGSM refs!)
            mat_candidates = [
                getattr(shape, "shader_name_raw", None),
                shape.shader_name_normalized,
                getattr(shape, "embedded_root_material_raw", None),
                shape.embedded_root_material_normalized,
            ]
            for m_raw in mat_candidates:
                m_clean = _clean_bethesda_rel(m_raw)
                if not m_clean or not m_clean.endswith((".bgsm", ".bgem")) or m_clean in seen_mat:
                    continue
                seen_mat.add(m_clean)
                m_disk = extract_ba2(m_clean)
                if m_disk is not None:
                    mats_out.append(str(m_disk))
                    try:
                        parsed = parse_material_file(m_disk)
                        for t_norm in parsed.textures_normalized.values():
                            t_clean = _clean_bethesda_rel(t_norm)
                            if t_clean and t_clean not in seen_tex:
                                seen_tex.add(t_clean)
                                t_disk = extract_ba2(t_clean)
                                if t_disk:
                                    tex_out.append(str(t_disk))
                    except Exception as e:
                        print(f"[WARN] BGSM parse failed {m_disk.name}: {e}")
            for t_norm in shape.embedded_textures_normalized.values():
                t_clean = _clean_bethesda_rel(t_norm)
                if t_clean and t_clean not in seen_tex:
                    seen_tex.add(t_clean)
                    t_disk = extract_ba2(t_clean)
                    if t_disk:
                        tex_out.append(str(t_disk))
        return {"nif": str(nif_disk), "materials": mats_out, "textures": tex_out}

    manifest: dict[str, Any] = {"scenery": {}, "terrain_textures": {}}

    for stem, nif_rel, mode in OVERHAUL_SPECS:
        info = extract_nif_with_deps(nif_rel)
        info["mode"] = mode
        info["source_nif"] = nif_rel
        manifest["scenery"][stem] = info
        print(f"[extract] {stem:22s} nif={bool(info['nif'])} mats={len(info['materials']):2d} tex={len(info['textures']):2d}")

    for stem, d_rel, n_rel, s_rel in TERRAIN_TEXTURES:
        d_disk = extract_ba2(d_rel)
        n_disk = extract_ba2(n_rel)
        s_disk = extract_ba2(s_rel)
        manifest["terrain_textures"][stem] = {
            "diffuse": str(d_disk) if d_disk else None,
            "normal": str(n_disk) if n_disk else None,
            "specular": str(s_disk) if s_disk else None,
        }
        print(f"[extract] Terrain {stem:18s} d={bool(d_disk)} n={bool(n_disk)} s={bool(s_disk)}")

    WORK_ROOT.mkdir(parents=True, exist_ok=True)
    (WORK_ROOT / "extract_manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    print("[extract] Done ->", WORK_ROOT / "extract_manifest.json")


def _run_blender(only_filter: str | None = None) -> None:
    import bpy  # type: ignore
    from mathutils import Matrix, Vector  # type: ignore
    import numpy as np  # type: ignore

    for p in (str(PIPELINE_SRC), str(PYNIFLY_DIR.parent)):
        if p not in sys.path:
            sys.path.insert(0, p)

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
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    TERRAIN_OUT_DIR.mkdir(parents=True, exist_ok=True)

    def _weather_image_pixels(img, mode: str) -> None:
        """Apply authentic Arroyo art-direction color weathering on diffuse textures directly in Blender."""
        if img is None or img.size[0] <= 0 or img.size[1] <= 0:
            return
        w, h = img.size[0], img.size[1]
        arr = np.empty(w * h * 4, dtype=np.float32)
        img.pixels.foreach_get(arr)
        rgba = arr.reshape((h, w, 4))
        rgb = rgba[:, :, :3]

        if mode in ("tribal_yurt", "tribal_yurt_end", "tribal_yurt_end_b", "tribal_yurt_side"):
            # Transform sterile white Great Khan tent canvas into authentic Fallout 2 Arroyo
            # stitched sun-baked animal-hide / ochre-umber leather (matching yar1*.frm & ybk1*.frm)
            # while desaturating bright faction red/blue paint stripes into earthy tribal ochre/rust!
            luma = rgb[:, :, 0] * 0.299 + rgb[:, :, 1] * 0.587 + rgb[:, :, 2] * 0.114
            # Detect bright canvas areas (high luminance, low saturation) vs painted cloth
            cmax = np.max(rgb, axis=2)
            cmin = np.min(rgb, axis=2)
            sat = np.where(cmax > 1e-4, (cmax - cmin) / np.maximum(cmax, 1e-4), 0.0)

            # Desaturate bright neon/blue/red flags & banners heavily into dusty tribal pigments
            desat_rgb = np.stack([luma, luma, luma], axis=2)
            muted = rgb * 0.35 + desat_rgb * 0.65

            # Warm rawhide / tanned buffalo-leather tint: warm sandy ochre highlights, deep umber crevices
            hide_tint = np.array([0.74, 0.56, 0.39], dtype=np.float32)
            weathered = np.power(np.clip(muted, 0.0, 1.0), 1.18) * hide_tint

            # Add subtle vertical earthy dust weathering gradient near base/hem for grounding
            y_grad = np.linspace(0.76, 1.04, h, dtype=np.float32).reshape((h, 1, 1))
            # Keep very bright canvas well-tamed (no glowing white tent roofs under sunlight!)
            canvas_mask = np.clip((luma - 0.45) * 2.2, 0.0, 1.0)[:, :, None]
            final_rgb = weathered * (1.0 - 0.16 * canvas_mask) * y_grad
            rgba[:, :, :3] = np.clip(final_rgb, 0.0, 1.0)
        elif mode == "stone_well":
            # Lift dark stone slightly and warm into sunlit Arroyo pale-sandstone masonry (matching well1.frm)
            rgb_lifted = np.power(np.clip(rgb, 0.0, 1.0), 0.78) * np.array([1.25, 1.17, 1.02], dtype=np.float32)
            rgba[:, :, :3] = np.clip(rgb_lifted, 0.0, 1.0)
        elif mode in ("desert_stone", "cave_entrance"):
            # Desaturate garish Utah coral-pink Zion sandstone into weathered Mojave/Oregon ochre-umber canyon stone
            luma = rgb[:, :, 0] * 0.299 + rgb[:, :, 1] * 0.587 + rgb[:, :, 2] * 0.114
            desat = np.stack([luma, luma, luma], axis=2)
            muted = rgb * 0.36 + desat * 0.64
            stone_tint = np.array([0.84, 0.75, 0.64], dtype=np.float32)
            rgba[:, :, :3] = np.clip(np.power(np.clip(muted, 0.0, 1.0), 1.08) * stone_tint, 0.0, 1.0)
        elif mode == "tanned_hide":
            # Shift bright white/blue stretched hides into authentic sun-tanned desert rawhide leather
            luma = rgb[:, :, 0] * 0.299 + rgb[:, :, 1] * 0.587 + rgb[:, :, 2] * 0.114
            desat = np.stack([luma, luma, luma], axis=2)
            muted = rgb * 0.30 + desat * 0.70
            rgba[:, :, :3] = np.clip(muted * np.array([0.78, 0.62, 0.44], dtype=np.float32), 0.0, 1.0)
        elif mode == "foliage_drought":
            # Shift neon autumn orange-red leaves into authentic Fallout 2 drought-stressed olive-sage & dry ochre-gold!
            luma = rgb[:, :, 0] * 0.299 + rgb[:, :, 1] * 0.587 + rgb[:, :, 2] * 0.114
            desat = np.stack([luma, luma, luma], axis=2)
            # Detect warm orange/yellow foliage pixels vs brown bark (high red-minus-blue)
            orange_mask = np.clip((rgb[:, :, 0] - rgb[:, :, 2] - 0.12) * 3.0, 0.0, 1.0)[:, :, None]
            olive_gold = np.stack([luma * 0.72, luma * 0.76, luma * 0.36], axis=2)
            blended = rgb * (1.0 - 0.75 * orange_mask) + olive_gold * (0.75 * orange_mask)
            rgba[:, :, :3] = np.clip(blended * 0.92, 0.0, 1.0)
        elif mode == "foliage_herb":
            # Tone down bright white Datura flower petals into dusty wild sage-green/cream wasteland herbs
            luma = rgb[:, :, 0] * 0.299 + rgb[:, :, 1] * 0.587 + rgb[:, :, 2] * 0.114
            white_mask = np.clip((luma - 0.52) * 2.6, 0.0, 1.0)[:, :, None]
            muted_flower = np.stack([luma * 0.54, luma * 0.64, luma * 0.38], axis=2)
            rgba[:, :, :3] = np.clip(rgb * (1.0 - 0.78 * white_mask) + muted_flower * (0.78 * white_mask), 0.0, 1.0)

        img.pixels.foreach_set(rgba.ravel())
        img.update()
        try:
            img.pack()
        except Exception:
            pass

    def _pbr_rebuild_for_nif(nif_p: Path, mode: str) -> None:
        scan = scan_nif(nif_p, pynifly_addon_dir=PYNIFLY_DIR)
        plans_by_key: dict[str, dict[str, Any]] = {}
        fallback_plan: dict[str, Any] | None = None
        for shape in scan.shapes:
            bgsm = None
            for m_raw in (
                getattr(shape, "shader_name_raw", None),
                shape.shader_name_normalized,
                getattr(shape, "embedded_root_material_raw", None),
                shape.embedded_root_material_normalized,
            ):
                m_clean = _clean_bethesda_rel(m_raw)
                if m_clean and m_clean.endswith((".bgsm", ".bgem")):
                    m_disk = fo4_index.resolve(m_clean, asset_kind="material")
                    if m_disk:
                        try:
                            bgsm = parse_material_file(m_disk)
                            break
                        except Exception as e:
                            print(f"[WARN] BGSM parse failed {m_disk.name}: {e}")
            resolved_tex: dict[str, str] = {}
            tex_source = bgsm.textures_normalized if bgsm is not None else shape.embedded_textures_normalized
            for slot, t_norm in tex_source.items():
                t_clean = _clean_bethesda_rel(t_norm)
                t_disk = fo4_index.resolve(t_clean, asset_kind="texture")
                if t_disk:
                    resolved_tex[slot] = str(t_disk)
            try:
                plan_obj = build_pbr_material_plan(shape, bgsm, resolved_tex, cfg)
                pdict = plan_obj.to_dict()
                is_foliage = mode.startswith("foliage")
                if is_foliage:
                    pdict["double_sided"] = True
                    # Auto-detect cutout alpha in diffuse texture for foliage/leaves/grass cards
                    diff_p = pdict.get("diffuse_texture_path")
                    if diff_p and Path(diff_p).exists() and pdict.get("alpha_mode") in (None, "OPAQUE"):
                        try:
                            probe_img = _load_or_find_image(diff_p)
                            _ = len(probe_img.pixels)
                            pw, ph = probe_img.size[:]
                            if pw > 0 and ph > 0:
                                parr = np.empty(pw * ph * 4, dtype=np.float32)
                                probe_img.pixels.foreach_get(parr)
                                amin = float(parr[3::4].min())
                                if amin < 0.85:
                                    pdict["alpha_mode"] = "MASK"
                                    pdict["alpha_cutoff"] = 0.42
                        except Exception:
                            pass
                plans_by_key[shape.name.lower()] = pdict
                m_key = _clean_bethesda_rel(getattr(shape, "shader_name_raw", None) or shape.shader_name_normalized)
                if m_key:
                    plans_by_key[Path(m_key).stem.lower()] = pdict
                    plans_by_key[m_key.lower()] = pdict
                if fallback_plan is None:
                    fallback_plan = pdict
            except Exception as e:
                print(f"[WARN] PBR plan failed for {shape.name}: {e}")

        image_cache: dict[str, Any] = {}
        mat_cache: dict[str, Any] = {}
        weathered_imgs: set[str] = set()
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
                    [mode, plan.get("diffuse_texture_path"), plan.get("normal_texture_path"), plan.get("smooth_spec_texture_path"), plan.get("alpha_mode")],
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
                    if mode.startswith("foliage"):
                        mat.use_backface_culling = False
                    if mode in ("tribal_yurt", "tribal_yurt_end", "tribal_yurt_end_b", "tribal_yurt_side", "stone_well", "desert_stone", "cave_entrance", "tanned_hide", "foliage_drought", "foliage_herb") and mat.use_nodes and mat.node_tree:
                        for node in mat.node_tree.nodes:
                            if node.type == "TEX_IMAGE" and node.image is not None:
                                # Only weather Base Color image (not normal/ORM maps!)
                                is_color = any(
                                    lk.to_socket.name == "Base Color"
                                    for out_s in node.outputs for lk in out_s.links
                                )
                                if is_color and node.image.name not in weathered_imgs:
                                    # Make unique copy so cached textures aren't mutated cross-asset
                                    dup = node.image.copy()
                                    dup.name = f"{mode}_{node.image.name}"
                                    _weather_image_pixels(dup, mode)
                                    node.image = dup
                                    weathered_imgs.add(dup.name)
                    mat_cache[cache_key] = mat
                except Exception as e:
                    print(f"[WARN] PBR rebuild failed on {mat.name}: {e}")

    def _export_terrain_textures() -> None:
        print("\n[blender] === Exporting 1024px Native FO4/NukaWorld/Zion PBR Terrain Textures (R=AO, G=Rough, B=Height) ===")
        norm_cache: dict[str, Any] = {}
        target_sz = 1024

        def _save_png(img: Any, out_path: Path, color_space: str, max_size: int = target_sz) -> None:
            _ = len(img.pixels)
            w, h = img.size[:]
            if w <= 0 or h <= 0:
                raise RuntimeError(f"Empty DDS image: {img.filepath}")
            raw = np.empty(w * h * 4, dtype=np.float32)
            img.pixels.foreach_get(raw)
            tmp = bpy.data.images.new(name=f"_exp_{out_path.stem}", width=w, height=h, alpha=False)
            tmp.colorspace_settings.name = color_space
            tmp.pixels.foreach_set(raw)
            if w != max_size or h != max_size:
                tmp.scale(max_size, max_size)
            tmp.filepath_raw = str(out_path)
            tmp.file_format = "PNG"
            tmp.save()
            bpy.data.images.remove(tmp, do_unlink=True)

        for stem, tinfo in manifest.get("terrain_textures", {}).items():
            d_path = tinfo.get("diffuse")
            n_path = tinfo.get("normal")
            s_path = tinfo.get("specular")
            if not d_path or not Path(d_path).exists():
                print(f"[WARN] Terrain {stem} missing diffuse!")
                continue
            _clear_scene()
            d_img = _load_or_find_image(d_path)
            _ = len(d_img.pixels)
            dw, dh = d_img.size[:]
            d_arr = np.empty(dw * dh * 4, dtype=np.float32)
            d_img.pixels.foreach_get(d_arr)
            d_px = d_arr.reshape((dh, dw, 4))
            # Derive normalized micro-height from diffuse luminance (pebbles/ridges high, cracks/grooves low)
            luma = d_px[:, :, 0] * 0.299 + d_px[:, :, 1] * 0.587 + d_px[:, :, 2] * 0.114
            lo, hi = float(np.percentile(luma, 4)), float(np.percentile(luma, 96))
            height_map = np.clip((luma - lo) / max(1e-4, hi - lo), 0.0, 1.0)
            _save_png(d_img, TERRAIN_OUT_DIR / f"{stem}_albedo.png", "sRGB")

            if n_path and Path(n_path).exists():
                n_raw = _load_or_find_image(n_path)
                n_gl, _ = _generate_opengl_normal_image(
                    n_raw,
                    str(PBR_TEX_DIR),
                    stem,
                    norm_cache,
                    flip_green=True,
                    max_texture_size=target_sz,
                )
                _save_png(n_gl, TERRAIN_OUT_DIR / f"{stem}_normal.png", "Non-Color")

            # Build ORM+Height map: R=AO, G=Roughness, B=Height (metallic is 0 in terrain shader)
            orm = np.ones((dh, dw, 4), dtype=np.float32)
            if s_path and Path(s_path).exists():
                s_raw = _load_or_find_image(s_path)
                _ = len(s_raw.pixels)
                sw, sh = s_raw.size[:]
                if sw == dw and sh == dh:
                    s_arr = np.empty(sw * sh * 4, dtype=np.float32)
                    s_raw.pixels.foreach_get(s_arr)
                    s_px = s_arr.reshape((sh, sw, 4))
                    gloss = np.clip(0.5 * (s_px[:, :, 0] + s_px[:, :, 1]), 0.0, 1.0)
                    orm[:, :, 0] = np.clip(0.80 + 0.20 * height_map, 0.70, 1.0)
                    orm[:, :, 1] = np.clip(0.96 - gloss * 0.28, 0.68, 0.97)
                else:
                    orm[:, :, 0] = np.clip(0.80 + 0.20 * height_map, 0.70, 1.0)
                    orm[:, :, 1] = np.clip(0.92 - 0.14 * height_map, 0.72, 0.96)
            else:
                orm[:, :, 0] = np.clip(0.80 + 0.20 * height_map, 0.70, 1.0)
                orm[:, :, 1] = np.clip(0.92 - 0.14 * height_map, 0.72, 0.96)
            orm[:, :, 2] = height_map
            orm_img = bpy.data.images.new(name=f"_orm_{stem}", width=dw, height=dh, alpha=False)
            orm_img.colorspace_settings.name = "Non-Color"
            orm_img.pixels.foreach_set(orm.ravel())
            _save_png(orm_img, TERRAIN_OUT_DIR / f"{stem}_orm.png", "Non-Color")
            bpy.data.images.remove(orm_img, do_unlink=True)
            print(f"[blender] Terrain PBR+Height OK -> {stem} ({dw}x{dh} -> {target_sz}x{target_sz})")

    if not only_filter or only_filter == "terrain":
        _export_terrain_textures()
        if only_filter == "terrain":
            return

    exported_count = 0
    for stem, sinfo in manifest.get("scenery", {}).items():
        if only_filter:
            f_low = only_filter.lower()
            if f_low == "foliage":
                if not sinfo.get("mode", "").startswith("foliage"):
                    continue
            elif f_low == "pass2":
                if sinfo.get("mode", "") not in ("stone_well", "desert_stone", "tanned_hide", "foliage_drought", "foliage_herb"):
                    continue
            elif f_low == "pass3":
                if stem not in ("ArroyoLodgeOpenEnd", "ArroyoLodgeOpenEndB", "ArroyoLodgeOpenSide", "ArroyoCaveEntrance", "ArroyoWoodCart", "ArroyoShovel"):
                    continue
            elif f_low not in stem.lower():
                continue
        nif_str = sinfo.get("nif")
        mode = sinfo.get("mode", "default")
        if not nif_str or not Path(nif_str).exists():
            print(f"[SKIP] {stem}: missing extracted NIF")
            continue
        _clear_scene()
        _enable_pynifly(str(PYNIFLY_DIR), str(FO4_EXTRACTED))
        bpy.ops.import_scene.pynifly(
            filepath=nif_str,
            rename_bones=False,
            rename_bones_niftools=False,
            rotate_bones_pretty=False,
            blender_xf=False,
            import_animations=False,
            import_collisions=False,
        )
        mesh_objs = []
        for obj in list(bpy.data.objects):
            excl, _ = _is_auxiliary_object(
                obj,
                {
                    "exclude_collision_meshes": True,
                    "exclude_editor_markers": True,
                    "exclude_connect_points": True,
                    "exclude_cameras_and_lights": True,
                },
            )
            low = obj.name.lower()
            is_shade_helper = low.endswith(":1") and "head03shade" in low
            is_khan_banner = mode.startswith("tribal_yurt") and any(w in low for w in ("flag", "banner", "pennant", "sign", "decal", "graffiti"))
            is_cave_white_util = (mode == "cave_entrance") and low.endswith(":3")
            if excl or is_shade_helper or is_khan_banner or is_cave_white_util or obj.type != "MESH" or not obj.data or len(obj.data.vertices) == 0:
                bpy.data.objects.remove(obj, do_unlink=True)
                continue
            mesh_objs.append(obj)
        if not mesh_objs:
            print(f"[WARN] {stem}: no visual meshes after filtering!")
            continue

        _pbr_rebuild_for_nif(Path(nif_str), mode)

        # Remove underground cistern shaft submeshes on dlc04well01 (Z < -0.2m -> subterranean shaft)
        if mode == "stone_well":
            kept = []
            for obj in mesh_objs:
                z_pts = [(obj.matrix_world @ v.co).z for v in obj.data.vertices]
                if max(z_pts) <= 5.0:  # Entirely below ground level (FO4 units: 5u ~ 0.07m)
                    bpy.data.objects.remove(obj, do_unlink=True)
                    continue
                # Clamp any skirt vertices extending deep below ground so the well sits cleanly at Y=0!
                inv_w = obj.matrix_world.inverted()
                for v in obj.data.vertices:
                    wp = obj.matrix_world @ v.co
                    if wp.z < -8.0:
                        wp.z = -8.0
                        v.co = inv_w @ wp
                obj.data.update()
                kept.append(obj)
            mesh_objs = kept

        # Normalize placement: center XY at 0 and ground lowest Z at 0 (or NIF Z=0 for stone_well), scale FO4 units -> meters
        fo4_scale = 1.0 / 70.0
        all_pts = [obj.matrix_world @ v.co for obj in mesh_objs for v in obj.data.vertices]
        min_x = min(p.x for p in all_pts); max_x = max(p.x for p in all_pts)
        min_y = min(p.y for p in all_pts); max_y = max(p.y for p in all_pts)
        min_z = min(p.z for p in all_pts); max_z = max(p.z for p in all_pts)
        cx, cy = (min_x + max_x) * 0.5, (min_y + max_y) * 0.5
        if mode in ("tribal_yurt_end", "tribal_yurt_end_b", "tribal_yurt_side"):
            # Center on the ACTUAL SOLID WALL RING (vertical height 15%..45%, inner 85% radius excluding awning & stakes)
            # so all 4 walls sit 100% symmetrically centered on Fallout 2's 6.06 x 9.00 blocked wall hexes!
            z_lo = min_z + (max_z - min_z) * 0.14
            z_hi = min_z + (max_z - min_z) * 0.45
            wall_ring = [p for p in all_pts if z_lo <= p.z <= z_hi]
            if wall_ring:
                # Trim outliers (guy-rope stakes & awning protrusion) using median/trimmed bounds (10th..90th percentile)
                xs = sorted(p.x for p in wall_ring)
                ys = sorted(p.y for p in wall_ring)
                i0, i1 = int(len(xs) * 0.10), int(len(xs) * 0.90)
                cx = (xs[i0] + xs[i1]) * 0.5
                cy = (ys[i0] + ys[i1]) * 0.5
        ground_z = 0.0 if mode == "stone_well" else min_z
        offset = Vector((-cx, -cy, -ground_z))
        for obj in mesh_objs:
            m_world = obj.matrix_world.copy()
            obj.parent = None
            obj.matrix_world = Matrix.Identity(4)
            obj.data.transform(Matrix.Scale(fo4_scale, 4) @ Matrix.Translation(offset) @ m_world)
            obj.data.update()

        # Phase 2 geometry alignment: open-awning rectangular-fitted lodges split into TentWalls + TentRoof, flat shovel, dark cave interior
        if mode in ("tribal_yurt_end", "tribal_yurt_end_b", "tribal_yurt_side"):
            # Locate the canvas drum submesh (NVGreatKhanTent03:1) so guy-rope stakes sticking out to 5.7m
            # NEVER bias wall drum centering, and raycast at z=1.0m to measure the EXACT doorway opening angle!
            canvas_obj = next((o for o in mesh_objs if ":1" in o.name), mesh_objs[-1])
            origin_z1 = Vector((0.0, 0.0, 1.0))
            def _ray_dist(obj, ang_rad):
                hit, loc, _, _ = obj.ray_cast(origin_z1, Vector((math.cos(ang_rad), math.sin(ang_rad), 0.0)), distance=12.0)
                return (loc.x, loc.y) if hit else None

            # 1) Measure exact canvas drum center & radius along the 4 cardinal axes (0, 90, 180, 270 deg)
            p_px = _ray_dist(canvas_obj, 0.0)
            p_nx = _ray_dist(canvas_obj, math.pi)
            p_py = _ray_dist(canvas_obj, math.pi * 0.5)
            p_ny = _ray_dist(canvas_obj, math.pi * 1.5)
            dcx = ((p_px[0] if p_px else 3.35) + (p_nx[0] if p_nx else -3.35)) * 0.5
            dcy = ((p_py[1] if p_py else 3.35) + (p_ny[1] if p_ny else -3.35)) * 0.5
            rx_raw = abs((p_px[0] if p_px else 3.35) - (p_nx[0] if p_nx else -3.35)) * 0.5
            ry_raw = abs((p_py[1] if p_py else 3.35) - (p_ny[1] if p_ny else -3.35)) * 0.5
            core_r = (rx_raw + ry_raw) * 0.5
            sx_circ = core_r / max(0.5, rx_raw)
            sy_circ = core_r / max(0.5, ry_raw)
            norm_m = Matrix.Diagonal((sx_circ, sy_circ, 1.0, 1.0)) @ Matrix.Translation(Vector((-dcx, -dcy, 0.0)))
            for obj in mesh_objs:
                obj.data.transform(norm_m)
                obj.data.update()

            # 2) Raycast every 1 degree around the centered circular canvas drum to measure exact doorway azimuth!
            open_degs = []
            for deg in range(360):
                if _ray_dist(canvas_obj, math.radians(deg)) is None:
                    open_degs.append(deg)
            if open_degs:
                # Circular mean of open degrees (handles 0/360 wrap cleanly)
                door_rad = math.atan2(
                    sum(math.sin(math.radians(d)) for d in open_degs),
                    sum(math.cos(math.radians(d)) for d in open_degs),
                )
            else:
                door_rad = math.radians(145.5)

            # 3) Rotate rigidly so the open doorway + awning lands DEAD CENTER on Fallout 2's walkable doorway hex!
            #    Fallout 2 blocked wall ring: X = +-3.03m, Z = +-4.50m (interior <= +-2.17/+-3.50, outside >= +-3.90/+-5.50).
            #    yar2* (End/EndB): walkable doorway at DX = -0.43, DZ = +4.50 (+Z_gltf = -Y_blender).
            #    yar1* (Side):     walkable doorway at DX = -3.03, DZ = +1.50 (-X_gltf = -X_blender, +Z_gltf = -Y_blender).
            target_half_x = 3.12
            target_half_y = 4.62
            if mode == "tribal_yurt_side":
                target_door_rad = math.atan2(-1.50 / target_half_y, -3.03 / target_half_x)
            else:
                target_door_rad = math.atan2(-4.50 / target_half_y, -0.43 / target_half_x)
            rot_z = target_door_rad - door_rad
            rot_m = Matrix.Rotation(rot_z, 4, "Z")
            for obj in mesh_objs:
                obj.data.transform(rot_m)
                obj.data.update()

            # 4) Apply clean symmetric squircle (p=4.2, blend=0.90) onto 3.12 x 4.62m so ALL 4 walls & corners sit directly
            #    over the red blocked wall hex ring while keeping the open doorway + awning completely clear!
            for obj in mesh_objs:
                for v in obj.data.vertices:
                    x, y, z = v.co.x, v.co.y, v.co.z
                    r = math.hypot(x, y)
                    ang = math.atan2(y, x)
                    ang_diff = abs((ang - target_door_rad + math.pi) % (2.0 * math.pi) - math.pi)
                    in_awning = (ang_diff < math.radians(24.0)) and (z > 1.2)
                    if r > core_r * 1.04:
                        if in_awning:
                            # Keep doorway awning canopy intact, lightly capped so it doesn't poke too far into paths
                            max_awn = core_r * 1.28
                            if r > max_awn:
                                s = max_awn / r
                                x *= s; y *= s; r = max_awn
                        else:
                            # Tuck wide guy-rope stakes tightly next to the wall perimeter (inside blocked footprint)
                            new_r = core_r * 1.04 + (r - core_r * 1.04) * 0.14
                            s = new_r / r
                            x *= s; y *= s; r = new_r
                    if r > 1e-4:
                        ca = abs(x) / r
                        sa = abs(y) / r
                        sq_scale = 1.0 / ((ca ** 4.2 + sa ** 4.2) ** (1.0 / 4.2))
                        blend_sq = 1.0 + (sq_scale - 1.0) * 0.90
                        x *= blend_sq
                        y *= blend_sq
                    x *= (target_half_x / core_r)
                    y *= (target_half_y / core_r)
                    v.co.x = x; v.co.y = y; v.co.z = z * 0.92
                obj.data.update()

            # 5) Bisect cleanly at horizontal eave plane z = 2.20m and split into TentWalls (0..2.20m) + TentRoof (2.20..3.97m)
            #    so Godot hides ONLY the conical roof dome when the player steps inside, keeping standing walls razor-sharp!
            import bmesh  # type: ignore
            bpy.ops.object.select_all(action="DESELECT")
            for obj in mesh_objs:
                obj.select_set(True)
            bpy.context.view_layer.objects.active = mesh_objs[0]
            if len(mesh_objs) > 1:
                bpy.ops.object.join()
            joined = bpy.context.view_layer.objects.active
            roof_cut_z = 2.20

            # Cleanly slice crossing faces along z = roof_cut_z first so both halves meet watertight with zero jagged gaps!
            bm_cut = bmesh.new()
            bm_cut.from_mesh(joined.data)
            bmesh.ops.bisect_plane(
                bm_cut,
                geom=list(bm_cut.verts) + list(bm_cut.edges) + list(bm_cut.faces),
                plane_co=Vector((0.0, 0.0, roof_cut_z)),
                plane_no=Vector((0.0, 0.0, 1.0)),
                clear_inner=False,
                clear_outer=False,
            )
            bm_cut.to_mesh(joined.data)
            bm_cut.free()
            joined.data.update()

            def _extract_by_z(src_obj, keep_roof: bool, new_name: str):
                dup = src_obj.copy()
                dup.data = src_obj.data.copy()
                dup.name = new_name
                dup.data.name = new_name + "_Mesh"
                bpy.context.collection.objects.link(dup)
                bm = bmesh.new()
                bm.from_mesh(dup.data)
                bm.faces.ensure_lookup_table()
                to_del = []
                for f in bm.faces:
                    cz = sum(v.co.z for v in f.verts) / len(f.verts)
                    is_roof_face = cz > roof_cut_z
                    if is_roof_face != keep_roof:
                        to_del.append(f)
                if to_del:
                    bmesh.ops.delete(bm, geom=to_del, context="FACES")
                orphan_verts = [v for v in bm.verts if not v.link_faces]
                if orphan_verts:
                    bmesh.ops.delete(bm, geom=orphan_verts, context="VERTS")
                bm.to_mesh(dup.data)
                bm.free()
                dup.data.update()
                return dup

            walls_obj = _extract_by_z(joined, keep_roof=False, new_name="TentWalls")
            roof_obj = _extract_by_z(joined, keep_roof=True, new_name="TentRoof")
            bpy.data.objects.remove(joined, do_unlink=True)
            mesh_objs = [o for o in (walls_obj, roof_obj) if len(o.data.polygons) > 0]
        elif mode == "ground_flat":
            rot_flat = Matrix.Rotation(math.pi * 0.5, 4, "X")
            for obj in mesh_objs:
                obj.data.transform(rot_flat)
            pts2 = [v.co for obj in mesh_objs for v in obj.data.vertices]
            mz2 = min(p.z for p in pts2)
            for obj in mesh_objs:
                obj.data.transform(Matrix.Translation(Vector((0.0, 0.0, -mz2))))
                obj.data.update()
        elif mode == "cave_entrance":
            bm_mesh = bpy.data.meshes.new("CaveInteriorDarkness")
            verts = [(-5.0, 2.0, 0.0), (5.0, 2.0, 0.0), (5.0, 2.0, 7.5), (-5.0, 2.0, 7.5)]
            bm_mesh.from_pydata(verts, [], [(0, 1, 2, 3)])
            bm_mesh.update()
            dark_obj = bpy.data.objects.new("CaveInteriorDarkness", bm_mesh)
            bpy.context.collection.objects.link(dark_obj)
            dark_mat = bpy.data.materials.new("CaveDarknessMat")
            dark_mat.use_nodes = True
            bsdf = dark_mat.node_tree.nodes.get("Principled BSDF")
            if bsdf:
                bsdf.inputs["Base Color"].default_value = (0.008, 0.006, 0.005, 1.0)
                bsdf.inputs["Roughness"].default_value = 1.0
            dark_mat.use_backface_culling = False
            dark_obj.data.materials.append(dark_mat)
            mesh_objs.append(dark_obj)

        all_pts_final = [v.co for obj in mesh_objs for v in obj.data.vertices]
        size_m = (
            max(p.x for p in all_pts_final) - min(p.x for p in all_pts_final),
            max(p.y for p in all_pts_final) - min(p.y for p in all_pts_final),
            max(p.z for p in all_pts_final) - min(p.z for p in all_pts_final),
        )
        out_glb = OUT_DIR / f"{stem}.glb"
        bpy.ops.object.select_all(action="DESELECT")
        for obj in mesh_objs:
            obj.select_set(True)
        bpy.context.view_layer.objects.active = mesh_objs[0]
        bpy.ops.export_scene.gltf(
            filepath=str(out_glb),
            export_format="GLB",
            use_selection=True,
            export_yup=True,
            export_apply=True,
            export_texcoords=True,
            export_normals=True,
            export_tangents=True,
            export_materials="EXPORT",
            export_image_format="WEBP",
            export_image_quality=88,
            export_animations=False,
        )
        exported_count += 1
        print(f"[blender] OK {stem:22s} -> {out_glb.name} ({out_glb.stat().st_size // 1024:4d} KB, size={[round(c, 2) for c in size_m]} m, parts={len(mesh_objs)})")

    print(f"\n[blender] Completed Arroyo Overhaul export: {exported_count} GLB assets in {OUT_DIR}")


def main() -> None:
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    ap = argparse.ArgumentParser()
    ap.add_argument("--extract", action="store_true")
    ap.add_argument("--blender", action="store_true")
    ap.add_argument("--only", type=str, default=None)
    args = ap.parse_args(argv)
    if args.extract:
        _extract_all()
    if args.blender:
        _run_blender(args.only)


if __name__ == "__main__":
    main()
