"""Arroyo Village Revamp Asset Builder (Blender 5.2 -> Assets/Arroyo/Revamp/*.glb).

Builds authentic Fallout 2 Arroyo village furniture, firepit, pottery, and corral
hay assets matching the original RPU FRM silhouettes and earthy tribal palette,
strictly sourcing PBR textures & base meshes from Fallout 4 / FalloutNV34 BA2s
and existing local Assets/ (never modifying or overwriting any pre-existing GLB!).

Outputs (all brand-new paths under Assets/Arroyo/Revamp/):
  - ArroyoStoneFirepit.glb   (woodfire.frm — low stone ring + charred wood + ember bed)
  - ArroyoTribalBed.glb      (aybed1/2.frm — raised wooden tribal cot, woven siding, mattress, pillow & folded blanket)
  - ArroyoTribalShelf.glb    (abkshlf1/2.frm — rustic 2-tier wooden shelf stocked with clay bowls & pots)
  - ArroyoTallClayJar.glb    (arvase2.frm — tall terracotta/red-brown tribal clay jar)
  - ArroyoShallowBowl.glb    (bowl2.frm — wide shallow clay/stone basin without pestle)
  - ArroyoGroundBedroll.glb  (bed3/4.frm — weathered wasteland ground bedroll)
  - ArroyoHayPile.glb        (haybed01..06.frm — corral dry straw bedding pile)

Usage:
  "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b --factory-startup --python tools/Export-ArroyoRevampAssets.py -- [--render]
"""
from __future__ import annotations

import argparse
import math
import random
import re
import sys
from pathlib import Path
from typing import Any

import bmesh
import bpy
import numpy as np
from mathutils import Euler, Matrix, Vector

PROJECT_ROOT = Path(__file__).resolve().parent.parent
PIPELINE_SRC = Path(r"C:\Users\VITOR\.gemini\antigravity\worktrees\FalloutAssetPipeline\prl04_village_ui_audio")
FO4_DATA = Path(r"D:\SteamLibrary\steamapps\common\Fallout 4\Data")
PYNIFLY_DIR = Path(r"C:\Users\VITOR\AppData\Roaming\Blender Foundation\Blender\5.2\scripts\addons\io_scene_nifly")

WORK_ROOT = PROJECT_ROOT / "work" / "arroyo_revamp_pipeline"
BA2_CACHE = WORK_ROOT / "ba2_cache"
PBR_TEX_DIR = WORK_ROOT / "pbr_textures"
PREVIEW_DIR = WORK_ROOT / "previews"
OUT_DIR = PROJECT_ROOT / "Assets" / "Arroyo" / "Revamp"

if str(PIPELINE_SRC) not in sys.path:
    sys.path.insert(0, str(PIPELINE_SRC))

from src.archive.ba2_extractor import extract_ba2_entry_bytes, read_ba2_index  # noqa: E402
from src.blender.worker_convert_nif import (  # noqa: E402
    _enable_pynifly,
    _rebuild_material_as_gltf_pbr,
)
from src.config_loader import PipelineConfig  # noqa: E402
from src.discovery.bgsm_parser import parse_material_file  # noqa: E402
from src.discovery.nif_scanner import scan_nif  # noqa: E402
from src.materials.pbr_converter import build_pbr_material_plan  # noqa: E402

BA2_ORDER = [
    "Fallout4 - Meshes.ba2",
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
    "Fallout34 - Main.ba2",
    "Fallout34 - Textures.ba2",
    "FalloutNV34 - Main.ba2",
    "FalloutNV34 - Textures.ba2",
    "FalloutNV34_2 - Textures.ba2",
    "FalloutNV34_3 - Textures.ba2",
    "FalloutNV34_4 - Textures.ba2",
    "FalloutNV34_5 - Textures.ba2",
]


class Ba2Fetcher:
    def __init__(self) -> None:
        self._idx: dict[str, Any] = {}
        for name in BA2_ORDER:
            p = FO4_DATA / name
            if p.is_file():
                for k, v in read_ba2_index(p).items():
                    self._idx[k.replace("\\", "/").lower()] = v

    def fetch(self, rel: str | None) -> Path | None:
        if not rel:
            return None
        k = str(rel).replace("\\", "/").strip().lstrip("/").lower()
        m = re.search(r"(?:^|/)data/(meshes/|materials/|textures/)(.+)$", k)
        if m:
            k = m.group(1) + m.group(2)
        entry = self._idx.get(k)
        if entry is None:
            for pre in ("", "textures/", "materials/", "meshes/"):
                entry = self._idx.get(pre + k)
                if entry is not None:
                    break
        if entry is None:
            return None
        parts = entry.original_name.replace("\\", "/").lstrip("/").split("/")
        if parts[0].lower() in ("meshes", "materials", "textures"):
            parts[0] = parts[0].capitalize()
        dest = BA2_CACHE / Path(*parts)
        if not dest.exists():
            dest.parent.mkdir(parents=True, exist_ok=True)
            dest.write_bytes(extract_ba2_entry_bytes(entry))
        return dest


def _clear_scene() -> None:
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    for col in (bpy.data.meshes, bpy.data.materials, bpy.data.images, bpy.data.lights, bpy.data.cameras, bpy.data.armatures):
        for item in list(col):
            if item.users == 0:
                col.remove(item)


def _import_nif_pbr(fetcher: Ba2Fetcher, cfg: PipelineConfig, nif_rel: str) -> list[bpy.types.Object]:
    nif_p = fetcher.fetch(nif_rel)
    if nif_p is None:
        raise FileNotFoundError(f"Missing NIF in BA2s: {nif_rel}")
    scan = scan_nif(nif_p, pynifly_addon_dir=PYNIFLY_DIR)
    plans: dict[str, dict[str, Any]] = {}
    fallback: dict[str, Any] | None = None
    for sh in scan.shapes:
        bgsm = None
        for m_raw in (
            getattr(sh, "shader_name_raw", None),
            sh.shader_name_normalized,
            getattr(sh, "embedded_root_material_raw", None),
            sh.embedded_root_material_normalized,
        ):
            if m_raw and str(m_raw).lower().endswith((".bgsm", ".bgem")):
                mp = fetcher.fetch(m_raw)
                if mp:
                    try:
                        bgsm = parse_material_file(mp)
                        break
                    except Exception:
                        pass
        resolved: dict[str, str] = {}
        tsrc = bgsm.textures_normalized if bgsm is not None else sh.embedded_textures_normalized
        for slot, tn in tsrc.items():
            tp = fetcher.fetch(tn)
            if tp:
                resolved[slot] = str(tp)
        try:
            pdict = build_pbr_material_plan(sh, bgsm, resolved, cfg).to_dict()
            plans[sh.name.lower()] = pdict
            if fallback is None:
                fallback = pdict
        except Exception:
            pass

    before = set(bpy.data.objects)
    _enable_pynifly(str(PYNIFLY_DIR), str(BA2_CACHE))
    bpy.ops.import_scene.pynifly(
        filepath=str(nif_p),
        rename_bones=False,
        rename_bones_niftools=False,
        rotate_bones_pretty=False,
        blender_xf=False,
        import_animations=False,
        import_collisions=False,
    )
    imported = [o for o in bpy.data.objects if o not in before]
    kept: list[bpy.types.Object] = []
    image_cache: dict[str, Any] = {}
    for obj in imported:
        low = obj.name.lower()
        if obj.type != "MESH" or not obj.data or len(obj.data.vertices) == 0 or "collision" in low or "marker" in low:
            bpy.data.objects.remove(obj, do_unlink=True)
            continue
        plan = plans.get(low) or plans.get(low.split(":")[0]) or fallback
        if plan:
            for m in obj.data.materials:
                if m is not None:
                    try:
                        _rebuild_material_as_gltf_pbr(
                            m, plan, str(PBR_TEX_DIR),
                            {"image_format": "AUTO", "webp_quality": 90, "max_texture_size": 1024},
                            image_cache,
                        )
                    except Exception:
                        pass
        kept.append(obj)
    return kept


def _import_glb(path: Path) -> list[bpy.types.Object]:
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=str(path))
    imported = [o for o in bpy.data.objects if o not in before]
    meshes: list[bpy.types.Object] = []
    for o in imported:
        if o.type == "MESH" and o.data and len(o.data.vertices) > 0:
            # Bake world transform and unparent cleanly
            mw = o.matrix_world.copy()
            o.parent = None
            o.matrix_world = Matrix.Identity(4)
            o.data.transform(mw)
            o.data.update()
            meshes.append(o)
        elif o.type != "MESH":
            bpy.data.objects.remove(o, do_unlink=True)
    return meshes


