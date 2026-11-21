"""Fallout: Vault 13 Mod -> Fallout Remake (Godot 4 GLB) Asset Pipeline.

Resolves assets strictly in priority order:
  1) Extracted Fallout: Vault 13 Final Build:
       D:\\FalloutRemakeAssets\\Mods\\Vault13_FinalBuild\\v13final\\Data\\
  2) Fallout 4 Base / DLC / Fallout34 / FalloutNV34 BA2s inside:
       D:\\SteamLibrary\\steamapps\\common\\Fallout 4\\Data\\
  NEVER reads from Fallout New Vegas\\Data.

Outputs ONLY into new directories (never modifying pre-existing Assets/ files):
  - Assets/Arroyo/Vault13/*.glb          (Static Arroyo well, pots, cacti, flora, desert props)
  - Assets/Characters/Garments/*.glb     (Skinned 144-bone modular Vault 13 Suit & Armored outfits)
  - work/vault13_pipeline/previews/*.png (Blender EEVEE verification renders)

Usage:
  "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b --factory-startup --python tools/Export-Vault13Assets.py -- [--only props|garments|all|<substr>] [--render]
"""
from __future__ import annotations

import argparse
import json
import math
import os
import sys
import time
from pathlib import Path
from typing import Any

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

PROJECT_ROOT = Path(__file__).resolve().parent.parent
WORK_ROOT = PROJECT_ROOT / "work" / "vault13_pipeline"
FO4_FALLBACK_DIR = WORK_ROOT / "fo4_fallback"
PBR_TEX_DIR = WORK_ROOT / "pbr_textures"
PREVIEW_DIR = WORK_ROOT / "previews"

V13_DATA = Path(r"D:\FalloutRemakeAssets\Mods\Vault13_FinalBuild\v13final\Data")
FO4_DATA = Path(r"D:\SteamLibrary\steamapps\common\Fallout 4\Data")
PIPELINE_SRC = Path(r"C:\Users\VITOR\.gemini\antigravity\worktrees\FalloutAssetPipeline\prl04_village_ui_audio")
PYNIFLY_DIR = Path(r"C:\Users\VITOR\AppData\Roaming\Blender Foundation\Blender\5.2\scripts\addons\io_scene_nifly")

BASE_MALE_BLEND = Path(r"D:\FalloutRemakeAssets\Characters\BaseHumanMale\BaseHumanMale.blend")
BASE_FEMALE_BLEND = Path(r"D:\FalloutRemakeAssets\Characters\BaseHumanFemale\BaseHumanFemale.blend")

OUT_PROPS_DIR = PROJECT_ROOT / "Assets" / "Arroyo" / "Vault13"
OUT_GARMENTS_DIR = PROJECT_ROOT / "Assets" / "Characters" / "Garments"

if str(PIPELINE_SRC) not in sys.path:
    sys.path.insert(0, str(PIPELINE_SRC))

from src.archive.ba2_extractor import extract_ba2_entry_bytes, read_ba2_index  # noqa: E402
from src.blender.worker_convert_nif import (  # noqa: E402
    _enable_pynifly,
    _is_auxiliary_object,
    _load_or_find_image,
    _rebuild_material_as_gltf_pbr,
)
from src.config_loader import PipelineConfig  # noqa: E402
from src.discovery.bgsm_parser import parse_material_bytes  # noqa: E402
from src.discovery.nif_scanner import scan_nif  # noqa: E402
from src.materials.pbr_converter import build_pbr_material_plan  # noqa: E402

BA2_FALLBACK_ORDER = [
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
    "Fallout4 - Meshes.ba2",
    "DLCCoast - Main.ba2",
    "DLCCoast - Textures.ba2",
    "DLCNukaWorld - Main.ba2",
    "DLCNukaWorld - Textures.ba2",
]

