"""Plastic Explosive (C4) 3D Model, HD Explosion VFX & FO4 Explosion Audio Exporter.

Builds authentic Fallout 4 PBR assets for the armed Plastic Explosives (PID 85 / 209)
without modifying any pre-existing asset in Assets/:

  Assets/Props/Explosives/
    - PlasticExplosive.glb           (FO4 meshes/props/quest/explosive01.nif, PBR ORM + separate ExplosiveLed mesh)

  Assets/Props/Explosives/VFX/
    - FO4_FireballAnim.png           (2048x1024, 8x4 fluid-sim explosion fireball flipbook)
    - FO4_SmokeBurstAnim.png         (1024x1024, 8x8 billowing explosion smoke flipbook)
    - FO4_StoneDebrisAtlas.png       (1024x1024, 2x2 flying stone rubble blast clusters)
    - FO4_FireBurstsAtlas.png        (512x512, 2x2 radial fireburst core atlas)
    - FO4_ShockwaveRing.png          (512x512, radial-masked concussive shockwave ring)
    - FO4_SparkTrailsAtlas.png       (64x256, glowing explosive spark streak atlas)

  Assets/Audio/FO4/explosive/
    - fx_explosion_c4_01.wav         (44.1 kHz 16-bit mono PCM full 4-layer FO4 convmed + thump composite #1)
    - fx_explosion_c4_02.wav         (44.1 kHz 16-bit mono PCM full 4-layer FO4 convmed + thump composite #2)
    - fx_explosion_rubble_01.wav     (44.1 kHz 16-bit mono PCM cave stone rockfall collapse layer)
    - wpn_grenademine_armed_01.wav   (48 kHz 16-bit mono PCM explosive arming sound)
    - wpn_mine_tick.wav              (16 kHz 16-bit mono PCM subtle final-countdown tick)

Usage:
  "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b --factory-startup --python tools/Export-PlasticExplosiveAssets.py -- [--render]
"""
from __future__ import annotations

import argparse
import hashlib
import json
import math
import subprocess
import sys
import wave
from pathlib import Path

import bpy
import numpy as np
from mathutils import Matrix, Vector

PROJECT_ROOT = Path(__file__).resolve().parent.parent
PIPELINE_SRC = Path(r"C:\Dev\FalloutAssetPipeline")
FO4_DATA = Path(r"D:\SteamLibrary\steamapps\common\Fallout 4\Data")
XWMA_EXE = Path(r"D:\SteamLibrary\steamapps\common\Fallout 4\Tools\Audio\xwmaencode.exe")
PYNIFLY_DIR = Path(r"C:\Users\VITOR\AppData\Roaming\Blender Foundation\Blender\5.2\scripts\addons\io_scene_nifly")

WORK_ROOT = PROJECT_ROOT / "work" / "explosive_pipeline"
BA2_CACHE = WORK_ROOT / "ba2_cache"
PBR_DIR = WORK_ROOT / "pbr_textures"
AUDIO_WORK = WORK_ROOT / "audio_work"
PREVIEW_DIR = WORK_ROOT / "previews"

PROP_OUT_DIR = PROJECT_ROOT / "Assets" / "Props" / "Explosives"
VFX_OUT_DIR = PROP_OUT_DIR / "VFX"
AUDIO_OUT_DIR = PROJECT_ROOT / "Assets" / "Audio" / "FO4" / "explosive"
SFX_MANIFEST_PATH = PROJECT_ROOT / "Assets" / "Audio" / "FO4" / "fo4_sfx_manifest.json"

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
            p = FO4_DATA / ba2_name
            self._indices[ba2_name] = read_ba2_index(p) if p.exists() else {}
        return self._indices[ba2_name]

    def fetch_bytes(self, rel_path: str) -> bytes:
        norm = rel_path.replace("\\", "/").lstrip("/").lower()
        for ba2_name in BA2_ORDER:
            idx = self._get_index(ba2_name)
            if norm in idx:
                return extract_ba2_entry_bytes(idx[norm])
        raise FileNotFoundError(f"Missing in FO4 BA2s: {rel_path}")

    def extract(self, rel_path: str) -> Path:
        norm = rel_path.replace("\\", "/").lstrip("/").lower()
        dst = BA2_CACHE / norm
        if dst.exists() and dst.stat().st_size > 0:
            return dst
        dst.parent.mkdir(parents=True, exist_ok=True)
        dst.write_bytes(self.fetch_bytes(norm))
        return dst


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
        return arr[: h2 * 2, : w2 * 2].reshape(h2, 2, w2, 2, arr.shape[2]).mean(axis=(1, 3))
    return arr


