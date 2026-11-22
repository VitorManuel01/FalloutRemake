"""Arroyo Polish Asset Pipeline (Blender 5.2 -> Godot 4 GLB & PBR Terrain V2).

Strictly sources assets from:
  1) Fallout: Vault 13 Final Build (D:\\FalloutRemakeAssets\\Mods\\Vault13_FinalBuild\\v13final\\Data)
  2) Fallout 4 Base / DLC / Fallout34 / FalloutNV34 / F34_ClassicOutfits BA2s inside
     D:\\SteamLibrary\\steamapps\\common\\Fallout 4\\Data
  3) Existing FalloutRemake character GLBs (Cameron.glb, PresetFemale1.glb) for garment derivation.
NEVER reads from Fallout New Vegas\\Data and NEVER overwrites pre-existing Assets/ files.

Outputs (all brand-new paths):
  - Assets/Arroyo/Overhaul/TerrainV2/ArroyoV2_{Desert,Path,Garden,Rocky,Chasm}_{albedo,normal,orm}.png
  - Assets/Characters/Garments/ArroyoCameronOutfit_Male.glb
  - Assets/Characters/Garments/ArroyoCameronPantsTop_Female.glb
  - Assets/Characters/Garments/ArroyoRobe_Male.glb
  - Assets/Characters/Garments/ArroyoRobe_Female.glb
  - Assets/Arroyo/Overhaul/ArroyoCaveWaterfall.glb
  - Assets/Arroyo/Overhaul/ArroyoCaveBeacon.glb
  - work/arroyo_polish_pipeline/previews/*.png

Usage:
  "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b --factory-startup --python tools/Export-ArroyoPolishAssets.py -- [--only all|terrain|garments|waterfall] [--render]
"""
from __future__ import annotations

import argparse
import json
import math
import sys
import time
from pathlib import Path
from typing import Any

import bmesh
import bpy
import numpy as np
from mathutils import Euler, Matrix, Vector
from mathutils.bvhtree import BVHTree

PROJECT_ROOT = Path(__file__).resolve().parent.parent
WORK_ROOT = PROJECT_ROOT / "work" / "arroyo_polish_pipeline"
BA2_CACHE = WORK_ROOT / "ba2_cache"
PBR_TEX_DIR = WORK_ROOT / "pbr_textures"
PREVIEW_DIR = WORK_ROOT / "previews"

V13_DATA = Path(r"D:\FalloutRemakeAssets\Mods\Vault13_FinalBuild\v13final\Data")
FO4_DATA = Path(r"D:\SteamLibrary\steamapps\common\Fallout 4\Data")
PIPELINE_SRC = Path(r"C:\Users\VITOR\.gemini\antigravity\worktrees\FalloutAssetPipeline\prl04_village_ui_audio")
PYNIFLY_DIR = Path(r"C:\Users\VITOR\AppData\Roaming\Blender Foundation\Blender\5.2\scripts\addons\io_scene_nifly")

BASE_MALE_BLEND = Path(r"D:\FalloutRemakeAssets\Characters\BaseHumanMale\BaseHumanMale.blend")
BASE_FEMALE_BLEND = Path(r"D:\FalloutRemakeAssets\Characters\BaseHumanFemale\BaseHumanFemale.blend")
CAMERON_GLB = PROJECT_ROOT / "Assets" / "Characters" / "Cameron.glb"
PRESET_FEMALE_GLB = PROJECT_ROOT / "Assets" / "Characters" / "ChosenOne" / "PresetFemale1.glb"

OUT_TERRAIN_DIR = PROJECT_ROOT / "Assets" / "Arroyo" / "Overhaul" / "TerrainV2"
OUT_GARMENTS_DIR = PROJECT_ROOT / "Assets" / "Characters" / "Garments"
OUT_OVERHAUL_DIR = PROJECT_ROOT / "Assets" / "Arroyo" / "Overhaul"

if str(PIPELINE_SRC) not in sys.path:
    sys.path.insert(0, str(PIPELINE_SRC))

from src.archive.ba2_extractor import extract_ba2_entry_bytes, read_ba2_index  # noqa: E402
from src.blender.worker_convert_nif import (  # noqa: E402
    _enable_pynifly,
    _load_or_find_image,
    _rebuild_material_as_gltf_pbr,
)
from src.config_loader import PipelineConfig  # noqa: E402
from src.discovery.bgsm_parser import parse_material_bytes  # noqa: E402
from src.discovery.nif_scanner import scan_nif  # noqa: E402
from src.materials.pbr_converter import build_pbr_material_plan  # noqa: E402

BA2_ORDER = [
    "F34_ClassicOutfits - Main.ba2",
    "F34_ClassicOutfits - Textures.ba2",
    "Fallout4 - Materials.ba2",
    "Fallout4 - Meshes.ba2",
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
    "FalloutNV34 - Main.ba2",
    "FalloutNV34_2 - Main.ba2",
    "FalloutNV34 - Textures.ba2",
    "FalloutNV34_2 - Textures.ba2",
    "FalloutNV34_3 - Textures.ba2",
    "FalloutNV34_4 - Textures.ba2",
    "FalloutNV34_5 - Textures.ba2",
]


def _norm_rel(path: str) -> str:
    p = path.strip().replace("\\", "/").lstrip("/")
    while p.lower().startswith("data/"):
        p = p[5:]
    return p


class MultiBa2Resolver:
    def __init__(self) -> None:
        self._indices: dict[str, dict[str, Any]] = {}

    def _get_index(self, ba2_name: str) -> dict[str, Any]:
        if ba2_name not in self._indices:
            p = FO4_DATA / ba2_name
            if not p.is_file():
                self._indices[ba2_name] = {}
            else:
                raw = read_ba2_index(p)
                self._indices[ba2_name] = {k.replace("\\", "/").lower(): v for k, v in raw.items()}
        return self._indices[ba2_name]

    def resolve(self, rel_path: str) -> Path | None:
        rel = _norm_rel(rel_path)
        key = rel.lower()
        # 1. Vault 13 loose files first
        v13 = V13_DATA / rel
        if v13.is_file():
            return v13
        # 2. Local cache
        cached = BA2_CACHE / rel
        if cached.is_file():
            return cached
        # 3. Existing overhaul cache
        ov_cached = PROJECT_ROOT / "work" / "arroyo_overhaul_pipeline" / "fo4_extracted" / rel
        if ov_cached.is_file():
            return ov_cached
        # 4. FO4 & FO4-mod BA2s
        for ba2_name in BA2_ORDER:
            idx = self._get_index(ba2_name)
            entry = idx.get(key)
            if entry is not None:
                cached.parent.mkdir(parents=True, exist_ok=True)
                cached.write_bytes(extract_ba2_entry_bytes(entry))
                return cached
        return None


def _clear_scene_keep_addons() -> None:
    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    for col in (bpy.data.meshes, bpy.data.materials, bpy.data.images, bpy.data.armatures, bpy.data.actions, bpy.data.lights, bpy.data.cameras):
        for item in list(col):
            if item.users == 0:
                col.remove(item)


def _load_rgba_array(path: Path, size: int) -> np.ndarray:
    im = bpy.data.images.load(str(path), check_existing=False)
    if im.size[0] != size or im.size[1] != size:
        im.scale(size, size)
    arr = np.array(im.pixels[:], dtype=np.float32).reshape((size, size, 4))
    bpy.data.images.remove(im)
    return arr


def _save_rgba_png(arr: np.ndarray, out_path: Path, is_data: bool = False) -> None:
    h, w, _ = arr.shape
    out_path.parent.mkdir(parents=True, exist_ok=True)
    im = bpy.data.images.new(out_path.stem, w, h, alpha=False)
    if is_data:
        im.colorspace_settings.name = "Non-Color"
    rgba = np.ones((h, w, 4), dtype=np.float32)
    rgba[:, :, :3] = np.clip(arr[:, :, :3], 0.0, 1.0)
    im.pixels.foreach_set(rgba.ravel())
    im.filepath_raw = str(out_path)
    im.file_format = "PNG"
    im.save()
    bpy.data.images.remove(im)