# Static Arroyo / Desert Props (output_stem, rel_nif_under_V13_Data, mode)
STATIC_PROP_SPECS: list[tuple[str, str, str]] = [
    ("V13_ArroyoWell", "Meshes/FalloutVault13/SetDressing/ShadyS_Well/ShadyS_Well.nif", "well"),
    ("V13_ClayBucket", "Meshes/FalloutVault13/SetDressing/ShadyS_Pots/SS_Clay_Bucket.nif", "default"),
    ("V13_MortarPestle", "Meshes/FalloutVault13/SetDressing/ShadyS_Pots/SS_Mortar_And_Pestle.nif", "default"),
    ("V13_VaseShort", "Meshes/FalloutVault13/SetDressing/ShadyS_Pots/SS_Vase_Short.nif", "default"),
    ("V13_VaseTall", "Meshes/FalloutVault13/SetDressing/ShadyS_Pots/SS_Vase_Tall.nif", "default"),
    ("V13_SaguaroCactus01", "Meshes/FalloutVault13/Landscape/Trees/SaguaroCactus01.nif", "default"),
    ("V13_SaguaroCactus02", "Meshes/FalloutVault13/Landscape/Trees/SaguaroCactus02.nif", "default"),
    ("V13_SaguaroCactus03", "Meshes/FalloutVault13/Landscape/Trees/SaguaroCactus03.nif", "default"),
    ("V13_OrganPipeCactus01", "Meshes/FalloutVault13/Landscape/Trees/OrganPipeCactus01.nif", "default"),
    ("V13_OrganPipeCactus02", "Meshes/FalloutVault13/Landscape/Trees/OrganPipeCactus02.nif", "default"),
    ("V13_OpuntiaCactus01", "Meshes/FalloutVault13/Landscape/Plants/OpuntiaCactus01.nif", "foliage"),
    ("V13_OpuntiaCactus02", "Meshes/FalloutVault13/Landscape/Plants/OpuntiaCactus02.nif", "foliage"),
    ("V13_Agave01", "Meshes/FalloutVault13/Landscape/Plants/Agave01.nif", "foliage"),
    ("V13_Agave02", "Meshes/FalloutVault13/Landscape/Plants/Agave02.nif", "foliage"),
    ("V13_CreosoteBush01", "Meshes/FalloutVault13/Landscape/Plants/CreosoteBush01.nif", "foliage"),
    ("V13_CreosoteBush02", "Meshes/FalloutVault13/Landscape/Plants/CreosoteBush02.nif", "foliage"),
    ("V13_JoshuaTree01", "Meshes/FalloutVault13/Landscape/Trees/JoshuaTree01.nif", "foliage"),
    ("V13_JoshuaTree02", "Meshes/FalloutVault13/Landscape/Trees/JoshuaTree02.nif", "foliage"),
    ("V13_KhanEffigy", "Meshes/FalloutVault13/SetDressing/Khan_Effigy/V13_Jonah_KhanEffigy.nif", "foliage"),
    ("V13_ShadyTable", "Meshes/FalloutVault13/SetDressing/Shadysands/ShadyTable01.nif", "default"),
    ("V13_ShadyChair", "Meshes/FalloutVault13/Furniture/ShadySands/ShadyChair01.nif", "default"),
    ("V13_Vault13SuitWorld", "Meshes/FalloutVault13/Clothes/Vaultsuit/Vault13Suit/VaultSuitGO.nif", "default"),
    ("V13_Stalactite01", "Meshes/FalloutVault13/SetDressing/Stalagtite/V13_Jonah_Stalagtite_1.nif", "default"),
    ("V13_Stalactite02", "Meshes/FalloutVault13/SetDressing/Stalagtite/V13_Jonah_Stalagtite_2.nif", "default"),
    ("V13_WCRockBoulder01", "Meshes/FalloutVault13/Landscape/Rocks/WCRockLight/LIGHTWCRock01.nif", "default"),
    ("V13_WCRockBoulder02", "Meshes/FalloutVault13/Landscape/Rocks/WCRockLight/LIGHTWCRockSmoothBoulder01.nif", "default"),
]

# Skinned Modular Garments bound to exact 144-bone BaseHumanMale / BaseHumanFemale armatures
GARMENT_SPECS: list[dict[str, Any]] = [
    {
        "id": "Vault13Suit_Male",
        "gender": "male",
        "layers": [
            {
                "nif": "Meshes/FalloutVault13/Clothes/Vaultsuit/Vault13Suit/Vault13Suit.nif",
                "include_shapes": None,
                "bgsm_swaps": {},
            }
        ],
    },
    {
        "id": "Vault13Suit_Female",
        "gender": "female",
        "layers": [
            {
                "nif": "Meshes/FalloutVault13/Clothes/Vaultsuit/Vault13Suit/FemaleVault13Suit.nif",
                "include_shapes": None,
                "bgsm_swaps": {},
            }
        ],
    },
    {
        "id": "Vault13Suit_Armored_Male",
        "gender": "male",
        "layers": [
            {
                "nif": "Meshes/FalloutVault13/Clothes/Vaultsuit/Vault13Suit/Vault13Suit.nif",
                "include_shapes": None,
                "bgsm_swaps": {},
                "role": "base_suit",
            },
            {
                "nif": "Meshes/FalloutVault13/Clothes/Street_Warrior/Street_Warrior_M.nif",
                "include_shapes": ["Shoulder_Armor", "Torso_Straps", "Arm_Straps_LOW", "Knee_Pad"],
                "bgsm_swaps": {},
                "role": "armor_overlay",
            },
        ],
    },
    {
        "id": "Vault13Suit_Armored_Female",
        "gender": "female",
        "layers": [
            {
                "nif": "Meshes/FalloutVault13/Clothes/Vaultsuit/Vault13Suit/FemaleVault13Suit.nif",
                "include_shapes": None,
                "bgsm_swaps": {},
                "role": "base_suit",
            },
            {
                "nif": "Meshes/FalloutVault13/Clothes/Street_Warrior/Street_Warrior_F.nif",
                "include_shapes": ["Shoulder_Armor", "Torso_Straps", "Arm_Straps_LOW", "Knee_Pad"],
                "bgsm_swaps": {},
                "role": "armor_overlay",
            },
        ],
    },
    {
        "id": "StreetWarrior_Male",
        "gender": "male",
        "keep_exposed_body": True,
        "layers": [
            {
                "nif": "Meshes/FalloutVault13/Clothes/Street_Warrior/Street_Warrior_M.nif",
                "include_shapes": None,
                "bgsm_swaps": {},
            }
        ],
    },
    {
        "id": "StreetWarrior_Female",
        "gender": "female",
        "keep_exposed_body": True,
        "layers": [
            {
                "nif": "Meshes/FalloutVault13/Clothes/Street_Warrior/Street_Warrior_F.nif",
                "include_shapes": None,
                "bgsm_swaps": {},
            }
        ],
    },
]


def _norm_rel(p: str | None) -> str:
    if not p:
        return ""
    s = p.replace("\\", "/").strip().lstrip("/")
    low = s.lower()
    if "/data/" in low:
        s = s[low.rfind("/data/") + 6:]
        low = s.lower()
    for prefix in ("data/", "./"):
        if low.startswith(prefix):
            s = s[len(prefix):]
            low = s.lower()
    return low