def export_plastic_explosive_glb(fetcher: Ba2Fetcher, cfg: PipelineConfig) -> Path:
    print("[explosive-glb] Exporting authentic FO4 Plastic Explosive (explosive01.nif)...", flush=True)
    _clear_scene()
    PBR_DIR.mkdir(parents=True, exist_ok=True)
    PROP_OUT_DIR.mkdir(parents=True, exist_ok=True)

    nif_path = fetcher.extract("meshes/props/quest/explosive01.nif")
    nif_info = scan_nif(nif_path)

    plans: dict[str, dict[str, object]] = {}
    fallback_plan: dict[str, object] | None = None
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
            if fallback_plan is None:
                fallback_plan = pdict
        except Exception:
            pass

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

    # Strip collision, markers, and non-mesh empties so Godot imports pure renderable geometry
    for obj in list(bpy.data.objects):
        low = obj.name.lower()
        if obj.type != "MESH" or any(k in low for k in ("collision", "bhk", "marker", "invmarker", "bsbound")):
            bpy.data.objects.remove(obj, do_unlink=True)

    meshes = [o for o in bpy.data.objects if o.type == "MESH" and o.data and len(o.data.vertices) > 0]
    if not meshes:
        raise RuntimeError("No visual meshes imported from explosive01.nif")

    # Apply world transforms into mesh data and remove parent chains
    for o in meshes:
        mw = o.matrix_world.copy()
        o.parent = None
        o.matrix_world = Matrix.Identity(4)
        o.data.transform(mw)
        o.data.update()

    # Rebuild materials with proper FO4 PBR conversion (normal DX->GL, ORM roughness/metallic)
    body_plan = next((v for k, v in plans.items() if "explosive01" in k), fallback_plan)
    image_cache: dict[str, object] = {}

    led_objs: list[bpy.types.Object] = []
    body_objs: list[bpy.types.Object] = []
    for o in meshes:
        if "light" in o.name.lower() or len(o.data.vertices) <= 40:
            led_objs.append(o)
        else:
            body_objs.append(o)

    for idx, o in enumerate(body_objs):
        o.name = "ExplosiveBody" if idx == 0 else f"ExplosiveBody_{idx}"
        if not o.data.materials:
            o.data.materials.append(bpy.data.materials.new("PlasticExplosive_Mat"))
        mat = o.data.materials[0]
        mat.name = "PlasticExplosive_Mat"
        if body_plan:
            _rebuild_material_as_gltf_pbr(
                mat, body_plan, str(PBR_DIR),
                {"image_format": "AUTO", "webp_quality": 90, "max_texture_size": 1024},
                image_cache,
            )

    for idx, o in enumerate(led_objs):
        o.name = "ExplosiveLed" if idx == 0 else f"ExplosiveLed_{idx}"
        led_mat = bpy.data.materials.new("PlasticExplosiveLed_Mat")
        led_mat.use_nodes = True
        nt = led_mat.node_tree
        nt.nodes.clear()
        bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
        out = nt.nodes.new("ShaderNodeOutputMaterial")
        bsdf.inputs["Base Color"].default_value = (0.95, 0.10, 0.06, 1.0)
        bsdf.inputs["Roughness"].default_value = 0.22
        bsdf.inputs["Emission Color"].default_value = (1.0, 0.14, 0.05, 1.0)
        bsdf.inputs["Emission Strength"].default_value = 3.2
        nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
        o.data.materials.clear()
        o.data.materials.append(led_mat)

    # Normalize scale: max horizontal footprint = 0.54 m, centered in XY, resting flush at Z = 0
    all_objs = body_objs + led_objs
    pts = [v.co for o in all_objs for v in o.data.vertices]
    mn = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    mx = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    cx, cy = (mn.x + mx.x) * 0.5, (mn.y + mx.y) * 0.5
    max_xy = max(mx.x - mn.x, mx.y - mn.y, 0.01)
    scale = 0.54 / max_xy

    for o in all_objs:
        o.data.transform(Matrix.Translation(Vector((-cx, -cy, -mn.z))))
        o.data.transform(Matrix.Scale(scale, 4))
        o.data.update()

    pts2 = [v.co for o in all_objs for v in o.data.vertices]
    sz = (
        max(p.x for p in pts2) - min(p.x for p in pts2),
        max(p.y for p in pts2) - min(p.y for p in pts2),
        max(p.z for p in pts2) - min(p.z for p in pts2),
    )

    bpy.ops.object.select_all(action="DESELECT")
    for o in all_objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = all_objs[0]

    out_glb = PROP_OUT_DIR / "PlasticExplosive.glb"
    bpy.ops.export_scene.gltf(
        filepath=str(out_glb),
        export_format="GLB",
        use_selection=True,
        export_texcoords=True,
        export_normals=True,
        export_materials="EXPORT",
        export_image_format="WEBP",
        export_image_quality=88,
        export_yup=True,
    )
    print(
        f"[explosive-glb] OK {out_glb.name} ({out_glb.stat().st_size // 1024} KB, "
        f"size=({sz[0]:.3f}, {sz[1]:.3f}, {sz[2]:.3f})m, meshes={[o.name for o in all_objs]})",
        flush=True,
    )
    return out_glb