# ==============================================================================
# 1. TERRAIN V2 (Vault 13 4K California Desert PBR -> 1024px Seamless PBR+Height)
# ==============================================================================
def export_terrain_v2() -> list[dict[str, Any]]:
    print("\n=== [1/3] Exporting Vault 13 Arroyo Terrain V2 (1024px Seamless PBR+Height) ===", flush=True)
    OUT_TERRAIN_DIR.mkdir(parents=True, exist_ok=True)
    v13_g = V13_DATA / "Textures" / "FalloutVault13" / "Landscape" / "Ground"
    size = 1024

    # (stem, primary_base, optional_secondary_blend, blend_weight, albedo_tint, rough_bias)
    specs = [
        ("ArroyoV2_Desert", "DesertSoilHard", "DesertSoilCracked", 0.24, (1.03, 0.99, 0.93), 0.02),
        ("ArroyoV2_Path",   "DesertSoilCracked", "DesertSoilArid", 0.20, (1.09, 1.05, 0.98), -0.02),
        ("ArroyoV2_Garden", "TemperateSoilFertile", None, 0.0, (0.94, 0.90, 0.85), -0.04),
        ("ArroyoV2_Rocky",  "DesertSoilGravel", "DesertSoilRocky", 0.25, (1.02, 0.98, 0.92), 0.00),
        ("ArroyoV2_Chasm",  "BlastedMudCrusted", "MountainGroundRocky", 0.20, (0.96, 0.91, 0.85), 0.04),
    ]

    reports = []
    for stem, base_name, blend_name, blend_w, tint, rough_bias in specs:
        t0 = time.perf_counter()
        d = _load_rgba_array(v13_g / f"{base_name}_d.dds", size)
        n = _load_rgba_array(v13_g / f"{base_name}_n.dds", size)
        s = _load_rgba_array(v13_g / f"{base_name}_s.dds", size)

        if blend_name and blend_w > 0.0:
            d2 = _load_rgba_array(v13_g / f"{blend_name}_d.dds", size)
            n2 = _load_rgba_array(v13_g / f"{blend_name}_n.dds", size)
            s2 = _load_rgba_array(v13_g / f"{blend_name}_s.dds", size)
            d = d * (1.0 - blend_w) + d2 * blend_w
            n = n * (1.0 - blend_w) + n2 * blend_w
            s = s * (1.0 - blend_w) + s2 * blend_w

        # Mild natural desert warmth without crushing contrast
        albedo = np.clip(d[:, :, :3] * np.array(tint, dtype=np.float32), 0.0, 1.0)

        # DirectX normal -> OpenGL normal (flip Y/green channel, reconstruct valid unit Z)
        nx = n[:, :, 0] * 2.0 - 1.0
        ny = (1.0 - n[:, :, 1]) * 2.0 - 1.0
        nz = np.sqrt(np.clip(1.0 - nx * nx - ny * ny, 0.01, 1.0))
        norm_gl = np.stack([nx * 0.5 + 0.5, ny * 0.5 + 0.5, nz * 0.5 + 0.5], axis=-1)

        # ORM: R=micro-AO, G=Roughness, B=Height (for crisp height-splat blending in shader)
        luma = albedo[:, :, 0] * 0.299 + albedo[:, :, 1] * 0.587 + albedo[:, :, 2] * 0.114
        luma_mean = float(np.mean(luma))
        luma_std = max(0.05, float(np.std(luma)))
        height = np.clip(0.5 + (luma - luma_mean) / (luma_std * 3.2), 0.05, 0.95)
        ao = np.clip(0.72 + 0.28 * height, 0.52, 1.0)
        # FO4 _s.dds stores Gloss in R (or G); convert to dry arid roughness [0.70..0.95]
        gloss = s[:, :, 0]
        rough = np.clip(0.94 - gloss * 0.34 + rough_bias, 0.68, 0.96)
        orm = np.stack([ao, rough, height], axis=-1)

        _save_rgba_png(albedo, OUT_TERRAIN_DIR / f"{stem}_albedo.png", is_data=False)
        _save_rgba_png(norm_gl, OUT_TERRAIN_DIR / f"{stem}_normal.png", is_data=True)
        _save_rgba_png(orm, OUT_TERRAIN_DIR / f"{stem}_orm.png", is_data=True)
        dt = time.perf_counter() - t0
        print(f"  [terrain] OK {stem:18s} <- {base_name} ({dt:.1f}s)", flush=True)
        reports.append({"stem": stem, "source": base_name, "blend": blend_name})
    return reports


# ==============================================================================
# SHARED GARMENT SKINNING & STUDIO RENDER HELPERS
# ==============================================================================
def _sample_body_weights_bvh(co: Vector, body_obj: Any, body_bvh: BVHTree, body_canon_groups: list[list[tuple[str, float]]]) -> dict[str, float]:
    _, _, fi, _ = body_bvh.find_nearest(co)
    if fi is None:
        return {"Pelvis": 1.0}
    poly = body_obj.data.polygons[fi]
    best_vi = min(poly.vertices, key=lambda vi: (body_obj.data.vertices[vi].co - co).length_squared)
    wmap = dict(body_canon_groups[best_vi])
    return wmap if wmap else {"Pelvis": 1.0}


def _clean_and_remap_weights(garment_obj: Any, body_obj: Any, canon: dict[str, str], force_bvh: bool = False) -> dict[str, int]:
    for g in list(garment_obj.vertex_groups):
        if g.name.startswith("FO4 Seg"):
            garment_obj.vertex_groups.remove(g)

    if force_bvh:
        for g in list(garment_obj.vertex_groups):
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
    needs_bvh = force_bvh or bool(non_canon_idxs) or any(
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


def _push_outside_body(garment_obj: Any, body_obj: Any, clearance: float = 0.45, max_dist: float = 3.2) -> int:
    mw_b = body_obj.matrix_world
    bverts = [mw_b @ v.co for v in body_obj.data.vertices]
    bpolys = [tuple(p.vertices) for p in body_obj.data.polygons]
    tree = BVHTree.FromPolygons(bverts, bpolys)
    mw = garment_obj.matrix_world
    inv_mw = mw.inverted()
    pushed = 0
    for v in garment_obj.data.vertices:
        wp = mw @ v.co
        loc, nrm, _, dist = tree.find_nearest(wp)
        if loc is None or nrm is None:
            continue
        signed = (wp - loc).dot(nrm)
        if dist < max_dist and signed < clearance:
            v.co = inv_mw @ (loc + nrm * clearance)
            pushed += 1
    garment_obj.data.update()
    return pushed


def _render_preview_pair(
    out_png: Path,
    target_z: float,
    cam_dist: float,
    yaws_deg: tuple[float, float] = (20.0, 165.0),
    elev_deg: float = 12.0,
) -> None:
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

    world = bpy.data.worlds.new("PolishPreviewWorld")
    world.use_nodes = True
    wn = world.node_tree.nodes
    wn.clear()
    bg = wn.new("ShaderNodeBackground")
    wo = wn.new("ShaderNodeOutputWorld")
    bg.inputs[0].default_value = (0.30, 0.32, 0.35, 1.0)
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
        arr = np.array(img.pixels[:], dtype=np.float32).reshape((cell, cell, 4))
        bpy.data.images.remove(img)
        strips.append(arr)

    combined = np.concatenate(strips, axis=1)
    out = bpy.data.images.new(out_png.stem, cell * len(strips), cell, alpha=False)
    out.pixels.foreach_set(combined.ravel())
    out.filepath_raw = str(out_png)
    out.file_format = "PNG"
    out.save()
    bpy.data.images.remove(out)
    if tmp_path.exists():
        tmp_path.unlink()


def _export_skinned_garment(garment: Any, arm: Any, out_glb: Path) -> None:
    out_glb.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    objs = garment if isinstance(garment, (list, tuple)) else [garment]
    for g in objs:
        g.select_set(True)
    arm.select_set(True)
    bpy.context.view_layer.objects.active = arm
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


def _strip_imported_armature(obj: Any) -> None:
    for m in list(obj.modifiers):
        if m.type == "ARMATURE":
            obj.modifiers.remove(m)
    mw = obj.matrix_world.copy()
    obj.parent = None
    obj.matrix_world = Matrix.Identity(4)
    obj.data.transform(mw)
    obj.data.update()


def _keep_mesh_islands_by_predicate(obj: Any, keep_fn) -> tuple[int, int]:
    """Splits vertex connected components and deletes faces of islands that fail keep_fn(verts_world)."""
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    mw = obj.matrix_world
    visited = set()
    to_delete_verts = []
    kept_islands = 0
    dropped_islands = 0
    for v in bm.verts:
        if v.index in visited:
            continue
        comp = []
        stack = [v]
        visited.add(v.index)
        while stack:
            cur = stack.pop()
            comp.append(cur)
            for e in cur.link_edges:
                nb = e.other_vert(cur)
                if nb.index not in visited:
                    visited.add(nb.index)
                    stack.append(nb)
        pts = [mw @ cv.co for cv in comp]
        if keep_fn(pts):
            kept_islands += 1
        else:
            dropped_islands += 1
            to_delete_verts.extend(comp)
    if to_delete_verts:
        bmesh.ops.delete(bm, geom=to_delete_verts, context="VERTS")
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    return kept_islands, dropped_islands


# ==============================================================================
# 2. GARMENTS (Items 2 & 3: Cameron Male/Female + Hooded Burlap Monk Robe M/F)
# ==============================================================================
def _export_cameron_male_garment(do_render: bool) -> dict[str, Any]:
    t0 = time.perf_counter()
    gid = "ArroyoCameronOutfit_Male"
    bpy.ops.wm.open_mainfile(filepath=str(BASE_MALE_BLEND))
    arm = bpy.data.objects["HumanArmature"]
    body = bpy.data.objects["BaseMaleBody:0"]
    canon = {b.name.lower(): b.name for b in arm.data.bones}
    if arm.animation_data:
        arm.animation_data.action = None
    for pb in arm.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
    bpy.context.view_layer.update()

    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=str(CAMERON_GLB))
    imported = [o for o in bpy.data.objects if o not in before]

    keep_meshes = []
    cam_body = None
    for o in list(imported):
        if o.type == "MESH" and (o.name.startswith("Arroyo_TribalStrap_Single") or o.name.startswith("Arroyo_WarboyTrousers")):
            _strip_imported_armature(o)
            keep_meshes.append(o)
        elif o.type == "MESH" and o.name.startswith("BaseMaleBody"):
            # Cameron's BaseMaleBody has complete bare feet (z=0.59) and full wrists (|x|=37.94), whereas
            # PresetMale* BaseMaleBody meshes were trimmed at z=24.8 and |x|=33.9 for Wildman boots/bracers!
            _strip_imported_armature(o)
            cam_body = o
        else:
            bpy.data.objects.remove(o, do_unlink=True)

    # Trim any stray floating artifact vertices above Z=88 on WarboyTrousers
    for o in keep_meshes:
        if "WarboyTrousers" in o.name:
            _keep_mesh_islands_by_predicate(o, lambda pts: max(p.z for p in pts) < 89.0)

    bpy.ops.object.select_all(action="DESELECT")
    for o in keep_meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = keep_meshes[0]
    if len(keep_meshes) > 1:
        bpy.ops.object.join()
    garment = bpy.context.view_layer.objects.active
    garment.name = gid
    garment.data.name = gid

    ref_body = cam_body if cam_body is not None else body
    pushed = _push_outside_body(garment, ref_body, clearance=0.40, max_dist=3.0)
    w_stats = _clean_and_remap_weights(garment, body, canon)
    garment.parent = arm
    mod = garment.modifiers.new("Armature", "ARMATURE")
    mod.object = arm

    export_list = [garment]
    if cam_body is not None:
        cam_body.name = "ReplacementBody_Male"
        cam_body.data.name = "ReplacementBody_Male"
        _clean_and_remap_weights(cam_body, body, canon)
        cam_body.parent = arm
        bmod = cam_body.modifiers.new("Armature", "ARMATURE")
        bmod.object = arm
        export_list.append(cam_body)
    bpy.context.view_layer.update()

    out_glb = OUT_GARMENTS_DIR / f"{gid}.glb"
    _export_skinned_garment(export_list, arm, out_glb)

    if do_render:
        body.hide_render = True
        body.hide_viewport = True
        _render_preview_pair(PREVIEW_DIR / f"{gid}_preview.png", target_z=64.0, cam_dist=185.0)

    kb = out_glb.stat().st_size // 1024
    print(f"  [garment] OK {gid:30s} -> {out_glb.name} ({kb} KB, v={len(garment.data.vertices)}, bones={w_stats['bones']}, pushed={pushed}, {time.perf_counter()-t0:.1f}s)", flush=True)
    return {"id": gid, "kb": kb, "verts": len(garment.data.vertices)}