class LayeredAssetResolver:
    """Resolves Materials/Textures/Meshes from Vault 13 loose Data first, then Fallout 4 Data/BA2s."""

    def __init__(self) -> None:
        self.v13_index: dict[str, Path] = {}
        self.fo4_ba2: dict[str, Any] = {}
        self._build_v13_index()
        self._build_fo4_ba2_index()

    def _build_v13_index(self) -> None:
        for sub in ("Meshes", "Materials", "Textures"):
            root = V13_DATA / sub
            if not root.is_dir():
                continue
            for dirpath, _, filenames in os.walk(root):
                dp = Path(dirpath)
                for fn in filenames:
                    full = dp / fn
                    rel = str(full.relative_to(V13_DATA)).replace("\\", "/").lower()
                    self.v13_index[rel] = full
        print(f"[resolver] Indexed {len(self.v13_index)} Vault 13 files", flush=True)

    def _build_fo4_ba2_index(self) -> None:
        for name in BA2_FALLBACK_ORDER:
            ba2 = FO4_DATA / name
            if not ba2.is_file():
                continue
            try:
                for entry in read_ba2_index(ba2).values():
                    k = _norm_rel(entry.original_name)
                    if k not in self.fo4_ba2:
                        self.fo4_ba2[k] = entry
            except Exception as ex:
                print(f"[resolver] WARN {name}: {ex}", flush=True)
        print(f"[resolver] Indexed {len(self.fo4_ba2)} FO4 fallback BA2 entries", flush=True)

    def resolve(self, rel_path: str | None, default_prefix: str = "") -> Path | None:
        if not rel_path:
            return None
        key = _norm_rel(rel_path)
        candidates = [key]
        if default_prefix and not key.startswith(default_prefix):
            candidates.append(default_prefix + key)

        for cand in candidates:
            if cand in self.v13_index:
                return self.v13_index[cand]

        for cand in candidates:
            fo4_loose = FO4_DATA / cand
            if fo4_loose.is_file():
                return fo4_loose

        for cand in candidates:
            cached = FO4_FALLBACK_DIR / cand
            if cached.is_file():
                return cached
            entry = self.fo4_ba2.get(cand)
            if entry is not None:
                cached.parent.mkdir(parents=True, exist_ok=True)
                cached.write_bytes(extract_ba2_entry_bytes(entry))
                return cached
        return None


def _clear_scene() -> None:
    bpy.ops.wm.read_factory_settings(use_empty=True)


def _match_shape_info(obj_name: str, shapes_by_name: dict[str, Any], ordered_shapes: list[Any], fallback_idx: int) -> Any:
    if obj_name in shapes_by_name:
        return shapes_by_name[obj_name]
    base = obj_name.split(".")[0]
    if base in shapes_by_name:
        return shapes_by_name[base]
    low = base.lower()
    for k, s in shapes_by_name.items():
        kl = k.lower()
        if kl == low or kl.startswith(low + ":") or low.startswith(kl + ":"):
            return s
    if 0 <= fallback_idx < len(ordered_shapes):
        return ordered_shapes[fallback_idx]
    return None


def _is_embedded_body_shape(obj_name: str, shape_info: Any) -> bool:
    low = obj_name.lower()
    if any(k in low for k in (
        "basemalebody", "basefemalebody", "femalebody", "malebody",
        "femalefitted", "body_fitted", "bodyfitted", "basemalehead", "basefemalehead",
    )):
        return True
    if shape_info is not None:
        sn = (getattr(shape_info, "shader_name_normalized", "") or "").lower()
        if any(k in sn for k in ("basehumanskin.bgsm", "basehumanfemaleskin.bgsm", "malebody.bgsm", "femalebody.bgsm")):
            return True
    return False


def _detect_diffuse_alpha(diff_path: str | None) -> bool:
    if not diff_path or not Path(diff_path).is_file():
        return False
    try:
        img = _load_or_find_image(diff_path)
        _ = len(img.pixels)
        w, h = img.size[:]
        if w <= 0 or h <= 0:
            return False
        arr = np.empty(w * h * 4, dtype=np.float32)
        img.pixels.foreach_get(arr)
        return float(arr[3::4].min()) < 0.85
    except Exception:
        return False