def _bake_and_normalize(objs: list[bpy.types.Object], scale_factor: float = 1.0, center_xy: bool = True, ground_z: bool = True) -> Vector:
    for o in objs:
        mw = o.matrix_world.copy()
        o.parent = None
        o.matrix_world = Matrix.Identity(4)
        o.data.transform(mw)
        o.data.update()
    pts = [v.co for o in objs for v in o.data.vertices]
    mn = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    mx = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    tx = -0.5 * (mn.x + mx.x) if center_xy else 0.0
    ty = -0.5 * (mn.y + mx.y) if center_xy else 0.0
    tz = -mn.z if ground_z else 0.0
    xf = Matrix.Scale(scale_factor, 4) @ Matrix.Translation(Vector((tx, ty, tz)))
    for o in objs:
        o.data.transform(xf)
        o.data.update()
    return (mx - mn) * scale_factor


def _tint_material_albedo(mat: bpy.types.Material, mul_rgb: tuple[float, float, float], desat: float = 0.0, gamma: float = 1.0, roughness_bias: float = 0.0) -> None:
    if not mat or not mat.use_nodes or not mat.node_tree:
        return
    for n in mat.node_tree.nodes:
        if n.type == "BSDF_PRINCIPLED":
            if roughness_bias != 0.0 and not n.inputs["Roughness"].is_linked:
                n.inputs["Roughness"].default_value = max(0.2, min(0.98, n.inputs["Roughness"].default_value + roughness_bias))
        if n.type == "TEX_IMAGE" and n.image is not None:
            is_color = any(lk.to_socket.name == "Base Color" for out_s in n.outputs for lk in out_s.links)
            if not is_color:
                continue
            img = n.image.copy()
            _ = len(img.pixels)
            w, h = img.size[:]
            if w <= 0 or h <= 0:
                continue
            arr = np.empty(w * h * 4, dtype=np.float32)
            img.pixels.foreach_get(arr)
            px = arr.reshape((h, w, 4))
            rgb = px[:, :, :3]
            if desat > 0.0:
                luma = rgb[:, :, 0] * 0.299 + rgb[:, :, 1] * 0.587 + rgb[:, :, 2] * 0.114
                gray = np.stack([luma, luma, luma], axis=2)
                rgb = rgb * (1.0 - desat) + gray * desat
            if gamma != 1.0:
                rgb = np.power(np.clip(rgb, 0.0, 1.0), gamma)
            rgb = rgb * np.array(mul_rgb, dtype=np.float32)
            px[:, :, :3] = np.clip(rgb, 0.0, 1.0)
            img.pixels.foreach_set(px.ravel())
            img.update()
            try:
                img.pack()
            except Exception:
                pass
            n.image = img


def _make_procedural_pbr_mat(
    name: str,
    base_rgb: tuple[float, float, float],
    roughness: float = 0.86,
    emission_rgb: tuple[float, float, float] | None = None,
    emission_strength: float = 0.0,
    tex_source_mat: bpy.types.Material | None = None,
    tint_rgb: tuple[float, float, float] = (1.0, 1.0, 1.0),
    desat: float = 0.0,
    gamma: float = 1.0,
) -> bpy.types.Material:
    if tex_source_mat is not None:
        m = tex_source_mat.copy()
        m.name = name
        _tint_material_albedo(m, tint_rgb, desat=desat, gamma=gamma)
        return m
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes.get("Principled BSDF")
    if bsdf:
        bsdf.inputs["Base Color"].default_value = (*base_rgb, 1.0)
        bsdf.inputs["Roughness"].default_value = roughness
        bsdf.inputs["Metallic"].default_value = 0.0
        if emission_rgb is not None and emission_strength > 0.0:
            bsdf.inputs["Emission Color"].default_value = (*emission_rgb, 1.0)
            bsdf.inputs["Emission Strength"].default_value = emission_strength
    return m


def _create_box_uv_mesh(name: str, bm: bmesh.types.BMesh, mat: bpy.types.Material, uv_scale: float = 1.2) -> bpy.types.Object:
    uv_layer = bm.loops.layers.uv.verify()
    bm.normal_update()
    for f in bm.faces:
        n = f.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        for loop in f.loops:
            co = loop.vert.co
            if az >= ax and az >= ay:
                u, v = co.x * uv_scale, co.y * uv_scale
            elif ax >= ay:
                u, v = co.y * uv_scale, co.z * uv_scale
            else:
                u, v = co.x * uv_scale, co.z * uv_scale
            loop[uv_layer].uv = (u, v)
    me = bpy.data.meshes.new(name + "_Mesh")
    bm.to_mesh(me)
    bm.free()
    me.materials.append(mat)
    for p in me.polygons:
        p.use_smooth = True
    obj = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(obj)
    return obj


def _add_beveled_plank(bm: bmesh.types.BMesh, center: Vector, size: Vector, rot_euler: tuple[float, float, float] = (0.0, 0.0, 0.0), bevel_w: float = 0.008) -> None:
    tmp = bmesh.new()
    bmesh.ops.create_cube(tmp, size=1.0)
    bmesh.ops.scale(tmp, vec=size, verts=tmp.verts)
    if bevel_w > 0.0:
        bmesh.ops.bevel(tmp, geom=list(tmp.edges), offset=bevel_w, segments=2, affect="EDGES")
    rot_m = Euler(rot_euler, "XYZ").to_matrix().to_4x4()
    bmesh.ops.transform(tmp, matrix=Matrix.Translation(center) @ rot_m, verts=tmp.verts)
    me_tmp = bpy.data.meshes.new("_tmp")
    tmp.to_mesh(me_tmp)
    tmp.free()
    bm.from_mesh(me_tmp)
    bpy.data.meshes.remove(me_tmp)


def _add_organic_cylinder(bm: bmesh.types.BMesh, p0: Vector, p1: Vector, r0: float, r1: float, segs: int = 10, rings: int = 4, jitter: float = 0.004, seed: int = 1) -> None:
    rng = random.Random(seed)
    axis = p1 - p0
    length = axis.length
    if length < 1e-4:
        return
    z_dir = axis.normalized()
    up = Vector((0, 0, 1)) if abs(z_dir.z) < 0.9 else Vector((1, 0, 0))
    x_dir = up.cross(z_dir).normalized()
    y_dir = z_dir.cross(x_dir).normalized()
    ring_verts: list[list[bmesh.types.BMVert]] = []
    for ri in range(rings + 1):
        t = ri / rings
        r = r0 * (1.0 - t) + r1 * t
        c = p0 + axis * t
        row = []
        for si in range(segs):
            ang = si * (math.tau / segs)
            rad = r + rng.uniform(-jitter, jitter)
            pt = c + (x_dir * math.cos(ang) + y_dir * math.sin(ang)) * rad
            row.append(bm.verts.new(pt))
        ring_verts.append(row)
    for ri in range(rings):
        for si in range(segs):
            sn = (si + 1) % segs
            bm.faces.new((ring_verts[ri][si], ring_verts[ri][sn], ring_verts[ri + 1][sn], ring_verts[ri + 1][si]))
    bm.faces.new(list(reversed(ring_verts[0])))
    bm.faces.new(ring_verts[-1])