def _export_cameron_female_garment(do_render: bool) -> dict[str, Any]:
    t0 = time.perf_counter()
    gid = "ArroyoCameronPantsTop_Female"
    bpy.ops.wm.open_mainfile(filepath=str(BASE_FEMALE_BLEND))
    arm = bpy.data.objects["HumanArmature"]
    body = bpy.data.objects["BaseFemaleBody:0"]
    canon = {b.name.lower(): b.name for b in arm.data.bones}
    if arm.animation_data:
        arm.animation_data.action = None
    for pb in arm.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
    bpy.context.view_layer.update()

    # 1) Grab existing female tribal top + sandals + arm wraps from PresetFemale1.glb (strip skirt & shin wraps!)
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=str(PRESET_FEMALE_GLB))
    imp_f = [o for o in bpy.data.objects if o not in before]
    top_obj = None
    for o in list(imp_f):
        if o.type == "MESH" and o.name.startswith("ArroyoF_Wildman"):
            _strip_imported_armature(o)
            top_obj = o
        else:
            bpy.data.objects.remove(o, do_unlink=True)
    if top_obj is None:
        raise RuntimeError("Missing ArroyoF_Wildman in PresetFemale1.glb")

    # Keep tribal top (z_min >= 88), ALL wrist/forearm wraps (|X| >= 24.0 so zero wrist cut!), and sandals (z_max <= 17.6);
    # drop ONLY the old loincloth/skirt, waist cords & shin wraps!
    kept_i, dropped_i = _keep_mesh_islands_by_predicate(
        top_obj,
        lambda pts: (
            max(p.z for p in pts) <= 17.6
            or max(abs(p.x) for p in pts) >= 24.0
            or min(p.z for p in pts) >= 88.0
        ),
    )

    # 2) Grab Cameron's WarboyTrousers and fit cleanly to female hips/legs!
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=str(CAMERON_GLB))
    imp_c = [o for o in bpy.data.objects if o not in before]
    pants_obj = None
    for o in list(imp_c):
        if o.type == "MESH" and o.name.startswith("Arroyo_WarboyTrousers"):
            _strip_imported_armature(o)
            pants_obj = o
        else:
            bpy.data.objects.remove(o, do_unlink=True)
    if pants_obj is None:
        raise RuntimeError("Missing Arroyo_WarboyTrousers in Cameron.glb")

    # Keep only trousers (drop stray upper islands z_max >= 89)
    _keep_mesh_islands_by_predicate(pants_obj, lambda pts: max(p.z for p in pts) < 89.0)

    # Match male trousers silhouette cleanly to female pelvis/thighs/waist proportions before BVH clearance push
    f_pts = [v.co for v in body.data.vertices if 18.0 <= v.co.z <= 82.0]
    p_pts = [v.co for v in pants_obj.data.vertices]
    f_cx = sum(p.x for p in f_pts) / len(f_pts)
    f_cy = sum(p.y for p in f_pts) / len(f_pts)
    p_cx = sum(p.x for p in p_pts) / len(p_pts)
    p_cy = sum(p.y for p in p_pts) / len(p_pts)

    for v in pants_obj.data.vertices:
        z = v.co.z
        # Give comfortable clearance around female hips & front thighs so zero skin pokes through!
        sx = 0.99 if z > 58.0 else 0.98
        sy = 1.06 if 40.0 <= z <= 78.0 else 1.02
        sz = 0.99
        v.co.x = (v.co.x - p_cx) * sx + f_cx
        v.co.y = (v.co.y - p_cy) * sy + f_cy
        v.co.z = v.co.z * sz
    pants_obj.data.update()

    pushed_pants = _push_outside_body(pants_obj, body, clearance=0.90, max_dist=6.0)
    pushed_pants += _push_outside_body(pants_obj, body, clearance=0.85, max_dist=5.0)
    # Re-transfer female skeleton weights cleanly onto fitted pants
    _clean_and_remap_weights(pants_obj, body, canon, force_bvh=True)
    _clean_and_remap_weights(top_obj, body, canon, force_bvh=False)

    bpy.ops.object.select_all(action="DESELECT")
    top_obj.select_set(True)
    pants_obj.select_set(True)
    bpy.context.view_layer.objects.active = top_obj
    bpy.ops.object.join()
    garment = bpy.context.view_layer.objects.active
    garment.name = gid
    garment.data.name = gid
    w_stats = _clean_and_remap_weights(garment, body, canon, force_bvh=False)

    garment.parent = arm
    mod = garment.modifiers.new("Armature", "ARMATURE")
    mod.object = arm
    bpy.context.view_layer.update()

    out_glb = OUT_GARMENTS_DIR / f"{gid}.glb"
    _export_skinned_garment(garment, arm, out_glb)

    if do_render:
        body.hide_render = False
        body.hide_viewport = False
        _render_preview_pair(PREVIEW_DIR / f"{gid}_preview.png", target_z=68.0, cam_dist=185.0)

    kb = out_glb.stat().st_size // 1024
    print(f"  [garment] OK {gid:30s} -> {out_glb.name} ({kb} KB, v={len(garment.data.vertices)}, topIslands={kept_i}/drop={dropped_i}, pushed={pushed_pants}, {time.perf_counter()-t0:.1f}s)", flush=True)
    return {"id": gid, "kb": kb, "verts": len(garment.data.vertices)}


def _grade_burlap_robe_albedo(src_png: Path, dst_png: Path) -> Path:
    """Weather and color-grade OasisDruid robe textures into classic Fallout 2 coarse dark-brown burlap (Image 2)."""
    im = bpy.data.images.load(str(src_png), check_existing=False)
    w, h = im.size[0], im.size[1]
    arr = np.array(im.pixels[:], dtype=np.float32).reshape((h, w, 4))
    bpy.data.images.remove(im)

    rgb = arr[:, :, :3]
    luma = rgb[:, :, 0] * 0.299 + rgb[:, :, 1] * 0.587 + rgb[:, :, 2] * 0.114
    # Desaturate any pale/greenish Oasis dye and shift into deep weathered raw burlap brown
    desat = np.stack([luma, luma, luma], axis=-1)
    mixed = desat * 0.58 + rgb * 0.42
    # Warm earthy burlap tint + punchy cloth crease contrast
    burlap_tint = np.array([0.82, 0.62, 0.39], dtype=np.float32)
    graded = np.power(np.clip(mixed, 0.0, 1.0), 1.18) * burlap_tint
    # Lift mid-highlights gently so weave texture pops cleanly under isometric sun
    graded = np.clip(graded * 1.12, 0.015, 0.92)

    out = bpy.data.images.new(dst_png.stem, w, h, alpha=False)
    rgba = np.ones((h, w, 4), dtype=np.float32)
    rgba[:, :, :3] = graded
    out.pixels.foreach_set(rgba.ravel())
    out.filepath_raw = str(dst_png)
    out.file_format = "PNG"
    out.save()
    bpy.data.images.remove(out)
    return dst_png


def _apply_nif_pbr(
    mesh_objs: list[Any],
    nif_path: Path,
    resolver: MultiBa2Resolver,
    cfg: PipelineConfig,
    prefix: str,
    burlap_grade: bool = False,
) -> None:
    report = scan_nif(nif_path)
    ordered_shapes = list(report.shapes)

    plans_by_shape: dict[str, dict[str, Any]] = {}
    for shape in ordered_shapes:
        raw_bgsm = _norm_rel(getattr(shape, "shader_name_raw", None) or getattr(shape, "shader_name_normalized", "") or "")
        bgsm = None
        if raw_bgsm.endswith((".bgsm", ".bgem")):
            bp = resolver.resolve(raw_bgsm) or resolver.resolve("materials/" + raw_bgsm)
            if bp is not None and bp.is_file():
                try:
                    bgsm = parse_material_bytes(bp.read_bytes(), raw_bgsm)
                except Exception as ex:
                    print(f"[WARN] BGSM parse failed {raw_bgsm}: {ex}", flush=True)

        tex_sources: dict[str, str] = {}
        if bgsm is not None:
            for slot, rel in (bgsm.textures_normalized or {}).items():
                if rel:
                    tex_sources[slot] = rel
        for slot, rel in (getattr(shape, "embedded_textures_normalized", None) or {}).items():
            if rel and slot not in tex_sources:
                tex_sources[slot] = rel

        resolved_tex: dict[str, str] = {}
        for slot, rel in tex_sources.items():
            norm = _norm_rel(rel)
            tp = resolver.resolve(norm) or resolver.resolve("textures/" + norm)
            if tp is not None and tp.is_file():
                resolved_tex[slot] = str(tp)

        plan_obj = build_pbr_material_plan(shape, bgsm, resolved_tex, cfg)
        pdict = plan_obj.to_dict()
        if burlap_grade and pdict.get("diffuse_texture_path") and Path(pdict["diffuse_texture_path"]).is_file():
            graded_path = PBR_TEX_DIR / f"{prefix}_{Path(pdict['diffuse_texture_path']).stem}_burlap.png"
            _grade_burlap_robe_albedo(Path(pdict["diffuse_texture_path"]), graded_path)
            pdict["diffuse_texture_path"] = str(graded_path)
            pdict["fallback_roughness_factor"] = 0.88
            pdict["double_sided"] = True
        plans_by_shape[shape.name.lower()] = pdict

    orm_cache: dict[str, Any] = {}
    norm_cache: dict[str, Any] = {}
    for idx, obj in enumerate(mesh_objs):
        nm = obj.name.split(".")[0].lower()
        plan = plans_by_shape.get(nm)
        if plan is None:
            for k, p in plans_by_shape.items():
                if k in nm or nm in k:
                    plan = p
                    break
        if plan is None and idx < len(ordered_shapes):
            plan = plans_by_shape.get(ordered_shapes[idx].name.lower())
        if plan is None and plans_by_shape:
            plan = next(iter(plans_by_shape.values()))
        if plan is None:
            continue
        mat = bpy.data.materials.new(name=f"{prefix}_{idx}_{obj.name.split('.')[0]}")
        mat.use_nodes = True
        obj.data.materials.clear()
        obj.data.materials.append(mat)
        _rebuild_material_as_gltf_pbr(
            mat=mat,
            plan=plan,
            temp_dir=str(PBR_TEX_DIR),
            orm_cache=orm_cache,
            norm_cache=norm_cache,
            max_texture_size=1024,
        )
        if plan.get("double_sided"):
            mat.use_backface_culling = False


