"""Arroyo Geckos, Herbs & Glowing Sea Radioactive Pools Asset Pipeline (Blender 5.2 -> Godot 4 GLB).

Strictly sources assets from Fallout 4 & Fallout 4 mods:
  1) Project Mojave BA2s (D:\\Downloads\\Fallout Tools\\Project Mojave - Main Files (Early Access v0.2)-55215-0-2-1636736894)
     -> Complete 65-bone bipedal Gecko rig, meshes & custom animations (Idle, IdleCombat, Walk, Run, Attack1..4, Hit, Death1..2)
  2) Fallout 4 Base + FalloutNV34 + F34_ClassicWeapons BA2s (D:\\SteamLibrary\\steamapps\\common\\Fallout 4\\Data)
     -> Authentic Broc Flower & Xander Root plant NIFs + textures
     -> Authentic Fallout 4 Glowing Sea Muck Pools (gsmuckpool_s01, gsmuckpool_m01, ashpileplasmagoo) + animated toxic liquid textures
NEVER reads from Fallout New Vegas\\Data and NEVER overwrites pre-existing Assets/ files.

Outputs (all brand-new paths):
  - Assets/Creatures/Gecko.glb (+ Gecko_FO4_Anims.animlib.json)
  - Assets/Creatures/GeckoTough.glb (+ GeckoTough_FO4_Anims.animlib.json)
  - Assets/Arroyo/Overhaul/ArroyoBrocFlower.glb
  - Assets/Arroyo/Overhaul/ArroyoXanderRoot.glb
  - Assets/Arroyo/Overhaul/ArroyoRadPool01.glb
  - Assets/Arroyo/Overhaul/ArroyoRadPool02.glb
  - Assets/Arroyo/Overhaul/ArroyoRadGooSplat.glb
  - Assets/Arroyo/Overhaul/RadPool/{gs_water_d,gs_water_n,gs_topmuck_d,gs_mud_d,goopuddle_d,goopuddle_n}.png
  - work/arroyo_gecko_pipeline/previews/*.png

Usage:
  1) python tools/Export-ArroyoGeckoPack.py --extract
  2) "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b --factory-startup --python tools/Export-ArroyoGeckoPack.py -- --blender --render
"""
from __future__ import annotations

import argparse
import json
import math
import sys
from pathlib import Path
from typing import Any

PROJECT_ROOT = Path(__file__).resolve().parent.parent
WORK_ROOT = PROJECT_ROOT / "work" / "arroyo_gecko_pipeline"
EXTRACTED_DIR = WORK_ROOT / "extracted"
PBR_TEX_DIR = WORK_ROOT / "pbr_textures"
PREVIEW_DIR = WORK_ROOT / "previews"

PIPELINE_SRC = Path(r"C:\Users\VITOR\.gemini\antigravity\worktrees\FalloutAssetPipeline\prl04_village_ui_audio")
PYNIFLY_DIR = Path(r"C:\Users\VITOR\AppData\Roaming\Blender Foundation\Blender\5.2\scripts\addons\io_scene_nifly")
FO4_DATA = Path(r"D:\SteamLibrary\steamapps\common\Fallout 4\Data")
PM_DIR = Path(r"D:\Downloads\Fallout Tools\Project Mojave - Main Files (Early Access v0.2)-55215-0-2-1636736894")

CREATURES_OUT = PROJECT_ROOT / "Assets" / "Creatures"
OVERHAUL_OUT = PROJECT_ROOT / "Assets" / "Arroyo" / "Overhaul"
RADPOOL_TEX_OUT = OVERHAUL_OUT / "RadPool"

BA2_SOURCES: list[Path] = [
    FO4_DATA / "Fallout4 - Meshes.ba2",
    FO4_DATA / "Fallout4 - Materials.ba2",
    FO4_DATA / "Fallout4 - Textures1.ba2",
    FO4_DATA / "Fallout4 - Textures2.ba2",
    FO4_DATA / "Fallout4 - Textures3.ba2",
    FO4_DATA / "Fallout4 - Textures4.ba2",
    FO4_DATA / "Fallout4 - Textures5.ba2",
    FO4_DATA / "Fallout4 - Textures6.ba2",
    FO4_DATA / "Fallout4 - Textures7.ba2",
    FO4_DATA / "Fallout4 - Textures8.ba2",
    FO4_DATA / "Fallout4 - Textures9.ba2",
    FO4_DATA / "F34_ClassicWeapons_Textures2 - Textures.ba2",
    FO4_DATA / "FalloutNV34 - Main.ba2",
    FO4_DATA / "FalloutNV34_2 - Textures.ba2",
    PM_DIR / "ProjectMojave - Main.ba2",
    PM_DIR / "ProjectMojave - Textures.BA2",
]

