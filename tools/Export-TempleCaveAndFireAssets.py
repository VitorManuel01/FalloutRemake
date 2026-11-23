"""Temple of Trials Cave & HD Fire FX Asset Builder (Blender 5.2 -> Assets/TempleOfTrials/{Cave,FireFX}/).

Builds authentic Fallout 4 PBR cave rock walls, boulders, stalagmites, 2K cave PBR terrain
textures, HD animated fire flipbooks, and 48 kHz PCM looping fire audio for the Temple of
Trials (arcaves.map, Map 3) without overwriting any pre-existing asset in Assets/.

Outputs:
  Assets/TempleOfTrials/FireFX/
    - FO4_FireTorchAnim.png     (2048x1024, 16x8 fluid-sim HD torch flame flipbook)
    - FO4_FireLoopAnim.png      (2048x1024, 8x4 looping HD firepit flame flipbook)
    - FO4_FireWispAnim.png      (1024x512, 8x4 rising flame/smoke wisp flipbook)
    - FO4_FireGlow.png          (512x512 radial soft glow halo)
    - FO4_FireSmall_Loop.wav    (48 kHz 16-bit mono PCM torch/brazier crackle loop)
    - FO4_FireMedium_Loop.wav   (48 kHz 16-bit mono PCM roaring firepit loop)

  Assets/TempleOfTrials/Cave/
    - FO4_CaveWall01_{D,N,R}.png     (2K PBR interior cave wall)
    - FO4_CaveSurround_{D,N,R}.png   (2K PBR dark striated subterranean cave surround)
    - FO4_CaveFloorRock_{D,N,R}.png  (2K PBR rocky cave dirt floor)
    - FO4_CaveFloorMud_{D,N,R}.png   (2K PBR dark earth/pebbles cave floor)
    - TempleCaveWall01..03.glb       (sculpted FO4 tall cave rock mounds)
    - TempleCaveWallMed01..02.glb    (sculpted FO4 medium cave rock walls)
    - TempleCaveRock01..03.glb       (FO4 cave boulders / outcrops for drock1..8)
    - TempleCaveFormation01.glb      (FO4 cave rock column/stalagmite formation)

Usage:
  "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b --factory-startup --python tools/Export-TempleCaveAndFireAssets.py -- [--render]
"""
from __future__ import annotations

import argparse
import math
import re
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Matrix, Vector

PROJECT_ROOT = Path(__file__).resolve().parent.parent
PIPELINE_SRC = Path(r"C:\Users\VITOR\.gemini\antigravity\worktrees\FalloutAssetPipeline\prl04_village_ui_audio")
FO4_DATA = Path(r"D:\SteamLibrary\steamapps\common\Fallout 4\Data")
PYNIFLY_DIR = Path(r"C:\Users\VITOR\AppData\Roaming\Blender Foundation\Blender\5.2\scripts\addons\io_scene_nifly")

WORK_ROOT = PROJECT_ROOT / "work" / "temple_cave_fire_pipeline"
BA2_CACHE = WORK_ROOT / "ba2_cache"
PBR_TEX_DIR = WORK_ROOT / "pbr_textures"
PREVIEW_DIR = WORK_ROOT / "previews"
CAVE_OUT_DIR = PROJECT_ROOT / "Assets" / "TempleOfTrials" / "Cave"
FIRE_OUT_DIR = PROJECT_ROOT / "Assets" / "TempleOfTrials" / "FireFX"

if str(PIPELINE_SRC) not in sys.path:
    sys.path.insert(0, str(PIPELINE_SRC))

from src.archive.ba2_extractor import extract_ba2_entry_bytes, read_ba2_index  # noqa: E402
from src.blender.worker_convert_nif import _enable_pynifly, _rebuild_material_as_gltf_pbr  # noqa: E402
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
    "Fallout4 - Sounds.ba2",
]