def _build_plans_for_nif(
    nif_path: Path,
    resolver: LayeredAssetResolver,
    cfg: PipelineConfig,
    mode: str = "default",
    bgsm_swaps: dict[str, str] | None = None,
) -> tuple[dict[str, dict[str, Any]], dict[str, Any], list[Any]]:
    info = scan_nif(nif_path)
    swaps = {_norm_rel(k): _norm_rel(v) for k, v in (bgsm_swaps or {}).items()}
    plans_by_shape: dict[str, dict[str, Any]] = {}
    shapes_by_name: dict[str, Any] = {}
    for shape in info.shapes:
        shapes_by_name[shape.name] = shape
        raw_bgsm = _norm_rel(getattr(shape, "shader_name_raw", None) or shape.shader_name_normalized)
        if raw_bgsm in swaps:
            raw_bgsm = swaps[raw_bgsm]
        bgsm = None
        if raw_bgsm.endswith((".bgsm", ".bgem")):
            bp = resolver.resolve(raw_bgsm, "materials/")
            if bp is not None and bp.is_file():
                try:
                    bgsm = parse_material_bytes(bp.read_bytes(), raw_bgsm)
                except Exception as ex:
                    print(f"[WARN] BGSM parse failed {raw_bgsm}: {ex}", flush=True)

        resolved_tex: dict[str, str] = {}
        tex_sources: dict[str, str] = {}
        if bgsm is not None:
            for slot, rel in (bgsm.textures_normalized or {}).items():
                if rel:
                    tex_sources[slot] = rel
        for slot, rel in (shape.embedded_textures_normalized or {}).items():
            if rel and slot not in tex_sources:
                tex_sources[slot] = rel

        for slot, rel in tex_sources.items():
            tp = resolver.resolve(rel, "textures/")
            if tp is not None:
                resolved_tex[slot] = str(tp)

        plan_obj = build_pbr_material_plan(shape, bgsm, resolved_tex, cfg)
        pdict = plan_obj.to_dict()
        # Ensure cutout decals (like VaultNumber '13' or foliage) get clean alpha masking
        is_number_decal = "vaultnumber" in shape.name.lower() or "number13" in raw_bgsm
        if is_number_decal:
            if _detect_diffuse_alpha(pdict.get("diffuse_texture_path")):
                pdict["alpha_mode"] = "MASK"
                pdict["alpha_cutoff"] = 0.45
            # Crisp vibrant gold for the iconic Vault 13 back number
            pdict["metallic_factor"] = min(float(pdict.get("metallic_factor") or 0.0), 0.15)
            pdict["fallback_roughness_factor"] = 0.52
        elif mode == "foliage":
            pdict["double_sided"] = True
            if pdict.get("alpha_mode") in (None, "OPAQUE") and _detect_diffuse_alpha(pdict.get("diffuse_texture_path")):
                pdict["alpha_mode"] = "MASK"
                pdict["alpha_cutoff"] = 0.40
        elif bgsm is None and getattr(shape, "has_alpha_property", False):
            pdict["alpha_mode"] = "MASK"
            pdict["alpha_cutoff"] = 0.40
            pdict["double_sided"] = True

        plans_by_shape[shape.name] = pdict
    return plans_by_shape, shapes_by_name, list(info.shapes)


def _apply_pbr_to_objects(
    mesh_objs: list[Any],
    plans_by_shape: dict[str, dict[str, Any]],
    shapes_by_name: dict[str, Any],
    ordered_shapes: list[Any],
    prefix: str,
    mode: str = "default",
    max_texture_size: int = 1024,
) -> None:
    orm_cache: dict[str, Any] = {}
    norm_cache: dict[str, Any] = {}
    mat_cache: dict[str, Any] = {}

    for idx, obj in enumerate(mesh_objs):
        s_info = _match_shape_info(obj.name, shapes_by_name, ordered_shapes, idx)
        plan = plans_by_shape.get(s_info.name) if s_info is not None else None
        if plan is None and plans_by_shape:
            plan = next(iter(plans_by_shape.values()))
        if plan is None:
            continue
        cache_key = json.dumps(
            [
                mode,
                plan.get("diffuse_texture_path"),
                plan.get("normal_texture_path"),
                plan.get("smooth_spec_texture_path"),
                plan.get("alpha_mode"),
                plan.get("double_sided"),
            ],
            sort_keys=True,
        )
        if cache_key in mat_cache:
            obj.data.materials.clear()
            obj.data.materials.append(mat_cache[cache_key])
            continue
        mat_name = f"{prefix}_{idx}_{obj.name.split('.')[0]}"
        mat = bpy.data.materials.new(mat_name)
        mat.use_nodes = True
        obj.data.materials.clear()
        obj.data.materials.append(mat)
        _rebuild_material_as_gltf_pbr(
            mat=mat,
            plan=plan,
            temp_dir=str(PBR_TEX_DIR),
            orm_cache=orm_cache,
            norm_cache=norm_cache,
            max_texture_size=max_texture_size,
        )
        if mode == "foliage" or plan.get("double_sided"):
            mat.use_backface_culling = False
        mat_cache[cache_key] = mat


def _sample_body_weights_bvh(co: Vector, body_obj: Any, body_bvh: BVHTree, body_canon_groups: list[list[tuple[str, float]]]) -> dict[str, float]:
    _, _, fi, _ = body_bvh.find_nearest(co)
    if fi is None:
        return {"Pelvis": 1.0}
    poly = body_obj.data.polygons[fi]
    best_vi = min(poly.vertices, key=lambda vi: (body_obj.data.vertices[vi].co - co).length_squared)
    wmap = dict(body_canon_groups[best_vi])
    return wmap if wmap else {"Pelvis": 1.0}