def _export_glb(objs: list[bpy.types.Object], stem: str) -> Path:
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    out_path = OUT_DIR / f"{stem}.glb"
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.export_scene.gltf(
        filepath=str(out_path),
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
    pts = [v.co for o in objs for v in o.data.vertices]
    sz = (
        round(max(p.x for p in pts) - min(p.x for p in pts), 2),
        round(max(p.y for p in pts) - min(p.y for p in pts), 2),
        round(max(p.z for p in pts) - min(p.z for p in pts), 2),
    )
    print(f"[revamp] OK {stem:22s} -> {out_path.name} ({out_path.stat().st_size // 1024:4d} KB, size_XYZ={sz}m, parts={len(objs)})", flush=True)
    return out_path


# ------------------------------------------------------------------------------
# 1. ArroyoStoneFirepit.glb (woodfire.frm — stone ring + logs + glowing coals)
# ------------------------------------------------------------------------------
def build_stone_firepit(fetcher: Ba2Fetcher, cfg: PipelineConfig) -> Path:
    _clear_scene()
    objs = _import_nif_pbr(fetcher, cfg, "meshes/landscape/campfiremed01_off_noskirt.nif")
    _bake_and_normalize(objs, scale_factor=1.0 / 70.0)
    # Rescale cleanly to ~1.12m diameter and warm/char stones slightly
    pts = [v.co for o in objs for v in o.data.vertices]
    span_xy = max(max(p.x for p in pts) - min(p.x for p in pts), max(p.y for p in pts) - min(p.y for p in pts), 0.1)
    s = 1.12 / span_xy
    for o in objs:
        o.data.transform(Matrix.Diagonal((s, s, s * 0.85, 1.0)))
        o.data.update()
        for m in o.data.materials:
            if m:
                _tint_material_albedo(m, (0.94, 0.84, 0.74), desat=0.10, gamma=1.05)

    # Organic charred coal mound + glowing ember chunks nestled right inside the stone ring
    rng = random.Random(42)
    bm_ash = bmesh.new()
    bmesh.ops.create_icosphere(bm_ash, subdivisions=3, radius=0.34)
    for v in bm_ash.verts:
        r = math.hypot(v.co.x, v.co.y)
        if v.co.z < 0.0:
            v.co.z = 0.0
        else:
            v.co.z = v.co.z * 0.24 * max(0.15, 1.0 - (r / 0.38) ** 2) + rng.uniform(0.0, 0.015)
        v.co.x *= 1.0 + rng.uniform(-0.08, 0.08)
        v.co.y *= 1.0 + rng.uniform(-0.08, 0.08)
    ash_mat = _make_procedural_pbr_mat("FirepitAshMat", (0.06, 0.045, 0.038), roughness=0.96)
    ash_obj = _create_box_uv_mesh("FirepitAshBed", bm_ash, ash_mat)

    bm_coals = bmesh.new()
    for i in range(18):
        ang = i * 2.39996 + rng.uniform(-0.2, 0.2)
        rad = math.sqrt((i + 0.5) / 18.0) * 0.26
        cx, cy = math.cos(ang) * rad, math.sin(ang) * rad
        tmp = bmesh.new()
        bmesh.ops.create_icosphere(tmp, subdivisions=1, radius=rng.uniform(0.032, 0.055))
        bmesh.ops.scale(tmp, vec=(rng.uniform(0.8, 1.3), rng.uniform(0.8, 1.3), rng.uniform(0.45, 0.75)), verts=tmp.verts)
        bmesh.ops.transform(tmp, matrix=Matrix.Translation(Vector((cx, cy, 0.045 + rng.uniform(0.0, 0.035)))), verts=tmp.verts)
        me_t = bpy.data.meshes.new("_c")
        tmp.to_mesh(me_t); tmp.free()
        bm_coals.from_mesh(me_t)
        bpy.data.meshes.remove(me_t)
    coal_mat = _make_procedural_pbr_mat(
        "FirepitEmberCoalsMat",
        (0.24, 0.04, 0.01),
        roughness=0.88,
        emission_rgb=(1.0, 0.22, 0.02),
        emission_strength=3.6,
    )
    coals_obj = _create_box_uv_mesh("FirepitEmberCoals", bm_coals, coal_mat)
    objs.extend([ash_obj, coals_obj])
    return _export_glb(objs, "ArroyoStoneFirepit")


# ------------------------------------------------------------------------------
# 2. ArroyoTribalBed.glb (aybed1/2.frm — authentic raised wooden tribal cot)
# ------------------------------------------------------------------------------
def build_tribal_bed(fetcher: Ba2Fetcher, cfg: PipelineConfig) -> Path:
    _clear_scene()
    # Grab authentic FO4/FNV PBR materials: weathered wood, cloth mattress, tribal rug weave
    wood_src = _import_nif_pbr(fetcher, cfg, "meshes/fnv/furniture/shelveswoodenshelf01.nif")
    wood_base_mat = wood_src[0].data.materials[0]
    cloth_src = _import_nif_pbr(fetcher, cfg, "meshes/furniture/sleepingbag01.nif")
    cloth_base_mat = cloth_src[0].data.materials[0]
    rug_src = _import_glb(PROJECT_ROOT / "Assets" / "Arroyo" / "Overhaul" / "ArroyoRug01.glb")
    rug_base_mat = rug_src[0].data.materials[0]

    mat_wood = _make_procedural_pbr_mat("TribalBedWood", (0.28, 0.20, 0.14), tex_source_mat=wood_base_mat, tint_rgb=(0.76, 0.66, 0.56), desat=0.18, gamma=1.08)
    mat_weave = _make_procedural_pbr_mat("TribalBedWovenSide", (0.14, 0.16, 0.11), tex_source_mat=rug_base_mat, tint_rgb=(0.30, 0.35, 0.24), desat=0.55, gamma=1.18)
    mat_mattress = _make_procedural_pbr_mat("TribalBedMattress", (0.58, 0.52, 0.40), tex_source_mat=cloth_base_mat, tint_rgb=(0.98, 0.93, 0.80), desat=0.28, gamma=1.02)
    mat_pillow = _make_procedural_pbr_mat("TribalBedPillow", (0.54, 0.49, 0.42), tex_source_mat=cloth_base_mat, tint_rgb=(0.82, 0.78, 0.70), desat=0.45, gamma=1.06)
    mat_blanket = _make_procedural_pbr_mat("TribalBedBlanket", (0.42, 0.39, 0.35), tex_source_mat=cloth_base_mat, tint_rgb=(0.66, 0.62, 0.55), desat=0.52, gamma=1.10)
    mat_rope = _make_procedural_pbr_mat("TribalBedRope", (0.48, 0.39, 0.27), roughness=0.92)

    for src_list in (wood_src, cloth_src, rug_src):
        for o in src_list:
            bpy.data.objects.remove(o, do_unlink=True)

    # Dimensions (Blender X=length 2.02m, Y=width 1.00m, Z=up)
    L, W = 2.02, 1.00
    hx, hy = L * 0.5, W * 0.5
    deck_z = 0.40

    # A) Rustic timber legs & rails
    bm_wood = bmesh.new()
    leg_positions = [(-hx + 0.08, -hy + 0.07), (hx - 0.08, -hy + 0.07), (-hx + 0.08, hy - 0.07), (hx - 0.08, hy - 0.07)]
    for i, (lx, ly) in enumerate(leg_positions):
        _add_organic_cylinder(bm_wood, Vector((lx, ly, 0.0)), Vector((lx, ly, deck_z + 0.05)), 0.042, 0.036, segs=10, rings=4, seed=10 + i)
    # Lower horizontal stretcher rails & top bedframe poles
    for ly in (-hy + 0.07, hy - 0.07):
        _add_organic_cylinder(bm_wood, Vector((-hx + 0.04, ly, 0.16)), Vector((hx - 0.04, ly, 0.16)), 0.028, 0.028, segs=8, rings=5, seed=20)
        _add_organic_cylinder(bm_wood, Vector((-hx + 0.02, ly, deck_z)), Vector((hx - 0.02, ly, deck_z)), 0.038, 0.036, segs=10, rings=6, seed=22)
    for lx in (-hx + 0.08, hx - 0.08):
        _add_organic_cylinder(bm_wood, Vector((lx, -hy + 0.05, 0.16)), Vector((lx, hy - 0.05, 0.16)), 0.028, 0.028, segs=8, rings=4, seed=25)
        _add_organic_cylinder(bm_wood, Vector((lx, -hy + 0.03, deck_z)), Vector((lx, hy - 0.03, deck_z)), 0.038, 0.036, segs=10, rings=4, seed=27)
    # Wooden slats under mattress
    for s in range(7):
        sx = -hx + 0.22 + s * ((L - 0.44) / 6.0)
        _add_beveled_plank(bm_wood, Vector((sx, 0.0, deck_z - 0.01)), Vector((0.10, W - 0.12, 0.028)), bevel_w=0.005)
    wood_obj = _create_box_uv_mesh("BedWoodFrame", bm_wood, mat_wood, uv_scale=1.1)

    # B) Dark woven skirt/side banding under bed edges (iconic aybed1/2 green-umber woven apron!)
    bm_weave = bmesh.new()
    _add_beveled_plank(bm_weave, Vector((0.0, -hy + 0.065, 0.28)), Vector((L - 0.18, 0.032, 0.21)), bevel_w=0.006)
    _add_beveled_plank(bm_weave, Vector((0.0, hy - 0.065, 0.28)), Vector((L - 0.18, 0.032, 0.21)), bevel_w=0.006)
    _add_beveled_plank(bm_weave, Vector((-hx + 0.075, 0.0, 0.28)), Vector((0.032, W - 0.16, 0.21)), bevel_w=0.006)
    _add_beveled_plank(bm_weave, Vector((hx - 0.075, 0.0, 0.28)), Vector((0.032, W - 0.16, 0.21)), bevel_w=0.006)
    weave_obj = _create_box_uv_mesh("BedWovenSkirt", bm_weave, mat_weave, uv_scale=1.8)

    # C) Softly contoured woven-straw / rawhide mattress pad
    bm_mat = bmesh.new()
    bmesh.ops.create_cube(bm_mat, size=1.0)
    bmesh.ops.subdivide_edges(bm_mat, edges=list(bm_mat.edges), cuts=6, use_grid_fill=True)
    rng = random.Random(77)
    for v in bm_mat.verts:
        x = v.co.x * (L - 0.08)
        y = v.co.y * (W - 0.06)
        z = v.co.z * 0.14
        # Soft pillowed edges & subtle organic sag in the middle
        nx, ny = abs(v.co.x) * 2.0, abs(v.co.y) * 2.0
        edge_round = max(0.0, 1.0 - max(nx, ny) ** 5)
        if v.co.z > 0:
            z = 0.07 * (0.68 + 0.36 * edge_round) - 0.015 * math.exp(-((x / 0.6) ** 2 + (y / 0.35) ** 2))
            z += math.sin(x * 7.0 + y * 5.0) * 0.006 + rng.uniform(-0.003, 0.003)
        else:
            z = -0.065 * (0.85 + 0.15 * edge_round)
        v.co = Vector((x, y, deck_z + 0.07 + z))
    mattress_obj = _create_box_uv_mesh("BedMattress", bm_mat, mat_mattress, uv_scale=0.95)

    # D) Rope lashings along the mattress perimeter (exact visual signature on aybed1/2!)
    bm_rope = bmesh.new()
    for i in range(9):
        rx = -hx + 0.14 + i * ((L - 0.28) / 8.0)
        for side in (-1.0, 1.0):
            _add_organic_cylinder(
                bm_rope,
                Vector((rx, side * (hy - 0.03), deck_z - 0.01)),
                Vector((rx, side * (hy - 0.03), deck_z + 0.13)),
                0.013, 0.013, segs=6, rings=2, jitter=0.001, seed=100 + i,
            )
    rope_obj = _create_box_uv_mesh("BedRopeLashings", bm_rope, mat_rope, uv_scale=2.0)

    # E) Rounded tribal pillow on the left head end (-X)
    bm_pil = bmesh.new()
    bmesh.ops.create_icosphere(bm_pil, subdivisions=3, radius=1.0)
    for v in bm_pil.verts:
        px = v.co.x * 0.19
        py = v.co.y * 0.35
        pz = v.co.z * 0.078
        if pz < 0:
            pz *= 0.45
        pz += math.sin(py * 9.0) * 0.006
        v.co = Vector((-hx + 0.28 + px, py, deck_z + 0.175 + pz))
    pillow_obj = _create_box_uv_mesh("BedPillow", bm_pil, mat_pillow, uv_scale=1.6)

    # F) Folded blanket resting neatly across the foot end (+X)
    bm_blk = bmesh.new()
    bmesh.ops.create_cube(bm_blk, size=1.0)
    bmesh.ops.subdivide_edges(bm_blk, edges=list(bm_blk.edges), cuts=5, use_grid_fill=True)
    for v in bm_blk.verts:
        bx = v.co.x * 0.48
        by = v.co.y * (W - 0.12)
        bz = v.co.z * 0.072
        edge = max(abs(v.co.x), abs(v.co.y)) * 2.0
        if v.co.z > 0:
            bz = 0.038 * (0.72 + 0.30 * max(0.0, 1.0 - edge ** 4)) + math.sin(by * 10.0) * 0.005
        v.co = Vector((hx - 0.34 + bx, by, deck_z + 0.165 + bz))
    blanket_obj = _create_box_uv_mesh("BedFoldedBlanket", bm_blk, mat_blanket, uv_scale=1.4)

    return _export_glb([wood_obj, weave_obj, mattress_obj, rope_obj, pillow_obj, blanket_obj], "ArroyoTribalBed")


# ------------------------------------------------------------------------------
# 3. ArroyoTribalShelf.glb (abkshlf1/2.frm — rustic 2-tier wooden shelf w/ pots)
# ------------------------------------------------------------------------------
def build_tribal_shelf(fetcher: Ba2Fetcher, cfg: PipelineConfig) -> Path:
    _clear_scene()
    wood_src = _import_nif_pbr(fetcher, cfg, "meshes/fnv/furniture/shelveswoodenshelf01.nif")
    wood_base_mat = wood_src[0].data.materials[0]
    mat_wood = _make_procedural_pbr_mat("TribalShelfWood", (0.34, 0.26, 0.19), tex_source_mat=wood_base_mat, tint_rgb=(0.86, 0.78, 0.68), desat=0.22, gamma=1.04)
    mat_wood_dark = _make_procedural_pbr_mat("TribalShelfTrim", (0.22, 0.16, 0.11), tex_source_mat=wood_base_mat, tint_rgb=(0.56, 0.48, 0.40), desat=0.25, gamma=1.12)
    for o in wood_src:
        bpy.data.objects.remove(o, do_unlink=True)

    # Dimensions: Blender X=width 1.46m, Y=depth 0.44m (back at +Y -> Godot -Z, front open at -Y -> Godot +Z!), Z=height 1.00m
    W, D, H = 1.46, 0.44, 1.00
    hw, hd = W * 0.5, D * 0.5
    shelf_z1 = 0.15
    shelf_z2 = 0.58

    bm_wood = bmesh.new()
    # 4 corner posts
    for sx in (-hw + 0.032, hw - 0.032):
        for sy in (-hd + 0.032, hd - 0.032):
            _add_beveled_plank(bm_wood, Vector((sx, sy, H * 0.5)), Vector((0.056, 0.056, H)), bevel_w=0.006)
    # 2 shelf decks (3 rustic planks each)
    for sz in (shelf_z1, shelf_z2):
        for py in (-0.125, 0.0, 0.125):
            _add_beveled_plank(bm_wood, Vector((0.0, py, sz)), Vector((W - 0.05, 0.118, 0.034)), bevel_w=0.005)
    # Backboard slats (at +Y -> Godot -Z, hugging the tent wall!)
    for bi in range(4):
        bz = 0.20 + bi * 0.21
        _add_beveled_plank(bm_wood, Vector((0.0, hd - 0.022, bz)), Vector((W - 0.04, 0.028, 0.195)), bevel_w=0.004)
    # Side panels (left & right ends with rustic boards)
    for sx in (-hw + 0.022, hw - 0.022):
        _add_beveled_plank(bm_wood, Vector((sx, 0.0, 0.36)), Vector((0.028, D - 0.06, 0.38)), bevel_w=0.004)
        _add_beveled_plank(bm_wood, Vector((sx, 0.0, 0.78)), Vector((0.028, D - 0.06, 0.36)), bevel_w=0.004)
    shelf_body = _create_box_uv_mesh("ShelfWoodBody", bm_wood, mat_wood, uv_scale=1.0)

    # Cross-bracing & woven side trim (authentic abkshlf1/2 side detail!)
    bm_trim = bmesh.new()
    for sx in (-hw - 0.006, hw + 0.006):
        _add_beveled_plank(bm_trim, Vector((sx, 0.0, 0.36)), Vector((0.018, D * 0.88, 0.034)), rot_euler=(0.58, 0.0, 0.0), bevel_w=0.004)
        _add_beveled_plank(bm_trim, Vector((sx, 0.0, 0.36)), Vector((0.018, D * 0.88, 0.034)), rot_euler=(-0.58, 0.0, 0.0), bevel_w=0.004)
        _add_beveled_plank(bm_trim, Vector((sx, 0.0, 0.76)), Vector((0.018, D * 0.88, 0.034)), rot_euler=(0.55, 0.0, 0.0), bevel_w=0.004)
        _add_beveled_plank(bm_trim, Vector((sx, 0.0, 0.76)), Vector((0.018, D * 0.88, 0.034)), rot_euler=(-0.55, 0.0, 0.0), bevel_w=0.004)
    # Front rail trim under shelves
    _add_beveled_plank(bm_trim, Vector((0.0, -hd + 0.018, shelf_z1 - 0.024)), Vector((W - 0.08, 0.026, 0.034)), bevel_w=0.004)
    _add_beveled_plank(bm_trim, Vector((0.0, -hd + 0.018, shelf_z2 - 0.024)), Vector((W - 0.08, 0.026, 0.034)), bevel_w=0.004)
    shelf_trim = _create_box_uv_mesh("ShelfWoodTrim", bm_trim, mat_wood_dark, uv_scale=1.4)

    all_objs = [shelf_body, shelf_trim]

    # Stock the 2 shelves with authentic scaled tribal pottery (matching abkshlf1/2.frm!)
    def place_prop_on_shelf(glb_path: Path, pos: Vector, target_w: float, yaw_deg: float = 0.0, name_prefix: str = "ShelfItem") -> None:
        if not glb_path.exists():
            return
        loaded = _import_glb(glb_path)
        if not loaded:
            return
        pts = [v.co for o in loaded for v in o.data.vertices]
        mn = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
        mx = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
        span = max(mx.x - mn.x, mx.y - mn.y, 0.01)
        sc = target_w / span
        c_xy = Vector((0.5 * (mn.x + mx.x), 0.5 * (mn.y + mx.y), mn.z))
        xf = Matrix.Translation(pos) @ Matrix.Rotation(math.radians(yaw_deg), 4, "Z") @ Matrix.Scale(sc, 4) @ Matrix.Translation(-c_xy)
        for idx_o, o in enumerate(loaded):
            o.name = f"{name_prefix}_{idx_o}"
            o.data.transform(xf)
            o.data.update()
            all_objs.append(o)

    ov = PROJECT_ROOT / "Assets" / "Arroyo" / "Overhaul"
    v13 = PROJECT_ROOT / "Assets" / "Arroyo" / "Vault13"
    # Upper shelf (z = shelf_z2 + 0.017 = 0.597): wide bowl left, small pot mid, clay pot right
    place_prop_on_shelf(v13 / "V13_MortarPestle.glb", Vector((-0.44, -0.02, shelf_z2 + 0.017)), 0.30, 25.0, "TopBowlLeft")
    place_prop_on_shelf(ov / "ArroyoClayPot01.glb", Vector((0.02, 0.03, shelf_z2 + 0.017)), 0.19, -35.0, "TopPotMid")
    place_prop_on_shelf(ov / "ArroyoClayPot02.glb", Vector((0.42, -0.01, shelf_z2 + 0.017)), 0.24, 50.0, "TopJarRight")
    # Lower shelf (z = shelf_z1 + 0.017 = 0.167): rounded pot left, wide basin center-right, clay cup far right
    place_prop_on_shelf(v13 / "V13_VaseShort.glb", Vector((-0.46, 0.02, shelf_z1 + 0.017)), 0.25, 15.0, "BotPotLeft")
    place_prop_on_shelf(v13 / "V13_MortarPestle.glb", Vector((0.05, -0.02, shelf_z1 + 0.017)), 0.34, 140.0, "BotBasinMid")
    place_prop_on_shelf(v13 / "V13_ClayBucket.glb", Vector((0.48, 0.01, shelf_z1 + 0.017)), 0.24, -20.0, "BotBucketRight")

    return _export_glb(all_objs, "ArroyoTribalShelf")


# ------------------------------------------------------------------------------
# 4. ArroyoTallClayJar.glb (arvase2.frm — tall red-brown coiled terracotta jar)
# ------------------------------------------------------------------------------
def _build_terracotta_pbr_material() -> bpy.types.Material:
    """Create a seamless 512x512 hand-coiled reddish-brown terracotta PBR material matching arvase2.frm."""
    size = 512
    yy, xx = np.mgrid[0:size, 0:size].astype(np.float32) / float(size)
    # Multi-frequency seamless noise via trigonometric sums (periodic in [0..1] along U!)
    ang = xx * math.tau
    grain = (
        0.45 * np.sin(ang * 5.0 + yy * 19.0)
        + 0.30 * np.cos(ang * 11.0 - yy * 37.0 + 1.2)
        + 0.25 * np.sin(ang * 23.0 + yy * 71.0 - 0.7)
    )
    rng = np.random.default_rng(244)
    micro = rng.normal(0.0, 0.06, size=(size, size)).astype(np.float32)
    # Horizontal coiled-clay bands + subtle vertical hand-smoothed striations matching arvase2.frm
    coils = np.sin(yy * 28.0 * math.tau + grain * 0.85) * 0.5 + 0.5
    fine_coils = np.sin(yy * 64.0 * math.tau + grain * 0.4) * 0.5 + 0.5
    # Subtle darker decorative tribal terracotta bands near upper shoulder and belly
    band1 = np.exp(-((yy - 0.70) / 0.045) ** 2)
    band2 = np.exp(-((yy - 0.44) / 0.035) ** 2)
    band3 = np.exp(-((yy - 0.22) / 0.040) ** 2)
    # Earthy kiln-fired soot darkening near the base and rim
    base_soot = np.clip((0.18 - yy) / 0.18, 0.0, 1.0)
    rim_wear = np.clip((yy - 0.90) / 0.10, 0.0, 1.0)

    # Warm terracotta clay palette (matches arvase2.frm in User Image 1!)
    base_r = 0.43 + 0.09 * coils + 0.04 * fine_coils + 0.05 * grain + micro
    base_g = 0.23 + 0.06 * coils + 0.025 * fine_coils + 0.035 * grain + micro * 0.7
    base_b = 0.15 + 0.04 * coils + 0.015 * fine_coils + 0.02 * grain + micro * 0.5

    # Weave horizontal terracotta-ochre & dark-umber kiln marks
    stripe_mask = np.clip(band1 * 0.55 + band2 * 0.40 + band3 * 0.35, 0.0, 0.65)
    dark_mul = (1.0 - 0.36 * stripe_mask) * (1.0 - 0.30 * base_soot) * (1.0 + 0.12 * rim_wear)
    rgb = np.stack([
        np.clip(base_r * dark_mul, 0.04, 0.85),
        np.clip(base_g * dark_mul, 0.03, 0.65),
        np.clip(base_b * dark_mul, 0.02, 0.50),
    ], axis=-1)

    # Height -> OpenGL normal map for tactile coiled clay relief
    height = np.clip(0.5 + 0.28 * (coils - 0.5) + 0.14 * (fine_coils - 0.5) + 0.12 * grain + micro * 0.8, 0.0, 1.0)
    dh_dx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) * 2.2
    dh_dy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) * 2.6
    nz = np.ones_like(height)
    inv_len = 1.0 / np.sqrt(dh_dx * dh_dx + dh_dy * dh_dy + nz * nz)
    n_rgb = np.stack([(-dh_dx * inv_len) * 0.5 + 0.5, (-dh_dy * inv_len) * 0.5 + 0.5, (nz * inv_len) * 0.5 + 0.5], axis=-1)

    rough = np.clip(0.84 - 0.10 * coils + 0.08 * base_soot + micro * 0.25, 0.68, 0.96)

    def make_packed_img(name: str, data_rgb: np.ndarray, is_data: bool) -> bpy.types.Image:
        img = bpy.data.images.new(name, size, size, alpha=False)
        if is_data:
            img.colorspace_settings.name = "Non-Color"
        rgba = np.ones((size, size, 4), dtype=np.float32)
        rgba[:, :, :3] = data_rgb
        img.pixels.foreach_set(rgba.ravel())
        img.pack()
        return img

    img_col = make_packed_img("ArroyoTerracotta_Albedo", rgb, False)
    img_nrm = make_packed_img("ArroyoTerracotta_Normal", n_rgb, True)
    img_rgh = make_packed_img("ArroyoTerracotta_Rough", np.stack([rough, rough, rough], axis=-1), True)

    mat = bpy.data.materials.new("ArroyoTerracottaJarMat")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    tex_col = nt.nodes.new("ShaderNodeTexImage"); tex_col.image = img_col
    tex_nrm = nt.nodes.new("ShaderNodeTexImage"); tex_nrm.image = img_nrm
    tex_rgh = nt.nodes.new("ShaderNodeTexImage"); tex_rgh.image = img_rgh
    nrm_node = nt.nodes.new("ShaderNodeNormalMap"); nrm_node.inputs["Strength"].default_value = 0.75
    nt.links.new(tex_col.outputs["Color"], bsdf.inputs["Base Color"])
    nt.links.new(tex_rgh.outputs["Color"], bsdf.inputs["Roughness"])
    nt.links.new(tex_nrm.outputs["Color"], nrm_node.inputs["Color"])
    nt.links.new(nrm_node.outputs["Normal"], bsdf.inputs["Normal"])
    bsdf.inputs["Metallic"].default_value = 0.0
    return mat