def _export_monk_robe_garment(resolver: MultiBa2Resolver, cfg: PipelineConfig, is_female: bool, do_render: bool) -> dict[str, Any]:
    t0 = time.perf_counter()
    gid = "ArroyoRobe_Female" if is_female else "ArroyoRobe_Male"
    base_blend = BASE_FEMALE_BLEND if is_female else BASE_MALE_BLEND
    body_name = "BaseFemaleBody:0" if is_female else "BaseMaleBody:0"

    bpy.ops.wm.open_mainfile(filepath=str(base_blend))
    arm = bpy.data.objects["HumanArmature"]
    body = bpy.data.objects[body_name]
    canon = {b.name.lower(): b.name for b in arm.data.bones}
    if arm.animation_data:
        arm.animation_data.action = None
    for pb in arm.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
    bpy.context.view_layer.update()

    _enable_pynifly(str(PYNIFLY_DIR), str(BA2_CACHE))

    robe_nif_rel = "Meshes/CapitalWasteland/Clothes/OasisVillager/OasisDruidF.nif" if is_female else "Meshes/CapitalWasteland/Clothes/OasisVillager/OasisDruidM.nif"
    hood_nif_rel = "Meshes/CapitalWasteland/Clothes/OasisVillager/HoodF.nif" if is_female else "Meshes/CapitalWasteland/Clothes/OasisVillager/HoodM.nif"

    robe_parts = []
    for tag, rel in [("robe", robe_nif_rel), ("hood", hood_nif_rel)]:
        nif_path = resolver.resolve(rel)
        if nif_path is None:
            raise FileNotFoundError(f"Missing NIF for {gid}: {rel}")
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
        layer_meshes = []
        for o in list(new_objs):
            if o.type != "MESH" or not o.data or len(o.data.vertices) == 0:
                bpy.data.objects.remove(o, do_unlink=True)
                continue
            nl = o.name.lower()
            if "basebody" in nl or "basemalebody" in nl or "basefemalebody" in nl or "hands" in nl or "twig" in nl or nl.startswith("object002"):
                bpy.data.objects.remove(o, do_unlink=True)
                continue
            _strip_imported_armature(o)
            if tag == "hood":
                # Ensure hood follows Head bone solidly with zero neck stretch detachment
                for g in list(o.vertex_groups):
                    o.vertex_groups.remove(g)
                vg = o.vertex_groups.new(name="Head")
                vg.add(list(range(len(o.data.vertices))), 1.0, "REPLACE")
            layer_meshes.append(o)
        _apply_nif_pbr(layer_meshes, nif_path, resolver, cfg, prefix=f"{gid}_{tag}", burlap_grade=True)
        robe_parts.extend(layer_meshes)

    if not robe_parts:
        raise RuntimeError(f"No robe meshes survived for {gid}")

    bpy.ops.object.select_all(action="DESELECT")
    for o in robe_parts:
        o.select_set(True)
    bpy.context.view_layer.objects.active = robe_parts[0]
    if len(robe_parts) > 1:
        bpy.ops.object.join()
    garment = bpy.context.view_layer.objects.active
    garment.name = gid
    garment.data.name = gid

    w_stats = _clean_and_remap_weights(garment, body, canon)
    garment.parent = arm
    mod = garment.modifiers.new("Armature", "ARMATURE")
    mod.object = arm
    bpy.context.view_layer.update()

    out_glb = OUT_GARMENTS_DIR / f"{gid}.glb"
    _export_skinned_garment(garment, arm, out_glb)

    if do_render:
        body.hide_render = True
        body.hide_viewport = True
        _render_preview_pair(PREVIEW_DIR / f"{gid}_preview.png", target_z=68.0, cam_dist=185.0)

    kb = out_glb.stat().st_size // 1024
    print(f"  [garment] OK {gid:30s} -> {out_glb.name} ({kb} KB, v={len(garment.data.vertices)}, bones={w_stats['bones']}, {time.perf_counter()-t0:.1f}s)", flush=True)
    return {"id": gid, "kb": kb, "verts": len(garment.data.vertices)}


# ==============================================================================
# 3. REAL SCULPTED STONE WATERFALL & CAVE BEACON (Item 4 — arvillag.map cave exit)
# ==============================================================================
def _make_wet_rock_material(resolver: MultiBa2Resolver, name: str) -> Any:
    """Wet dark river-boulder PBR material built directly from Fallout 4's RockRiverStones_Wet textures."""
    d_path = resolver.resolve("Textures/Landscape/Rocks/RockRiverStones_Wet_d.DDS")
    n_path = resolver.resolve("Textures/Landscape/Rocks/RockRiverStones_Wet_n.DDS")
    s_path = resolver.resolve("Textures/Landscape/Rocks/RockRiverStones_Wet_s.DDS")
    size = 1024
    if d_path and n_path:
        d = _load_rgba_array(d_path, size)
        n = _load_rgba_array(n_path, size)
        s = _load_rgba_array(s_path, size) if s_path else np.full((size, size, 4), 0.45, dtype=np.float32)
        # Slightly cool dark wet stone matching User's Screenshot 3 rounded wet spring boulders
        albedo = np.clip(d[:, :, :3] * np.array([0.74, 0.72, 0.68], dtype=np.float32), 0.02, 0.95)
        nx = n[:, :, 0] * 2.0 - 1.0
        ny = (1.0 - n[:, :, 1]) * 2.0 - 1.0
        nz = np.sqrt(np.clip(1.0 - nx * nx - ny * ny, 0.01, 1.0))
        norm_gl = np.stack([nx * 0.5 + 0.5, ny * 0.5 + 0.5, nz * 0.5 + 0.5], axis=-1)
        rough = np.clip(0.58 - s[:, :, 0] * 0.30, 0.16, 0.65)
        orm = np.stack([np.full((size, size), 0.85, dtype=np.float32), rough, np.zeros((size, size), dtype=np.float32)], axis=-1)

        a_png = PBR_TEX_DIR / f"{name}_albedo.png"
        n_png = PBR_TEX_DIR / f"{name}_normal.png"
        o_png = PBR_TEX_DIR / f"{name}_orm.png"
        _save_rgba_png(albedo, a_png, is_data=False)
        _save_rgba_png(norm_gl, n_png, is_data=True)
        _save_rgba_png(orm, o_png, is_data=True)

        mat = bpy.data.materials.new(name)
        mat.use_nodes = True
        nt = mat.node_tree
        nt.nodes.clear()
        out = nt.nodes.new("ShaderNodeOutputMaterial")
        bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
        nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

        tex_a = nt.nodes.new("ShaderNodeTexImage")
        tex_a.image = bpy.data.images.load(str(a_png), check_existing=False)
        nt.links.new(tex_a.outputs["Color"], bsdf.inputs["Base Color"])

        tex_n = nt.nodes.new("ShaderNodeTexImage")
        tex_n.image = bpy.data.images.load(str(n_png), check_existing=False)
        tex_n.image.colorspace_settings.name = "Non-Color"
        nmap = nt.nodes.new("ShaderNodeNormalMap")
        nt.links.new(tex_n.outputs["Color"], nmap.inputs["Color"])
        nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])

        tex_o = nt.nodes.new("ShaderNodeTexImage")
        tex_o.image = bpy.data.images.load(str(o_png), check_existing=False)
        tex_o.image.colorspace_settings.name = "Non-Color"
        sep = nt.nodes.new("ShaderNodeSeparateColor")
        nt.links.new(tex_o.outputs["Color"], sep.inputs["Color"])
        nt.links.new(sep.outputs["Green"], bsdf.inputs["Roughness"])
        return mat

    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    if bsdf:
        bsdf.inputs["Base Color"].default_value = (0.18, 0.17, 0.16, 1.0)
        bsdf.inputs["Roughness"].default_value = 0.28
    return mat