def _clean_and_remap_weights(garment_obj: Any, body_obj: Any, arm_obj: Any, canon: dict[str, str]) -> dict[str, int]:
    for g in list(garment_obj.vertex_groups):
        if g.name.startswith("FO4 Seg"):
            garment_obj.vertex_groups.remove(g)

    non_canon_idxs: set[int] = set()
    for g in list(garment_obj.vertex_groups):
        c = canon.get(g.name.lower())
        if c is not None:
            if c != g.name:
                g.name = c
        else:
            non_canon_idxs.add(g.index)

    remapped = 0
    needs_bvh = bool(non_canon_idxs) or any(
        not any(ge.group not in non_canon_idxs and ge.weight > 1e-6 for ge in v.groups)
        for v in garment_obj.data.vertices
    )
    if needs_bvh:
        bverts = [v.co.copy() for v in body_obj.data.vertices]
        bpolys = [tuple(p.vertices) for p in body_obj.data.polygons]
        body_bvh = BVHTree.FromPolygons(bverts, bpolys)
        bnames = {g.index: g.name for g in body_obj.vertex_groups}
        canon_vals = set(canon.values())
        body_canon_groups = [
            [(bnames[ge.group], float(ge.weight)) for ge in v.groups if ge.weight > 1e-5 and bnames[ge.group] in canon_vals]
            for v in body_obj.data.vertices
        ]
        vg_by_name = {g.name: g for g in garment_obj.vertex_groups if g.index not in non_canon_idxs}

        def get_vg(bname: str):
            if bname not in vg_by_name:
                vg_by_name[bname] = garment_obj.vertex_groups.new(name=bname)
            return vg_by_name[bname]

        vg_idx_to_name = {g.index: g.name for g in garment_obj.vertex_groups}
        for v in garment_obj.data.vertices:
            w_canon: dict[str, float] = {}
            w_miss = 0.0
            for ge in v.groups:
                if ge.weight <= 1e-6:
                    continue
                if ge.group in non_canon_idxs:
                    w_miss += float(ge.weight)
                else:
                    bname = vg_idx_to_name[ge.group]
                    w_canon[bname] = w_canon.get(bname, 0.0) + float(ge.weight)
            if w_miss > 1e-5 or not w_canon:
                fill_w = w_miss if w_canon else 1.0
                body_w = _sample_body_weights_bvh(v.co, body_obj, body_bvh, body_canon_groups)
                btot = sum(body_w.values()) or 1.0
                for bname, bw in body_w.items():
                    w_canon[bname] = w_canon.get(bname, 0.0) + fill_w * (bw / btot)
                for bname, bw in w_canon.items():
                    get_vg(bname).add([v.index], bw, "REPLACE")
                remapped += 1

        canon_vals = set(canon.values())
        for g in list(garment_obj.vertex_groups):
            if g.name not in canon_vals:
                garment_obj.vertex_groups.remove(g)

    for v in garment_obj.data.vertices:
        gs = sorted((g for g in v.groups if g.weight > 1e-6), key=lambda g: -g.weight)
        for g in gs[4:]:
            garment_obj.vertex_groups[g.group].remove([v.index])
        top = gs[:4]
        tot = sum(g.weight for g in top)
        if tot > 0:
            for g in top:
                g.weight = g.weight / tot

    used = {g.group for v in garment_obj.data.vertices for g in v.groups if g.weight > 0}
    keep_names = {g.name for g in garment_obj.vertex_groups if g.index in used}
    for name in [g.name for g in garment_obj.vertex_groups]:
        if name not in keep_names:
            garment_obj.vertex_groups.remove(garment_obj.vertex_groups[name])

    unweighted = sum(1 for v in garment_obj.data.vertices if not any(g.weight > 0 for g in v.groups))
    return {"remapped": remapped, "unweighted": unweighted, "bones": len(garment_obj.vertex_groups)}


def _push_overlay_outside_base(overlay_objs: list[Any], base_objs: list[Any], clearance: float = 0.45) -> int:
    """Push any armor overlay vertices that sink inside or too close to the Vault 13 jumpsuit cleanly outward."""
    if not overlay_objs or not base_objs:
        return 0
    bverts: list[Vector] = []
    bpolys: list[tuple[int, ...]] = []
    offset = 0
    for ob in base_objs:
        mw = ob.matrix_world
        for v in ob.data.vertices:
            bverts.append(mw @ v.co)
        for p in ob.data.polygons:
            bpolys.append(tuple(vi + offset for vi in p.vertices))
        offset += len(ob.data.vertices)
    if not bpolys:
        return 0
    tree = BVHTree.FromPolygons(bverts, bpolys)
    pushed = 0
    for ob in overlay_objs:
        mw = ob.matrix_world
        inv_mw = mw.inverted()
        for v in ob.data.vertices:
            wp = mw @ v.co
            loc, nrm, _, dist = tree.find_nearest(wp)
            if loc is None or nrm is None:
                continue
            signed = (wp - loc).dot(nrm)
            # Only adjust vertices embedded inside (signed < 0) or hugging too tight (< clearance) within 3.5 FO4 units
            if dist < 3.5 and signed < clearance:
                wp_new = loc + nrm * clearance
                v.co = inv_mw @ wp_new
                pushed += 1
        ob.data.update()
    return pushed