def build_tall_clay_jar() -> Path:
    _clear_scene()
    mat_clay = _build_terracotta_pbr_material()
    mat_inside = _make_procedural_pbr_mat("ArroyoJarInteriorMat", (0.11, 0.055, 0.038), roughness=0.95)

    # Lathe profile matching arvase2.frm (tall ovoid barrel-jar: diameter ~0.48m, height ~0.82m)
    profile = [
        (0.00, 0.000),
        (0.00, 0.135),
        (0.06, 0.175),
        (0.16, 0.212),
        (0.30, 0.236),
        (0.46, 0.242),
        (0.60, 0.234),
        (0.71, 0.210),
        (0.78, 0.178),
        (0.815, 0.162),
        (0.825, 0.148),
        (0.805, 0.132),
        (0.68, 0.155),
        (0.50, 0.160),
        (0.50, 0.000),
    ]
    segs = 28
    rng = random.Random(244)
    bm = bmesh.new()
    uv_layer = bm.loops.layers.uv.verify()
    rings: list[list[bmesh.types.BMVert]] = []
    for ri, (pz, pr) in enumerate(profile):
        row = []
        if pr <= 1e-4:
            row.append(bm.verts.new(Vector((0.0, 0.0, pz))))
        else:
            coil = math.sin(pz * 52.0) * 0.0032 if 0.08 <= pz <= 0.78 else 0.0
            for si in range(segs):
                ang = si * (math.tau / segs)
                wobble = math.sin(ang * 3.0 + pz * 5.0) * 0.0025 + rng.uniform(-0.001, 0.001)
                r = max(0.01, pr + coil + wobble)
                row.append(bm.verts.new(Vector((math.cos(ang) * r, math.sin(ang) * r, pz))))
        rings.append(row)

    for ri in range(len(profile) - 1):
        r0, r1 = rings[ri], rings[ri + 1]
        is_inner = ri >= 10
        v0 = min(1.0, profile[ri][0] / 0.825)
        v1 = min(1.0, profile[ri + 1][0] / 0.825)
        if len(r0) == 1 and len(r1) > 1:
            for si in range(segs):
                sn = (si + 1) % segs
                f = bm.faces.new((r0[0], r1[sn], r1[si]))
                f.material_index = 1 if is_inner else 0
                for lp in f.loops:
                    lp[uv_layer].uv = (si / segs, v1)
        elif len(r0) > 1 and len(r1) == 1:
            for si in range(segs):
                sn = (si + 1) % segs
                f = bm.faces.new((r0[si], r0[sn], r1[0]))
                f.material_index = 1 if is_inner else 0
                for lp in f.loops:
                    lp[uv_layer].uv = (si / segs, v0)
        else:
            for si in range(segs):
                sn = (si + 1) % segs
                f = bm.faces.new((r0[si], r0[sn], r1[sn], r1[si]))
                f.material_index = 1 if is_inner else 0
                u0, u1 = si / segs, (si + 1) / segs
                f.loops[0][uv_layer].uv = (u0, v0)
                f.loops[1][uv_layer].uv = (u1, v0)
                f.loops[2][uv_layer].uv = (u1, v1)
                f.loops[3][uv_layer].uv = (u0, v1)

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new("ArroyoTallClayJar_Mesh")
    bm.to_mesh(me)
    bm.free()
    me.materials.append(mat_clay)
    me.materials.append(mat_inside)
    for p in me.polygons:
        p.use_smooth = True
    jar_obj = bpy.data.objects.new("ArroyoTallClayJar", me)
    bpy.context.collection.objects.link(jar_obj)
    return _export_glb([jar_obj], "ArroyoTallClayJar")


