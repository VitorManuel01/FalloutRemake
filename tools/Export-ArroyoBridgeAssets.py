"""Arroyo Great Bridge (arbridge.map, Map 5) Hero Asset Pipeline (Blender 5.2 -> Godot 4 GLB).

Resolves NIF/BGSM/DDS sources strictly from:
  1) Extracted Fallout: Vault 13 Final Build (D:\\FalloutRemakeAssets\\Mods\\Vault13_FinalBuild\\v13final\\Data)
  2) Fallout 4 Base / DLC / Fallout34 / FalloutNV34 BA2s inside D:\\SteamLibrary\\steamapps\\common\\Fallout 4\\Data
NEVER reads from Fallout New Vegas\\Data.

Outputs ONLY into brand-new Assets/Arroyo/Bridge/ (never modifying existing Assets/ files):
  - Assets/Arroyo/Bridge/ArroyoGreatBridge.glb        (Hero 25.9m x 2.6m weathered timber & braided-rope suspension bridge w/ hanging vines)
  - Assets/Arroyo/Bridge/BridgeClotheslineRope.glb    (7.0m hanging rope line w/ tattered strips between dead trees east of cart)
  - Assets/Arroyo/Bridge/ArroyoBridgePetroglyphs.png  (2048x1024 RGBA weathered Arroyo tribal cliff petroglyphs atlas)
  - Assets/Arroyo/Bridge/Bridge*.glb                  (Dark desert scrub trees, dead trees, cliff roots, dry grass, dark cliffs & pale anchor rocks)

Usage:
  "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b --factory-startup --python tools/Export-ArroyoBridgeAssets.py -- [--only all|bridge|props|petro|<substr>]
"""
from __future__ import annotations

import argparse
import json
import math
import os
import random
import sys
import time
from pathlib import Path
from typing import Any

import bmesh
import bpy
import numpy as np
from mathutils import Euler, Matrix, Vector

PROJECT_ROOT = Path(__file__).resolve().parent.parent
WORK_ROOT = PROJECT_ROOT / "work" / "arroyo_bridge_pipeline"
FO4_CACHE_DIR = WORK_ROOT / "fo4_cache"
OVERHAUL_CACHE_DIR = PROJECT_ROOT / "work" / "arroyo_overhaul_pipeline" / "fo4_extracted"
PBR_TEX_DIR = WORK_ROOT / "pbr_textures"
OUT_DIR = PROJECT_ROOT / "Assets" / "Arroyo" / "Bridge"

V13_DATA = Path(r"D:\FalloutRemakeAssets\Mods\Vault13_FinalBuild\v13final\Data")
FO4_DATA = Path(r"D:\SteamLibrary\steamapps\common\Fallout 4\Data")
PIPELINE_SRC = Path(r"C:\Users\VITOR\.gemini\antigravity\worktrees\FalloutAssetPipeline\prl04_village_ui_audio")
PYNIFLY_DIR = Path(r"C:\Users\VITOR\AppData\Roaming\Blender Foundation\Blender\5.2\scripts\addons\io_scene_nifly")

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
    "FalloutNV34 - Main.ba2",
    "FalloutNV34_2 - Main.ba2",
    "FalloutNV34 - Textures.ba2",
    "FalloutNV34_2 - Textures.ba2",
    "FalloutNV34_3 - Textures.ba2",
    "FalloutNV34_4 - Textures.ba2",
    "FalloutNV34_5 - Textures.ba2",
]