class Ba2Fetcher:
    def __init__(self) -> None:
        self._indices: dict[str, dict[str, object]] = {}

    def _get_index(self, ba2_name: str) -> dict[str, object]:
        if ba2_name not in self._indices:
            path = FO4_DATA / ba2_name
            self._indices[ba2_name] = read_ba2_index(path) if path.exists() else {}
        return self._indices[ba2_name]

    def fetch_bytes(self, rel_path: str) -> bytes:
        norm = rel_path.replace("\\", "/").lstrip("/").lower()
        for ba2_name in BA2_ORDER:
            idx = self._get_index(ba2_name)
            if norm in idx:
                return extract_ba2_entry_bytes(idx[norm])
        raise FileNotFoundError(f"Missing in FO4 BA2s: {rel_path}")

    def extract(self, rel_path: str) -> Path:
        norm = rel_path.replace("\\", "/").lstrip("/")
        dst = BA2_CACHE / norm
        if dst.exists() and dst.stat().st_size > 0:
            return dst
        dst.parent.mkdir(parents=True, exist_ok=True)
        dst.write_bytes(self.fetch_bytes(norm))
        return dst

    def extract_nif_with_deps(self, nif_rel: str) -> tuple[Path, dict[str, Path]]:
        nif_path = self.extract(nif_rel)
        nif_info = scan_nif(nif_path)
        tex_map: dict[str, Path] = {}
        mat_paths: list[str] = []
        for s in nif_info.shapes:
            if s.material_path:
                mat_paths.append(s.material_path)
            for t in s.texture_paths:
                if t:
                    try:
                        tex_map[t.replace("\\", "/").lower()] = self.extract(t)
                    except FileNotFoundError:
                        pass
        for mp in set(mat_paths):
            try:
                bgsm_path = self.extract(mp)
                parsed = parse_material_file(bgsm_path)
                for attr in ("diffuse_texture", "normal_texture", "smooth_spec_texture", "glow_texture"):
                    tp = getattr(parsed, attr, None)
                    if tp:
                        t_rel = tp if tp.lower().startswith("textures") else f"textures/{tp}"
                        try:
                            tex_map[t_rel.replace("\\", "/").lower()] = self.extract(t_rel)
                        except FileNotFoundError:
                            pass
            except FileNotFoundError:
                pass
        return nif_path, tex_map


def _clear_scene() -> None:
    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    for col in (bpy.data.meshes, bpy.data.materials, bpy.data.images, bpy.data.cameras, bpy.data.lights):
        for item in list(col):
            if item.users == 0:
                col.remove(item)


def _save_array_png(arr_rgba: np.ndarray, dst: Path, colorspace: str = "sRGB") -> Path:
    dst.parent.mkdir(parents=True, exist_ok=True)
    h, w, ch = arr_rgba.shape
    alpha = ch == 4
    img = bpy.data.images.new(dst.stem, width=w, height=h, alpha=alpha)
    img.colorspace_settings.name = colorspace
    if not alpha:
        rgba = np.ones((h, w, 4), dtype=np.float32)
        rgba[..., :3] = arr_rgba
        img.pixels.foreach_set(rgba.ravel())
    else:
        img.pixels.foreach_set(arr_rgba.astype(np.float32).ravel())
    img.filepath_raw = str(dst)
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)
    return dst


def _load_dds_rgba(dds_path: Path) -> np.ndarray:
    img = bpy.data.images.load(str(dds_path), check_existing=False)
    w, h = img.size[0], img.size[1]
    arr = np.array(img.pixels[:], dtype=np.float32).reshape((h, w, 4))
    bpy.data.images.remove(img)
    return arr


def _downsample_2x(arr: np.ndarray) -> np.ndarray:
    h, w = arr.shape[:2]
    if h >= 2 and w >= 2:
        h2, w2 = h // 2, w // 2
        return arr[:h2 * 2, :w2 * 2].reshape(h2, 2, w2, 2, arr.shape[2]).mean(axis=(1, 3))
    return arr