# ------------------------------------------------------------------------------
# 5. ArroyoShallowBowl.glb (bowl2.frm — shallow clay/stone basin without pestle)
# ------------------------------------------------------------------------------
def build_shallow_bowl() -> Path:
    _clear_scene()
    # Reuse terracotta-stone PBR recipe tinted into authentic bowl2.frm dark slate rim & warm tan clay interior
    size = 512
    yy, xx = np.mgrid[0:size, 0:size].astype(np.float32) / float(size)
    ang = xx * math.tau
    grain = 0.5 * np.sin(ang * 7.0 + yy * 23.0) + 0.5 * np.cos(ang * 13.0 - yy * 41.0)
    rng = np.random.default_rng(796)
    micro = rng.normal(0.0, 0.04, size=(size, size)).astype(np.float32)

    # Outer rim (yy < 0.52) dark weathered charcoal-clay stone; inner concave floor (yy >= 0.52) warm ochre-tan clay!
    inner_blend = np.clip((yy - 0.48) / 0.12, 0.0, 1.0)
    out_r, out_g, out_b = 0.22 + 0.03 * grain, 0.21 + 0.03 * grain, 0.23 + 0.03 * grain
    in_r, in_g, in_b = 0.46 + 0.04 * grain, 0.36 + 0.035 * grain, 0.23 + 0.025 * grain
    r = out_r * (1.0 - inner_blend) + in_r * inner_blend + micro
    g = out_g * (1.0 - inner_blend) + in_g * inner_blend + micro * 0.85
    b = out_b * (1.0 - inner_blend) + in_b * inner_blend + micro * 0.70
    rgb = np.stack([np.clip(r, 0.05, 0.85), np.clip(g, 0.05, 0.78), np.clip(b, 0.05, 0.70)], axis=-1)

    height = np.clip(0.5 + 0.14 * grain + micro * 1.2, 0.0, 1.0)
    dh_dx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) * 1.8
    dh_dy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) * 1.8
    inv_l = 1.0 / np.sqrt(dh_dx * dh_dx + dh_dy * dh_dy + 1.0)
    n_rgb = np.stack([(-dh_dx * inv_l) * 0.5 + 0.5, (-dh_dy * inv_l) * 0.5 + 0.5, inv_l * 0.5 + 0.5], axis=-1)

    def pack_img(name: str, data_rgb: np.ndarray, is_data: bool) -> bpy.types.Image:
        img = bpy.data.images.new(name, size, size, alpha=False)
        if is_data:
            img.colorspace_settings.name = "Non-Color"
        rgba = np.ones((size, size, 4), dtype=np.float32)
        rgba[:, :, :3] = data_rgb
        img.pixels.foreach_set(rgba.ravel())
        img.pack()
        return img

    mat = bpy.data.materials.new("ArroyoShallowBowlMat")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    tc = nt.nodes.new("ShaderNodeTexImage"); tc.image = pack_img("ShallowBowl_Albedo", rgb, False)
    tn = nt.nodes.new("ShaderNodeTexImage"); tn.image = pack_img("ShallowBowl_Normal", n_rgb, True)
    nm = nt.nodes.new("ShaderNodeNormalMap"); nm.inputs["Strength"].default_value = 0.65
    nt.links.new(tc.outputs["Color"], bsdf.inputs["Base Color"])
    nt.links.new(tn.outputs["Color"], nm.inputs["Color"])
    nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
    bsdf.inputs["Roughness"].default_value = 0.86
    bsdf.inputs["Metallic"].default_value = 0.0

    # Lathe profile: wide low basin (0.60m diameter x 0.14m tall) matching bowl2.frm
    profile = [
        (0.000, 0.000, 0.05),
        (0.000, 0.215, 0.15),
        (0.040, 0.268, 0.26),
        (0.095, 0.296, 0.36),
        (0.132, 0.302, 0.44),
        (0.142, 0.290, 0.48),
        (0.132, 0.268, 0.53),
        (0.085, 0.244, 0.68),
        (0.044, 0.180, 0.82),
        (0.036, 0.000, 0.96),
    ]
    segs = 28
    bm = bmesh.new()
    uv_layer = bm.loops.layers.uv.verify()
    rings: list[list[bmesh.types.BMVert]] = []
    for pz, pr, _ in profile:
        if pr <= 1e-4:
            rings.append([bm.verts.new(Vector((0.0, 0.0, pz)))])
        else:
            row = []
            for si in range(segs):
                ang_s = si * (math.tau / segs)
                wob = math.sin(ang_s * 3.0) * 0.003
                row.append(bm.verts.new(Vector((math.cos(ang_s) * (pr + wob), math.sin(ang_s) * (pr + wob), pz))))
            rings.append(row)

    for ri in range(len(profile) - 1):
        r0, r1 = rings[ri], rings[ri + 1]
        v0, v1 = profile[ri][2], profile[ri + 1][2]
        if len(r0) == 1 and len(r1) > 1:
            for si in range(segs):
                sn = (si + 1) % segs
                f = bm.faces.new((r0[0], r1[sn], r1[si]))
                for lp in f.loops:
                    lp[uv_layer].uv = (si / segs, v1)
        elif len(r0) > 1 and len(r1) == 1:
            for si in range(segs):
                sn = (si + 1) % segs
                f = bm.faces.new((r0[si], r0[sn], r1[0]))
                for lp in f.loops:
                    lp[uv_layer].uv = (si / segs, v0)
        else:
            for si in range(segs):
                sn = (si + 1) % segs
                f = bm.faces.new((r0[si], r0[sn], r1[sn], r1[si]))
                u0, u1 = si / segs, (si + 1) / segs
                f.loops[0][uv_layer].uv = (u0, v0)
                f.loops[1][uv_layer].uv = (u1, v0)
                f.loops[2][uv_layer].uv = (u1, v1)
                f.loops[3][uv_layer].uv = (u0, v1)

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new("ArroyoShallowBowl_Mesh")
    bm.to_mesh(me)
    bm.free()
    me.materials.append(mat)
    for p in me.polygons:
        p.use_smooth = True
    obj = bpy.data.objects.new("ArroyoShallowBowl", me)
    bpy.context.collection.objects.link(obj)
    return _export_glb([obj], "ArroyoShallowBowl")