def _build_sculpted_boulder(name: str, center: Vector, radii: Vector, seed: int, mat: Any) -> Any:
    """Create an organic rounded wet river boulder via subdivided icosphere + multi-octave rocky displacement."""
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=3, radius=1.0)
    rng = np.random.default_rng(seed)
    # Random harmonic directions for natural irregular river-worn stone facets
    dirs = rng.normal(size=(7, 3))
    dirs /= np.linalg.norm(dirs, axis=1, keepdims=True)
    phases = rng.uniform(0, math.tau, size=7)
    freqs = np.array([1.7, 2.3, 3.1, 4.2, 5.5, 6.8, 8.4])
    amps = np.array([0.14, 0.11, 0.08, 0.05, 0.035, 0.025, 0.015])

    for v in bm.verts:
        p = np.array([v.co.x, v.co.y, v.co.z], dtype=np.float64)
        disp = 1.0
        for d, ph, fr, am in zip(dirs, phases, freqs, amps):
            disp += am * math.sin(float(np.dot(p, d)) * fr + ph)
        # Flatten bottom slightly so boulders sit heavily into the earth
        pz = v.co.z * radii.z * disp
        if pz < -radii.z * 0.45:
            pz = -radii.z * 0.45 + (pz + radii.z * 0.45) * 0.35
        v.co = Vector((v.co.x * radii.x * disp, v.co.y * radii.y * disp, pz)) + center

    # Box-style triplanar UV projection for seamless wet river stone texture
    uv_layer = bm.loops.layers.uv.new("UVMap")
    for f in bm.faces:
        n = f.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        for loop in f.loops:
            c = loop.vert.co
            if az >= ax and az >= ay:
                loop[uv_layer].uv = (c.x * 0.55, c.y * 0.55)
            elif ax >= ay:
                loop[uv_layer].uv = (c.y * 0.55, c.z * 0.55)
            else:
                loop[uv_layer].uv = (c.x * 0.55, c.z * 0.55)

    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    for p in me.polygons:
        p.use_smooth = True
    me.materials.append(mat)
    ob = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(ob)
    return ob


def _find_upstream_tex_nodes(socket: Any, visited: set[Any] | None = None) -> list[Any]:
    """Recursively find every ShaderNodeTexImage feeding a Principled BSDF input (even behind Mix/SeparateColor)."""
    if visited is None:
        visited = set()
    found: list[Any] = []
    if not socket or not socket.is_linked:
        return found
    for link in socket.links:
        node = link.from_node
        if node in visited:
            continue
        visited.add(node)
        if node.type == "TEX_IMAGE" and node.image is not None:
            found.append(node)
        else:
            for inp in getattr(node, "inputs", []):
                found.extend(_find_upstream_tex_nodes(inp, visited))
    return found


def _bake_matte_mountain_stone_albedo(src_img: Any, dst_png: Path, wetness: float) -> Any:
    """Bake authentic matte weathered grey-slate mountain/river stone albedo directly into PNG pixels."""
    w, h = src_img.size[0], src_img.size[1]
    arr = np.array(src_img.pixels[:], dtype=np.float32).reshape((h, w, 4))
    rgb = arr[:, :, :3]
    luma = rgb[:, :, 0] * 0.299 + rgb[:, :, 1] * 0.587 + rgb[:, :, 2] * 0.114
    desat = np.stack([luma, luma, luma], axis=-1)
    # Remove reddish/orange sandstone cast -> authentic weathered cool grey-taupe FO2 mountain stone (Screenshot 3)
    stone = desat * 0.84 + rgb * 0.16
    # Preserve natural mineral/crevice contrast without crushing to muddy dark brown
    contrast = np.power(np.clip(stone, 0.0, 1.0), 1.08 + 0.12 * wetness)
    # Outer dry stones: weathered pale-mid dusty grey; inner stream stones: darkened damp slate grey
    scale_rgb = np.array([
        0.64 - 0.24 * wetness,
        0.63 - 0.23 * wetness,
        0.60 - 0.20 * wetness,
    ], dtype=np.float32)
    baked = np.clip(contrast * scale_rgb, 0.03, 0.78)

    out = bpy.data.images.new(dst_png.stem, w, h, alpha=False)
    rgba = np.ones((h, w, 4), dtype=np.float32)
    rgba[:, :, :3] = baked
    out.pixels.foreach_set(rgba.ravel())
    if w > 512 or h > 512:
        out.scale(min(w, 512), min(h, 512))
    out.filepath_raw = str(dst_png)
    out.file_format = "PNG"
    out.save()
    out.pack()
    return out


def _bake_stone_orm_roughness(src_img: Any, dst_png: Path, wetness: float) -> Any:
    """Preserve real rock micro-roughness texture detail while keeping matte stone roughness (ZERO plastic!)."""
    w, h = src_img.size[0], src_img.size[1]
    arr = np.array(src_img.pixels[:], dtype=np.float32).reshape((h, w, 4))
    # Keep R (AO) intact, zero B (metallic), remap G (roughness) to realistic matte/damp stone range
    g_src = np.clip(arr[:, :, 1], 0.0, 1.0)
    # Dry outer rock: 0.84..0.96 (chalky natural stone); wet stream-bed rock: 0.58..0.76 (damp stone, NEVER plastic!)
    r_lo = 0.84 - 0.26 * wetness
    r_hi = 0.96 - 0.20 * wetness
    # Normalize variance around source mean so every crack/grain retains real roughness modulation
    g_min, g_max = float(g_src.min()), float(g_src.max())
    if g_max - g_min > 0.03:
        g_norm = (g_src - g_min) / (g_max - g_min)
    else:
        g_norm = np.full_like(g_src, 0.5)
    arr[:, :, 1] = np.clip(r_lo + g_norm * (r_hi - r_lo), 0.52, 0.98)
    arr[:, :, 2] = 0.0  # stone is strictly dielectric (metallic = 0)
    arr[:, :, 3] = 1.0

    out = bpy.data.images.new(dst_png.stem, w, h, alpha=False)
    out.colorspace_settings.name = "Non-Color"
    out.pixels.foreach_set(arr.ravel())
    if w > 512 or h > 512:
        out.scale(min(w, 512), min(h, 512))
    out.filepath_raw = str(dst_png)
    out.file_format = "PNG"
    out.save()
    out.pack()
    return out


_STONE_MAT_CACHE: dict[str, Any] = {}
_STONE_ALB_CACHE: dict[str, Any] = {}
_STONE_ORM_CACHE: dict[str, Any] = {}


def _darken_wet_boulder_materials(objs: list[Any], prefix: str, wetness: float) -> None:
    """Re-bake cool weathered matte mountain stone albedo + micro-roughness ORM (shared across 2 buckets for compact GLB!)."""
    bucket = "Wet" if wetness >= 0.55 else "Dry"
    eff_wet = 0.85 if bucket == "Wet" else 0.15
    for ob in objs:
        for slot in ob.material_slots:
            mat = slot.material
            if not mat or not mat.use_nodes:
                continue
            base_nm = mat.name.split(".")[0]
            key = f"MStone_{bucket}_{base_nm}"
            if key in _STONE_MAT_CACHE:
                slot.material = _STONE_MAT_CACHE[key]
                continue
            new_mat = mat.copy()
            new_mat.name = key
            nt = new_mat.node_tree
            bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
            if bsdf:
                base_nodes = _find_upstream_tex_nodes(bsdf.inputs["Base Color"])
                if base_nodes:
                    for tex_node in base_nodes:
                        src_nm = tex_node.image.name.split(".")[0]
                        img_key = f"{bucket}_{src_nm}"
                        if img_key not in _STONE_ALB_CACHE:
                            safe_nm = "".join(c if c.isalnum() or c == "_" else "_" for c in img_key)[:64]
                            dst_png = PBR_TEX_DIR / f"mstone_alb_{safe_nm}.png"
                            _STONE_ALB_CACHE[img_key] = _bake_matte_mountain_stone_albedo(tex_node.image, dst_png, eff_wet)
                        tex_node.image = _STONE_ALB_CACHE[img_key]
                else:
                    v = 0.36 - 0.14 * eff_wet
                    bsdf.inputs["Base Color"].default_value = (v, v, v * 0.98, 1.0)

                rough_in = bsdf.inputs["Roughness"]
                rough_nodes = _find_upstream_tex_nodes(rough_in)
                if rough_nodes:
                    for r_node in rough_nodes:
                        src_nm = r_node.image.name.split(".")[0]
                        img_key = f"{bucket}_{src_nm}"
                        if img_key not in _STONE_ORM_CACHE:
                            safe_nm = "".join(c if c.isalnum() or c == "_" else "_" for c in img_key)[:64]
                            dst_png = PBR_TEX_DIR / f"mstone_orm_{safe_nm}.png"
                            _STONE_ORM_CACHE[img_key] = _bake_stone_orm_roughness(r_node.image, dst_png, eff_wet)
                        r_node.image = _STONE_ORM_CACHE[img_key]
                else:
                    rough_in.default_value = 0.88 - 0.20 * eff_wet

                if "Metallic" in bsdf.inputs:
                    if not rough_nodes and bsdf.inputs["Metallic"].is_linked:
                        nt.links.remove(bsdf.inputs["Metallic"].links[0])
                    if not bsdf.inputs["Metallic"].is_linked:
                        bsdf.inputs["Metallic"].default_value = 0.0
                if "Specular IOR Level" in bsdf.inputs:
                    bsdf.inputs["Specular IOR Level"].default_value = 0.22 + 0.14 * eff_wet
            _STONE_MAT_CACHE[key] = new_mat
            slot.material = new_mat