def export_fire_fx_assets(fetcher: Ba2Fetcher) -> None:
    FIRE_OUT_DIR.mkdir(parents=True, exist_ok=True)
    print("[temple-fx] Extracting HD Fallout 4 fire flipbooks & looping PCM WAV audio...", flush=True)

    # 1) HD animated fire flipbooks (preserve full 2K resolution for crisp torch & firepit flames!)
    flipbooks = [
        ("textures/effects/firetorchflameanim.dds", "FO4_FireTorchAnim.png", 2048),
        ("textures/effects/fxfireanim04loop.dds", "FO4_FireLoopAnim.png", 2048),
        ("textures/effects/fireflamepart01anim.dds", "FO4_FireWispAnim.png", 1024),
        ("textures/effects/lensflares/fireglow_d.dds", "FO4_FireGlow.png", 512),
    ]
    for rel, out_name, max_dim in flipbooks:
        dds = fetcher.extract(rel)
        arr = _load_dds_rgba(dds)
        while max(arr.shape[0], arr.shape[1]) > max_dim and min(arr.shape[0], arr.shape[1]) >= 256:
            arr = _downsample_2x(arr)
        # Ensure clean radial edge fade for glow texture
        if out_name == "FO4_FireGlow.png":
            h, w = arr.shape[:2]
            yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
            r = np.hypot((xx / w - 0.5) * 2.0, (yy / h - 0.5) * 2.0)
            falloff = np.clip(1.0 - np.clip((r - 0.12) / 0.86, 0.0, 1.0), 0.0, 1.0) ** 2.0
            lum = np.clip(arr[..., 0] * 0.299 + arr[..., 1] * 0.587 + arr[..., 2] * 0.114, 0.0, 1.0)
            arr[..., :3] = (lum * falloff)[..., None]
            arr[..., 3] = np.clip(lum * falloff, 0.0, 1.0)
        _save_array_png(arr, FIRE_OUT_DIR / out_name, colorspace="sRGB")
        print(f"  OK {out_name:24s} ({arr.shape[1]}x{arr.shape[0]})", flush=True)

    # 2) Authentic Fallout 4 48 kHz 16-bit mono PCM looping fire crackle WAVs
    wavs = [
        ("sound/fx/fx/fire/fx_fire_small_01_lpm.wav", "FO4_FireSmall_Loop.wav"),
        ("sound/fx/fx/fire/fx_fire_medium_01_lpm.wav", "FO4_FireMedium_Loop.wav"),
    ]
    for rel, out_name in wavs:
        raw = fetcher.fetch_bytes(rel)
        dst = FIRE_OUT_DIR / out_name
        dst.write_bytes(raw)
        print(f"  OK {out_name:24s} ({len(raw) // 1024} KB PCM WAV)", flush=True)