def export_explosion_vfx_textures(fetcher: Ba2Fetcher) -> None:
    print("[explosive-vfx] Extracting HD Fallout 4 explosion VFX flipbooks & atlases...", flush=True)
    VFX_OUT_DIR.mkdir(parents=True, exist_ok=True)

    specs = [
        ("textures/effects/fireballloop_anim_d.dds", "FO4_FireballAnim.png", 2048),
        ("textures/effects/smokeburstpuffanim.dds", "FO4_SmokeBurstAnim.png", 1024),
        ("textures/effects/stonerocksblastatlas_d.dds", "FO4_StoneDebrisAtlas.png", 1024),
        ("textures/effects/fireburstsatlas.dds", "FO4_FireBurstsAtlas.png", 512),
        ("textures/effects/lightflarering01.dds", "FO4_ShockwaveRing.png", 512),
        ("textures/effects/bitssparkstrailsatlas02_d.dds", "FO4_SparkTrailsAtlas.png", 256),
    ]
    for rel, out_name, max_dim in specs:
        dds = fetcher.extract(rel)
        arr = _load_dds_rgba(dds)
        while max(arr.shape[0], arr.shape[1]) > max_dim and min(arr.shape[0], arr.shape[1]) >= 256:
            arr = _downsample_2x(arr)

        if out_name == "FO4_ShockwaveRing.png":
            # Shape into a crisp expanding circular concussive ring with zero square edge bleed
            h, w = arr.shape[:2]
            yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
            r = np.hypot((xx / w - 0.5) * 2.0, (yy / h - 0.5) * 2.0)
            ring_band = np.exp(-((r - 0.64) / 0.16) ** 2)
            outer_cut = np.clip(1.0 - np.clip((r - 0.80) / 0.18, 0.0, 1.0), 0.0, 1.0)
            inner_cut = np.clip((r - 0.22) / 0.30, 0.0, 1.0)
            lum = np.clip(arr[..., 0] * 0.299 + arr[..., 1] * 0.587 + arr[..., 2] * 0.114, 0.0, 1.0)
            val = np.clip((0.45 + 0.55 * lum) * ring_band * outer_cut * inner_cut, 0.0, 1.0)
            arr[..., :3] = val[..., None]
            arr[..., 3] = val

        _save_array_png(arr, VFX_OUT_DIR / out_name, colorspace="sRGB")
        print(f"  OK {out_name:26s} ({arr.shape[1]}x{arr.shape[0]})", flush=True)