def _place_real_fo4_boulder(
    glb_path: Path,
    name: str,
    pos: Vector,
    uniform_diameter: float,
    rot_deg: tuple[float, float, float],
    wetness: float,
    aspect: tuple[float, float, float] = (1.0, 1.0, 1.0),
) -> list[Any]:
    """Place a real FO4 rock with STRICTLY UNIFORM scaling (zero unnatural vertical stretching!)."""
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=str(glb_path))
    new_objs = [o for o in bpy.data.objects if o not in before]
    meshes = []
    for o in list(new_objs):
        if o.type != "MESH" or not o.data or len(o.data.vertices) == 0:
            bpy.data.objects.remove(o, do_unlink=True)
            continue
        mw = o.matrix_world.copy()
        o.parent = None
        o.matrix_world = Matrix.Identity(4)
        o.data.transform(mw)
        meshes.append(o)
    if not meshes:
        return []
    pts = [v.co for m in meshes for v in m.data.vertices]
    cx = 0.5 * (min(p.x for p in pts) + max(p.x for p in pts))
    cy = 0.5 * (min(p.y for p in pts) + max(p.y for p in pts))
    cz = min(p.z for p in pts)
    sx0 = max(0.01, max(p.x for p in pts) - min(p.x for p in pts))
    sy0 = max(0.01, max(p.y for p in pts) - min(p.y for p in pts))
    sz0 = max(0.01, max(p.z for p in pts) - min(p.z for p in pts))
    # Uniform scale by max dimension so natural rock silhouette & grain NEVER stretch!
    u_s = uniform_diameter / max(sx0, sy0, sz0)
    rot_m = Euler(tuple(math.radians(a) for a in rot_deg), "XYZ").to_matrix().to_4x4()
    xform = (
        Matrix.Translation(pos)
        @ rot_m
        @ Matrix.Diagonal((u_s * aspect[0], u_s * aspect[1], u_s * aspect[2], 1.0))
        @ Matrix.Translation(Vector((-cx, -cy, -cz)))
    )
    for i, m in enumerate(meshes):
        m.name = f"{name}_{i}" if len(meshes) > 1 else name
        m.data.transform(xform)
        m.data.update()
    _darken_wet_boulder_materials(meshes, f"StoneW{int(wetness*100)}", wetness)
    return meshes


def _build_rivulet_mesh(
    name: str,
    rock_bvh: BVHTree,
    z_top: float,
    z_bot: float,
    x_fn: Any,
    half_w_fn: Any,
    water_mat: Any,
    rows: int = 36,
    cols: int = 12,
    fan_base: bool = True,
) -> Any:
    """Build one narrow, organic, rock-hugging mountain spring rivulet tucked into stone crevices."""
    bm = bmesh.new()
    grid: list[list[Any]] = []
    for r in range(rows):
        v_t = r / (rows - 1)  # 0.0 = top spring origin, 1.0 = bottom cobbles
        z = z_top * (1.0 - v_t) + z_bot * v_t
        cx = x_fn(v_t)
        hw = half_w_fn(v_t)
        row_verts = []
        for c in range(cols):
            u_t = c / (cols - 1)
            x = cx + (u_t - 0.5) * 2.0 * hw
            hit_loc, _, _, _ = rock_bvh.ray_cast(Vector((x, -3.2, z)), Vector((0.0, 1.0, 0.0)), 6.0)
            if hit_loc is not None:
                # Hug rock contour tightly (1.0..2.8 cm proud) so water runs OVER real stone facets
                edge_taper = math.sin(u_t * math.pi)
                y = hit_loc.y - (0.008 + 0.022 * edge_taper)
            else:
                y = 0.25 * (1.0 - v_t) - 0.92 * v_t
            # Tuck top 12% neatly back into the dark rock crevice so spring clearly emerges FROM between boulders!
            if v_t < 0.12:
                tuck = 1.0 - (v_t / 0.12)
                y += 0.18 * (tuck ** 1.4)
            if fan_base and v_t > 0.84:
                fan = (v_t - 0.84) / 0.16
                y = min(y, -0.78 - 0.26 * fan)
                z = max(0.035, z * (1.0 - fan * 0.35))
            row_verts.append(bm.verts.new(Vector((x, y, z))))
        grid.append(row_verts)

    # Gentle liquid-thread continuity across steep overhangs without cutting through boulders
    for _ in range(3):
        ys = [[v.co.y for v in row] for row in grid]
        for r in range(1, rows - 1):
            for c in range(cols):
                avg_y = 0.25 * ys[r - 1][c] + 0.50 * ys[r][c] + 0.25 * ys[r + 1][c]
                grid[r][c].co.y = min(grid[r][c].co.y, avg_y)

    uv_layer = bm.loops.layers.uv.new("UVMap")
    for r in range(rows - 1):
        for c in range(cols - 1):
            f = bm.faces.new((grid[r][c], grid[r][c + 1], grid[r + 1][c + 1], grid[r + 1][c]))
            f.smooth = True
            u0, u1 = c / (cols - 1), (c + 1) / (cols - 1)
            # Store UV.y = 1.0 - v_t in Blender so after glTF's V-flip, Godot UV.y = 0.0 at TOP and 1.0 at BOTTOM!
            v0, v1 = 1.0 - (r / (rows - 1)), 1.0 - ((r + 1) / (rows - 1))
            for loop, uv in zip(f.loops, [(u0, v0), (u1, v0), (u1, v1), (u0, v1)]):
                loop[uv_layer].uv = uv

    w_me = bpy.data.meshes.new(name)
    bm.to_mesh(w_me)
    bm.free()
    w_me.materials.append(water_mat)
    ob = bpy.data.objects.new(name, w_me)
    bpy.context.collection.objects.link(ob)
    return ob