# ------------------------------------------------------------------------------
# 6. ArroyoGroundBedroll.glb (bed3/4.frm — wasteland ground bedroll/mattress)
# ------------------------------------------------------------------------------
def build_ground_bedroll(fetcher: Ba2Fetcher, cfg: PipelineConfig) -> Path:
    _clear_scene()
    objs = _import_nif_pbr(fetcher, cfg, "meshes/furniture/sleepingbag01.nif")
    _bake_and_normalize(objs, scale_factor=1.0 / 70.0)
    pts = [v.co for o in objs for v in o.data.vertices]
    sx = max(p.x for p in pts) - min(p.x for p in pts)
    sy = max(p.y for p in pts) - min(p.y for p in pts)
    if sy > sx:
        for o in objs:
            o.data.transform(Matrix.Rotation(math.pi * 0.5, 4, "Z"))
            o.data.update()
        pts = [v.co for o in objs for v in o.data.vertices]
        sx = max(p.x for p in pts) - min(p.x for p in pts)
    s = 1.88 / max(sx, 0.1)
    for o in objs:
        o.data.transform(Matrix.Scale(s, 4))
        o.data.update()
        for m in o.data.materials:
            if m:
                _tint_material_albedo(m, (0.76, 0.75, 0.72), desat=0.68, gamma=1.06)
    _bake_and_normalize(objs, scale_factor=1.0)
    return _export_glb(objs, "ArroyoGroundBedroll")