def _render_preview_pair(
    out_png: Path,
    target_z: float,
    cam_dist: float,
    yaws_deg: tuple[float, float] = (20.0, 165.0),
    elev_deg: float = 14.0,
) -> None:
    """Render a side-by-side 2x1 studio preview PNG (Front 3/4 + Back 3/4) via EEVEE."""
    sc = bpy.context.scene
    for engine in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE"):
        try:
            sc.render.engine = engine
            break
        except TypeError:
            pass
    cell = 512
    sc.render.resolution_x = cell
    sc.render.resolution_y = cell
    sc.render.film_transparent = False
    sc.view_settings.view_transform = "Standard"

    world = bpy.data.worlds.new("V13PreviewWorld")
    world.use_nodes = True
    wn = world.node_tree.nodes
    wn.clear()
    bg = wn.new("ShaderNodeBackground")
    wo = wn.new("ShaderNodeOutputWorld")
    bg.inputs[0].default_value = (0.34, 0.37, 0.42, 1.0)
    bg.inputs[1].default_value = 0.85
    world.node_tree.links.new(bg.outputs[0], wo.inputs[0])
    sc.world = world

    for o in list(bpy.data.objects):
        if o.type in ("LIGHT", "CAMERA"):
            bpy.data.objects.remove(o, do_unlink=True)

    sun = bpy.data.objects.new("KeySun", bpy.data.lights.new("KeySun", "SUN"))
    sun.data.energy = 3.2
    sun.rotation_euler = (math.radians(48), 0, math.radians(145))
    sc.collection.objects.link(sun)

    fill = bpy.data.objects.new("FillSun", bpy.data.lights.new("FillSun", "SUN"))
    fill.data.energy = 1.6
    fill.rotation_euler = (math.radians(42), 0, math.radians(-35))
    sc.collection.objects.link(fill)

    cam = bpy.data.objects.new("PreviewCam", bpy.data.cameras.new("PreviewCam"))
    cam.data.clip_start = 0.05
    cam.data.clip_end = 5000.0
    sc.collection.objects.link(cam)
    sc.camera = cam

    strips = []
    tmp_path = PREVIEW_DIR / "_tmp_frame.png"
    PREVIEW_DIR.mkdir(parents=True, exist_ok=True)
    target = Vector((0.0, 0.0, target_z))
    elev = math.radians(elev_deg)

    for yaw_deg in yaws_deg:
        yr = math.radians(yaw_deg)
        # Front in FO4 Blender space faces -Y
        cx = cam_dist * math.cos(elev) * math.sin(yr)
        cy = -cam_dist * math.cos(elev) * math.cos(yr)
        cz = target_z + cam_dist * math.sin(elev)
        cam.location = Vector((cx, cy, cz))
        direction = (target - cam.location).normalized()
        cam.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
        sc.render.filepath = str(tmp_path)
        sc.render.image_settings.file_format = "PNG"
        bpy.ops.render.render(write_still=True)
        img = bpy.data.images.load(str(tmp_path), check_existing=False)
        arr = np.empty(cell * cell * 4, dtype=np.float32)
        img.pixels.foreach_get(arr)
        strips.append(arr.reshape((cell, cell, 4)))
        bpy.data.images.remove(img)

    combined = np.concatenate(strips, axis=1)
    out_img = bpy.data.images.new(name="_v13_pair", width=cell * len(strips), height=cell, alpha=True)
    out_img.pixels.foreach_set(combined.ravel())
    out_img.filepath_raw = str(out_png)
    out_img.file_format = "PNG"
    out_img.save()
    bpy.data.images.remove(out_img)
    if tmp_path.exists():
        tmp_path.unlink()