def _export_cave_interior_tunnel() -> dict[str, Any]:
    """Export a real 3D sculpted rocky cave tunnel (ArroyoCaveInterior.glb) with ribbed sandstone walls,
    continuous dusty cave floor, and natural depth-shadow AO gradient (replacing the flat pitch-black plug!)."""
    _clear_scene_keep_addons()
    t0 = time.perf_counter()

    # Reuse real sandstone rock albedo/normal from ArroyoCanyonWall01.glb + desert floor from TerrainV2!
    wall_mat = None
    canyon_glb = OUT_OVERHAUL_DIR / "ArroyoCanyonWall01.glb"
    if canyon_glb.is_file():
        before = set(bpy.data.objects)
        bpy.ops.import_scene.gltf(filepath=str(canyon_glb))
        imported = [o for o in bpy.data.objects if o not in before]
        for o in imported:
            if o.type == "MESH" and o.data and o.data.materials:
                wall_mat = o.data.materials[0].copy()
                wall_mat.name = "CaveTunnelRockMat"
                break
        for o in imported:
            bpy.data.objects.remove(o, do_unlink=True)

    if wall_mat is None:
        wall_mat = bpy.data.materials.new("CaveTunnelRockMat")
        wall_mat.use_nodes = True

    # Bake darker shadowed sandstone tint + strictly matte roughness (0.93) on cave wall material
    nt = wall_mat.node_tree
    bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if bsdf:
        # Hook vertex color "CaveDepthAO" into Base Color via Multiply so depth naturally falls into cave shadow!
        vcol = nt.nodes.new("ShaderNodeVertexColor")
        vcol.layer_name = "CaveDepthAO"
        base_in = bsdf.inputs["Base Color"]
        if base_in.is_linked:
            src_sock = base_in.links[0].from_socket
            nt.links.remove(base_in.links[0])
            # Also darken source sandstone image moderately for shaded cave interior
            for tnode in _find_upstream_tex_nodes(src_sock):
                pass
            mix_n = nt.nodes.new("ShaderNodeMix")
            mix_n.data_type = "RGBA"
            mix_n.blend_type = "MULTIPLY"
            mix_n.inputs["Factor"].default_value = 1.0
            nt.links.new(src_sock, mix_n.inputs[6])
            nt.links.new(vcol.outputs["Color"], mix_n.inputs[7])
            nt.links.new(mix_n.outputs[2], base_in)
        else:
            bsdf.inputs["Base Color"].default_value = (0.28, 0.21, 0.16, 1.0)
        rough_in = bsdf.inputs["Roughness"]
        if rough_in.is_linked:
            nt.links.remove(rough_in.links[0])
        rough_in.default_value = 0.94
        if "Metallic" in bsdf.inputs:
            if bsdf.inputs["Metallic"].is_linked:
                nt.links.remove(bsdf.inputs["Metallic"].links[0])
            bsdf.inputs["Metallic"].default_value = 0.0
        if "Specular IOR Level" in bsdf.inputs:
            bsdf.inputs["Specular IOR Level"].default_value = 0.18
    wall_mat.use_backface_culling = False

    # Build receding rocky tunnel shell (front mouth at Y=0 facing -Y, extending deep into mountain to Y=+7.4m)
    rings = 22
    segs = 26
    bm = bmesh.new()
    vgrid: list[list[Any]] = []
    for r in range(rings):
        d = r / (rings - 1)  # 0.0 = cave entrance mouth, 1.0 = deep rear backwall
        y = d * 7.4
        # Curve gently inward-left like Screenshot 3's dark temple cavern throat
        curve_x = -0.85 * (d ** 1.6)
        # Taper slightly inward then close smoothly into rear cavern wall at d > 0.86
        close_f = 1.0 if d < 0.86 else max(0.05, 1.0 - ((d - 0.86) / 0.14) ** 1.4)
        rx = (2.65 - 0.35 * d) * close_f
        rz = (2.55 - 0.30 * d) * close_f
        row = []
        for s in range(segs):
            # Arch from floor-right (-0.08*pi) over ceiling to floor-left (1.08*pi)
            ang = -0.06 * math.pi + (s / (segs - 1)) * (1.12 * math.pi)
            # Natural vertical limestone/sandstone rock ribs (visible inside cave in Screenshot 3!)
            rib = 0.14 * math.sin(y * 3.1 + math.sin(ang * 3.0) * 0.8) + 0.09 * math.cos(ang * 7.0 + y * 1.4)
            strata = 0.06 * math.sin(math.sin(ang) * 9.0 + y * 0.7)
            disp = (rib + strata) * min(1.0, d * 4.0) * close_f
            px = curve_x + math.cos(ang) * (rx + disp)
            pz = max(-0.08, math.sin(ang) * (rz + disp) + 0.08)
            row.append(bm.verts.new(Vector((px, y, pz))))
        vgrid.append(row)

    uv_layer = bm.loops.layers.uv.new("UVMap")
    col_layer = bm.loops.layers.color.new("CaveDepthAO")
    for r in range(rings - 1):
        d0, d1 = r / (rings - 1), (r + 1) / (rings - 1)
        # Smooth natural cave shadow falloff (NOT flat #000000 black: visible ribbed walls 0..5m, soft charcoal depth!)
        ao0 = max(0.06, 0.72 * ((1.0 - d0) ** 1.65) + 0.06)
        ao1 = max(0.06, 0.72 * ((1.0 - d1) ** 1.65) + 0.06)
        for s in range(segs - 1):
            # Inward-facing winding (visible from outside looking along +Y into the tunnel!)
            f = bm.faces.new((vgrid[r][s], vgrid[r + 1][s], vgrid[r + 1][s + 1], vgrid[r][s + 1]))
            f.smooth = True
            u0, u1 = (s / (segs - 1)) * 2.4, ((s + 1) / (segs - 1)) * 2.4
            v0, v1 = d0 * 2.4, d1 * 2.4
            for loop, uv, ao in zip(f.loops, [(u0, v0), (u0, v1), (u1, v1), (u1, v0)], [ao0, ao1, ao1, ao0]):
                loop[uv_layer].uv = uv
                loop[col_layer] = (ao, ao * 0.94, ao * 0.88, 1.0)

    # Cap far back wall gently so zero sky leaks through deep end
    back_center = bm.verts.new(Vector((-0.85, 7.55, 0.95)))
    for s in range(segs - 1):
        f = bm.faces.new((vgrid[-1][s], back_center, vgrid[-1][s + 1]))
        f.smooth = True
        for loop in f.loops:
            loop[uv_layer].uv = (0.5, 0.5)
            loop[col_layer] = (0.06, 0.055, 0.05, 1.0)

    shell_me = bpy.data.meshes.new("CaveTunnelWalls")
    bm.to_mesh(shell_me)
    bm.free()
    shell_me.materials.append(wall_mat)
    shell_ob = bpy.data.objects.new("CaveTunnelWalls", shell_me)
    bpy.context.collection.objects.link(shell_ob)

    # Dusty shadowed rocky cave floor curving continuously inward (real dirt texture from Vault 13 TerrainV2!)
    floor_mat = bpy.data.materials.new("CaveTunnelFloorMat")
    floor_mat.use_nodes = True
    fnt = floor_mat.node_tree
    fbsdf = fnt.nodes["Principled BSDF"]
    fbsdf.inputs["Roughness"].default_value = 0.95
    if "Specular IOR Level" in fbsdf.inputs:
        fbsdf.inputs["Specular IOR Level"].default_value = 0.14
    fvcol = fnt.nodes.new("ShaderNodeVertexColor")
    fvcol.layer_name = "CaveDepthAO"
    alb_p = OUT_TERRAIN_DIR / "ArroyoV2_Desert_albedo.png"
    nrm_p = OUT_TERRAIN_DIR / "ArroyoV2_Rocky_normal.png"
    if alb_p.is_file():
        tex_a = fnt.nodes.new("ShaderNodeTexImage")
        tex_a.image = bpy.data.images.load(str(alb_p), check_existing=False)
        tex_a.image.pack()
        mix_f = fnt.nodes.new("ShaderNodeMix")
        mix_f.data_type = "RGBA"
        mix_f.blend_type = "MULTIPLY"
        mix_f.inputs["Factor"].default_value = 1.0
        fnt.links.new(tex_a.outputs["Color"], mix_f.inputs[6])
        fnt.links.new(fvcol.outputs["Color"], mix_f.inputs[7])
        fnt.links.new(mix_f.outputs[2], fbsdf.inputs["Base Color"])
    if nrm_p.is_file():
        tex_n = fnt.nodes.new("ShaderNodeTexImage")
        tex_n.image = bpy.data.images.load(str(nrm_p), check_existing=False)
        tex_n.image.colorspace_settings.name = "Non-Color"
        tex_n.image.pack()
        nmap = fnt.nodes.new("ShaderNodeNormalMap")
        nmap.inputs["Strength"].default_value = 0.95
        fnt.links.new(tex_n.outputs["Color"], nmap.inputs["Color"])
        fnt.links.new(nmap.outputs["Normal"], fbsdf.inputs["Normal"])

    bmf = bmesh.new()
    f_rows, f_cols = 14, 10
    fgrid = []
    for r in range(f_rows):
        d = r / (f_rows - 1)
        y = -0.35 + d * 7.8
        cx = -0.85 * (d ** 1.6)
        hw = 2.85 - 0.55 * d
        row = []
        for c in range(f_cols):
            u = c / (f_cols - 1)
            x = cx + (u - 0.5) * 2.0 * hw
            z = 0.015 + 0.06 * math.sin(x * 1.9 + y * 1.3) * d
            row.append(bmf.verts.new(Vector((x, y, z))))
        fgrid.append(row)
    fuv = bmf.loops.layers.uv.new("UVMap")
    fcol = bmf.loops.layers.color.new("CaveDepthAO")
    for r in range(f_rows - 1):
        d0, d1 = r / (f_rows - 1), (r + 1) / (f_rows - 1)
        ao0 = max(0.06, 0.78 * ((1.0 - d0) ** 1.55) + 0.06)
        ao1 = max(0.06, 0.78 * ((1.0 - d1) ** 1.55) + 0.06)
        for c in range(f_cols - 1):
            f = bmf.faces.new((fgrid[r][c], fgrid[r][c + 1], fgrid[r + 1][c + 1], fgrid[r + 1][c]))
            f.smooth = True
            for loop, ao in zip(f.loops, [ao0, ao0, ao1, ao1]):
                co = loop.vert.co
                loop[fuv].uv = (co.x * 0.35, co.y * 0.35)
                loop[fcol] = (ao, ao * 0.93, ao * 0.86, 1.0)
    fl_me = bpy.data.meshes.new("CaveTunnelFloor")
    bmf.to_mesh(fl_me)
    bmf.free()
    fl_me.materials.append(floor_mat)
    fl_ob = bpy.data.objects.new("CaveTunnelFloor", fl_me)
    bpy.context.collection.objects.link(fl_ob)

    out_cave = OUT_OVERHAUL_DIR / "ArroyoCaveInterior.glb"
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.export_scene.gltf(
        filepath=str(out_cave),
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
    kb = out_cave.stat().st_size // 1024
    print(f"  [cave-interior] OK ArroyoCaveInterior.glb ({kb} KB, {time.perf_counter()-t0:.1f}s)", flush=True)
    return {"id": "ArroyoCaveInterior", "kb": kb}


def export_cave_waterfall_and_beacon(resolver: MultiBa2Resolver, do_render: bool) -> list[dict[str, Any]]:
    print("\n=== [3/3] Exporting Natural Mountain Spring Waterfall, Cave Tunnel & Cave Beacon ===", flush=True)
    _clear_scene_keep_addons()
    OUT_OVERHAUL_DIR.mkdir(parents=True, exist_ok=True)
    t0 = time.perf_counter()

    # Real natural FO4 rounded river & mountain boulders (STRICTLY UNIFORMLY SCALED — zero stretching, zero plastic!)
    nature_rocks = OUT_OVERHAUL_DIR.parents[1] / "Nature" / "Rocks"
    rr = nature_rocks / "riverrock1.glb"
    rs = nature_rocks / "rocks01.glb"
    bf = nature_rocks / "blastedforestboulder01.glb"
    rp = OUT_OVERHAUL_DIR / "ArroyoRubblePile01.glb"
    if not rr.is_file():
        rr = OUT_OVERHAUL_DIR / "ArroyoBoulder03.glb"
    if not rs.is_file():
        rs = OUT_OVERHAUL_DIR / "ArroyoBoulder04.glb"
    if not bf.is_file():
        bf = OUT_OVERHAUL_DIR / "ArroyoBoulder01.glb"

    _STONE_MAT_CACHE.clear()
    _STONE_ALB_CACHE.clear()
    _STONE_ORM_CACHE.clear()

    # Compose a tightly packed, solid, grounded natural grey-stone mountain spring outcrop (Screenshot 3):
    # ZERO air gaps between boulders; strictly uniform scaling; dry matte outer stones + damp wet inner trickle bed!
    rock_placements = [
        # (glb, name, bottom_center_pos, uniform_diameter_m, rot_deg, wetness 0..1, subtle_aspect)
        (bf, "SpringBackCore",  Vector(( 0.00,  0.65, 0.35)), 2.25, ( 2,  -4,  18), 0.75, (1.02, 1.00, 0.96)),
        (bf, "SpringBackCrown", Vector(( 0.02,  0.58, 1.28)), 1.60, ( 4,  -6,  34), 0.72, (1.02, 1.00, 0.96)),
        (rs, "SpringUpperL",    Vector((-0.82,  0.46, 0.62)), 1.55, (-5,   8,  58), 0.20, (1.00, 1.00, 0.98)),
        (rs, "SpringUpperR",    Vector(( 0.80,  0.42, 0.58)), 1.48, ( 5,  -7, -52), 0.20, (1.00, 1.00, 0.98)),
        (rr, "SpringLipTop",    Vector((-0.02,  0.18, 0.78)), 1.25, ( 8,   4,  18), 0.95, (1.04, 0.98, 0.94)),
        (bf, "SpringFlankL",    Vector((-1.18,  0.04, 0.00)), 1.65, ( 0,   4, 114), 0.12, (1.02, 1.00, 0.95)),
        (rs, "SpringFlankR",    Vector(( 1.12,  0.02, 0.00)), 1.55, ( 0,  -5, -92), 0.12, (1.02, 1.00, 0.95)),
        (rr, "SpringMidStoneL", Vector((-0.44, -0.06, 0.34)), 1.12, ( 6,  10,  42), 0.85, (1.00, 1.00, 0.94)),
        (rr, "SpringMidStoneR", Vector(( 0.45, -0.08, 0.30)), 1.08, (-4,  -8, -36), 0.82, (1.00, 1.00, 0.94)),
        (rr, "SpringLowStep",   Vector(( 0.00, -0.28, 0.00)), 1.18, ( 5,  -3,  28), 0.98, (1.05, 1.00, 0.90)),
        (rr, "SpringBaseL",     Vector((-0.82, -0.52, 0.00)), 0.98, (-3,   6, 148), 0.35, (1.02, 1.00, 0.92)),
        (rr, "SpringBaseR",     Vector(( 0.78, -0.50, 0.00)), 0.94, ( 4,  -5, -28), 0.35, (1.02, 1.00, 0.92)),
        (rr, "SpringBaseFront", Vector((-0.34, -0.74, 0.00)), 0.64, ( 2,   8,  72), 0.80, (1.04, 1.00, 0.86)),
        (rr, "SpringBaseFrR",   Vector(( 0.38, -0.72, 0.00)), 0.58, (-3,  -6, -64), 0.80, (1.04, 1.00, 0.86)),
        (rp, "SpringCobbles",   Vector((-0.02, -0.82, 0.00)), 2.25, ( 0,   0,  14), 0.70, (1.04, 0.96, 0.88)),
    ]

    rock_objs: list[Any] = []
    for glb_p, nm, pos, diam, rot, wet, asp in rock_placements:
        if glb_p.is_file():
            rock_objs.extend(_place_real_fo4_boulder(glb_p, nm, pos, diam, rot, wet, asp))

    if not rock_objs:
        raise RuntimeError("No real FO4 rock GLBs found")

    # Build BVH over all natural rocks so our delicate spring rivulets conform millimeter-close to real stone facets!
    bverts: list[Vector] = []
    bpolys: list[tuple[int, ...]] = []
    off = 0
    for ro in rock_objs:
        for v in ro.data.vertices:
            bverts.append(v.co.copy())
        for p in ro.data.polygons:
            bpolys.append(tuple(vi + off for vi in p.vertices))
        off += len(ro.data.vertices)
    rock_bvh = BVHTree.FromPolygons(bverts, bpolys)

    water_mat = bpy.data.materials.new("WaterfallStreamPlaceholderMat")
    water_mat.use_nodes = True
    bsdf = water_mat.node_tree.nodes.get("Principled BSDF")
    if bsdf:
        bsdf.inputs["Base Color"].default_value = (0.72, 0.79, 0.82, 1.0)
        bsdf.inputs["Roughness"].default_value = 0.12
        bsdf.inputs["Alpha"].default_value = 0.52

    # 3 delicate narrow natural spring rivulets emerging softly from the dark rock seam and trickling down the stones
    _build_rivulet_mesh(
        "WaterfallStreamMain",
        rock_bvh,
        z_top=1.62,
        z_bot=0.04,
        x_fn=lambda t: -0.04 * math.sin(t * math.pi * 2.2) + 0.015 * t,
        half_w_fn=lambda t: 0.042 + 0.095 * (t ** 0.88) + 0.022 * (math.sin(t * math.pi * 3.0) ** 2),
        water_mat=water_mat,
        rows=38,
        cols=14,
        fan_base=True,
    )
    _build_rivulet_mesh(
        "WaterfallStreamBranchL",
        rock_bvh,
        z_top=1.12,
        z_bot=0.05,
        x_fn=lambda t: -0.06 - 0.18 * (t ** 0.92) - 0.03 * math.sin(t * math.pi * 2.0),
        half_w_fn=lambda t: 0.025 + 0.048 * (t ** 0.85),
        water_mat=water_mat,
        rows=24,
        cols=8,
        fan_base=False,
    )
    _build_rivulet_mesh(
        "WaterfallStreamBranchR",
        rock_bvh,
        z_top=0.98,
        z_bot=0.05,
        x_fn=lambda t: 0.07 + 0.17 * (t ** 0.88) + 0.025 * math.sin(t * math.pi * 2.0),
        half_w_fn=lambda t: 0.024 + 0.044 * (t ** 0.85),
        water_mat=water_mat,
        rows=22,
        cols=8,
        fan_base=False,
    )

    # Subtle irregular damp seepage & tiny rock-base splash sheet among cobbles
    bm_s = bmesh.new()
    bmesh.ops.create_grid(bm_s, x_segments=12, y_segments=10, size=1.0)
    uv_s = bm_s.loops.layers.uv.new("UVMap")
    for v in bm_s.verts:
        vx, vy = v.co.x * 0.82, v.co.y * 0.58 - 0.95
        vz = 0.036 + 0.008 * math.sin(vx * 5.2) * math.cos(vy * 4.8)
        v.co = Vector((vx, vy, vz))
    for f in bm_s.faces:
        f.smooth = True
        for loop in f.loops:
            c = loop.vert.co
            loop[uv_s].uv = ((c.x / 1.64) + 0.5, ((c.y + 0.95) / 1.16) + 0.5)
    s_me = bpy.data.meshes.new("WaterfallSeepageMesh")
    bm_s.to_mesh(s_me)
    bm_s.free()
    s_me.materials.append(water_mat)
    seep_ob = bpy.data.objects.new("WaterfallSeepageMesh", s_me)
    bpy.context.collection.objects.link(seep_ob)

    out_wf = OUT_OVERHAUL_DIR / "ArroyoCaveWaterfall.glb"
    bpy.ops.object.select_all(action="SELECT")
    bpy.context.view_layer.objects.active = rock_objs[0]
    bpy.ops.export_scene.gltf(
        filepath=str(out_wf),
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
    if do_render:
        _render_preview_pair(PREVIEW_DIR / "ArroyoCaveWaterfall_preview.png", target_z=1.05, cam_dist=4.8, yaws_deg=(24.0, -32.0), elev_deg=26.0)
    kb_wf = out_wf.stat().st_size // 1024
    print(f"  [waterfall] OK ArroyoCaveWaterfall.glb ({kb_wf} KB, {len(rock_objs)} natural matte FO4 stones + 3 organic rivulets, {time.perf_counter()-t0:.1f}s)", flush=True)

    # Export real 3D shadowed cave interior tunnel (replaces flat pitch-black cylinder plug!)
    cave_res = _export_cave_interior_tunnel()

    # Export ArroyoCaveBeacon.glb (iconic Fallout 2 red-domed steel wall beacon mounted on right cave jamb in Screenshot 3!)
    _clear_scene_keep_addons()
    metal_mat = bpy.data.materials.new("CaveBeaconMetal")
    metal_mat.use_nodes = True
    bsdf_m = metal_mat.node_tree.nodes["Principled BSDF"]
    bsdf_m.inputs["Base Color"].default_value = (0.44, 0.43, 0.41, 1.0)
    bsdf_m.inputs["Metallic"].default_value = 0.78
    bsdf_m.inputs["Roughness"].default_value = 0.42

    red_mat = bpy.data.materials.new("CaveBeaconRedLens")
    red_mat.use_nodes = True
    bsdf_r = red_mat.node_tree.nodes["Principled BSDF"]
    bsdf_r.inputs["Base Color"].default_value = (0.92, 0.07, 0.05, 1.0)
    bsdf_r.inputs["Roughness"].default_value = 0.14
    if "Emission Color" in bsdf_r.inputs:
        bsdf_r.inputs["Emission Color"].default_value = (1.0, 0.12, 0.06, 1.0)
        bsdf_r.inputs["Emission Strength"].default_value = 3.2

    bpy.ops.mesh.primitive_cylinder_add(vertices=14, radius=0.11, depth=0.62, location=(0, 0, 0.0))
    pipe = bpy.context.active_object
    pipe.name = "BeaconHousing"
    pipe.data.materials.append(metal_mat)

    bpy.ops.mesh.primitive_cylinder_add(vertices=14, radius=0.145, depth=0.11, location=(0, 0, 0.22))
    collar = bpy.context.active_object
    collar.name = "BeaconCollar"
    collar.data.materials.append(metal_mat)

    bpy.ops.mesh.primitive_uv_sphere_add(segments=14, ring_count=10, radius=0.125, location=(0, 0, 0.34))
    dome = bpy.context.active_object
    dome.name = "BeaconRedDome"
    dome.data.materials.append(red_mat)

    out_bc = OUT_OVERHAUL_DIR / "ArroyoCaveBeacon.glb"
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.export_scene.gltf(
        filepath=str(out_bc),
        export_format="GLB",
        use_selection=True,
        export_yup=True,
        export_apply=True,
        export_materials="EXPORT",
        export_animations=False,
    )
    kb_bc = out_bc.stat().st_size // 1024
    print(f"  [waterfall] OK ArroyoCaveBeacon.glb ({kb_bc} KB)", flush=True)
    return [{"id": "ArroyoCaveWaterfall", "kb": kb_wf}, cave_res, {"id": "ArroyoCaveBeacon", "kb": kb_bc}]


def main() -> int:
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument("--only", type=str, default="all", help="all | terrain | garments | waterfall")
    ap.add_argument("--render", action="store_true", help="Render EEVEE verification previews")
    args = ap.parse_args(argv)

    WORK_ROOT.mkdir(parents=True, exist_ok=True)
    BA2_CACHE.mkdir(parents=True, exist_ok=True)
    PBR_TEX_DIR.mkdir(parents=True, exist_ok=True)
    PREVIEW_DIR.mkdir(parents=True, exist_ok=True)

    cfg = PipelineConfig.load(PIPELINE_SRC / "config" / "pipeline_config.json")
    resolver = MultiBa2Resolver()

    summary: dict[str, Any] = {}
    if args.only in ("all", "terrain"):
        summary["terrain"] = export_terrain_v2()
    if args.only in ("all", "garments"):
        print("\n=== [2/3] Exporting Arroyo Villager Outfits & Hooded Burlap Monk Robes ===", flush=True)
        summary["garments"] = [
            _export_cameron_male_garment(args.render),
            _export_cameron_female_garment(args.render),
            _export_monk_robe_garment(resolver, cfg, is_female=False, do_render=args.render),
            _export_monk_robe_garment(resolver, cfg, is_female=True, do_render=args.render),
        ]
    if args.only in ("all", "waterfall"):
        summary["waterfall"] = export_cave_waterfall_and_beacon(resolver, args.render)

    (WORK_ROOT / "export_summary.json").write_text(json.dumps(summary, indent=2), encoding="utf-8")
    print("\n[arroyo-polish] ALL EXPORTS COMPLETE.", flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