# Bipedal 65-bone Project Mojave Gecko animations (reverse getup_left/right -> anatomically exact Death1/Death2!)
GECKO_ANIMATIONS: list[tuple[str, str, bool, bool]] = [
    # (clip_name, rel_hkx_path, loop, reverse_frames)
    ("Idle", "meshes/capitalwasteland/actors/gecko/animations/idle.hkx", True, False),
    ("IdleCombat", "meshes/capitalwasteland/actors/gecko/animations/idlecombat.hkx", True, False),
    ("Combat_Idle", "meshes/capitalwasteland/actors/gecko/animations/idlecombat_hiss.hkx", True, False),
    ("WalkForward", "meshes/capitalwasteland/actors/gecko/animations/walkforward.hkx", True, False),
    ("RunForward", "meshes/capitalwasteland/actors/gecko/animations/runforward.hkx", True, False),
    ("Attack1", "meshes/capitalwasteland/actors/gecko/animations/attack1.hkx", False, False),
    ("Attack2", "meshes/capitalwasteland/actors/gecko/animations/attack2.hkx", False, False),
    ("Attack3", "meshes/capitalwasteland/actors/gecko/animations/attack3.hkx", False, False),
    ("Attack4", "meshes/capitalwasteland/actors/gecko/animations/attack4.hkx", False, False),
    ("Hit_React", "meshes/capitalwasteland/actors/gecko/animations/recoil1.hkx", False, False),
    ("Hit_Stagger_Back", "meshes/capitalwasteland/actors/gecko/animations/criticalhit_torso.hkx", False, False),
    ("Death1", "meshes/capitalwasteland/actors/gecko/animations/getup_left.hkx", False, True),
    ("Death2", "meshes/capitalwasteland/actors/gecko/animations/getup_right.hkx", False, True),
]

GECKO_VARIANTS: dict[str, dict[str, Any]] = {
    "Gecko": {
        "nif": "meshes/capitalwasteland/actors/gecko/characterassets/gecko.nif",
        "override_diffuse": "textures/capitalwasteland/actors/gecko/geckobody_d.dds",
    },
    "GeckoTough": {
        "nif": "meshes/capitalwasteland/actors/gecko/characterassets/gecko.nif",
        "override_diffuse": "textures/capitalwasteland/actors/gecko/bodygecko03_d.dds",
    },
}

STATIC_PROPS: list[tuple[str, str, str]] = [
    ("ArroyoBrocFlower", "meshes/fnv/clutter/junk/nv/brocflower.nif", "herb"),
    ("ArroyoXanderRoot", "meshes/fnv/clutter/junk/nv/xanderrootplant.nif", "herb"),
    ("ArroyoRadPool01", "meshes/landscape/glowingseamuckpools/gsmuckpool_s01.nif", "radpool"),
    ("ArroyoRadPool02", "meshes/landscape/glowingseamuckpools/gsmuckpool_m01.nif", "radpool"),
    ("ArroyoRadGooSplat", "meshes/effects/ashpileplasmagoo.nif", "radgoo"),
]

RADPOOL_RAW_TEXTURES: dict[str, str] = {
    "gs_water_d": "textures/landscape/gsmuckpools/glowingseamuckwatergreen_d.dds",
    "gs_water_n": "textures/landscape/gsmuckpools/glowingseamuckwater02_n.dds",
    "gs_water_s": "textures/landscape/gsmuckpools/glowingseamuckwater02_s.dds",
    "gs_topmuck_d": "textures/landscape/gsmuckpools/glowingseatopmuck01_d.dds",
    "gs_topmuck_n": "textures/landscape/gsmuckpools/glowingseatopmuck01_n.dds",
    "gs_mud_d": "textures/landscape/ground/glowingseamud01_d.dds",
    "gs_mud_n": "textures/landscape/ground/glowingseamud01_n.dds",
    "goopuddle_d": "textures/effects/goopuddle_d.dds",
    "goopuddle_n": "textures/effects/goopuddle_n.dds",
    "goopuddle_s": "textures/effects/goopuddle_s.dds",
}