# (output_stem, rel_nif, mode)
# modes:
#   "dark_tree"   -> dark parched desert scrub tree (double-sided foliage, desaturated weathered bark/leaves)
#   "dead_tree"   -> bare gnarled dead desert tree (no bright green leaves)
#   "dry_grass"   -> golden-tan dry desert grass tuft
#   "dark_cliff"  -> Vault 13 dark craggy West Coast canyon cliff / rock (dark umber-charcoal rock)
#   "pale_rock"   -> Vault 13 pale weathered sandstone rock (south bridge anchor rocks)
#   "roots"       -> gnarled dark weathered cliff-rim overhanging roots
BRIDGE_PROP_SPECS: list[tuple[str, str, str]] = [
    # --- Dark Desert Scrub & Dead Trees (weathered umber-brown bark, sparse twigs — NOT pitch black!) ---
    ("BridgeScrubTreeS", "Meshes/DLC04/Landscape/Plants/Briar_TreeS01.nif", "dark_tree"),
    ("BridgeScrubTreeM", "Meshes/DLC04/Landscape/Plants/Briar_TreeM01.nif", "dark_tree"),
    ("BridgeScrubTreeL", "Meshes/DLC04/Landscape/Plants/Briar_TreeL01.nif", "dark_tree"),
    ("BridgeDeadScrub01", "meshes/fnv/landscape/trees/treedead01.nif", "dead_tree"),
    ("BridgeDeadScrub02", "meshes/fnv/landscape/trees/treedead02.nif", "dead_tree"),
    ("BridgeDeadScrub03", "meshes/fnv/landscape/trees/nvsassafrasdead01.nif", "dead_tree"),
    ("BridgeDeadScrub04", "meshes/fnv/landscape/trees/nvsassafrasdead02.nif", "dead_tree"),
    # --- Gnarled Cliff-Rim Dead Scrub ---
    ("BridgeRimDeadScrub01", "Meshes/Landscape/Plants/DeadShrub01.nif", "dead_tree"),
    ("BridgeRimDeadScrub02", "Meshes/Landscape/Plants/DeadShrub03.nif", "dead_tree"),
    # --- Authentic Sun-Bleached Golden-Tan Dry Desert Grass Clusters (matching User Images 1 & 2!) ---
    ("BridgeDryGrass01", "meshes/dlc04/landscape/grass/dlc04_largegrasscluster01.nif", "dry_grass"),
    ("BridgeDryGrass02", "meshes/dlc04/landscape/grass/dlc04_largegrasscluster02.nif", "dry_grass"),
    # --- Rich Desert-Green Saguaros & Bushes (Vault 13 meshes graded to natural Mojave green!) ---
    ("BridgeSaguaro01", "Meshes/FalloutVault13/Landscape/Trees/SaguaroCactus01.nif", "desert_green"),
    ("BridgeSaguaro02", "Meshes/FalloutVault13/Landscape/Trees/SaguaroCactus02.nif", "desert_green"),
    ("BridgeGreenBush01", "Meshes/FalloutVault13/Landscape/Plants/CreosoteBush01.nif", "desert_bush"),
    ("BridgeGreenBush02", "Meshes/FalloutVault13/Landscape/Plants/CreosoteBush02.nif", "desert_bush"),
    # --- Vault 13 Dark Craggy Rocks & Pale Sandstone South Anchor Boulders ---
    ("BridgeDarkRock01", "Meshes/FalloutVault13/Landscape/Rocks/WCRockDark/DARKWCRock01.nif", "dark_cliff"),
    ("BridgeDarkRock02", "Meshes/FalloutVault13/Landscape/Rocks/WCRockDark/DARKWCRock02.nif", "dark_cliff"),
    ("BridgePaleAnchorRock01", "Meshes/FalloutVault13/Landscape/Rocks/WCRockLight/LIGHTWCRock01.nif", "pale_rock"),
    ("BridgePaleAnchorRock02", "Meshes/FalloutVault13/Landscape/Rocks/WCRockLight/LIGHTWCRock03.nif", "pale_rock"),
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
    def __init__(self) -> None:
        self.v13_index: dict[str, Path] = {}
        self.overhaul_index: dict[str, Path] = {}
        self.fo4_ba2: dict[str, Any] = {}
        self._build_disk_index(V13_DATA, self.v13_index, "Vault13")
        self._build_disk_index(OVERHAUL_CACHE_DIR, self.overhaul_index, "OverhaulCache")
        self._build_fo4_ba2_index()

    def _build_disk_index(self, root_dir: Path, target: dict[str, Path], label: str) -> None:
        if not root_dir.is_dir():
            return
        for sub in ("Meshes", "Materials", "Textures"):
            root = root_dir / sub
            if not root.is_dir():
                continue
            for dp, _, fns in os.walk(root):
                dp_p = Path(dp)
                for fn in fns:
                    if fn.endswith((".uid", ".import")):
                        continue
                    full = dp_p / fn
                    rel = str(full.relative_to(root_dir)).replace("\\", "/").lower()
                    target[rel] = full
        print(f"[resolver] Indexed {len(target)} {label} files", flush=True)

    def _build_fo4_ba2_index(self) -> None:
        for name in BA2_ORDER:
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
        print(f"[resolver] Indexed {len(self.fo4_ba2)} FO4/DLC/F34/FNV34 BA2 entries", flush=True)

    def resolve(self, rel_path: str | None, default_prefix: str = "") -> Path | None:
        if not rel_path:
            return None
        key = _norm_rel(rel_path)
        cands = [key]
        if default_prefix and not key.startswith(default_prefix):
            cands.append(default_prefix + key)
        for c in cands:
            if c in self.v13_index:
                return self.v13_index[c]
        for c in cands:
            if c in self.overhaul_index:
                return self.overhaul_index[c]
        for c in cands:
            loose = FO4_DATA / c
            if loose.is_file():
                return loose
        for c in cands:
            cached = FO4_CACHE_DIR / c
            if cached.is_file():
                return cached
            entry = self.fo4_ba2.get(c)
            if entry is not None:
                cached.parent.mkdir(parents=True, exist_ok=True)
                cached.write_bytes(extract_ba2_entry_bytes(entry))
                return cached
        return None


def _clear_scene() -> None:
    bpy.ops.wm.read_factory_settings(use_empty=True)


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


def _tint_material_albedo(mat: Any, mul_rgb: tuple[float, float, float], desat: float = 0.0, rough_min: float = 0.72) -> None:
    """Safely grades a Principled BSDF material's base color texture via Hue/Sat + Multiply nodes."""
    if not mat or not mat.use_nodes or not mat.node_tree:
        return
    nt = mat.node_tree
    bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if bsdf is None:
        return
    if not bsdf.inputs["Roughness"].is_linked:
        bsdf.inputs["Roughness"].default_value = max(rough_min, float(bsdf.inputs["Roughness"].default_value))
    if not bsdf.inputs["Metallic"].is_linked:
        bsdf.inputs["Metallic"].default_value = 0.0
    bc = bsdf.inputs["Base Color"]
    if not bc.is_linked:
        c = bc.default_value
        luma = 0.299 * c[0] + 0.587 * c[1] + 0.114 * c[2]
        r = (c[0] * (1.0 - desat) + luma * desat) * mul_rgb[0]
        g = (c[1] * (1.0 - desat) + luma * desat) * mul_rgb[1]
        b = (c[2] * (1.0 - desat) + luma * desat) * mul_rgb[2]
        bc.default_value = (min(1.0, r), min(1.0, g), min(1.0, b), 1.0)
        return
    src_sock = bc.links[0].from_socket
    # Bake color grade directly into packed PNG pixels for 100% glTF export fidelity!
    tex_node = src_sock.node
    if tex_node.type == "TEX_IMAGE" and tex_node.image is not None:
        img = tex_node.image
        w, h = img.size[:]
        if w > 0 and h > 0:
            arr = np.empty(w * h * 4, dtype=np.float32)
            img.pixels.foreach_get(arr)
            px = arr.reshape((-1, 4))
            if desat > 0.0:
                luma = 0.299 * px[:, 0] + 0.587 * px[:, 1] + 0.114 * px[:, 2]
                for ch in range(3):
                    px[:, ch] = px[:, ch] * (1.0 - desat) + luma * desat
            px[:, 0] = np.clip(px[:, 0] * mul_rgb[0], 0.0, 1.0)
            px[:, 1] = np.clip(px[:, 1] * mul_rgb[1], 0.0, 1.0)
            px[:, 2] = np.clip(px[:, 2] * mul_rgb[2], 0.0, 1.0)
            out_img = bpy.data.images.new(f"{mat.name}_graded", width=w, height=h, alpha=True)
            out_img.pixels.foreach_set(px.ravel())
            out_img.pack()
            tex_node.image = out_img


def _make_pbr_mat_from_dds(
    name: str,
    diff_path: Path | None,
    norm_path: Path | None,
    spec_path: Path | None,
    fallback_rgba: tuple[float, float, float, float],
    roughness: float = 0.86,
    mul_rgb: tuple[float, float, float] = (1.0, 1.0, 1.0),
    desat: float = 0.0,
    double_sided: bool = False,
) -> Any:
    """Create a glTF-exportable PBR material from genuine FO4/Zion DDS textures."""
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    if double_sided:
        mat.use_backface_culling = False
    if diff_path and diff_path.is_file():
        plan = {
            "diffuse_texture_path": str(diff_path),
            "normal_texture_path": str(norm_path) if norm_path and norm_path.is_file() else None,
            "smooth_spec_texture_path": str(spec_path) if spec_path and spec_path.is_file() else None,
            "alpha_mode": "OPAQUE",
            "alpha_cutoff": 0.5,
            "double_sided": double_sided,
            "metallic_factor": 0.0,
            "fallback_roughness_factor": roughness,
        }
        _rebuild_material_as_gltf_pbr(
            mat=mat,
            plan=plan,
            temp_dir=str(PBR_TEX_DIR),
            orm_cache={},
            norm_cache={},
            max_texture_size=1024,
        )
        if mul_rgb != (1.0, 1.0, 1.0) or desat > 0.0:
            _tint_material_albedo(mat, mul_rgb, desat=desat, rough_min=roughness)
    else:
        nt = mat.node_tree
        bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
        bsdf.inputs["Base Color"].default_value = fallback_rgba
        bsdf.inputs["Roughness"].default_value = roughness
        bsdf.inputs["Metallic"].default_value = 0.0
    return mat


def _add_tube_along_curve(
    bm: bmesh.types.BMesh,
    pts: list[Vector],
    radius: float,
    sides: int = 6,
    uv_scale_v: float = 2.0,
    taper_end: float = 1.0,
) -> None:
    """Sweep a clean UV-mapped cylindrical rope/cable/vine along 3D control points."""
    if len(pts) < 2:
        return
    uv_layer = bm.loops.layers.uv.verify()
    rings: list[list[Any]] = []
    cum_len = 0.0
    ring_vs: list[float] = []
    n = len(pts)
    for i, p in enumerate(pts):
        if i > 0:
            cum_len += (p - pts[i - 1]).length
        t = i / max(1, n - 1)
        r = radius * (1.0 * (1.0 - t) + taper_end * t)
        if i == 0:
            tang = (pts[1] - pts[0]).normalized()
        elif i == n - 1:
            tang = (pts[-1] - pts[-2]).normalized()
        else:
            tang = (pts[i + 1] - pts[i - 1]).normalized()
        up = Vector((0.0, 0.0, 1.0)) if abs(tang.z) < 0.9 else Vector((1.0, 0.0, 0.0))
        u_ax = tang.cross(up).normalized()
        v_ax = tang.cross(u_ax).normalized()
        ring = []
        for s in range(sides):
            ang = 2.0 * math.pi * s / sides
            offset = (u_ax * math.cos(ang) + v_ax * math.sin(ang)) * r
            ring.append(bm.verts.new(p + offset))
        rings.append(ring)
        ring_vs.append(cum_len * uv_scale_v)

    for i in range(n - 1):
        r0 = rings[i]
        r1 = rings[i + 1]
        v0 = ring_vs[i]
        v1 = ring_vs[i + 1]
        for s in range(sides):
            sn = (s + 1) % sides
            try:
                f = bm.faces.new((r0[s], r0[sn], r1[sn], r1[s]))
                f.smooth = True
                u0 = s / sides
                u1 = (s + 1) / sides
                uvs = [(u0, v0), (u1, v0), (u1, v1), (u0, v1)]
                for loop, uv in zip(f.loops, uvs):
                    loop[uv_layer].uv = uv
            except ValueError:
                pass


def _add_box_uv(
    bm: bmesh.types.BMesh,
    center: Vector,
    size: Vector,
    rot_euler: Euler | None = None,
    uv_scale: float = 0.85,
) -> None:
    """Create a bevelled-look weathered timber box with proper box-projected UVs in Blender Z-up space."""
    uv_layer = bm.loops.layers.uv.verify()
    mat = Matrix.Translation(center)
    if rot_euler is not None:
        mat = mat @ rot_euler.to_matrix().to_4x4()
    mat = mat @ Matrix.Diagonal((size.x, size.y, size.z, 1.0))
    ret = bmesh.ops.create_cube(bm, size=1.0, matrix=mat)
    verts = ret["verts"]
    faces = list({f for v in verts for f in v.link_faces})
    for f in faces:
        f.normal_update()
        n = f.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        for loop in f.loops:
            co = loop.vert.co
            if az >= ax and az >= ay:
                loop[uv_layer].uv = (co.x * uv_scale, co.y * uv_scale)
            elif ax >= ay:
                loop[uv_layer].uv = (co.y * uv_scale, co.z * uv_scale)
            else:
                loop[uv_layer].uv = (co.x * uv_scale, co.z * uv_scale)


def _export_selected_glb(out_path: Path) -> None:
    out_path.parent.mkdir(parents=True, exist_ok=True)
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


def build_hero_great_bridge(resolver: LayeredAssetResolver) -> None:
    """Build the iconic 25.9m Fallout 2 Arroyo Great Suspension Bridge (ArroyoGreatBridge.glb).

    Blender Z-up -> glTF/Godot Y-up mapping (export_yup=True):
      Blender X  -> Godot +X (across bridge width, -1.3 .. +1.3m)
      Blender Y  -> Godot -Z (so Blender -Y = Godot +Z, North->South span!)
      Blender Z  -> Godot +Y (vertical height; walkable plank top = 0.00m!)
    """
    _clear_scene()
    rng = random.Random(19980930)  # Fallout 2 release date seed!

    # Resolve genuine Fallout 4 / Zion Canyon weathered wood & rope PBR textures
    wood_d = resolver.resolve("textures/architecture/shacks/shackwoodtile01_d.dds") or resolver.resolve("textures/fnv/architecture/wasteland/ropebridge01.dds")
    wood_n = resolver.resolve("textures/architecture/shacks/shackwoodtile01_n.dds") or resolver.resolve("textures/fnv/architecture/wasteland/ropebridge01_n.dds")
    wood_s = resolver.resolve("textures/architecture/shacks/shackwoodtile01_s.dds") or resolver.resolve("textures/fnv/architecture/wasteland/ropebridge01_s.dds")

    rope_d = resolver.resolve("textures/fnv/architecture/wasteland/ropebridge01.dds") or resolver.resolve("textures/setdressing/clothrope01_d.dds")
    rope_n = resolver.resolve("textures/fnv/architecture/wasteland/ropebridge01_n.dds") or resolver.resolve("textures/setdressing/clothrope01_n.dds")
    rope_s = resolver.resolve("textures/fnv/architecture/wasteland/ropebridge01_s.dds") or resolver.resolve("textures/setdressing/clothrope01_s.dds")

    # Sun-baked arid grey-umber wood planks (matching Fallout 2's weathered sun-bleached timber!)
    mat_plank = _make_pbr_mat_from_dds(
        "BridgeWoodPlank", wood_d, wood_n, wood_s,
        fallback_rgba=(0.30, 0.23, 0.17, 1.0),
        roughness=0.88, mul_rgb=(0.76, 0.68, 0.58), desat=0.22,
    )
    # Darker weathered timber for stanchion posts, stringers & mooring pylons
    mat_post = _make_pbr_mat_from_dds(
        "BridgeTimberPost", wood_d, wood_n, wood_s,
        fallback_rgba=(0.20, 0.15, 0.11, 1.0),
        roughness=0.90, mul_rgb=(0.56, 0.49, 0.41), desat=0.28,
    )
    # Weathered tan-ochre braided hemp rope
    mat_rope = _make_pbr_mat_from_dds(
        "BridgeBraidedRope", rope_d, rope_n, rope_s,
        fallback_rgba=(0.45, 0.35, 0.23, 1.0),
        roughness=0.92, mul_rgb=(0.92, 0.78, 0.58), desat=0.15,
    )
    # Dry dead canyon vines / frayed moss tendrils hanging down into the abyss
    mat_vine = _make_pbr_mat_from_dds(
        "BridgeHangingVine", rope_d, rope_n, rope_s,
        fallback_rgba=(0.24, 0.21, 0.15, 1.0),
        roughness=0.95, mul_rgb=(0.52, 0.47, 0.34), desat=0.30, double_sided=True,
    )

    # Exact calibrated dimensions matching arbridge.map walkable bridge corridor:
    # Span along Blender Y from +12.95 (North abutment, Godot Z=-12.95) to -12.95 (South abutment, Godot Z=+12.95)
    HALF_LEN = 12.95  # Total 25.90m (absZ 99.10 .. 125.00)
    DECK_W = 2.26     # Walkable planks span x in [-1.13 .. +1.13]
    RAIL_X = 1.24     # Rope railings & stanchion posts at x = +-1.24 (total outer ~2.58m between col 107 & col 104!)

    # 1) WOODEN PLANKS + TIMBER STRINGERS + THRESHOLD BEAMS
    bm_planks = bmesh.new()
    num_planks = 92
    plank_step = (2.0 * HALF_LEN) / num_planks
    for i in range(num_planks):
        y = -HALF_LEN + (i + 0.5) * plank_step
        pw = DECK_W + rng.uniform(-0.14, 0.12)
        px = rng.uniform(-0.04, 0.04)
        p_depth = plank_step * rng.uniform(0.76, 0.90)  # realistic narrow gaps between hand-split boards
        p_thick = rng.uniform(0.065, 0.088)
        # Keep top surface flush at Z = 0.00m (+-1.2cm irregularity so boots never clip or float!)
        z_top = rng.uniform(-0.014, 0.008)
        rot = Euler((
            rng.uniform(-0.018, 0.018),
            rng.uniform(-0.022, 0.022),
            rng.uniform(-0.032, 0.032),
        ))
        _add_box_uv(bm_planks, Vector((px, y, z_top - p_thick * 0.5)), Vector((pw, p_depth, p_thick)), rot, uv_scale=0.65)

    # 2) DARK TIMBER STRINGERS, STANCHION POSTS & MOORING PYLONS
    bm_posts = bmesh.new()
    # Twin heavy longitudinal timber stringers under the planks
    for sx in (-0.82, 0.82):
        segs = 12
        seg_l = (2.0 * HALF_LEN) / segs
        for k in range(segs):
            y = -HALF_LEN + (k + 0.5) * seg_l
            _add_box_uv(bm_posts, Vector((sx, y, -0.14)), Vector((0.15, seg_l + 0.08, 0.15)), uv_scale=0.55)

    # Heavy threshold sill beams anchored into the dirt at BOTH ends
    for end_y in (-HALF_LEN - 0.12, HALF_LEN + 0.12):
        _add_box_uv(bm_posts, Vector((0.0, end_y, -0.05)), Vector((3.05, 0.34, 0.22)), uv_scale=0.55)

    # 17 pairs of weathered wooden railing stanchion posts along the entire 25.9m span
    num_posts = 17
    post_ys = [-HALF_LEN + i * (2.0 * HALF_LEN) / (num_posts - 1) for i in range(num_posts)]
    post_tops: dict[int, list[Vector]] = {-1: [], 1: []}

    for side in (-1, 1):
        for idx, py in enumerate(post_ys):
            is_end = idx in (0, num_posts - 1)
            is_north_west = (idx == num_posts - 1 and side == -1)  # Iconic taller post right beside Mynoc!
            base_x = side * (RAIL_X + (0.14 if is_end else 0.0))
            height = 1.88 if is_north_west else (1.58 if is_end else rng.uniform(1.06, 1.24))
            bot_z = -0.75 if is_end else -0.34
            radius_bot = 0.125 if is_end else 0.072
            radius_top = 0.105 if is_end else 0.058
            lean_x = side * (0.04 if is_end else rng.uniform(0.06, 0.15))
            lean_y = rng.uniform(-0.05, 0.05)

            # Build slightly crooked multi-segment rustic log post
            mid_z = (bot_z + height) * 0.45
            p0 = Vector((base_x, py, bot_z))
            p1 = Vector((base_x + lean_x * 0.45 + rng.uniform(-0.02, 0.02), py + lean_y * 0.5, mid_z))
            p2 = Vector((base_x + lean_x, py + lean_y, height))
            _add_tube_along_curve(bm_posts, [p0, p1, p2], radius=radius_bot, sides=7, uv_scale_v=0.8, taper_end=radius_top / radius_bot)

            # Rail tie height sits slightly below post tip
            tie_z = 1.32 if is_end else (height - 0.10)
            tie_frac = (tie_z - bot_z) / (height - bot_z)
            tie_pt = p0.lerp(p2, tie_frac)
            post_tops[side].append(tie_pt)

        # Ground mooring stakes anchored compactly into solid dirt right behind BOTH ends (never overhanging cliff edge!)
        for end_sign in (-1, 1):
            stake_y = end_sign * (HALF_LEN + 1.05)
            stake_x = side * (RAIL_X + 0.16)
            s0 = Vector((stake_x, stake_y, -0.55))
            s1 = Vector((stake_x + side * 0.06, stake_y + end_sign * 0.14, 0.38))
            _add_tube_along_curve(bm_posts, [s0, s1], radius=0.085, sides=6, uv_scale_v=1.0, taper_end=0.75)

    # 3) BRAIDED SUSPENSION ROPES, HANDRAILS, CROSS-LACING & UNDER-DECK CATENARY CABLES
    bm_rope = bmesh.new()

    def add_catenary(p_a: Vector, p_b: Vector, sag: float, radius: float, steps: int = 8, sides: int = 6) -> list[Vector]:
        pts = []
        for s in range(steps + 1):
            t = s / steps
            pt = p_a.lerp(p_b, t)
            pt.z -= sag * 4.0 * t * (1.0 - t)
            pts.append(pt)
        _add_tube_along_curve(bm_rope, pts, radius=radius, sides=sides, uv_scale_v=1.8)
        return pts

    for side in (-1, 1):
        tops = post_tops[side]
        # Top handrail rope + mid guard rope between consecutive stanchion posts
        for i in range(len(tops) - 1):
            a, b = tops[i], tops[i + 1]
            # Top thick sagging rope
            top_pts = add_catenary(a, b, sag=rng.uniform(0.11, 0.18), radius=0.052, steps=6, sides=6)
            # Mid secondary rope
            ma = Vector((a.x, a.y, a.z * 0.52))
            mb = Vector((b.x, b.y, b.z * 0.52))
            add_catenary(ma, mb, sag=rng.uniform(0.08, 0.14), radius=0.032, steps=5, sides=5)

            # Vertical & crossed rope net ties from top handrail down to deck edge
            for k in (1, 3, 5):
                tp = top_pts[k]
                dp = Vector((side * (DECK_W * 0.49), tp.y, -0.02))
                mid = tp.lerp(dp, 0.5) + Vector((rng.uniform(-0.03, 0.03), rng.uniform(-0.03, 0.03), 0.0))
                _add_tube_along_curve(bm_rope, [tp, mid, dp], radius=0.021, sides=4, uv_scale_v=2.2)

            # Diagonal X-bracing rope in each bay (signature Fallout 2 rustic suspension bridge netting!)
            d_a = Vector((side * (DECK_W * 0.49), a.y, -0.02))
            d_b = Vector((side * (DECK_W * 0.49), b.y, -0.02))
            _add_tube_along_curve(bm_rope, [a.lerp(d_a, 0.08), a.lerp(d_b, 0.5), d_b], radius=0.018, sides=4, uv_scale_v=2.0)

        # Rope lashing collars wrapped around every post top & deck joint
        for tp in tops:
            for ring_z in (tp.z, 0.06):
                collar = []
                for s in range(9):
                    ang = 2.0 * math.pi * s / 8.0
                    collar.append(Vector((tp.x + math.cos(ang) * 0.095, tp.y + math.sin(ang) * 0.095, ring_z)))
                _add_tube_along_curve(bm_rope, collar, radius=0.028, sides=4, uv_scale_v=3.0)

        # Heavy taut anchor cables from BOTH end mooring posts down to the ground stakes
        for end_idx, end_sign in ((0, -1), (num_posts - 1, 1)):
            tp = tops[end_idx]
            stake_top = Vector((side * (RAIL_X + 0.19), end_sign * (HALF_LEN + 1.08), 0.22))
            add_catenary(tp, stake_top, sag=0.06, radius=0.056, steps=6, sides=6)
            # Lower tieback cable
            low_p = Vector((tp.x, tp.y, 0.55))
            add_catenary(low_p, stake_top, sag=0.03, radius=0.038, steps=4, sides=5)

        # Heavy sagging under-deck suspension cables spanning the FULL 25.9m chasm!
        for cx, sag_depth, rad in ((side * 1.02, 1.35, 0.062), (side * 0.52, 0.85, 0.048)):
            c_pts = []
            for s in range(25):
                t = s / 24.0
                cy = -HALF_LEN + t * (2.0 * HALF_LEN)
                cz = -0.18 - sag_depth * 4.0 * t * (1.0 - t)
                c_pts.append(Vector((cx, cy, cz)))
            _add_tube_along_curve(bm_rope, c_pts, radius=rad, sides=6, uv_scale_v=1.5)
            # Vertical hanger ropes tying sagging lower cable up to the timber deck
            for s in range(2, 23, 2):
                lp = c_pts[s]
                up_p = Vector((lp.x, lp.y, -0.06))
                _add_tube_along_curve(bm_rope, [lp, up_p], radius=0.022, sides=4, uv_scale_v=2.0)

    # 4) HANGING VINES, FRAYED ROPE LOOPS & TATTERED TENDRILS DROOPING INTO THE CHASM!
    # Look at User Images 1 & 2: iconic loops of dead vines & frayed rope hanging below the north-west edge + along handrails!
    bm_vines = bmesh.new()
    # Dramatic looping vines on the West/camera-facing side (-X) near the North half (y in [+1.5 .. +11.8])
    vine_loops = [
        (11.4, 9.2, 2.55, -1),
        (10.6, 8.1, 3.10, -1),
        (9.5, 7.2, 2.20, -1),
        (7.8, 5.4, 1.85, -1),
        (5.6, 3.5, 1.55, -1),
        (1.8, -0.8, 1.45, -1),
        (-3.2, -5.8, 1.35, -1),
        (-8.0, -10.5, 1.25, -1),
        (10.8, 8.6, 1.65, 1),
        (3.5, 1.2, 1.30, 1),
        (-6.2, -8.8, 1.25, 1),
    ]
    for ya, yb, drop, side in vine_loops:
        pts = []
        steps = 10
        for s in range(steps + 1):
            t = s / steps
            y = ya * (1.0 - t) + yb * t
            z = -0.08 - drop * math.sin(math.pi * t) ** 1.15
            x = side * (DECK_W * 0.52 + 0.14 * math.sin(math.pi * t) + rng.uniform(-0.05, 0.05))
            pts.append(Vector((x, y, z)))
        _add_tube_along_curve(bm_vines, pts, radius=rng.uniform(0.026, 0.042), sides=5, uv_scale_v=2.0)

    # Individual dangling frayed rope tendrils / hanging dry grass tufts along BOTH railings (matching Image 1 & 2!)
    for side in (-1, 1):
        for k in range(34):
            y = rng.uniform(-HALF_LEN + 0.5, HALF_LEN - 0.5)
            start_z = rng.uniform(0.55, 1.05) if k % 2 == 0 else -0.06
            length = rng.uniform(0.45, 1.55) if start_z > 0 else rng.uniform(0.75, 2.40)
            x0 = side * (RAIL_X if start_z > 0 else DECK_W * 0.51)
            pts = []
            for s in range(6):
                t = s / 5.0
                pts.append(Vector((
                    x0 + side * 0.08 * t + math.sin(t * 4.5 + k) * 0.05,
                    y + math.cos(t * 3.8 + k) * 0.06,
                    start_z - length * t,
                )))
            _add_tube_along_curve(bm_vines, pts, radius=0.024, sides=4, uv_scale_v=2.5, taper_end=0.25)

    def finalize_part(name: str, bm: bmesh.types.BMesh, mat: Any) -> Any:
        mesh = bpy.data.meshes.new(name)
        bm.to_mesh(mesh)
        bm.free()
        obj = bpy.data.objects.new(name, mesh)
        bpy.context.collection.objects.link(obj)
        obj.data.materials.append(mat)
        return obj

    objs = [
        finalize_part("BridgeDeckPlanks", bm_planks, mat_plank),
        finalize_part("BridgeTimberPosts", bm_posts, mat_post),
        finalize_part("BridgeSuspensionRopes", bm_rope, mat_rope),
        finalize_part("BridgeHangingVines", bm_vines, mat_vine),
    ]
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]

    out = OUT_DIR / "ArroyoGreatBridge.glb"
    _export_selected_glb(out)
    tris = sum(len(o.data.polygons) for o in objs)
    print(f"[bridge] OK -> {out.name} ({out.stat().st_size // 1024} KB, {tris} polys, span=25.90m)", flush=True)