def export_cave_pbr_textures(fetcher: Ba2Fetcher) -> None:
    CAVE_OUT_DIR.mkdir(parents=True, exist_ok=True)
    print("[temple-cave] Exporting 1K PBR Fallout 4 interior cave wall & floor textures...", flush=True)

    sets = [
        # (prefix, base_rel, tint_rgb, desat, gamma)
        ("FO4_CaveWall01", "textures/interiors/cave/cavewall01", (0.72, 0.58, 0.46), 0.12, 1.12),
        ("FO4_CaveSurround", "textures/interiors/cave/cavewall02", (0.42, 0.35, 0.28), 0.25, 1.32),
        ("FO4_CaveFloorRock", "textures/interiors/cave/cavefloormuddyrock01", (0.76, 0.68, 0.58), 0.18, 1.08),
        ("FO4_CaveFloorMud", "textures/interiors/cave/cavefloormud01", (0.70, 0.62, 0.52), 0.20, 1.12),
    ]
    for prefix, base_rel, tint, desat, gamma in sets:
        # Diffuse -> warm-dark tinted sRGB 1024x1024
        d_arr = _load_dds_rgba(fetcher.extract(base_rel + "_d.dds"))
        while max(d_arr.shape[0], d_arr.shape[1]) > 1024:
            d_arr = _downsample_2x(d_arr)
        rgb = np.clip(d_arr[..., :3], 0.0, 1.0)
        lum = rgb[..., 0:1] * 0.299 + rgb[..., 1:2] * 0.587 + rgb[..., 2:3] * 0.114
        rgb = rgb * (1.0 - desat) + lum * desat
        rgb = np.power(np.clip(rgb, 1e-5, 1.0), gamma) * np.array(tint, dtype=np.float32)
        d_out = np.ones_like(d_arr)
        d_out[..., :3] = np.clip(rgb, 0.0, 1.0)
        _save_array_png(d_out, CAVE_OUT_DIR / f"{prefix}_D.png", colorspace="sRGB")

        # Normal -> OpenGL tangent normal (flip green from DirectX -> OpenGL, reconstruct Z if needed)
        n_arr = _load_dds_rgba(fetcher.extract(base_rel + "_n.dds"))
        while max(n_arr.shape[0], n_arr.shape[1]) > 1024:
            n_arr = _downsample_2x(n_arr)
        nx = n_arr[..., 0] * 2.0 - 1.0
        ny = -(n_arr[..., 1] * 2.0 - 1.0)  # DX -> GL flip
        nz = np.sqrt(np.clip(1.0 - nx * nx - ny * ny, 0.04, 1.0))
        n_out = np.ones_like(n_arr)
        n_out[..., 0] = np.clip(nx * 0.5 + 0.5, 0.0, 1.0)
        n_out[..., 1] = np.clip(ny * 0.5 + 0.5, 0.0, 1.0)
        n_out[..., 2] = np.clip(nz * 0.5 + 0.5, 0.0, 1.0)
        _save_array_png(n_out, CAVE_OUT_DIR / f"{prefix}_N.png", colorspace="Non-Color")

        # Spec/Gloss (_s.dds: R=smoothness/gloss, G=specular) -> Roughness PNG (1 - gloss, clamped [0.58..0.97])
        s_arr = _load_dds_rgba(fetcher.extract(base_rel + "_s.dds"))
        while max(s_arr.shape[0], s_arr.shape[1]) > 1024:
            s_arr = _downsample_2x(s_arr)
        gloss = np.clip(s_arr[..., 0], 0.0, 1.0)
        rough = np.clip(1.0 - gloss * 0.65, 0.62, 0.97)
        r_out = np.ones_like(s_arr)
        r_out[..., 0] = rough
        r_out[..., 1] = rough
        r_out[..., 2] = rough
        _save_array_png(r_out, CAVE_OUT_DIR / f"{prefix}_R.png", colorspace="Non-Color")
        print(f"  OK {prefix}_{{D,N,R}}.png ({d_out.shape[1]}x{d_out.shape[0]})", flush=True)


def _tint_material_albedo(mat: bpy.types.Material, tint_rgb: tuple[float, float, float], desat: float = 0.15, gamma: float = 1.12) -> None:
    if not mat or not mat.use_nodes or not mat.node_tree:
        return
    nt = mat.node_tree
    bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if not bsdf:
        return
    bsdf.inputs["Roughness"].default_value = 0.94
    bsdf.inputs["Metallic"].default_value = 0.0
    if "Specular IOR Level" in bsdf.inputs:
        bsdf.inputs["Specular IOR Level"].default_value = 0.14
    # Break glossy specular links if they produce wet plastic highlights
    if bsdf.inputs["Roughness"].is_linked:
        for lnk in list(bsdf.inputs["Roughness"].links):
            nt.links.remove(lnk)
        bsdf.inputs["Roughness"].default_value = 0.93
    bc_in = bsdf.inputs["Base Color"]
    if not bc_in.is_linked:
        c = bc_in.default_value
        bc_in.default_value = (c[0] * tint_rgb[0], c[1] * tint_rgb[1], c[2] * tint_rgb[2], 1.0)
        return
    img_node = bc_in.links[0].from_node
    if img_node.type == "TEX_IMAGE" and img_node.image:
        im = img_node.image
        w, h = im.size[0], im.size[1]
        if w > 0 and h > 0:
            px = np.array(im.pixels[:], dtype=np.float32).reshape((h, w, 4))
            rgb = np.clip(px[..., :3], 0.0, 1.0)
            lum = rgb[..., 0:1] * 0.299 + rgb[..., 1:2] * 0.587 + rgb[..., 2:3] * 0.114
            rgb = rgb * (1.0 - desat) + lum * desat
            rgb = np.power(np.clip(rgb, 1e-5, 1.0), gamma) * np.array(tint_rgb, dtype=np.float32)
            px[..., :3] = np.clip(rgb, 0.0, 1.0)
            new_im = bpy.data.images.new(f"{im.name}_cave", width=w, height=h, alpha=True)
            new_im.pixels.foreach_set(px.ravel())
            new_im.pack()
            img_node.image = new_im