def _extract_all() -> None:
    if str(PIPELINE_SRC) not in sys.path:
        sys.path.insert(0, str(PIPELINE_SRC))
    from src.archive.ba2_extractor import Ba2FileEntry, extract_ba2_entry_bytes, read_ba2_index
    from src.discovery.bgsm_parser import parse_material_file
    from src.discovery.nif_scanner import scan_nif
    from src.discovery.path_normalizer import normalize_bethesda_path

    EXTRACTED_DIR.mkdir(parents=True, exist_ok=True)
    index: dict[str, Ba2FileEntry] = {}
    for ba2 in BA2_SOURCES:
        if not ba2.exists():
            print(f"[WARN] BA2 missing: {ba2}")
            continue
        try:
            idx = read_ba2_index(ba2)
            index.update(idx)
        except Exception as exc:
            print(f"[WARN] Failed indexing {ba2.name}: {exc}")
    print(f"[extract] Indexed {len(index)} entries across {len(BA2_SOURCES)} BA2 archives.")

    def extract_one(rel: str) -> Path | None:
        norm = normalize_bethesda_path(rel, asset_kind="auto") or rel.lower().replace("\\", "/")
        entry = index.get(norm) or index.get(rel.lower().replace("\\", "/"))
        if entry is None:
            print(f"[MISS] {rel}")
            return None
        dest = EXTRACTED_DIR / Path(*norm.split("/"))
        if not dest.exists() or dest.stat().st_size == 0:
            dest.parent.mkdir(parents=True, exist_ok=True)
            dest.write_bytes(extract_ba2_entry_bytes(entry))
        return dest

    def extract_nif_tree(nif_rel: str) -> dict[str, Any]:
        nif_disk = extract_one(nif_rel)
        mats: list[str] = []
        texs: list[str] = []
        if nif_disk is None:
            return {"nif": None, "materials": mats, "textures": texs}
        scan = scan_nif(nif_disk, pynifly_addon_dir=PYNIFLY_DIR)
        seen_m: set[str] = set()
        seen_t: set[str] = set()
        for shape in scan.shapes:
            for m_norm in (shape.shader_name_normalized, shape.embedded_root_material_normalized):
                if not m_norm or not m_norm.endswith((".bgsm", ".bgem")) or m_norm in seen_m:
                    continue
                seen_m.add(m_norm)
                m_disk = extract_one(m_norm)
                if m_disk is not None:
                    mats.append(str(m_disk))
                    try:
                        parsed = parse_material_file(m_disk)
                        for t_norm in parsed.textures_normalized.values():
                            if t_norm and t_norm not in seen_t:
                                seen_t.add(t_norm)
                                t_disk = extract_one(t_norm)
                                if t_disk:
                                    texs.append(str(t_disk))
                    except Exception as exc:
                        print(f"[WARN] BGSM parse failed {m_disk.name}: {exc}")
            for t_norm in shape.embedded_textures_normalized.values():
                if t_norm and t_norm not in seen_t:
                    seen_t.add(t_norm)
                    t_disk = extract_one(t_norm)
                    if t_disk:
                        texs.append(str(t_disk))
        return {"nif": str(nif_disk), "materials": mats, "textures": texs}

    manifest: dict[str, Any] = {"geckos": {}, "props": {}, "radpool_textures": {}}

    skel_nif = extract_one("meshes/capitalwasteland/actors/gecko/characterassets/skeleton.nif")
    skel_hkx = extract_one("meshes/capitalwasteland/actors/gecko/characterassets/skeleton.hkx")
    anims_out = []
    for clip, rel, loop, rev in GECKO_ANIMATIONS:
        disk = extract_one(rel)
        anims_out.append({
            "clip": clip,
            "source_hkx": rel,
            "path": str(disk) if disk else None,
            "loop": loop,
            "reverse": rev,
        })
    for gname, gspec in GECKO_VARIANTS.items():
        mesh_info = extract_nif_tree(gspec["nif"])
        ov_diff = extract_one(gspec["override_diffuse"]) if gspec.get("override_diffuse") else None
        manifest["geckos"][gname] = {
            "skeleton_nif": str(skel_nif) if skel_nif else None,
            "skeleton_hkx": str(skel_hkx) if skel_hkx else None,
            "mesh": mesh_info,
            "override_diffuse": str(ov_diff) if ov_diff else None,
            "animations": anims_out,
        }
        print(f"[extract] Gecko {gname}: nif={bool(mesh_info['nif'])}, ov_diff={bool(ov_diff)}, anims={sum(1 for a in anims_out if a['path'])}/{len(anims_out)}")

    for stem, nif_rel, kind in STATIC_PROPS:
        info = extract_nif_tree(nif_rel)
        info["kind"] = kind
        info["source_nif"] = nif_rel
        manifest["props"][stem] = info
        print(f"[extract] Prop {stem}: nif={bool(info['nif'])}, mats={len(info['materials'])}, tex={len(info['textures'])}")

    for key, rel in RADPOOL_RAW_TEXTURES.items():
        disk = extract_one(rel)
        manifest["radpool_textures"][key] = str(disk) if disk else None
        print(f"[extract] RadPool tex {key}: {bool(disk)}")

    WORK_ROOT.mkdir(parents=True, exist_ok=True)
    (WORK_ROOT / "extract_manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    print("[extract] Wrote manifest ->", WORK_ROOT / "extract_manifest.json")


def _run_blender(only: str, render_previews: bool) -> None:
    import bpy  # type: ignore
    import numpy as np  # type: ignore
    from mathutils import Euler, Matrix, Quaternion, Vector  # type: ignore

    for p in (
        str(PIPELINE_SRC),
        str(PYNIFLY_DIR.parent),
        str(PYNIFLY_DIR / "hkx"),
        r"D:\FalloutRemakeAssets\Characters\BaseHumanMale\tools",
    ):
        if p not in sys.path:
            sys.path.insert(0, p)

    import anim_fo4  # type: ignore
    from src.blender.worker_convert_nif import (  # type: ignore
        _clear_scene,
        _enable_pynifly,
        _is_auxiliary_object,
        _load_or_find_image,
        _rebuild_material_as_gltf_pbr,
    )
    from src.config_loader import PipelineConfig  # type: ignore
    from src.discovery.bgsm_parser import parse_material_file  # type: ignore
    from src.discovery.nif_scanner import scan_nif  # type: ignore
    from src.discovery.path_normalizer import ExtractedDirectoryIndex  # type: ignore
    from src.materials.pbr_converter import build_pbr_material_plan  # type: ignore

    manifest = json.loads((WORK_ROOT / "extract_manifest.json").read_text(encoding="utf-8"))
    cfg = PipelineConfig.load(PIPELINE_SRC / "config" / "pipeline_config.json")
    ext_index = ExtractedDirectoryIndex(EXTRACTED_DIR)
    PBR_TEX_DIR.mkdir(parents=True, exist_ok=True)
    CREATURES_OUT.mkdir(parents=True, exist_ok=True)
    OVERHAUL_OUT.mkdir(parents=True, exist_ok=True)
    RADPOOL_TEX_OUT.mkdir(parents=True, exist_ok=True)
    PREVIEW_DIR.mkdir(parents=True, exist_ok=True)

    def _bone_rest_local(bone) -> tuple[Quaternion, Vector]:
        m = bone.matrix_local if bone.parent is None else bone.parent.matrix_local.inverted() @ bone.matrix_local
        loc, rot, _ = m.decompose()
        return rot, loc

    def _pbr_rebuild_for_nifs(
        nif_paths: list[Path],
        diffuse_override_by_substr: dict[str, str] | None = None,
        force_roughness_min: float | None = None,
        force_alpha_clip: bool = False,
    ) -> None:
        plans_by_key: dict[str, dict[str, Any]] = {}
        fallback_plan: dict[str, Any] | None = None
        for nif_p in nif_paths:
            scan = scan_nif(nif_p, pynifly_addon_dir=PYNIFLY_DIR)
            for shape in scan.shapes:
                bgsm = None
                m_norm = shape.shader_name_normalized or shape.embedded_root_material_normalized
                if m_norm and m_norm.endswith((".bgsm", ".bgem")):
                    m_disk = ext_index.resolve(m_norm, asset_kind="material")
                    if m_disk:
                        try:
                            bgsm = parse_material_file(m_disk)
                        except Exception as exc:
                            print(f"[WARN] BGSM parse failed {m_disk.name}: {exc}")
                resolved_tex: dict[str, str] = {}
                tex_source = dict(shape.embedded_textures_normalized)
                if bgsm is not None:
                    tex_source.update(bgsm.textures_normalized)
                for slot, t_norm in tex_source.items():
                    t_disk = ext_index.resolve(t_norm, asset_kind="texture")
                    if t_disk:
                        resolved_tex[slot] = str(t_disk)
                if diffuse_override_by_substr:
                    sn = shape.name.lower()
                    for sub, ov_path in diffuse_override_by_substr.items():
                        if sub in sn and ov_path:
                            resolved_tex["diffuse"] = ov_path
                try:
                    plan_obj = build_pbr_material_plan(shape, bgsm, resolved_tex, cfg)
                    pdict = plan_obj.to_dict()
                    if diffuse_override_by_substr:
                        sn = shape.name.lower()
                        for sub, ov_path in diffuse_override_by_substr.items():
                            if sub in sn and ov_path:
                                pdict["diffuse_texture_path"] = ov_path
                    if force_alpha_clip and pdict.get("alpha_mode") in (None, "OPAQUE"):
                        pdict["alpha_mode"] = "MASK"
                        pdict["alpha_cutoff"] = 0.42
                    plans_by_key[shape.name.lower()] = pdict
                    plans_by_key[shape.name.lower().split(":")[0]] = pdict
                    if m_norm:
                        plans_by_key[Path(m_norm).stem.lower()] = pdict
                        plans_by_key[m_norm.lower()] = pdict
                    if fallback_plan is None:
                        fallback_plan = pdict
                except Exception as exc:
                    print(f"[WARN] PBR plan failed for {shape.name}: {exc}")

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
                    [
                        plan.get("diffuse_texture_path"),
                        plan.get("normal_texture_path"),
                        plan.get("smooth_spec_texture_path"),
                        plan.get("alpha_mode"),
                        force_roughness_min,
                    ],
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
                    if force_roughness_min is not None and mat.use_nodes and mat.node_tree:
                        for n in mat.node_tree.nodes:
                            if n.type == "BSDF_PRINCIPLED":
                                r_inp = n.inputs.get("Roughness")
                                if r_inp and not r_inp.is_linked:
                                    r_inp.default_value = max(float(r_inp.default_value), force_roughness_min)
                    mat_cache[cache_key] = mat
                except Exception as exc:
                    print(f"[WARN] PBR rebuild failed on {mat.name}: {exc}")

    def _render_preview(out_png: Path, objs: list[Any], elev_deg: float = 28.0, az_deg: float = -35.0) -> None:
        if not render_previews or not objs:
            return
        scene = bpy.context.scene
        scene.render.engine = "BLENDER_EEVEE"
        scene.render.resolution_x = 640
        scene.render.resolution_y = 640
        scene.render.film_transparent = False
        scene.world = bpy.data.worlds.new("PrevWorld")
        scene.world.use_nodes = True
        bg = scene.world.node_tree.nodes.get("Background")
        if bg:
            bg.inputs[0].default_value = (0.14, 0.12, 0.10, 1.0)
            bg.inputs[1].default_value = 0.7

        pts = []
        deps = bpy.context.evaluated_depsgraph_get()
        for o in objs:
            if o.type != "MESH":
                continue
            eo = o.evaluated_get(deps)
            for c in eo.bound_box:
                pts.append(eo.matrix_world @ Vector(c))
        if not pts:
            return
        mn = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
        mx = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
        center = (mn + mx) * 0.5
        radius = max(0.25, (mx - mn).length * 0.55)

        cam_data = bpy.data.cameras.new("PrevCam")
        cam_data.lens = 50.0
        cam = bpy.data.objects.new("PrevCam", cam_data)
        scene.collection.objects.link(cam)
        el = math.radians(elev_deg)
        az = math.radians(az_deg)
        dist = radius * 2.75
        cam.location = center + Vector((
            dist * math.cos(el) * math.sin(az),
            -dist * math.cos(el) * math.cos(az),
            dist * math.sin(el),
        ))
        cam.rotation_euler = (center - cam.location).to_track_quat("-Z", "Y").to_euler()
        scene.camera = cam

        sun_d = bpy.data.lights.new("PrevSun", type="SUN")
        sun_d.energy = 3.2
        sun = bpy.data.objects.new("PrevSun", sun_d)
        scene.collection.objects.link(sun)
        sun.rotation_euler = Euler((math.radians(52), math.radians(15), math.radians(-30)), "XYZ")

        scene.render.filepath = str(out_png)
        bpy.ops.render.render(write_still=True)
        bpy.data.objects.remove(cam, do_unlink=True)
        bpy.data.objects.remove(sun, do_unlink=True)
        print(f"[preview] Rendered {out_png.name}")

    def _build_unified_armature(cname: str, skel_hkx_path: Path, skel_nif_path: Path):
        from io_scene_nifly import blender_defs as BD  # type: ignore
        from io_scene_nifly.hkx.import_hkx import (  # type: ignore
            PYN_HKX_BONES_PROP,
            PYN_HKX_FLOAT_SLOTS_PROP,
            PYN_HKX_GAME_PROP,
            PYN_HKX_LOCK_TRANSLATION_PROP,
            PYN_HKX_REFERENCE_FLOATS_PROP,
        )
        from io_scene_nifly.pyn.pynifly import NifFile  # type: ignore
        from io_scene_nifly.util.settings import (  # type: ignore
            PYN_BLENDER_XF_PROP,
            PYN_RENAME_BONES_NIFTOOLS_PROP,
            PYN_RENAME_BONES_PROP,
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
        return arma, skel_hkx

    def _export_gecko(cname: str, ginfo: dict[str, Any]) -> None:
        print(f"\n[blender] === Exporting Animated Bipedal Gecko: {cname} ===")
        _clear_scene()
        for old_act in list(bpy.data.actions):
            bpy.data.actions.remove(old_act)
        _enable_pynifly(str(PYNIFLY_DIR), str(EXTRACTED_DIR))
        bpy.context.scene.render.fps = 30
        bpy.context.scene.render.fps_base = 1.0

        skel_nif = Path(ginfo["skeleton_nif"])
        skel_hkx_path = Path(ginfo["skeleton_hkx"])
        mesh_nif = Path(ginfo["mesh"]["nif"])

        arma, skel_hkx = _build_unified_armature(cname, skel_hkx_path, skel_nif)

        # Import NIF with create_bones=True into a temporary armature so PyNifly preserves
        # ALL skin weights (including uppercase SPINE1 / SPINE2 that differ in case from skeleton.hkx).
        bpy.ops.object.select_all(action="DESELECT")
        bpy.context.view_layer.objects.active = None
        bpy.ops.import_scene.pynifly(
            filepath=str(mesh_nif),
            create_bones=True,
            rename_bones=False,
            rename_bones_niftools=False,
            rotate_bones_pretty=False,
            blender_xf=False,
            import_tris=False,
            import_animations=False,
            import_collisions=False,
            reference_skel=str(skel_nif),
        )

        bone_set = set(arma.data.bones.keys())
        bone_lower = {b.lower(): b for b in bone_set}
        visual_meshes = []
        for obj in list(bpy.data.objects):
            if obj is arma:
                continue
            if obj.type == "ARMATURE":
                bpy.data.objects.remove(obj, do_unlink=True)
                continue
            excl, _ = _is_auxiliary_object(
                obj,
                {
                    "exclude_collision_meshes": True,
                    "exclude_editor_markers": True,
                    "exclude_connect_points": True,
                    "exclude_cameras_and_lights": True,
                },
            )
            low_name = obj.name.lower()
            is_gore = "gore" in low_name or low_name.startswith(("bodycap", "headcap", "legcap", "armcap"))
            if excl or is_gore or obj.type != "MESH":
                bpy.data.objects.remove(obj, do_unlink=True)
                continue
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

        ov_map = None
        if ginfo.get("override_diffuse"):
            # Match main body shape (Gecko:0) without overriding GeckoEye:0
            ov_map = {"gecko:0": ginfo["override_diffuse"], "gecko": ginfo["override_diffuse"]}
            # Apply only to body shape; eye keeps its own eye texture
            for obj in visual_meshes:
                if "eye" in obj.name.lower():
                    ov_map.pop("gecko", None)
        _pbr_rebuild_for_nifs([mesh_nif], diffuse_override_by_substr={"gecko:0": ginfo["override_diffuse"]} if ginfo.get("override_diffuse") else None)

        verts = [v.co for m in visual_meshes for v in m.data.vertices]
        if verts:
            vmin = Vector((min(v.x for v in verts), min(v.y for v in verts), min(v.z for v in verts)))
            vmax = Vector((max(v.x for v in verts), max(v.y for v in verts), max(v.z for v in verts)))
            print(f"[blender] {cname} mesh bounds: min={[round(c,1) for c in vmin]} max={[round(c,1) for c in vmax]} size={[round(c,1) for c in (vmax-vmin)]}")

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
        created_actions: dict[str, Any] = {}

        for ainfo in ginfo["animations"]:
            clip_name = ainfo["clip"]
            hkx_str = ainfo.get("path")
            reverse_frames = bool(ainfo.get("reverse", False))
            if not hkx_str or not Path(hkx_str).exists():
                continue
            try:
                anim_data = anim_fo4.load_fo4_animation(hkx_str)
            except Exception as exc:
                print(f"[WARN] {cname} skip {clip_name}: {exc}")
                continue
            if anim_data.num_frames <= 0:
                continue

            indices = anim_data.track_to_bone_indices
            if indices:
                track_bone_names = [skel_hkx.bones[i] if 0 <= i < len(skel_hkx.bones) else "" for i in indices]
            else:
                track_bone_names = skel_hkx.bones[: anim_data.num_tracks]

            # For reversed get-up clips used as Death1/Death2, compress duration slightly (~0.75x) for crisp fall gravity!
            total_frames = anim_data.num_frames
            frame_indices = list(range(total_frames - 1, -1, -1)) if reverse_frames else list(range(total_frames))
            if reverse_frames and len(frame_indices) > 36:
                # Resample down to ~34 frames (~1.13s crisp collapse to ground)
                step = (len(frame_indices) - 1) / 33.0
                frame_indices = [frame_indices[int(round(i * step))] for i in range(34)]
            out_frame_count = len(frame_indices)

            action = bpy.data.actions.new(clip_name)
            action.frame_start = 1
            action.frame_end = out_frame_count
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
                is_root = bname.lower() == "root"
                keyed_bones += 1

                if track.rotations:
                    rc = [action.fcurve_ensure_for_datablock(arma, path_prefix + "rotation_quaternion", index=j) for j in range(4)]
                    prev_q = None
                    n_rot = len(track.rotations)
                    for out_f, src_f in enumerate(frame_indices):
                        quat = track.rotations[min(src_f, n_rot - 1)]
                        q_anim = Quaternion((quat[3], quat[0], quat[1], quat[2]))
                        q_delta = rest_q_inv @ q_anim
                        if prev_q is not None and q_delta.dot(prev_q) < 0.0:
                            q_delta = -q_delta
                        prev_q = q_delta
                        for j in range(4):
                            kfp = rc[j].keyframe_points.insert(out_f + 1, q_delta[j])
                            kfp.interpolation = "LINEAR"

                if track.translations and not is_root:
                    lc = [action.fcurve_ensure_for_datablock(arma, path_prefix + "location", index=j) for j in range(3)]
                    n_tr = len(track.translations)
                    for out_f, src_f in enumerate(frame_indices):
                        loc = track.translations[min(src_f, n_tr - 1)]
                        v_delta = rest_q_inv @ (Vector(loc) - rest_t)
                        for j in range(3):
                            kfp = lc[j].keyframe_points.insert(out_f + 1, v_delta[j])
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
            if not reverse_frames:
                for ann in getattr(anim_data, "annotations", []) or []:
                    ev_time = float(getattr(ann, "time", ann[0] if isinstance(ann, (tuple, list)) else 0.0))
                    ev_text = str(getattr(ann, "text", ann[1] if isinstance(ann, (tuple, list)) else ""))
                    if ev_text:
                        events.append({"name": ev_text, "time_sec": round(ev_time, 4)})
            if clip_name.startswith("Attack") and not any("hit" in e["name"].lower() for e in events):
                events.append({"name": "HitFrame", "time_sec": round((out_frame_count / 30.0) * 0.42, 4)})
            clips_meta[clip_name] = {
                "source_hkx": Path(ainfo["source_hkx"]).name + (" [reversed]" if reverse_frames else ""),
                "frames": int(out_frame_count),
                "duration_sec": round(out_frame_count / 30.0, 4),
                "loop": bool(ainfo["loop"]),
                "events": events,
            }
            exported_clip_names.append(clip_name)
            created_actions[clip_name] = action

        # Render preview in Idle pose (frame 10, front 3/4 view) BEFORE resetting pose bones
        if render_previews and "Idle" in created_actions:
            act_idle = created_actions["Idle"]
            arma.animation_data.action = act_idle
            if hasattr(act_idle, "slots") and len(act_idle.slots) > 0:
                try:
                    arma.animation_data.action_slot = act_idle.slots[0]
                except Exception:
                    pass
            bpy.context.scene.frame_set(10)
            bpy.context.view_layer.update()
            _render_preview(PREVIEW_DIR / f"{cname}_idle.png", visual_meshes, elev_deg=20.0, az_deg=148.0)
        if render_previews and "Death1" in created_actions and cname == "Gecko":
            act_d = created_actions["Death1"]
            arma.animation_data.action = act_d
            if hasattr(act_d, "slots") and len(act_d.slots) > 0:
                try:
                    arma.animation_data.action_slot = act_d.slots[0]
                except Exception:
                    pass
            bpy.context.scene.frame_set(int(act_d.frame_end))
            bpy.context.view_layer.update()
            _render_preview(PREVIEW_DIR / f"{cname}_death1_end.png", visual_meshes, elev_deg=35.0, az_deg=145.0)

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
        print(f"[blender] Exported {out_glb.name} ({out_glb.stat().st_size // 1024} KB), bones={len(arma.data.bones)}, clips={exported_clip_names}")

    def _export_static_prop(stem: str, pinfo: dict[str, Any]) -> None:
        if not pinfo.get("nif"):
            print(f"[SKIP] {stem}: NIF missing")
            return
        kind = pinfo["kind"]
        print(f"\n[blender] === Exporting {kind}: {stem} ===")
        _clear_scene()
        _enable_pynifly(str(PYNIFLY_DIR), str(EXTRACTED_DIR))
        nif_p = Path(pinfo["nif"])
        bpy.ops.import_scene.pynifly(
            filepath=str(nif_p),
            create_bones=False,
            rename_bones=False,
            rename_bones_niftools=False,
            rotate_bones_pretty=False,
            blender_xf=False,
            import_tris=False,
            import_animations=False,
            import_collisions=False,
        )

        meshes = []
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
            # Drop zero-scaled harvested-state dummy mesh XanderUpRoot:0 (vertices collapsed to 0,0,0)
            if stem == "ArroyoXanderRoot" and "xanderuproot" in obj.name.lower():
                bpy.data.objects.remove(obj, do_unlink=True)
                continue
            # Bake world transform into mesh vertices
            mw = obj.matrix_world.copy()
            obj.parent = None
            obj.matrix_world = Matrix.Identity(4)
            obj.data.transform(mw)
            obj.data.update()
            meshes.append(obj)

        if not meshes:
            print(f"[WARN] {stem}: no visual meshes")
            return

        # Normalize scale from FO4 units (1 unit ≈ 1/70m) to clean meters & center base at (0, 0, 0)
        fo4_to_m = 1.0 / 70.0
        for obj in meshes:
            obj.data.transform(Matrix.Scale(fo4_to_m, 4))
            obj.data.update()

        all_pts = [v.co for m in meshes for v in m.data.vertices]
        cx = 0.5 * (min(p.x for p in all_pts) + max(p.x for p in all_pts))
        cy = 0.5 * (min(p.y for p in all_pts) + max(p.y for p in all_pts))
        min_z = min(p.z for p in all_pts)

        if kind == "radpool":
            # Sink outer rim edge slightly & keep liquid surface gently recessed right near Z=0.04m so pool nests into flat Arroyo ground!
            water_zs = [v.co.z for m in meshes if "water" in m.name.lower() for v in m.data.vertices]
            ref_z = (sum(water_zs) / len(water_zs)) if water_zs else min_z
            shift = Vector((-cx, -cy, -ref_z + 0.035))
            # Flatten overly tall vertical skirt sides so pool sits low & organic on flat terrain (max rim ~0.18m)
            for obj in meshes:
                for v in obj.data.vertices:
                    v.co += shift
                    if "water" not in obj.name.lower() and "muck" not in obj.name.lower():
                        # Compress outer rim height softly into a natural low mud embankment (max +0.16m, min -0.06m)
                        v.co.z = max(-0.06, min(0.16, v.co.z * 0.22))
                    else:
                        v.co.z = max(0.025, min(0.065, v.co.z))
                obj.data.update()
        else:
            shift = Vector((-cx, -cy, -min_z))
            for obj in meshes:
                obj.data.transform(Matrix.Translation(shift))
                obj.data.update()

        # Rebuild materials to clean glTF PBR
        diff_ov = None
        if kind == "radpool":
            gs_green = manifest["radpool_textures"].get("gs_water_d")
            if gs_green:
                diff_ov = {"water": gs_green}
        elif stem == "ArroyoXanderRoot":
            up_dds = EXTRACTED_DIR / "textures" / "fnv" / "clutter" / "junk" / "nv" / "xanderuproot.dds"
            if up_dds.exists():
                diff_ov = {"xanderroot_a": str(up_dds)}
        _pbr_rebuild_for_nifs(
            [nif_p],
            diffuse_override_by_substr=diff_ov,
            force_roughness_min=0.82 if kind == "herb" else None,
            force_alpha_clip=(kind == "herb"),
        )

        # Ensure double-sided crisp glTF alphaMode=MASK leaves on herbs (direct Alpha link so glTF2 exports MASK!)
        # and smooth glossy liquid on radpool/radgoo
        for obj in meshes:
            for mat in obj.data.materials:
                if mat is None:
                    continue
                if kind == "herb":
                    mat.use_backface_culling = False
                    if hasattr(mat, "blend_method"):
                        mat.blend_method = "CLIP"
                    if hasattr(mat, "alpha_threshold"):
                        mat.alpha_threshold = 0.42
                    if mat.use_nodes and mat.node_tree:
                        nt = mat.node_tree
                        bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
                        diff_node = next((n for n in nt.nodes if n.type == "TEX_IMAGE" and n.name == "BaseColor_Texture"), None)
                        if bsdf is not None and diff_node is not None:
                            for lnk in list(bsdf.inputs["Alpha"].links):
                                nt.links.remove(lnk)
                            nt.links.new(diff_node.outputs["Alpha"], bsdf.inputs["Alpha"])
                elif kind in ("radpool", "radgoo") and ("water" in obj.name.lower() or "goo" in obj.name.lower()):
                    if mat.use_nodes and mat.node_tree:
                        for n in mat.node_tree.nodes:
                            if n.type == "BSDF_PRINCIPLED":
                                if not n.inputs["Roughness"].is_linked:
                                    n.inputs["Roughness"].default_value = 0.16
                                em = n.inputs.get("Emission Strength")
                                emc = n.inputs.get("Emission Color")
                                if em and emc:
                                    emc.default_value = (0.14, 0.36, 0.05, 1.0)
                                    em.default_value = 0.55

        all_pts2 = [v.co for m in meshes for v in m.data.vertices]
        sz = Vector((
            max(p.x for p in all_pts2) - min(p.x for p in all_pts2),
            max(p.y for p in all_pts2) - min(p.y for p in all_pts2),
            max(p.z for p in all_pts2) - min(p.z for p in all_pts2),
        ))
        print(f"[blender] {stem} final size (m): {[round(c, 3) for c in sz]} meshes={[m.name for m in meshes]}")

        _render_preview(PREVIEW_DIR / f"{stem}.png", meshes, elev_deg=32.0 if kind != "herb" else 22.0, az_deg=-35.0)

        out_glb = OVERHAUL_OUT / f"{stem}.glb"
        bpy.ops.object.select_all(action="DESELECT")
        for m in meshes:
            m.select_set(True)
        bpy.context.view_layer.objects.active = meshes[0]
        bpy.ops.export_scene.gltf(
            filepath=str(out_glb),
            export_format="GLB",
            use_selection=True,
            export_apply=True,
            export_yup=True,
            export_image_format="WEBP",
            export_image_quality=90,
        )
        print(f"[blender] Exported {out_glb.name} ({out_glb.stat().st_size // 1024} KB)")

    def _export_radpool_textures() -> None:
        print("\n[blender] === Exporting FO4 Glowing Sea / GooPuddle PNG textures for Godot shader ===")
        for key, dds_str in manifest.get("radpool_textures", {}).items():
            if not dds_str or not Path(dds_str).exists():
                continue
            img = bpy.data.images.load(dds_str, check_existing=False)
            w, h = img.size[0], img.size[1]
            # Convert DirectX normal (-Y) to OpenGL normal (+Y) for Godot!
            if key.endswith("_n"):
                px = np.array(img.pixels[:], dtype=np.float32).reshape((h, w, 4))
                px[:, :, 1] = 1.0 - px[:, :, 1]
                img.pixels.foreach_set(px.ravel())
            if max(w, h) > 512:
                img.scale(512, 512)
            out_png = RADPOOL_TEX_OUT / f"{key}.png"
            img.filepath_raw = str(out_png)
            img.file_format = "PNG"
            img.save()
            bpy.data.images.remove(img)
            print(f"[blender] Saved {out_png.name} ({out_png.stat().st_size // 1024} KB)")

    if only in ("all", "geckos"):
        for gname, ginfo in manifest["geckos"].items():
            _export_gecko(gname, ginfo)
    if only in ("all", "props"):
        for stem, pinfo in manifest["props"].items():
            _export_static_prop(stem, pinfo)
    if only in ("all", "textures", "props"):
        _export_radpool_textures()


def main() -> None:
    argv = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else sys.argv[1:]
    ap = argparse.ArgumentParser()
    ap.add_argument("--extract", action="store_true")
    ap.add_argument("--blender", action="store_true")
    ap.add_argument("--only", default="all", choices=["all", "geckos", "props", "textures"])
    ap.add_argument("--render", action="store_true")
    args = ap.parse_args(argv)
    if args.extract:
        _extract_all()
    if args.blender:
        _run_blender(args.only, args.render)


if __name__ == "__main__":
    main()