def build_clothesline_rope(resolver: LayeredAssetResolver) -> None:
    """Build the 7.0m hanging rope / tattered clothesline between tree4 (98.80, 95.38) & tree6 (98.80, 102.38)."""
    _clear_scene()
    rng = random.Random(20685)
    rope_d = resolver.resolve("textures/fnv/architecture/wasteland/ropebridge01.dds") or resolver.resolve("textures/setdressing/clothrope01_d.dds")
    rope_n = resolver.resolve("textures/fnv/architecture/wasteland/ropebridge01_n.dds") or resolver.resolve("textures/setdressing/clothrope01_n.dds")
    rope_s = resolver.resolve("textures/fnv/architecture/wasteland/ropebridge01_s.dds") or resolver.resolve("textures/setdressing/clothrope01_s.dds")

    mat_rope = _make_pbr_mat_from_dds(
        "ClotheslineRopeMat", rope_d, rope_n, rope_s,
        fallback_rgba=(0.40, 0.32, 0.22, 1.0),
        roughness=0.92, mul_rgb=(0.76, 0.66, 0.52), desat=0.25, double_sided=True,
    )

    bm = bmesh.new()
    # Span 7.0m along Blender Y (-3.5 .. +3.5 -> Godot +Z)
    half_y = 3.50
    top_pts = []
    for s in range(17):
        t = s / 16.0
        y = -half_y + t * (2.0 * half_y)
        z = 2.15 - 0.85 * 4.0 * t * (1.0 - t)
        top_pts.append(Vector((0.0, y, z)))
    _add_tube_along_curve(bm, top_pts, radius=0.036, sides=6, uv_scale_v=2.0)

    # Secondary lower twisted rope loop
    low_pts = []
    for s in range(13):
        t = s / 12.0
        y = -half_y + 0.35 + t * (2.0 * half_y - 0.70)
        z = 1.95 - 1.10 * 4.0 * t * (1.0 - t)
        low_pts.append(Vector((math.sin(t * 6.0) * 0.04, y, z)))
    _add_tube_along_curve(bm, low_pts, radius=0.022, sides=5, uv_scale_v=2.4)

    # Hanging frayed cords / dried hide strips along the line (visible in User Image 1!)
    for idx in (2, 4, 6, 8, 10, 12, 14):
        base = top_pts[idx]
        length = rng.uniform(0.35, 0.72)
        pts = [
            base,
            base + Vector((rng.uniform(-0.04, 0.04), rng.uniform(-0.04, 0.04), -length * 0.5)),
            base + Vector((rng.uniform(-0.06, 0.06), rng.uniform(-0.06, 0.06), -length)),
        ]
        _add_tube_along_curve(bm, pts, radius=0.024, sides=4, uv_scale_v=2.5, taper_end=0.35)

    mesh = bpy.data.meshes.new("BridgeClotheslineRope")
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new("BridgeClotheslineRope", mesh)
    bpy.context.collection.objects.link(obj)
    obj.data.materials.append(mat_rope)
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj

    out = OUT_DIR / "BridgeClotheslineRope.glb"
    _export_selected_glb(out)
    print(f"[clothesline] OK -> {out.name} ({out.stat().st_size // 1024} KB)", flush=True)