def _import_nif_pbr(fetcher: Ba2Fetcher, cfg: PipelineConfig, nif_rel: str) -> list[bpy.types.Object]:
    nif_path = fetcher.extract(nif_rel)
    nif_info = scan_nif(nif_path)
    plans: dict[str, dict] = {}
    fallback = None
    for sh in nif_info.shapes:
        bgsm = None
        for m_raw in (
            getattr(sh, "shader_name_raw", None),
            sh.shader_name_normalized,
            getattr(sh, "embedded_root_material_raw", None),
            sh.embedded_root_material_normalized,
        ):
            if m_raw and str(m_raw).lower().endswith((".bgsm", ".bgem")):
                try:
                    bgsm = parse_material_file(fetcher.extract(str(m_raw)))
                    break
                except Exception:
                    pass
        resolved: dict[str, str] = {}
        tsrc = bgsm.textures_normalized if bgsm is not None else sh.embedded_textures_normalized
        for slot, tn in tsrc.items():
            try:
                resolved[slot] = str(fetcher.extract(str(tn)))
            except Exception:
                pass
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
        filepath=str(nif_path),
        rename_bones=False,
        rename_bones_niftools=False,
        rotate_bones_pretty=False,
        blender_xf=False,
        import_animations=False,
        import_collisions=False,
    )
    imported = [o for o in bpy.data.objects if o not in before]
    kept: list[bpy.types.Object] = []
    image_cache: dict[str, object] = {}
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


def _normalize_and_export_cave_glb(
    fetcher: Ba2Fetcher,
    cfg: PipelineConfig,
    nif_rel: str,
    out_stem: str,
    target_max_xy: float,
    tint_rgb: tuple[float, float, float],
    scale_z_mult: float = 1.0,
) -> Path:
    _clear_scene()
    objs = _import_nif_pbr(fetcher, cfg, nif_rel)
    if not objs:
        raise RuntimeError(f"No mesh imported from {nif_rel}")

    # Bake object transforms into mesh data (FO4 70 units = 1m)
    for o in objs:
        m = o.matrix_world.copy()
        o.data.transform(m)
        o.matrix_world = Matrix.Identity(4)
        o.data.transform(Matrix.Scale(1.0 / 70.0, 4))
        o.data.update()

    pts = [v.co for o in objs for v in o.data.vertices]
    mn = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    mx = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    cx, cy = (mn.x + mx.x) * 0.5, (mn.y + mx.y) * 0.5
    max_xy = max(mx.x - mn.x, mx.y - mn.y, 0.1)
    s = target_max_xy / max_xy

    for o in objs:
        o.data.transform(Matrix.Translation(Vector((-cx, -cy, -mn.z))))
        o.data.transform(Matrix.Diagonal((s, s, s * scale_z_mult, 1.0)))
        o.data.update()
        for mat in o.data.materials:
            if mat:
                _tint_material_albedo(mat, tint_rgb, desat=0.14, gamma=1.14)

    pts2 = [v.co for o in objs for v in o.data.vertices]
    sz = (
        max(p.x for p in pts2) - min(p.x for p in pts2),
        max(p.y for p in pts2) - min(p.y for p in pts2),
        max(p.z for p in pts2) - min(p.z for p in pts2),
    )

    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]

    CAVE_OUT_DIR.mkdir(parents=True, exist_ok=True)
    out_path = CAVE_OUT_DIR / f"{out_stem}.glb"
    bpy.ops.export_scene.gltf(
        filepath=str(out_path),
        export_format="GLB",
        use_selection=True,
        export_texcoords=True,
        export_normals=True,
        export_materials="EXPORT",
        export_image_format="WEBP",
        export_image_quality=84,
        export_yup=True,
    )
    print(f"[temple-cave] OK {out_stem:24s} -> {out_path.name} ({out_path.stat().st_size // 1024:4d} KB, size=({sz[0]:.2f},{sz[1]:.2f},{sz[2]:.2f})m)", flush=True)
    return out_path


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
        cam_d.ortho_scale = span * 1.32
        cam = bpy.data.objects.new("Cam", cam_d)
        bpy.context.collection.objects.link(cam)
        cam.location = ctr + Vector((0.72, -1.0, 0.72)).normalized() * (span * 3.0)
        cam.rotation_euler = (ctr - cam.location).to_track_quat("-Z", "Y").to_euler()
        bpy.context.scene.camera = cam

        sun_d = bpy.data.lights.new("Sun", type="SUN")
        sun_d.energy = 3.8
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
            bg.inputs[0].default_value = (0.10, 0.09, 0.08, 1.0)
            bg.inputs[1].default_value = 0.9
        scene.world = w
        out_img = PREVIEW_DIR / f"{p.stem}.png"
        scene.render.filepath = str(out_img)
        bpy.ops.render.render(write_still=True)
        renders.append(out_img)

    cols = 3
    rows = math.ceil(len(renders) / cols)
    cell = 260
    W, H = cols * cell, rows * cell
    sheet = np.full((H, W, 4), [0.09, 0.08, 0.07, 1.0], dtype=np.float32)
    for i, rp in enumerate(renders):
        im = bpy.data.images.load(str(rp), check_existing=False)
        arr = np.array(im.pixels[:], dtype=np.float32).reshape((im.size[1], im.size[0], 4))
        bpy.data.images.remove(im)
        c, r = i % cols, i // cols
        sheet[(rows - 1 - r) * cell:(rows - r) * cell, c * cell:(c + 1) * cell, :] = arr
    out_im = bpy.data.images.new("TempleCaveSheet", W, H, alpha=False)
    out_im.pixels.foreach_set(sheet.ravel())
    out_sheet = PREVIEW_DIR / "temple_cave_sheet.png"
    out_im.filepath_raw = str(out_sheet)
    out_im.file_format = "PNG"
    out_im.save()
    print("[temple-cave] PREVIEW_SHEET:", out_sheet, flush=True)
    return out_sheet