# ------------------------------------------------------------------------------
# 7. ArroyoHayPile.glb (haybed01..06.frm — Brahmin corral dry straw mound)
# ------------------------------------------------------------------------------
def build_hay_pile(fetcher: Ba2Fetcher, cfg: PipelineConfig) -> Path:
    _clear_scene()
    # Build organic multi-toned earthy golden-brown dry straw pile with ~210 real 3D curved straw stalks
    # (linear RGB calibrated to match haybed01..06.frm under ACES desert sun — warm ochre straw, never pale cream!)
    mat_core = _make_procedural_pbr_mat("ArroyoHayCoreMat", (0.065, 0.045, 0.015), roughness=0.96)
    mat_straw_a = _make_procedural_pbr_mat("ArroyoHayStrawA", (0.125, 0.088, 0.026), roughness=0.93)
    mat_straw_b = _make_procedural_pbr_mat("ArroyoHayStrawB", (0.185, 0.132, 0.042), roughness=0.91)

    rng = random.Random(5680)
    bm_core = bmesh.new()
    bmesh.ops.create_icosphere(bm_core, subdivisions=3, radius=0.46)
    for v in bm_core.verts:
        r = math.hypot(v.co.x, v.co.y)
        if v.co.z < 0.0:
            v.co.z = 0.0
        else:
            v.co.z = v.co.z * 0.25 * max(0.05, 1.0 - (r / 0.52) ** 1.6) + rng.uniform(0.0, 0.018)
        v.co.x *= 1.15 + rng.uniform(-0.08, 0.08)
        v.co.y *= 0.86 + rng.uniform(-0.08, 0.08)
    core_obj = _create_box_uv_mesh("HayCore", bm_core, mat_core, uv_scale=2.0)

    bm_a = bmesh.new()
    bm_b = bmesh.new()
    for i in range(210):
        ang = rng.uniform(0.0, math.tau)
        rad = math.sqrt(rng.random()) * 0.54
        cx, cy = math.cos(ang) * rad * 1.15, math.sin(ang) * rad * 0.88
        cz = max(0.012, 0.12 * max(0.0, 1.0 - (rad / 0.58) ** 1.6) + rng.uniform(0.0, 0.04))
        yaw = rng.uniform(0.0, math.tau)
        pitch = rng.uniform(-0.24, 0.24)
        stalk_len = rng.uniform(0.22, 0.44)
        target_bm = bm_a if (i % 3 != 0) else bm_b
        _add_beveled_plank(
            target_bm,
            Vector((cx, cy, cz)),
            Vector((stalk_len, rng.uniform(0.016, 0.028), rng.uniform(0.008, 0.014))),
            rot_euler=(pitch, rng.uniform(-0.18, 0.18), yaw),
            bevel_w=0.0,
        )
    straw_a = _create_box_uv_mesh("HayStalksDark", bm_a, mat_straw_a, uv_scale=2.0)
    straw_b = _create_box_uv_mesh("HayStalksLight", bm_b, mat_straw_b, uv_scale=2.0)
    return _export_glb([core_obj, straw_a, straw_b], "ArroyoHayPile")