def export_static_props(resolver: LayeredAssetResolver, cfg: PipelineConfig, name_filter: str | None, do_render: bool) -> list[dict[str, Any]]:
    OUT_PROPS_DIR.mkdir(parents=True, exist_ok=True)
    reports = []
    fo4_scale = 1.0 / 70.0

    for stem, rel_nif, mode in STATIC_PROP_SPECS:
        if name_filter and name_filter not in ("all", "props") and name_filter.lower() not in stem.lower():
            continue
        nif_path = resolver.resolve(rel_nif)
        if nif_path is None or not nif_path.is_file():
            print(f"[SKIP] {stem}: missing {rel_nif}", flush=True)
            continue

        t0 = time.perf_counter()
        _clear_scene()
        _enable_pynifly(str(PYNIFLY_DIR), str(V13_DATA))
        bpy.ops.import_scene.pynifly(
            filepath=str(nif_path),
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
            if excl or obj.type != "MESH" or not obj.data or len(obj.data.vertices) == 0:
                bpy.data.objects.remove(obj, do_unlink=True)
                continue
            mesh_objs.append(obj)

        if not mesh_objs:
            print(f"[WARN] {stem}: no mesh objects after filtering", flush=True)
            continue

        plans_by_shape, shapes_by_name, ordered_shapes = _build_plans_for_nif(nif_path, resolver, cfg, mode=mode)
        _apply_pbr_to_objects(mesh_objs, plans_by_shape, shapes_by_name, ordered_shapes, prefix=stem, mode=mode, max_texture_size=1024)

        all_pts = [obj.matrix_world @ v.co for obj in mesh_objs for v in obj.data.vertices]
        min_x = min(p.x for p in all_pts)
        max_x = max(p.x for p in all_pts)
        min_y = min(p.y for p in all_pts)
        max_y = max(p.y for p in all_pts)
        min_z = min(p.z for p in all_pts)
        cx, cy = (min_x + max_x) * 0.5, (min_y + max_y) * 0.5
        # Ground nicely at Z=0 (for ShadyS_Well align stone basin bottom at Z=0 so timber crank post embeds cleanly)
        ground_z = min_z
        if mode == "well":
            concrete_objs = [o for o in mesh_objs if "concrete" in o.name.lower()]
            if concrete_objs:
                c_zs = [(o.matrix_world @ v.co).z for o in concrete_objs for v in o.data.vertices]
                # Lift well stone basin so its lower rim embeds slightly (~6 cm) into earth while base sits flush at Y=0
                ground_z = min(c_zs) + 4.0
            elif min_z < -15.0:
                ground_z = 0.0
        offset = Vector((-cx, -cy, -ground_z))

        for obj in mesh_objs:
            mw = obj.matrix_world.copy()
            obj.parent = None
            obj.matrix_world = Matrix.Identity(4)
            obj.data.transform(Matrix.Scale(fo4_scale, 4) @ Matrix.Translation(offset) @ mw)
            obj.data.update()

        final_pts = [v.co for obj in mesh_objs for v in obj.data.vertices]
        sx = max(p.x for p in final_pts) - min(p.x for p in final_pts)
        sy = max(p.y for p in final_pts) - min(p.y for p in final_pts)
        sz = max(p.z for p in final_pts) - min(p.z for p in final_pts)

        out_glb = OUT_PROPS_DIR / f"{stem}.glb"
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

        if do_render and stem in ("V13_ArroyoWell", "V13_MortarPestle", "V13_VaseTall", "V13_SaguaroCactus01", "V13_Vault13SuitWorld", "V13_KhanEffigy"):
            diag = max(sx, sy, sz, 0.35)
            _render_preview_pair(
                PREVIEW_DIR / f"{stem}_preview.png",
                target_z=sz * 0.45,
                cam_dist=diag * 1.95,
                yaws_deg=(30.0, 210.0),
                elev_deg=24.0,
            )

        kb = out_glb.stat().st_size // 1024
        dt = time.perf_counter() - t0
        print(f"[props] OK {stem:22s} -> {out_glb.name} ({kb:4d} KB, {[round(sx,2), round(sy,2), round(sz,2)]} m, {dt:.1f}s)", flush=True)
        reports.append({"id": stem, "glb": str(out_glb), "kb": kb, "size_m": [round(sx, 2), round(sy, 2), round(sz, 2)]})
    return reports


def export_garments(resolver: LayeredAssetResolver, cfg: PipelineConfig, name_filter: str | None, do_render: bool) -> list[dict[str, Any]]:
    OUT_GARMENTS_DIR.mkdir(parents=True, exist_ok=True)
    reports = []

    for spec in GARMENT_SPECS:
        gid = spec["id"]
        if name_filter and name_filter not in ("all", "garments") and name_filter.lower() not in gid.lower():
            continue
        t0 = time.perf_counter()
        is_female = spec["gender"] == "female"
        base_blend = BASE_FEMALE_BLEND if is_female else BASE_MALE_BLEND
        base_body_name = "BaseFemaleBody:0" if is_female else "BaseMaleBody:0"

        bpy.ops.wm.open_mainfile(filepath=str(base_blend))
        arm = bpy.data.objects["HumanArmature"]
        body = bpy.data.objects[base_body_name]
        canon = {b.name.lower(): b.name for b in arm.data.bones}

        # Reset pose cleanly
        if arm.animation_data:
            arm.animation_data.action = None
        for pb in arm.pose.bones:
            pb.matrix_basis = Matrix.Identity(4)
        bpy.context.view_layer.update()

        _enable_pynifly(str(PYNIFLY_DIR), str(V13_DATA))
        base_suit_meshes: list[Any] = []
        overlay_meshes: list[Any] = []
        all_garment_meshes: list[Any] = []

        for l_idx, layer in enumerate(spec["layers"]):
            nif_path = resolver.resolve(layer["nif"])
            if nif_path is None or not nif_path.is_file():
                raise FileNotFoundError(f"Missing NIF for {gid}: {layer['nif']}")

            plans_by_shape, shapes_by_name, ordered_shapes = _build_plans_for_nif(
                nif_path, resolver, cfg, mode="default", bgsm_swaps=layer.get("bgsm_swaps")
            )
            before = set(bpy.data.objects)
            bpy.ops.import_scene.pynifly(
                filepath=str(nif_path),
                rename_bones=False,
                rename_bones_niftools=False,
                rotate_bones_pretty=False,
                blender_xf=False,
                import_animations=False,
                import_collisions=False,
            )
            new_objs = [o for o in bpy.data.objects if o not in before]
            include_filter = {s.lower() for s in layer["include_shapes"]} if layer.get("include_shapes") else None

            layer_meshes: list[Any] = []
            for o in list(new_objs):
                if o.type != "MESH" or not o.data or len(o.data.vertices) == 0:
                    bpy.data.objects.remove(o, do_unlink=True)
                    continue
                s_info = _match_shape_info(o.name, shapes_by_name, ordered_shapes, len(layer_meshes))
                if _is_embedded_body_shape(o.name, s_info):
                    bpy.data.objects.remove(o, do_unlink=True)
                    continue
                base_name = o.name.split(".")[0].lower()
                if include_filter is not None:
                    matched_inc = any(base_name == f or base_name.startswith(f + ":") for f in include_filter)
                    if not matched_inc:
                        bpy.data.objects.remove(o, do_unlink=True)
                        continue
                # Strip imported armature modifiers so we cleanly rebind to canonical HumanArmature
                for m in list(o.modifiers):
                    if m.type == "ARMATURE":
                        o.modifiers.remove(m)
                mw = o.matrix_world.copy()
                o.parent = None
                o.matrix_world = mw
                layer_meshes.append(o)

            _apply_pbr_to_objects(
                layer_meshes,
                plans_by_shape,
                shapes_by_name,
                ordered_shapes,
                prefix=f"{gid}_L{l_idx}",
                mode="default",
                max_texture_size=1024,
            )
            if layer.get("role") == "base_suit":
                base_suit_meshes.extend(layer_meshes)
            elif layer.get("role") == "armor_overlay":
                overlay_meshes.extend(layer_meshes)
            all_garment_meshes.extend(layer_meshes)

        if not all_garment_meshes:
            raise RuntimeError(f"No garment meshes survived for {gid}")

        pushed = 0
        if overlay_meshes and base_suit_meshes:
            pushed = _push_overlay_outside_base(overlay_meshes, base_suit_meshes, clearance=0.42)

        # For cut-off-sleeve outfits (e.g., Street_Warrior Road Warrior jacket), preserve the bare exposed arm skin
        # from the canonical BaseMaleBody/BaseFemaleBody so the character never has a floating hand!
        if spec.get("keep_exposed_body"):
            gverts = [gm.matrix_world @ v.co for gm in all_garment_meshes for v in gm.data.vertices]
            gpolys = []
            v_off = 0
            for gm in all_garment_meshes:
                for p in gm.data.polygons:
                    gpolys.append(tuple(vi + v_off for vi in p.vertices))
                v_off += len(gm.data.vertices)
            gtree = BVHTree.FromPolygons(gverts, gpolys)
            arm_skin = body.copy()
            arm_skin.data = body.data.copy()
            arm_skin.name = f"{gid}_ExposedSkin"
            bpy.context.collection.objects.link(arm_skin)
            bm = bmesh.new()
            bm.from_mesh(arm_skin.data)
            bm.faces.ensure_lookup_table()
            bm.normal_update()
            mw_b = arm_skin.matrix_world
            nmat_b = mw_b.to_3x3()
            to_del = []
            for f in bm.faces:
                c = mw_b @ f.calc_center_median()
                n = (nmat_b @ f.normal).normalized()
                # Keep ONLY exposed right-arm skin (in FO4 Z-up facing -Y, character's right arm is +X, above hip z > 72)
                is_right_arm = c.x > 15.0 and c.z > 72.0
                if not is_right_arm:
                    to_del.append(f)
                    continue
                hit = gtree.ray_cast(c - n * 0.35, n, 6.0)[0] is not None
                if hit:
                    to_del.append(f)
            if to_del:
                bmesh.ops.delete(bm, geom=to_del, context="FACES")
            orphans = [v for v in bm.verts if not v.link_faces]
            if orphans:
                bmesh.ops.delete(bm, geom=orphans, context="VERTS")
            bm.to_mesh(arm_skin.data)
            bm.free()
            arm_skin.data.update()
            for m in list(arm_skin.modifiers):
                if m.type == "ARMATURE":
                    arm_skin.modifiers.remove(m)
            arm_skin.parent = None
            if len(arm_skin.data.polygons) > 0:
                all_garment_meshes.append(arm_skin)
            else:
                bpy.data.objects.remove(arm_skin, do_unlink=True)

        # Join into one clean multi-material mesh object bound to HumanArmature
        bpy.ops.object.select_all(action="DESELECT")
        for gm in all_garment_meshes:
            gm.select_set(True)
        bpy.context.view_layer.objects.active = all_garment_meshes[0]
        if len(all_garment_meshes) > 1:
            bpy.ops.object.join()
        garment = bpy.context.view_layer.objects.active
        garment.name = gid
        garment.data.name = gid

        w_stats = _clean_and_remap_weights(garment, body, arm, canon)
        garment.parent = arm
        mod = garment.modifiers.new("Armature", "ARMATURE")
        mod.object = arm
        bpy.context.view_layer.update()

        # Export isolated modular garment + 144-bone HumanArmature
        bpy.ops.object.select_all(action="DESELECT")
        garment.select_set(True)
        arm.select_set(True)
        bpy.context.view_layer.objects.active = arm

        out_glb = OUT_GARMENTS_DIR / f"{gid}.glb"
        bpy.ops.export_scene.gltf(
            filepath=str(out_glb),
            export_format="GLB",
            use_selection=True,
            export_apply=False,
            export_yup=True,
            export_skins=True,
            export_def_bones=False,
            export_animations=False,
            export_morph=False,
            export_materials="EXPORT",
            export_image_format="WEBP",
            export_image_quality=88,
        )

        if do_render:
            # Hide base torso/legs body mesh (leaving head + hands visible!) exactly as Godot runtime does
            body.hide_render = True
            body.hide_viewport = True
            _render_preview_pair(
                PREVIEW_DIR / f"{gid}_preview.png",
                target_z=68.0,
                cam_dist=185.0,
                yaws_deg=(18.0, 168.0),
                elev_deg=10.0,
            )

        kb = out_glb.stat().st_size // 1024
        dt = time.perf_counter() - t0
        print(
            f"[garments] OK {gid:26s} -> {out_glb.name} ({kb:4d} KB, v={len(garment.data.vertices)}, "
            f"bones={w_stats['bones']}, unw={w_stats['unweighted']}, pushed={pushed}, {dt:.1f}s)",
            flush=True,
        )
        reports.append(
            {
                "id": gid,
                "glb": str(out_glb),
                "kb": kb,
                "verts": len(garment.data.vertices),
                "bones": w_stats["bones"],
                "unweighted": w_stats["unweighted"],
                "overlay_pushed": pushed,
            }
        )
    return reports


def main() -> int:
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument("--only", type=str, default="all", help="props | garments | all | substring")
    ap.add_argument("--render", action="store_true", help="Render EEVEE verification previews")
    args = ap.parse_args(argv)

    WORK_ROOT.mkdir(parents=True, exist_ok=True)
    PBR_TEX_DIR.mkdir(parents=True, exist_ok=True)
    FO4_FALLBACK_DIR.mkdir(parents=True, exist_ok=True)

    cfg = PipelineConfig.load(PIPELINE_SRC / "config" / "pipeline_config.json")
    resolver = LayeredAssetResolver()

    summary: dict[str, Any] = {"props": [], "garments": []}
    if args.only in ("all", "props") or any(args.only.lower() in s[0].lower() for s in STATIC_PROP_SPECS):
        summary["props"] = export_static_props(resolver, cfg, args.only, args.render)
    if args.only in ("all", "garments") or any(args.only.lower() in g["id"].lower() for g in GARMENT_SPECS):
        summary["garments"] = export_garments(resolver, cfg, args.only, args.render)

    (WORK_ROOT / "export_summary.json").write_text(json.dumps(summary, indent=2), encoding="utf-8")
    print(f"\n[vault13] DONE: {len(summary['props'])} props + {len(summary['garments'])} garments exported.", flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