def generate_petroglyphs_atlas() -> None:
    """Generate a crisp 2048x1024 RGBA weathered Arroyo tribal cliff petroglyph atlas.

    Matches the exact Fallout 2 Arroyo Bridge canyon carvings seen in User Images 1 & 2:
      - Quadrant (0,0): Concentric sun-ray spiral w/ outer triangle teeth (left upper cliff)
      - Quadrant (0,1): Pair of Arroyo tribal stick-figure hunters (crouching & tall standing, left cliff)
      - Quadrant (1,0): Large concentric sun-spiral glyph (right cliff above Saguaro & far right)
      - Quadrant (1,1): Tribal spiral + geometric hunter/sun-wheel motif (east cliff wall)
    """
    W, H = 2048, 1024
    alpha = np.zeros((H, W), dtype=np.float32)

    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)

    def draw_segment(x0: float, y0: float, x1: float, y1: float, width: float, strength: float = 0.92) -> None:
        pad = int(width * 2.2) + 4
        ix0 = max(0, int(min(x0, x1)) - pad)
        ix1 = min(W, int(max(x0, x1)) + pad + 1)
        iy0 = max(0, int(min(y0, y1)) - pad)
        iy1 = min(H, int(max(y0, y1)) + pad + 1)
        if ix0 >= ix1 or iy0 >= iy1:
            return
        dx, dy = x1 - x0, y1 - y0
        l2 = dx * dx + dy * dy + 1e-6
        px = xx[iy0:iy1, ix0:ix1]
        py = yy[iy0:iy1, ix0:ix1]
        t = np.clip(((px - x0) * dx + (py - y0) * dy) / l2, 0.0, 1.0)
        dist = np.hypot(px - (x0 + t * dx), py - (y0 + t * dy))
        stroke = np.clip((width - dist) / (width * 0.45 + 1.0), 0.0, 1.0) * strength
        alpha[iy0:iy1, ix0:ix1] = np.maximum(alpha[iy0:iy1, ix0:ix1], stroke)

    def draw_polyline(pts: list[tuple[float, float]], width: float, strength: float = 0.92) -> None:
        for a, b in zip(pts[:-1], pts[1:]):
            draw_segment(a[0], a[1], b[0], b[1], width, strength)

    def draw_circle(cx: float, cy: float, r: float, width: float, filled: bool = False, strength: float = 0.92) -> None:
        pad = int(r + width * 2) + 4
        ix0, ix1 = max(0, int(cx - pad)), min(W, int(cx + pad) + 1)
        iy0, iy1 = max(0, int(cy - pad)), min(H, int(cy + pad) + 1)
        dist = np.hypot(xx[iy0:iy1, ix0:ix1] - cx, yy[iy0:iy1, ix0:ix1] - cy)
        if filled:
            stroke = np.clip((r - dist) / (width * 0.5 + 1.0), 0.0, 1.0) * strength
        else:
            stroke = np.clip((width - np.abs(dist - r)) / (width * 0.45 + 1.0), 0.0, 1.0) * strength
        alpha[iy0:iy1, ix0:ix1] = np.maximum(alpha[iy0:iy1, ix0:ix1], stroke)

    def draw_sun_spiral(cx: float, cy: float, max_r: float, turns: float, rays: int, width: float, ray_triangles: bool = True) -> None:
        # Archimedean spiral with subtle hand-carved wobble
        pts = []
        steps = int(turns * 52)
        for i in range(steps + 1):
            t = i / steps
            ang = t * turns * 2.0 * math.pi
            r = 8.0 + (max_r - 8.0) * t + math.sin(ang * 3.0) * 2.5
            pts.append((cx + math.cos(ang) * r, cy + math.sin(ang) * r))
        draw_polyline(pts, width, 0.95)
        # Outer sun rays / triangular teeth around the spiral
        for k in range(rays):
            ang = 2.0 * math.pi * k / rays + 0.15
            r_in = max_r + 12.0
            r_out = max_r + (58.0 if k % 2 == 0 else 42.0)
            if ray_triangles and k % 2 == 0:
                a_l = ang - 0.14
                a_r = ang + 0.14
                p_l = (cx + math.cos(a_l) * r_in, cy + math.sin(a_l) * r_in)
                p_r = (cx + math.cos(a_r) * r_in, cy + math.sin(a_r) * r_in)
                p_t = (cx + math.cos(ang) * r_out, cy + math.sin(ang) * r_out)
                draw_polyline([p_l, p_t, p_r, p_l], width * 0.78, 0.85)
            else:
                draw_segment(
                    cx + math.cos(ang) * r_in, cy + math.sin(ang) * r_in,
                    cx + math.cos(ang) * (r_out - 8.0), cy + math.sin(ang) * (r_out - 8.0),
                    width * 0.82, 0.84,
                )

    # Quadrant (0,0) [x: 0..1024, y: 0..512]: Left-upper sun spiral + tribal triangles (matching Image 2 left of bridge)
    draw_sun_spiral(512, 256, max_r=145.0, turns=3.6, rays=12, width=14.0, ray_triangles=True)
    # Flanking zigzag wave motif
    draw_polyline([(140, 320), (195, 240), (250, 320), (305, 240)], 11.0, 0.75)
    draw_polyline([(740, 240), (795, 320), (850, 240), (905, 320)], 11.0, 0.75)

    # Quadrant (1,0) [x: 1024..2048, y: 0..512]: Large East Canyon Concentric Sun-Spiral (right of bridge above Saguaro!)
    draw_sun_spiral(1536, 256, max_r=168.0, turns=4.2, rays=14, width=15.0, ray_triangles=False)
    draw_circle(1536, 256, 186.0, 9.0, filled=False, strength=0.65)

    # Quadrant (0,1) [x: 0..1024, y: 512..1024]: Two iconic Arroyo tribal stick-figure hunters (Image 2, left cliff!)
    # Figure 1 (left, crouched / running shaman-hunter)
    draw_circle(285, 650, 26.0, 12.0, filled=False, strength=0.92)
    draw_polyline([(295, 678), (322, 745), (340, 815)], 14.0, 0.94)  # arched torso
    draw_polyline([(310, 712), (240, 738), (218, 795)], 11.5, 0.88)  # front arm reaching down
    draw_polyline([(315, 718), (378, 700), (415, 655)], 11.5, 0.88)  # rear arm holding spear
    draw_polyline([(340, 815), (288, 865), (265, 938)], 12.5, 0.90)  # front leg bent
    draw_polyline([(340, 815), (392, 875), (412, 945)], 12.5, 0.90)  # rear leg
    # Spear shaft in hunter's hand
    draw_segment(360, 620, 445, 730, 8.5, 0.82)

    # Figure 2 (right, tall standing tribal spirit/hunter with outstretched arms & antlered headdress!)
    draw_circle(680, 610, 28.0, 12.5, filled=False, strength=0.94)
    # Antler / sun-ray headdress horns
    draw_polyline([(662, 585), (636, 548), (618, 558)], 8.5, 0.85)
    draw_polyline([(698, 585), (724, 548), (742, 558)], 8.5, 0.85)
    draw_segment(680, 638, 680, 818, 15.0, 0.95)  # tall spine
    # Outstretched bent arms
    draw_polyline([(680, 685), (602, 715), (562, 668)], 12.0, 0.90)
    draw_polyline([(680, 685), (760, 715), (798, 668)], 12.0, 0.90)
    # Wide-stance legs
    draw_polyline([(680, 818), (625, 888), (610, 962)], 13.0, 0.92)
    draw_polyline([(680, 818), (735, 888), (750, 962)], 13.0, 0.92)

    # Quadrant (1,1) [x: 1024..2048, y: 512..1024]: East Cliff Tribal Geometric + Lizard/Sun Glyph
    draw_sun_spiral(1340, 760, max_r=112.0, turns=3.2, rays=10, width=12.5, ray_triangles=True)
    # Tribal stylized desert gecko / horned spirit beside spiral
    draw_circle(1720, 650, 22.0, 10.5, filled=False, strength=0.90)
    draw_segment(1720, 672, 1720, 860, 13.0, 0.90)
    draw_polyline([(1640, 725), (1720, 710), (1800, 725)], 10.5, 0.86)
    draw_polyline([(1645, 825), (1720, 810), (1795, 825)], 10.5, 0.86)
    draw_polyline([(1720, 860), (1742, 915), (1708, 955)], 9.5, 0.82)

    # Apply realistic rock-carving erosion & chalky sandstone speckle noise!
    rng_np = np.random.default_rng(4242)
    # Multi-scale value noise via smooth bicubic-like upsampling
    def tile_noise(gh: int, gw: int) -> np.ndarray:
        coarse = rng_np.random((gh, gw), dtype=np.float32)
        y_idx = np.linspace(0, gh - 1, H)
        x_idx = np.linspace(0, gw - 1, W)
        y0 = np.floor(y_idx).astype(np.int32)
        x0 = np.floor(x_idx).astype(np.int32)
        y1 = np.minimum(y0 + 1, gh - 1)
        x1 = np.minimum(x0 + 1, gw - 1)
        fy = (y_idx - y0)[:, None]
        fx = (x_idx - x0)[None, :]
        fy = fy * fy * (3.0 - 2.0 * fy)
        fx = fx * fx * (3.0 - 2.0 * fx)
        top = coarse[y0][:, x0] * (1.0 - fx) + coarse[y0][:, x1] * fx
        bot = coarse[y1][:, x0] * (1.0 - fx) + coarse[y1][:, x1] * fx
        return top * (1.0 - fy) + bot * fy

    n_macro = tile_noise(24, 48)
    n_med = tile_noise(96, 192)
    n_fine = tile_noise(256, 512)
    erosion = 0.50 + 0.35 * n_macro + 0.25 * n_med + 0.18 * n_fine
    # Subtle weathering cracks break up solid lines so they look 100+ years carved into sandstone
    weathered = np.clip((alpha * erosion - 0.16) * 1.45, 0.0, 1.0)

    # Pale sun-bleached chalky ochre-cream pigment (matches Fallout 2's pale etched canyon rock art!)
    rgba = np.zeros((H, W, 4), dtype=np.float32)
    tone = 0.78 + 0.22 * n_med
    rgba[:, :, 0] = np.clip(0.84 * tone, 0.0, 1.0)
    rgba[:, :, 1] = np.clip(0.75 * tone, 0.0, 1.0)
    rgba[:, :, 2] = np.clip(0.62 * tone, 0.0, 1.0)
    rgba[:, :, 3] = weathered

    # Flip vertically for Blender image buffer (bottom-to-top) -> PNG top-to-bottom
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    out_png = OUT_DIR / "ArroyoBridgePetroglyphs.png"
    img = bpy.data.images.new("ArroyoBridgePetroglyphs", width=W, height=H, alpha=True)
    img.pixels.foreach_set(np.flipud(rgba).ravel())
    img.filepath_raw = str(out_png)
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)
    print(f"[petroglyphs] OK -> {out_png.name} ({out_png.stat().st_size // 1024} KB)", flush=True)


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


