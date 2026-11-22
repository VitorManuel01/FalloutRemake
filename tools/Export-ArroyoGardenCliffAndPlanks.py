"""Arroyo Wilderness (argarden.map) Real Fallout 4 / Project Mojave Cliff Wall & Long Wood Plank Walkway Pipeline.

Strictly sources authentic 3D meshes & PBR textures from Fallout 4 & Fallout 4 Mods (Project Mojave, Nuka-World, FO4 Base):
  1) Real AAA Fallout 4 & Project Mojave stratified vertical desert cliff walls:
     - Project Mojave: cliffvertia01, cliffvertib01, cliffvertic01, cliffcanyonl01, cliffcanyonl02, cliffcanyonl03
     - Fallout 4 Base: rockcliff01, rockcliff02, gsdirtclifflarge01, ecliffstr01
     -> Exported as modular PBR GLBs in Assets/Arroyo/Overhaul/GardenCliff/
  2) Real Fallout 4 long weathered timber planks (shack_single_planklng01..04 + shack_single_plank01/03)
     -> Assembled into Assets/Arroyo/Overhaul/ArroyoGardenPlanks.glb (slender long rustic plank walkway matching FO2 gbridge2.frm!)

Usage:
  1) python tools/Export-ArroyoGardenCliffAndPlanks.py --extract
  2) "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b --factory-startup --python tools/Export-ArroyoGardenCliffAndPlanks.py -- --blender --render
"""
from __future__ import annotations

import argparse
import json
import math
import sys
from pathlib import Path
from typing import Any

PROJECT_ROOT = Path(__file__).resolve().parent.parent
WORK_ROOT = PROJECT_ROOT / "work" / "arroyo_garden_cliff_pipeline"
EXTRACTED_DIR = WORK_ROOT / "extracted"
PBR_TEX_DIR = WORK_ROOT / "pbr_textures"
PREVIEW_DIR = WORK_ROOT / "previews"

PIPELINE_SRC = Path(r"C:\Users\VITOR\.gemini\antigravity\worktrees\FalloutAssetPipeline\prl04_village_ui_audio")
PYNIFLY_DIR = Path(r"C:\Users\VITOR\AppData\Roaming\Blender Foundation\Blender\5.2\scripts\addons\io_scene_nifly")
FO4_DATA = Path(r"D:\SteamLibrary\steamapps\common\Fallout 4\Data")
PM_DIR = Path(r"D:\Downloads\Fallout Tools\Project Mojave - Main Files (Early Access v0.2)-55215-0-2-1636736894")

OVERHAUL_OUT = PROJECT_ROOT / "Assets" / "Arroyo" / "Overhaul"
CLIFF_OUT = OVERHAUL_OUT / "GardenCliff"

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
    FO4_DATA / "DLCNukaWorld - Main.ba2",
    FO4_DATA / "DLCNukaWorld - Textures.ba2",
    FO4_DATA / "FalloutNV34 - Main.ba2",
    FO4_DATA / "FalloutNV34_2 - Textures.ba2",
    FO4_DATA / "FalloutNV34_3 - Textures.ba2",
    FO4_DATA / "FalloutNV34_4 - Textures.ba2",
    PM_DIR / "ProjectMojave - Main.ba2",
    PM_DIR / "ProjectMojave - Textures.BA2",
]

CLIFF_NIFS: dict[str, str] = {
    "PM_CliffVertA": "meshes/capitalwasteland/landscape/rocks/cliffvertia01.nif",
    "PM_CliffVertB": "meshes/capitalwasteland/landscape/rocks/cliffvertib01.nif",
    "PM_CliffVertC": "meshes/capitalwasteland/landscape/rocks/cliffvertic01.nif",
    "PM_CliffCanyon01": "meshes/capitalwasteland/landscape/rocks/nv/cliffcanyonl01.nif",
    "PM_CliffCanyon02": "meshes/capitalwasteland/landscape/rocks/nv/cliffcanyonl02.nif",
    "PM_CliffCanyon03": "meshes/capitalwasteland/landscape/rocks/nv/cliffcanyonl03.nif",
    "FO4_RockCliff01": "meshes/landscape/rocks/rockcliff01.nif",
    "FO4_RockCliff02": "meshes/landscape/rocks/rockcliff02.nif",
    "FO4_GsDirtCliff01": "meshes/landscape/dirtcliffs/gsdirtclifflarge01.nif",
}