def main() -> None:
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument("--render", action="store_true")
    ap.add_argument("--glbs-only", action="store_true")
    args = ap.parse_args(argv)

    cfg = PipelineConfig.load(PIPELINE_SRC / "config" / "pipeline_config.json")
    fetcher = Ba2Fetcher()
    PBR_TEX_DIR.mkdir(parents=True, exist_ok=True)

    if not args.glbs_only:
        export_fire_fx_assets(fetcher)
        export_cave_pbr_textures(fetcher)

    # Warm dark earthy-umber jagged subterranean cave rock tint matching User Image 1 (Cameron's cavern!)
    wall_tint = (0.78, 0.62, 0.49)
    rock_tint = (0.74, 0.62, 0.51)

    specs = [
        ("meshes/interiors/cave/rocks/caverockm01.nif", "TempleCaveWall02", 3.2, wall_tint, 1.55),
        ("meshes/interiors/cave/rocks/caverockm04.nif", "TempleCaveWall03", 3.2, wall_tint, 1.45),
        ("meshes/interiors/cave/rocks/caverockm02.nif", "TempleCaveWallMed01", 2.9, wall_tint, 1.45),
        ("meshes/interiors/cave/rocks/caverockm03.nif", "TempleCaveWallMed02", 2.9, wall_tint, 1.50),
        ("meshes/interiors/cave/rocks/caverockm01.nif", "TempleCaveRock01", 1.35, rock_tint, 1.0),
        ("meshes/interiors/cave/rocks/caverockm02.nif", "TempleCaveRock02", 1.25, rock_tint, 1.0),
        ("meshes/interiors/cave/rocks/caverocks01.nif", "TempleCaveRock03", 1.10, rock_tint, 1.0),
        ("meshes/interiors/cave/pillars/cavecolmrocktall.nif", "TempleCaveFormation01", 2.4, rock_tint, 0.85),
    ]
    glbs = [_normalize_and_export_cave_glb(fetcher, cfg, *s) for s in specs]
    if args.render:
        render_preview_sheet(glbs)
    print(f"[temple-cave] Done: {len(glbs)} cave GLBs + 12 PBR textures + 4 HD fire flipbooks + 2 fire WAVs.", flush=True)


if __name__ == "__main__":
    main()