def export_bridge_prop(stem: str, rel_nif: str, mode: str, resolver: LayeredAssetResolver, cfg: PipelineConfig) -> bool:
    nif_path = resolver.resolve(rel_nif, "meshes/")
    if nif_path is None or not nif_path.is_file():
        print(f"[MISS NIF] {stem}: {rel_nif}", flush=True)
        return False

    _clear_scene()
    _enable_pynifly(str(PYNIFLY_DIR), str(V13_DATA))

    info = scan_nif(nif_path)
    plans_by_shape: dict[str, dict[str, Any]] = {}
    shapes_by_name: dict[str, Any] = {}
    for shape in info.shapes:
        shapes_by_name[shape.name] = shape
        raw_bgsm = _norm_rel(getattr(shape, "shader_name_raw", None) or shape.shader_name_normalized)
        bgsm = None
        if raw_bgsm.endswith((".bgsm", ".bgem")):
            bp = resolver.resolve(raw_bgsm, "materials/")
            if bp is not None and bp.is_file():
                try:
                    bgsm = parse_material_bytes(bp.read_bytes(), raw_bgsm)
                except Exception:
                    pass
        tex_sources: dict[str, str] = {}
        if bgsm is not None:
            for slot, rel in (bgsm.textures_normalized or {}).items():
                if rel:
                    tex_sources[slot] = rel
        for slot, rel in (shape.embedded_textures_normalized or {}).items():
            if rel and slot not in tex_sources:
                tex_sources[slot] = rel
        resolved_tex: dict[str, str] = {}
        for slot, rel in tex_sources.items():
            tp = resolver.resolve(rel, "textures/")
            if tp is not None:
                resolved_tex[slot] = str(tp)
        plan = build_pbr_material_plan(shape, bgsm, resolved_tex, cfg).to_dict()
        if mode in ("dark_tree", "dead_tree", "dry_grass", "desert_bush"):
            plan["double_sided"] = True
            if plan.get("alpha_mode") in (None, "OPAQUE") and _detect_diffuse_alpha(plan.get("diffuse_texture_path")):
                plan["alpha_mode"] = "MASK"
                plan["alpha_cutoff"] = 0.36
        plans_by_shape[shape.name] = plan

    bpy.ops.import_scene.pynifly(
        filepath=str(nif_path),
        rename_bones=False,
        rename_bones_niftools=False,
        rotate_bones_pretty=False,
        blender_xf=False,
        import_animations=False,
        import_collisions=False,
    )

    aux_cfg = {
        "exclude_collision_meshes": True,
        "exclude_editor_markers": True,
        "exclude_connect_points": True,
        "exclude_furniture_markers": True,
        "exclude_shadow_meshes": True,
    }
    mesh_objs = [
        o for o in bpy.data.objects
        if o.type == "MESH" and not _is_auxiliary_object(o, aux_cfg)[0] and len(o.data.vertices) > 0
    ]
    if not mesh_objs:
        print(f"[EMPTY NIF] {stem}", flush=True)
        return False

    # Remove auxiliary objects / armatures
    keep = set(mesh_objs)
    for o in list(bpy.data.objects):
        if o not in keep:
            bpy.data.objects.remove(o, do_unlink=True)

    # Apply PBR materials + mode color grading
    orm_cache: dict[str, Any] = {}
    norm_cache: dict[str, Any] = {}
    mat_cache: dict[str, Any] = {}
    ordered_shapes = list(info.shapes)

    for idx, obj in enumerate(mesh_objs):
        s_info = _match_shape_info(obj.name, shapes_by_name, ordered_shapes, idx)
        plan = plans_by_shape.get(s_info.name) if s_info is not None else (next(iter(plans_by_shape.values())) if plans_by_shape else None)
        if plan is None:
            continue
        ck = json.dumps([mode, plan.get("diffuse_texture_path"), plan.get("alpha_mode")], sort_keys=True)
        if ck in mat_cache:
            obj.data.materials.clear()
            obj.data.materials.append(mat_cache[ck])
            continue
        mat = bpy.data.materials.new(f"{stem}_{idx}")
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
        if mode in ("dark_tree", "dead_tree", "dry_grass", "desert_bush") or plan.get("double_sided"):
            mat.use_backface_culling = False

        # Authentic Fallout 2 arbridge.map palette grading:
        if mode == "dark_tree":
            # Sun-weathered dark umber-brown desert scrub trees (visible bark grain, never crushed pitch-black!)
            _tint_material_albedo(mat, (1.18, 1.06, 0.88), desat=0.35, rough_min=0.88)
        elif mode == "dead_tree":
            # Weathered warm grey-brown desert deadwood
            _tint_material_albedo(mat, (1.12, 1.02, 0.86), desat=0.32, rough_min=0.90)
        elif mode == "dry_grass":
            # Bright sun-bleached golden-straw desert grass tufts (matching User Images 1 & 2!)
            _tint_material_albedo(mat, (1.62, 1.44, 0.96), desat=0.12, rough_min=0.86)
        elif mode == "desert_green":
            # Natural dusty Mojave olive-sage saguaro green (photorealistic, never neon!)
            _tint_material_albedo(mat, (0.46, 0.62, 0.39), desat=0.14, rough_min=0.85)
        elif mode == "desert_bush":
            # Deep dusty sage-green desert scrub bush (bush3.frm in User Images 1 & 2!)
            _tint_material_albedo(mat, (0.42, 0.58, 0.36), desat=0.16, rough_min=0.88)
        elif mode == "dark_cliff":
            # Dark weathered umber-charcoal West Coast canyon rock (matching User Images 1 & 2!)
            _tint_material_albedo(mat, (0.52, 0.43, 0.36), desat=0.38, rough_min=0.92)
        elif mode == "pale_rock":
            # Warm dusty sandstone anchor boulders flanking south bridge landing (User Image 2!)
            _tint_material_albedo(mat, (0.94, 0.84, 0.70), desat=0.25, rough_min=0.88)

        mat_cache[ck] = mat

    # Bake transforms, convert Bethesda units (1 unit = 0.0142875m) -> meters, center XY & ground minZ at 0
    FO4_TO_METERS = 0.0142875
    min_x = min_y = min_z = 1e9
    max_x = max_y = max_z = -1e9
    for obj in mesh_objs:
        mw = obj.matrix_world.copy()
        obj.parent = None
        obj.matrix_world = Matrix.Identity(4)
        obj.data.transform(Matrix.Scale(FO4_TO_METERS, 4) @ mw)
        obj.data.update()
        for v in obj.data.vertices:
            co = v.co
            if co.x < min_x: min_x = co.x
            if co.x > max_x: max_x = co.x
            if co.y < min_y: min_y = co.y
            if co.y > max_y: max_y = co.y
            if co.z < min_z: min_z = co.z
            if co.z > max_z: max_z = co.z

    cx = (min_x + max_x) * 0.5
    cy = (min_y + max_y) * 0.5
    shift = Matrix.Translation(Vector((-cx, -cy, -min_z)))
    for obj in mesh_objs:
        obj.data.transform(shift)
        obj.data.update()

    bpy.ops.object.select_all(action="DESELECT")
    for obj in mesh_objs:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = mesh_objs[0]

    out = OUT_DIR / f"{stem}.glb"
    _export_selected_glb(out)
    sx, sy, sz = max_x - min_x, max_y - min_y, max_z - min_z
    print(f"[prop] OK -> {out.name:28s} ({out.stat().st_size // 1024:4d} KB, size={sx:.2f}x{sy:.2f}x{sz:.2f}m)", flush=True)
    return True