PLANK_NIFS: list[str] = [
    "meshes/architecture/shacks/shack_single_planklng01.nif",
    "meshes/architecture/shacks/shack_single_planklng02.nif",
    "meshes/architecture/shacks/shack_single_planklng03.nif",
    "meshes/architecture/shacks/shack_single_planklng04.nif",
    "meshes/architecture/shacks/shack_single_plank01.nif",
    "meshes/architecture/shacks/shack_single_plank03.nif",
]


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
            continue
        try:
            index.update(read_ba2_index(ba2))
        except Exception as exc:
            print(f"[WARN] BA2 index skip {ba2.name}: {exc}")
    print(f"[extract] Indexed {len(index)} BA2 entries.")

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
        return {"nif": str(nif_disk), "source_nif": nif_rel, "materials": mats, "textures": texs}

    manifest: dict[str, Any] = {"cliffs": {}, "planks": []}
    for name, rel in CLIFF_NIFS.items():
        info = extract_nif_tree(rel)
        manifest["cliffs"][name] = info
        print(f"[extract] Cliff {name}: nif={bool(info['nif'])}, mats={len(info['materials'])}, tex={len(info['textures'])}")

    for rel in PLANK_NIFS:
        info = extract_nif_tree(rel)
        manifest["planks"].append(info)
        print(f"[extract] Plank {Path(rel).stem}: nif={bool(info['nif'])}, mats={len(info['materials'])}, tex={len(info['textures'])}")

    WORK_ROOT.mkdir(parents=True, exist_ok=True)
    (WORK_ROOT / "extract_manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    print("[extract] Wrote manifest ->", WORK_ROOT / "extract_manifest.json")


def _run_blender(render_previews: bool) -> None:
    import bpy  # type: ignore
    from mathutils import Euler, Matrix, Vector  # type: ignore

    for p in (str(PIPELINE_SRC), str(PYNIFLY_DIR.parent)):
        if p not in sys.path:
            sys.path.insert(0, p)

    from src.blender.worker_convert_nif import (  # type: ignore
        _clear_scene,
        _enable_pynifly,
        _is_auxiliary_object,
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
    CLIFF_OUT.mkdir(parents=True, exist_ok=True)
    OVERHAUL_OUT.mkdir(parents=True, exist_ok=True)
    PREVIEW_DIR.mkdir(parents=True, exist_ok=True)

    def _pbr_rebuild(nif_paths: list[Path], roughness_min: float = 0.84, tint_rgb: tuple[float, float, float] | None = None) -> None:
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
                        except Exception:
                            pass
                resolved_tex: dict[str, str] = {}
                tex_source = dict(shape.embedded_textures_normalized)
                if bgsm is not None:
                    tex_source.update(bgsm.textures_normalized)
                for slot, t_norm in tex_source.items():
                    t_disk = ext_index.resolve(t_norm, asset_kind="texture")
                    if t_disk:
                        resolved_tex[slot] = str(t_disk)
                try:
                    pdict = build_pbr_material_plan(shape, bgsm, resolved_tex, cfg).to_dict()
                    plans_by_key[shape.name.lower()] = pdict
                    plans_by_key[shape.name.lower().split(":")[0]] = pdict
                    if m_norm:
                        plans_by_key[Path(m_norm).stem.lower()] = pdict
                    if fallback_plan is None:
                        fallback_plan = pdict
                except Exception as exc:
                    print(f"[WARN] PBR plan failed {shape.name}: {exc}")

        img_cache: dict[str, Any] = {}
        mat_cache: dict[str, Any] = {}
        for obj in bpy.data.objects:
            if obj.type != "MESH" or not obj.data:
                continue
            ol = obj.name.lower()
            for s_idx, mat in enumerate(obj.data.materials):
                if mat is None:
                    continue
                ml = mat.name.lower()
                plan = plans_by_key.get(ol) or plans_by_key.get(ol.split(":")[0])
                if plan is None:
                    for k, p in plans_by_key.items():
                        if k and (k in ml or k in ol):
                            plan = p
                            break
                plan = plan or fallback_plan
                if plan is None:
                    continue
                ckey = json.dumps([plan.get("diffuse_texture_path"), plan.get("normal_texture_path"), tint_rgb], sort_keys=True)
                if ckey in mat_cache:
                    obj.data.materials[s_idx] = mat_cache[ckey]
                    continue
                try:
                    _rebuild_material_as_gltf_pbr(
                        mat,
                        plan,
                        str(PBR_TEX_DIR),
                        {"image_format": "AUTO", "webp_quality": 90, "max_texture_size": 1024},
                        img_cache,
                    )
                    if mat.use_nodes and mat.node_tree:
                        nt = mat.node_tree
                        bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
                        if bsdf:
                            r_inp = bsdf.inputs.get("Roughness")
                            if r_inp and not r_inp.is_linked:
                                r_inp.default_value = max(float(r_inp.default_value), roughness_min)
                            if tint_rgb is not None and bsdf.inputs["Base Color"].is_linked:
                                src_sock = bsdf.inputs["Base Color"].links[0].from_socket
                                mix = nt.nodes.new("ShaderNodeMix")
                                mix.data_type = "RGBA"
                                mix.blend_type = "MULTIPLY"
                                mix.inputs["Factor"].default_value = 1.0
                                mix.inputs["B"].default_value = (tint_rgb[0], tint_rgb[1], tint_rgb[2], 1.0)
                                nt.links.new(src_sock, mix.inputs["A"])
                                nt.links.new(mix.outputs["Result"], bsdf.inputs["Base Color"])
                    mat_cache[ckey] = mat
                except Exception as exc:
                    print(f"[WARN] PBR rebuild failed {mat.name}: {exc}")

    def _render_preview(out_png: Path, objs: list[Any], elev_deg: float = 28.0, az_deg: float = -35.0) -> None:
        if not render_previews or not objs:
            return
        scene = bpy.context.scene
        scene.render.engine = "BLENDER_EEVEE"
        scene.render.resolution_x = 640
        scene.render.resolution_y = 640
        scene.world = bpy.data.worlds.new("PrevWorld")
        scene.world.use_nodes = True
        bg = scene.world.node_tree.nodes.get("Background")
        if bg:
            bg.inputs[0].default_value = (0.14, 0.12, 0.10, 1.0)
            bg.inputs[1].default_value = 0.75
        bpy.context.view_layer.update()
        pts = [o.matrix_world @ v.co for o in objs if o.type == "MESH" for v in o.data.vertices]
        if not pts:
            return
        mn = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
        mx = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
        center = (mn + mx) * 0.5
        radius = max(0.25, (mx - mn).length * 0.55)
        cam_d = bpy.data.cameras.new("PrevCam")
        cam_d.lens = 50.0
        cam_d.clip_end = 5000.0
        cam = bpy.data.objects.new("PrevCam", cam_d)
        scene.collection.objects.link(cam)
        el, az = math.radians(elev_deg), math.radians(az_deg)
        dist = radius * 2.65
        cam.location = center + Vector((dist * math.cos(el) * math.sin(az), -dist * math.cos(el) * math.cos(az), dist * math.sin(el)))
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

    def _import_clean_nif_meshes(nif_p: Path) -> list[Any]:
        before = set(bpy.data.objects)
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
        added = []
        for obj in list(bpy.data.objects):
            if obj in before:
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
            if excl or obj.type != "MESH" or not obj.data or len(obj.data.vertices) == 0:
                bpy.data.objects.remove(obj, do_unlink=True)
                continue
            mw = obj.matrix_world.copy()
            obj.parent = None
            obj.matrix_world = Matrix.Identity(4)
            obj.data.transform(mw)
            obj.data.update()
            added.append(obj)
        return added

    # 1) Export real Fallout 4 / Project Mojave cliff modules!
    for cname, cinfo in manifest["cliffs"].items():
        if not cinfo.get("nif"):
            continue
        print(f"\n[blender] === Exporting Real FO4/Mod Cliff: {cname} ===")
        _clear_scene()
        _enable_pynifly(str(PYNIFLY_DIR), str(EXTRACTED_DIR))
        nif_p = Path(cinfo["nif"])
        meshes = _import_clean_nif_meshes(nif_p)
        if not meshes:
            continue
        fo4_to_m = 1.0 / 70.0
        for m in meshes:
            m.data.transform(Matrix.Scale(fo4_to_m, 4))
            m.data.update()
        pts = [v.co for m in meshes for v in m.data.vertices]
        cx = 0.5 * (min(p.x for p in pts) + max(p.x for p in pts))
        cy = 0.5 * (min(p.y for p in pts) + max(p.y for p in pts))
        min_z = min(p.z for p in pts)
        shift = Vector((-cx, -cy, -min_z))
        for m in meshes:
            m.data.transform(Matrix.Translation(shift))
            m.data.update()

        # Subtle Arroyo dark-umber desert shale color grading on overly pale/cool cliffs so every piece harmonizes naturally!
        tint = (0.76, 0.64, 0.52) if cname.startswith("FO4_RockCliff") else (0.86, 0.76, 0.66)
        _pbr_rebuild([nif_p], roughness_min=0.88, tint_rgb=tint)

        pts2 = [v.co for m in meshes for v in m.data.vertices]
        sz = [
            round(max(p.x for p in pts2) - min(p.x for p in pts2), 2),
            round(max(p.y for p in pts2) - min(p.y for p in pts2), 2),
            round(max(p.z for p in pts2) - min(p.z for p in pts2), 2),
        ]
        print(f"[blender] {cname} size (m)={sz}")
        _render_preview(PREVIEW_DIR / f"{cname}.png", meshes, elev_deg=24.0, az_deg=-25.0)

        out_glb = CLIFF_OUT / f"{cname}.glb"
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
            export_image_quality=88,
        )
        print(f"[blender] Exported {out_glb.name} ({out_glb.stat().st_size // 1024} KB)")

    # 2) Assemble authentic Fallout 4 Long Weathered Timber Plank Walkway (ArroyoGardenPlanks.glb)!
    # Matches original FO2 gbridge2.frm (User Image 1): 4 long rustic timber planks laid lengthwise side-by-side
    # (~5.8m long along +Y -> -Z in glTF, ~1.08m narrow width, ~0.12m low flat profile) lashed with 2 cross-cleats at both ends!
    print("\n[blender] === Assembling FO4 Long Timber Plank Walkway: ArroyoGardenPlanks ===")
    _clear_scene()
    _enable_pynifly(str(PYNIFLY_DIR), str(EXTRACTED_DIR))
    plank_entries = [p for p in manifest["planks"] if p.get("nif")]
    if plank_entries:
        long_nifs = [Path(p["nif"]) for p in plank_entries if "planklng" in p["source_nif"]]
        short_nifs = [Path(p["nif"]) for p in plank_entries if "planklng" not in p["source_nif"]]
        if not long_nifs:
            long_nifs = [Path(plank_entries[0]["nif"])]
        if not short_nifs:
            short_nifs = long_nifs

        assembled_objs = []
        used_nifs: list[Path] = []

        def _spawn_normalized_plank(nif_p: Path, name: str, target_len: float, target_w: float, target_h: float, pos: tuple[float, float, float], yaw_deg: float = 0.0, pitch_deg: float = 0.0, roll_deg: float = 0.0) -> None:
            ms = _import_clean_nif_meshes(nif_p)
            if not ms:
                return
            used_nifs.append(nif_p)
            # Join multi-part plank if needed
            bpy.ops.object.select_all(action="DESELECT")
            for o in ms:
                o.select_set(True)
            bpy.context.view_layer.objects.active = ms[0]
            if len(ms) > 1:
                bpy.ops.object.join()
            obj = bpy.context.view_layer.objects.active
            obj.name = name
            # Align longest axis to +Y (walkway lengthwise), thinnest axis to +Z (plank thickness)
            pts = [v.co for v in obj.data.vertices]
            ext = [
                max(p.x for p in pts) - min(p.x for p in pts),
                max(p.y for p in pts) - min(p.y for p in pts),
                max(p.z for p in pts) - min(p.z for p in pts),
            ]
            # Sort axes: thickest->Z (smallest), medium->X (width), longest->Y (length)
            order = sorted(range(3), key=lambda a: ext[a])  # [min_ax, mid_ax, max_ax]
            rot_m = Matrix.Identity(3)
            # Build orthonormal permutation mapping: mid_ax -> X, max_ax -> Y, min_ax -> Z
            basis_cols = [Vector((0, 0, 0)), Vector((0, 0, 0)), Vector((0, 0, 0))]
            basis_cols[0][order[1]] = 1.0  # X = width
            basis_cols[1][order[2]] = 1.0  # Y = length
            basis_cols[2][order[0]] = 1.0  # Z = thickness
            m_align = Matrix((
                (basis_cols[0].x, basis_cols[0].y, basis_cols[0].z, 0.0),
                (basis_cols[1].x, basis_cols[1].y, basis_cols[1].z, 0.0),
                (basis_cols[2].x, basis_cols[2].y, basis_cols[2].z, 0.0),
                (0.0, 0.0, 0.0, 1.0),
            ))
            if m_align.determinant() < 0:
                m_align[0] = -m_align[0]
            obj.data.transform(m_align)
            obj.data.update()

            pts2 = [v.co for v in obj.data.vertices]
            mn = Vector((min(p.x for p in pts2), min(p.y for p in pts2), min(p.z for p in pts2)))
            mx = Vector((max(p.x for p in pts2), max(p.y for p in pts2), max(p.z for p in pts2)))
            sz = mx - mn
            center = (mn + mx) * 0.5
            # Center X/Y, base at Z=0, scale cleanly to target plank dimensions (in meters!)
            obj.data.transform(Matrix.Translation((-center.x, -center.y, -mn.z)))
            sc_m = Matrix.Diagonal((
                target_w / max(1e-4, sz.x),
                target_len / max(1e-4, sz.y),
                target_h / max(1e-4, sz.z),
                1.0,
            ))
            obj.data.transform(sc_m)
            xf = Matrix.Translation(pos) @ Euler((math.radians(pitch_deg), math.radians(roll_deg), math.radians(yaw_deg)), "XYZ").to_matrix().to_4x4()
            obj.data.transform(xf)
            obj.data.update()
            assembled_objs.append(obj)

        # 4 long rustic weathered FO4 planks side-by-side (length ~5.75m along Y, total width ~1.06m, low & flat!)
        plank_specs = [
            (-0.37, 5.72, 0.23, 0.095, 0.035, 0.4,  0.0,  1.2),
            (-0.12, 5.86, 0.24, 0.100, 0.040, -0.3, 0.0, -0.8),
            ( 0.13, 5.78, 0.24, 0.098, 0.038, 0.3,  0.0,  0.6),
            ( 0.37, 5.66, 0.22, 0.092, 0.032, -0.5, 0.0, -1.1),
        ]
        for i, (px, plen, pw, ph, pz, yaw, pitch, roll) in enumerate(plank_specs):
            _spawn_normalized_plank(long_nifs[i % len(long_nifs)], f"LongPlank_{i}", plen, pw, ph, (px, (i % 2 - 0.5) * 0.10, pz), yaw_deg=yaw, pitch_deg=pitch, roll_deg=roll)

        # 2 rustic dark cross-cleat beams lashed near both ends underneath/over the long planks (just like User Image 1!)
        _spawn_normalized_plank(short_nifs[0], "EndCleat_A", 1.12, 0.18, 0.075, (0.0, -2.52, 0.095), yaw_deg=90.5)
        _spawn_normalized_plank(short_nifs[-1], "EndCleat_B", 1.12, 0.18, 0.075, (0.0,  2.52, 0.095), yaw_deg=89.4)
        # Subtle middle support cross-batten tucked underneath
        _spawn_normalized_plank(short_nifs[0], "MidSleeper", 1.06, 0.16, 0.055, (0.0, 0.0, 0.0), yaw_deg=90.0)

        # Dark weathered desert-timber grading matching FO2's sun-bleached dark brown planks!
        _pbr_rebuild(list(dict.fromkeys(used_nifs)), roughness_min=0.88, tint_rgb=(0.68, 0.56, 0.44))

        _render_preview(PREVIEW_DIR / "ArroyoGardenPlanks.png", assembled_objs, elev_deg=34.0, az_deg=-35.0)
        out_glb = OVERHAUL_OUT / "ArroyoGardenPlanks.glb"
        bpy.ops.object.select_all(action="DESELECT")
        for o in assembled_objs:
            o.select_set(True)
        bpy.context.view_layer.objects.active = assembled_objs[0]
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


def main() -> None:
    argv = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else sys.argv[1:]
    ap = argparse.ArgumentParser()
    ap.add_argument("--extract", action="store_true")
    ap.add_argument("--blender", action="store_true")
    ap.add_argument("--render", action="store_true")
    args = ap.parse_args(argv)
    if args.extract:
        _extract_all()
    if args.blender:
        _run_blender(args.render)


if __name__ == "__main__":
    main()