def _decode_xwm_to_float_mono(xwm_bytes: bytes, work_name: str, target_sr: int = 44100) -> tuple[np.ndarray, int]:
    AUDIO_WORK.mkdir(parents=True, exist_ok=True)
    p_xwm = AUDIO_WORK / f"{work_name}.xwm"
    p_wav = AUDIO_WORK / f"{work_name}.wav"
    p_xwm.write_bytes(xwm_bytes)
    subprocess.run([str(XWMA_EXE), str(p_xwm), str(p_wav)], check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    with wave.open(str(p_wav), "rb") as w:
        ch = w.getnchannels()
        sr = w.getframerate()
        nf = w.getnframes()
        raw = np.frombuffer(w.readframes(nf), dtype=np.int16).astype(np.float32) / 32768.0
    if ch > 1:
        raw = raw.reshape(-1, ch).mean(axis=1)
    if sr != target_sr and len(raw) > 1:
        n_out = int(round(len(raw) * target_sr / sr))
        x_old = np.linspace(0.0, 1.0, len(raw), dtype=np.float64)
        x_new = np.linspace(0.0, 1.0, n_out, dtype=np.float64)
        raw = np.interp(x_new, x_old, raw).astype(np.float32)
        sr = target_sr
    return raw, sr


def _write_mono_wav(samples: np.ndarray, sr: int, dst: Path) -> bytes:
    dst.parent.mkdir(parents=True, exist_ok=True)
    # Soft-clip headroom + normalize to 0.94 peak so the blast hits punchy without digital clipping
    peak = float(np.max(np.abs(samples))) if len(samples) else 1.0
    if peak > 1e-6:
        samples = samples / peak
    samples = np.tanh(samples * 1.18) / math.tanh(1.18) * 0.94
    pcm = np.clip(np.round(samples * 32767.0), -32768, 32767).astype("<i2")
    with wave.open(str(dst), "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(sr)
        w.writeframes(pcm.tobytes())
    return dst.read_bytes()


def _sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def export_explosion_audio(fetcher: Ba2Fetcher) -> None:
    print("[explosive-sfx] Extracting & composing Fallout 4 explosion WAV audio...", flush=True)
    AUDIO_OUT_DIR.mkdir(parents=True, exist_ok=True)
    sr = 44100
    manifest_entries: list[dict[str, object]] = []

    # 1) Two full-spectrum 4-layer FO4 conventional-medium C4 explosion composites + sub-bass thump
    for variant in (1, 2):
        v = f"{variant:02d}"
        layers = [
            (f"sound/fx/fx/explosion/convmed/fx_explosion_convmed_layera_{v}.xwm", 0.95),
            (f"sound/fx/fx/explosion/convmed/fx_explosion_convmed_layerb_{v}.xwm", 0.85),
            (f"sound/fx/fx/explosion/convmed/fx_explosion_convmed_layerc_{v}.xwm", 0.68),
            (f"sound/fx/fx/explosion/convmed/fx_explosion_convmed_layerd_{v}.xwm", 0.58),
            (f"sound/fx/fx/explosion/thump/fx_explosion_thump_a_{v}.xwm", 0.52),
        ]
        max_len = int(sr * 3.55)
        mix = np.zeros(max_len, dtype=np.float32)
        src_hasher = hashlib.sha256()
        for rel, gain in layers:
            raw_bytes = fetcher.fetch_bytes(rel)
            src_hasher.update(raw_bytes)
            arr, _ = _decode_xwm_to_float_mono(raw_bytes, f"c4_{v}_{Path(rel).stem}", target_sr=sr)
            n = min(len(arr), max_len)
            mix[:n] += arr[:n] * gain
        # Smooth tail fade-out on the last 0.45s
        fade_n = int(sr * 0.45)
        mix[-fade_n:] *= np.linspace(1.0, 0.0, fade_n, dtype=np.float32)
        out_name = f"fx_explosion_c4_{v}.wav"
        wav_bytes = _write_mono_wav(mix, sr, AUDIO_OUT_DIR / out_name)
        print(f"  OK {out_name:32s} ({len(wav_bytes) // 1024} KB, {len(mix) / sr:.2f}s)", flush=True)
        manifest_entries.append({
            "category": "explosive",
            "archive": "Fallout4 - Sounds.ba2",
            "path": f"composite:convmed_layer{{a,b,c,d}}_{v}+thump_a_{v}",
            "file": f"explosive/{out_name}",
            "source_sha256": src_hasher.hexdigest(),
            "wav_sha256": _sha256_bytes(wav_bytes),
            "bytes": len(wav_bytes),
        })

    # 2) Cave rockfall rubble collapse layer (for Temple stone barrier destruction)
    rubble_rel = "sound/fx/amb/interiors/cave/amb_int_cave_debris_rockfall_01.xwm"
    rubble_raw = fetcher.fetch_bytes(rubble_rel)
    rubble_arr, _ = _decode_xwm_to_float_mono(rubble_raw, "rockfall_01", target_sr=sr)
    # Trim to the sharpest 2.65s rockfall burst (peak window)
    win_n = int(sr * 2.65)
    if len(rubble_arr) > win_n:
        # Find the highest-energy 0.25s onset and start 0.10s before it
        step = sr // 20
        best_i, best_e = 0, -1.0
        for i in range(0, len(rubble_arr) - win_n, step):
            e = float(np.mean(rubble_arr[i : i + sr // 4] ** 2))
            if e > best_e:
                best_e, best_i = e, i
        start = max(0, best_i - sr // 10)
        rubble_arr = rubble_arr[start : start + win_n].copy()
    fi = int(sr * 0.03)
    fo = int(sr * 0.55)
    rubble_arr[:fi] *= np.linspace(0.0, 1.0, fi, dtype=np.float32)
    rubble_arr[-fo:] *= np.linspace(1.0, 0.0, fo, dtype=np.float32)
    rubble_name = "fx_explosion_rubble_01.wav"
    rubble_bytes = _write_mono_wav(rubble_arr, sr, AUDIO_OUT_DIR / rubble_name)
    print(f"  OK {rubble_name:32s} ({len(rubble_bytes) // 1024} KB, {len(rubble_arr) / sr:.2f}s)", flush=True)
    manifest_entries.append({
        "category": "explosive",
        "archive": "Fallout4 - Sounds.ba2",
        "path": rubble_rel,
        "file": f"explosive/{rubble_name}",
        "source_sha256": _sha256_bytes(rubble_raw),
        "wav_sha256": _sha256_bytes(rubble_bytes),
        "bytes": len(rubble_bytes),
    })

    # 3) Direct PCM WAVs for arming click/beep & final countdown tick
    for rel, out_name in [
        ("sound/fx/wpn/grenade/wpn_grenademine_armed_01.wav", "wpn_grenademine_armed_01.wav"),
        ("sound/fx/wpn/mine/wpn_mine_tick.wav", "wpn_mine_tick.wav"),
    ]:
        raw = fetcher.fetch_bytes(rel)
        dst = AUDIO_OUT_DIR / out_name
        dst.write_bytes(raw)
        print(f"  OK {out_name:32s} ({len(raw) // 1024} KB direct PCM WAV)", flush=True)
        manifest_entries.append({
            "category": "explosive",
            "archive": "Fallout4 - Sounds.ba2",
            "path": rel,
            "file": f"explosive/{out_name}",
            "source_sha256": _sha256_bytes(raw),
            "wav_sha256": _sha256_bytes(raw),
            "bytes": len(raw),
        })

    # Merge cleanly into Assets/Audio/FO4/fo4_sfx_manifest.json without duplicating entries
    if SFX_MANIFEST_PATH.exists():
        manifest = json.loads(SFX_MANIFEST_PATH.read_text(encoding="utf-8"))
        files = [f for f in manifest.get("files", []) if f.get("category") != "explosive"]
        files.extend(manifest_entries)
        manifest["files"] = files
        SFX_MANIFEST_PATH.write_text(json.dumps(manifest, indent=1) + "\n", encoding="utf-8")
        print(f"[explosive-sfx] Updated {SFX_MANIFEST_PATH.name} ({len(manifest_entries)} explosive entries).", flush=True)


def render_preview(glb_path: Path) -> Path:
    PREVIEW_DIR.mkdir(parents=True, exist_ok=True)
    _clear_scene()
    bpy.ops.import_scene.gltf(filepath=str(glb_path))
    meshes = [o for o in bpy.data.objects if o.type == "MESH" and o.data and len(o.data.vertices) > 0]
    pts = [o.matrix_world @ v.co for o in meshes for v in o.data.vertices]
    mn = Vector((min(v.x for v in pts), min(v.y for v in pts), min(v.z for v in pts)))
    mx = Vector((max(v.x for v in pts), max(v.y for v in pts), max(v.z for v in pts)))
    ctr = (mn + mx) * 0.5
    span = max((mx - mn).x, (mx - mn).y, (mx - mn).z, 0.1)

    cam_d = bpy.data.cameras.new("Cam")
    cam_d.type = "ORTHO"
    cam_d.ortho_scale = span * 1.35
    cam = bpy.data.objects.new("Cam", cam_d)
    bpy.context.collection.objects.link(cam)
    cam.location = ctr + Vector((0.75, -1.0, 0.85)).normalized() * (span * 3.0)
    cam.rotation_euler = (ctr - cam.location).to_track_quat("-Z", "Y").to_euler()
    bpy.context.scene.camera = cam

    for rot, eng in [((math.radians(48), math.radians(15), math.radians(-28)), 4.0),
                     ((math.radians(60), math.radians(-20), math.radians(145)), 1.6)]:
        sun_d = bpy.data.lights.new("Sun", type="SUN")
        sun_d.energy = eng
        sun = bpy.data.objects.new("Sun", sun_d)
        sun.rotation_euler = rot
        bpy.context.collection.objects.link(sun)

    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 512
    scene.render.resolution_y = 512
    w = bpy.data.worlds.new("W")
    w.use_nodes = True
    bg = w.node_tree.nodes.get("Background")
    if bg:
        bg.inputs[0].default_value = (0.12, 0.11, 0.10, 1.0)
        bg.inputs[1].default_value = 0.85
    scene.world = w
    out_img = PREVIEW_DIR / "PlasticExplosive_preview.png"
    scene.render.filepath = str(out_img)
    bpy.ops.render.render(write_still=True)
    print(f"[explosive-glb] PREVIEW: {out_img}", flush=True)
    return out_img


def main() -> None:
    argv = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument("--render", action="store_true")
    args = ap.parse_args(argv)

    cfg = PipelineConfig.load(PIPELINE_SRC / "config" / "pipeline_config.json")
    fetcher = Ba2Fetcher()

    glb = export_plastic_explosive_glb(fetcher, cfg)
    export_explosion_vfx_textures(fetcher)
    export_explosion_audio(fetcher)
    if args.render:
        render_preview(glb)
    print("[explosive-pipeline] ALL ASSETS EXPORTED SUCCESSFULLY.", flush=True)


if __name__ == "__main__":
    main()