def build_barrel_cactus() -> None:
    """Build a ribbed dark-desert-green Mojave Barrel Cactus (BridgeBarrelCactus.glb) matching FO2 cac2000.frm!"""
    _clear_scene()
    rng = random.Random(2000)

    # Procedural ribbed cactus skin texture (deep Mojave green troughs + weathered lighter sage ribs + golden areoles)
    W, H = 512, 512
    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
    u = xx / W
    v = yy / H
    ribs = 14.0
    rib_wave = 0.5 + 0.5 * np.cos(u * ribs * 2.0 * math.pi)
    # Spine clusters along the rib crests
    crest = np.power(rib_wave, 8.0)
    areole = crest * np.power(0.5 + 0.5 * np.cos(v * 26.0 * math.pi), 6.0)
    # Subtle natural color variation
    rng_np = np.random.default_rng(77)
    speck = rng_np.uniform(0.90, 1.10, (H, W)).astype(np.float32)

    r = (0.09 + 0.08 * rib_wave + 0.34 * areole) * speck
    g = (0.17 + 0.12 * rib_wave + 0.30 * areole) * speck
    b = (0.08 + 0.06 * rib_wave + 0.18 * areole) * speck
    # Crown wooly tan center at top (v > 0.88)
    crown = np.clip((v - 0.86) / 0.14, 0.0, 1.0)
    r = r * (1.0 - crown) + 0.48 * crown
    g = g * (1.0 - crown) + 0.43 * crown
    b = b * (1.0 - crown) + 0.28 * crown
    rgba = np.stack([np.clip(r, 0, 1), np.clip(g, 0, 1), np.clip(b, 0, 1), np.ones_like(r)], axis=-1)

    tex_img = bpy.data.images.new("BarrelCactusTex", width=W, height=H, alpha=True)
    tex_img.pixels.foreach_set(rgba.ravel())
    tex_img.pack()

    mat = bpy.data.materials.new("BarrelCactusMat")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    tex_node = nt.nodes.new("ShaderNodeTexImage")
    tex_node.image = tex_img
    nt.links.new(tex_node.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.82
    bsdf.inputs["Metallic"].default_value = 0.0

    # Ribbed barrel cactus body + small offshoot pup beside base (classic desert cluster silhouette!)
    bm = bmesh.new()
    uv_layer = bm.loops.layers.uv.verify()

    def add_ribbed_barrel(offset: Vector, radius: float, height: float, n_ribs: int = 14) -> None:
        rings = 14
        segs = n_ribs * 3
        ring_verts = []
        for ir in range(rings + 1):
            t = ir / rings  # 0 at bottom, 1 at top crown
            phi = t * math.pi
            # Rounded squat barrel profile with slight top crown dimple
            z = height * (0.5 - 0.5 * math.cos(phi))
            if t > 0.90:
                z -= 0.06 * height * ((t - 0.90) / 0.10)
            rad_env = math.sin(phi) ** 0.72 * (0.94 + 0.12 * math.sin(t * math.pi))
            if ir == 0:
                rad_env = 0.15
            elif ir == rings:
                rad_env = 0.04
            row = []
            for iseg in range(segs):
                ang = 2.0 * math.pi * iseg / segs
                rib_bump = 1.0 + 0.14 * math.cos(ang * n_ribs) * math.sin(phi)
                rr = radius * rad_env * rib_bump
                co = offset + Vector((math.cos(ang) * rr, math.sin(ang) * rr, z))
                row.append(bm.verts.new(co))
            ring_verts.append(row)
        for ir in range(rings):
            v0 = ir / rings
            v1 = (ir + 1) / rings
            for iseg in range(segs):
                sn = (iseg + 1) % segs
                u0 = iseg / segs
                u1 = (iseg + 1) / segs
                f = bm.faces.new((ring_verts[ir][iseg], ring_verts[ir][sn], ring_verts[ir + 1][sn], ring_verts[ir + 1][iseg]))
                f.smooth = True
                for loop, uv in zip(f.loops, [(u0, v0), (u1, v0), (u1, v1), (u0, v1)]):
                    loop[uv_layer].uv = uv

    add_ribbed_barrel(Vector((0.0, 0.0, 0.0)), radius=0.42, height=0.88, n_ribs=14)
    add_ribbed_barrel(Vector((0.32, 0.14, -0.02)), radius=0.22, height=0.46, n_ribs=12)

    mesh = bpy.data.meshes.new("BridgeBarrelCactus")
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new("BridgeBarrelCactus", mesh)
    bpy.context.collection.objects.link(obj)
    obj.data.materials.append(mat)
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj

    out = OUT_DIR / "BridgeBarrelCactus.glb"
    _export_selected_glb(out)
    print(f"[barrel] OK -> {out.name} ({out.stat().st_size // 1024} KB)", flush=True)


def main() -> None:
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument("--only", default="all")
    args = ap.parse_args(argv)
    only = args.only.lower()

    t0 = time.time()
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    PBR_TEX_DIR.mkdir(parents=True, exist_ok=True)

    resolver = LayeredAssetResolver()
    cfg = PipelineConfig.load(PIPELINE_SRC / "config" / "pipeline_config.json")

    if only in ("all", "petro") or "petro" in only:
        generate_petroglyphs_atlas()

    if only in ("all", "bridge") or "bridge" in only:
        build_hero_great_bridge(resolver)
        build_clothesline_rope(resolver)
        build_barrel_cactus()

    if only in ("all", "props") or only not in ("petro", "bridge"):
        ok = fail = 0
        for stem, rel_nif, mode in BRIDGE_PROP_SPECS:
            if only not in ("all", "props") and only not in stem.lower():
                continue
            if export_bridge_prop(stem, rel_nif, mode, resolver, cfg):
                ok += 1
            else:
                fail += 1
        print(f"[summary] Bridge props exported: {ok} OK, {fail} failed in {time.time() - t0:.1f}s", flush=True)


if __name__ == "__main__":
    main()