# ------------------------------------------------------------------------------
# 8. ArroyoSkullTotem.glb (sklpole1..3.frm — bleached bone & skull tribal totem)
# ------------------------------------------------------------------------------
def build_skull_totem(fetcher: Ba2Fetcher, cfg: PipelineConfig) -> Path:
    _clear_scene()
    # Authentic FO4 bleached bone & skull meshes (zero bright blue Khan rag!):
    # Tripod of 3 gnarled bleached driftwood/bone poles bound with dark leather twine,
    # two human skulls lashed at midsection, crowned by a weathered Brahmin skull!
    wood_src = _import_nif_pbr(fetcher, cfg, "meshes/fnv/furniture/shelveswoodenshelf01.nif")
    wood_base_mat = wood_src[0].data.materials[0]
    mat_pole = _make_procedural_pbr_mat(
        "SkullTotemPoleMat", (0.34, 0.31, 0.26), tex_source_mat=wood_base_mat,
        tint_rgb=(0.82, 0.78, 0.70), desat=0.62, gamma=1.02
    )
    mat_bind = _make_procedural_pbr_mat("SkullTotemLeatherMat", (0.11, 0.075, 0.045), roughness=0.92)
    for o in wood_src:
        bpy.data.objects.remove(o, do_unlink=True)

    objs: list[bpy.types.Object] = []

    # A) 3 converging sun-bleached tripod poles (height ~2.05m, splayed base radius ~0.34m matching sklpole1.frm)
    bm_poles = bmesh.new()
    for i in range(3):
        ang = i * (math.tau / 3.0) + 0.35
        base = Vector((math.cos(ang) * 0.34, math.sin(ang) * 0.34, 0.0))
        top = Vector((math.cos(ang + 0.15) * 0.05, math.sin(ang + 0.15) * 0.05, 1.82))
        _add_organic_cylinder(bm_poles, base, top, 0.052, 0.032, segs=10, rings=7, seed=80 + i)
    # Central spine stake rising into crown skull
    _add_organic_cylinder(bm_poles, Vector((0.0, 0.0, 0.20)), Vector((0.0, 0.0, 2.02)), 0.040, 0.026, segs=10, rings=6, seed=91)
    # Two cross-sticks holding the lashed skulls
    _add_organic_cylinder(bm_poles, Vector((-0.26, -0.05, 1.15)), Vector((0.26, 0.05, 1.18)), 0.024, 0.022, segs=8, rings=4, seed=94)
    poles_obj = _create_box_uv_mesh("TotemPoles", bm_poles, mat_pole, uv_scale=1.2)
    objs.append(poles_obj)

    # B) Dark rawhide leather bindings wrapping the neck and tripod junction
    bm_bind = bmesh.new()
    for bz, br, bh in [(0.92, 0.145, 0.05), (1.16, 0.13, 0.06), (1.58, 0.10, 0.06), (1.76, 0.085, 0.05)]:
        for k in range(3):
            bmesh.ops.create_cone(
                bm_bind, cap_ends=True, cap_tris=False, segments=14,
                radius1=br, radius2=br * 0.96, depth=bh * 0.45,
                matrix=Matrix.Translation(Vector((0.0, 0.0, bz + (k - 1) * bh * 0.42)))
                @ Euler((0.08 * (k - 1), -0.06 * (k - 1), k * 0.9)).to_matrix().to_4x4(),
            )
    bind_obj = _create_box_uv_mesh("TotemBindings", bm_bind, mat_bind, uv_scale=2.0)
    objs.append(bind_obj)

    # C) Real FO4 weathered human skulls lashed left & right at midsection (~1.16m)
    def place_nif_mesh(nif_rel: str, target_max_dim: float, pos: Vector, rot_deg: tuple[float, float, float], prefix: str) -> None:
        imported = _import_nif_pbr(fetcher, cfg, nif_rel)
        _bake_and_normalize(imported, scale_factor=1.0 / 70.0)
        pts = [v.co for o in imported for v in o.data.vertices]
        if not pts:
            return
        mn = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
        mx = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
        ctr = (mn + mx) * 0.5
        span = max((mx - mn).x, (mx - mn).y, (mx - mn).z, 0.01)
        sc = target_max_dim / span
        rot_m = Euler(tuple(math.radians(a) for a in rot_deg), "XYZ").to_matrix().to_4x4()
        for idx_o, o in enumerate(imported):
            o.name = f"{prefix}_{idx_o}"
            o.data.transform(Matrix.Translation(-ctr))
            o.data.transform(Matrix.Scale(sc, 4))
            o.data.transform(rot_m)
            o.data.transform(Matrix.Translation(pos))
            o.data.update()
            for m in o.data.materials:
                if m:
                    _tint_material_albedo(m, (0.86, 0.83, 0.76), desat=0.45, gamma=1.04)
            objs.append(o)

    place_nif_mesh("meshes/setdressing/skeletons/bonesskull.nif", 0.25, Vector((-0.17, -0.08, 1.18)), (8.0, -14.0, -35.0), "TotemSkullL")
    place_nif_mesh("meshes/setdressing/skeletons/bonesskull.nif", 0.24, Vector((0.17, -0.07, 1.15)), (6.0, 16.0, 32.0), "TotemSkullR")
    place_nif_mesh("meshes/setdressing/skeletons/bonesskull.nif", 0.22, Vector((0.0, 0.14, 1.24)), (-8.0, 0.0, 178.0), "TotemSkullB")

    # D) Crown weathered Brahmin skull mounted upright on top of the totem (~1.92m, echoing sklpole1's iconic silhouette!)
    place_nif_mesh("meshes/setdressing/brahminskull/brahminskull.nif", 0.56, Vector((0.0, -0.03, 1.92)), (18.0, 0.0, 0.0), "TotemCrownSkull")

    _bake_and_normalize(objs, scale_factor=1.0)
    return _export_glb(objs, "ArroyoSkullTotem")


def render_preview_sheet(glb_paths: list[Path]) -> Path:
    PREVIEW_DIR.mkdir(parents=True, exist_ok=True)
    renders: list[Path] = []
    for p in glb_paths:
        _clear_scene()
        bpy.ops.import_scene.gltf(filepath=str(p))
        meshes = [o for o in bpy.data.objects if o.type == "MESH" and o.data and len(o.data.vertices) > 0]
        pts = [o.matrix_world @ v.co for o in meshes for v in o.data.vertices]
        mn = Vector((min(v.x for v in pts), min(v.y for v in pts), min(v.z for v in pts)))
        mx = Vector((max(v.x for v in pts), max(v.y for v in pts), max(v.z for v in pts)))
        ctr = (mn + mx) * 0.5
        span = max((mx - mn).x, (mx - mn).y, (mx - mn).z, 0.1)

        cam_d = bpy.data.cameras.new("Cam")
        cam_d.type = "ORTHO"
        cam_d.ortho_scale = span * 1.38
        cam = bpy.data.objects.new("Cam", cam_d)
        bpy.context.collection.objects.link(cam)
        cam_dir = Vector((0.72, -1.0, 0.72)).normalized()
        cam.location = ctr + cam_dir * (span * 3.0)
        cam.rotation_euler = (ctr - cam.location).to_track_quat("-Z", "Y").to_euler()
        bpy.context.scene.camera = cam

        sun_d = bpy.data.lights.new("Sun", type="SUN")
        sun_d.energy = 3.5
        sun = bpy.data.objects.new("Sun", sun_d)
        sun.rotation_euler = (math.radians(48), math.radians(15), math.radians(-28))
        bpy.context.collection.objects.link(sun)

        scene = bpy.context.scene
        scene.render.engine = "BLENDER_EEVEE"
        scene.render.resolution_x = 260
        scene.render.resolution_y = 260
        w = bpy.data.worlds.new("W")
        w.use_nodes = True
        bg = w.node_tree.nodes.get("Background")
        if bg:
            bg.inputs[0].default_value = (0.14, 0.12, 0.10, 1.0)
            bg.inputs[1].default_value = 0.9
        scene.world = w
        out_img = PREVIEW_DIR / f"{p.stem}.png"
        scene.render.filepath = str(out_img)
        bpy.ops.render.render(write_still=True)
        renders.append(out_img)

    cols = 4
    rows = math.ceil(len(renders) / cols)
    cell = 260
    W, H = cols * cell, rows * cell
    sheet = np.full((H, W, 4), [0.11, 0.10, 0.09, 1.0], dtype=np.float32)
    for i, rp in enumerate(renders):
        im = bpy.data.images.load(str(rp), check_existing=False)
        arr = np.array(im.pixels[:], dtype=np.float32).reshape((im.size[1], im.size[0], 4))
        bpy.data.images.remove(im)
        c, r = i % cols, i // cols
        y0 = (rows - 1 - r) * cell
        x0 = c * cell
        sheet[y0:y0 + cell, x0:x0 + cell, :] = arr
    out_im = bpy.data.images.new("RevampSheet", W, H, alpha=False)
    out_im.pixels.foreach_set(sheet.ravel())
    out_sheet = PREVIEW_DIR / "arroyo_revamp_sheet.png"
    out_im.filepath_raw = str(out_sheet)
    out_im.file_format = "PNG"
    out_im.save()
    print("[revamp] PREVIEW_SHEET:", out_sheet, flush=True)
    return out_sheet


def main() -> None:
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument("--render", action="store_true")
    ap.add_argument("--only", nargs="*", default=None)
    args = ap.parse_args(argv)

    cfg = PipelineConfig.load(PIPELINE_SRC / "config" / "pipeline_config.json")
    fetcher = Ba2Fetcher()
    PBR_TEX_DIR.mkdir(parents=True, exist_ok=True)

    builders = [
        ("firepit", "ArroyoStoneFirepit.glb", lambda: build_stone_firepit(fetcher, cfg)),
        ("bed", "ArroyoTribalBed.glb", lambda: build_tribal_bed(fetcher, cfg)),
        ("shelf", "ArroyoTribalShelf.glb", lambda: build_tribal_shelf(fetcher, cfg)),
        ("jar", "ArroyoTallClayJar.glb", lambda: build_tall_clay_jar()),
        ("bowl", "ArroyoShallowBowl.glb", lambda: build_shallow_bowl()),
        ("bedroll", "ArroyoGroundBedroll.glb", lambda: build_ground_bedroll(fetcher, cfg)),
        ("hay", "ArroyoHayPile.glb", lambda: build_hay_pile(fetcher, cfg)),
        ("totem", "ArroyoSkullTotem.glb", lambda: build_skull_totem(fetcher, cfg)),
    ]
    selected = set(args.only) if args.only else None
    outputs: list[Path] = []
    for key, fname, fn in builders:
        if selected is None or key in selected:
            outputs.append(fn())
        elif (OUT_DIR / fname).exists():
            outputs.append(OUT_DIR / fname)
    if args.render:
        render_preview_sheet(outputs)
    print(f"[revamp] Exported {len(outputs)} Arroyo revamp assets to {OUT_DIR}", flush=True)


if __name__ == "__main__":
    main()
