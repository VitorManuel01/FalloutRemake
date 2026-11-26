"""Extracts & exports authentic Project Mojave Gecko locational hit-react, dodge, knockdown/getup,
extra attack animations into a brand-new standalone Godot 4 animation library
(Assets/Creatures/Gecko_FO4_Anims.glb), plus extracts FalloutNV34 Gecko combat WAVs into
Assets/Audio/FO4/gecko_{attack,hurt,death}/.

NEVER modifies Gecko.glb, GeckoTough.glb, or any pre-existing .glb/.import files.

Usage:
    1) python tools/Export-GeckoExtraAnims.py --extract
    2) "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b --factory-startup --python tools/Export-GeckoExtraAnims.py -- --blender
"""
from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path
from typing import Any

PROJECT_ROOT = Path(__file__).resolve().parent.parent
WORK_DIR = PROJECT_ROOT / "work" / "arroyo_gecko_pipeline"
EXTRACTED_DIR = WORK_DIR / "extracted"
PIPELINE_SRC = Path(r"C:\Users\VITOR\.gemini\antigravity\worktrees\FalloutAssetPipeline\prl04_village_ui_audio")
PYNIFLY_DIR = Path(r"C:\Users\VITOR\AppData\Roaming\Blender Foundation\Blender\5.2\scripts\addons\io_scene_nifly")
FO4_DATA = Path(r"D:\SteamLibrary\steamapps\common\Fallout 4\Data")
PM_DIR = Path(r"D:\Downloads\Fallout Tools\Project Mojave - Main Files (Early Access v0.2)-55215-0-2-1636736894")

CREATURES_OUT = PROJECT_ROOT / "Assets" / "Creatures"
AUDIO_FO4_OUT = PROJECT_ROOT / "Assets" / "Audio" / "FO4"
OUT_GLB = CREATURES_OUT / "Gecko_FO4_Anims.glb"
MANIFEST_PATH = WORK_DIR / "extra_anims_manifest.json"

EXTRA_GECKO_ANIMS: list[tuple[str, str, bool, bool]] = [
    # (clip_name, rel_hkx_path, loop, reverse_frames)
    ("Hit_Head_Front", "meshes/capitalwasteland/actors/gecko/animations/criticalhit_head.hkx", False, False),
    ("Hit_Chest_Front", "meshes/capitalwasteland/actors/gecko/animations/criticalhit_torso02.hkx", False, False),
    ("Hit_Chest_Back", "meshes/capitalwasteland/actors/gecko/animations/recoil2.hkx", False, False),
    ("Hit_LeftArm_Front", "meshes/capitalwasteland/actors/gecko/animations/recoil1.hkx", False, False),
    ("Hit_RightArm_Front", "meshes/capitalwasteland/actors/gecko/animations/recoil2.hkx", False, False),
    ("Hit_LeftLeg_Front", "meshes/capitalwasteland/actors/gecko/animations/criticalhit_lleg.hkx", False, False),
    ("Hit_RightLeg_Front", "meshes/capitalwasteland/actors/gecko/animations/criticalhit_rleg.hkx", False, False),
    ("Hit_Stagger_Medium", "meshes/capitalwasteland/actors/gecko/animations/criticalhit_head02.hkx", False, False),
    ("Dodge_Left", "meshes/capitalwasteland/actors/gecko/animations/idlecombat_jumpleft.hkx", False, False),
    ("Dodge_Right", "meshes/capitalwasteland/actors/gecko/animations/idlecombat_jumpright.hkx", False, False),
    ("Dodge_Back", "meshes/capitalwasteland/actors/gecko/animations/walkbackward.hkx", False, False),
    ("KnockedDown", "meshes/capitalwasteland/actors/gecko/animations/getup_left.hkx", False, True),
    ("GetUp", "meshes/capitalwasteland/actors/gecko/animations/getup_left.hkx", False, False),
    ("Attack5", "meshes/capitalwasteland/actors/gecko/animations/attack5.hkx", False, False),
    ("Attack6", "meshes/capitalwasteland/actors/gecko/animations/attack6.hkx", False, False),
    ("Idle_LickEye", "meshes/capitalwasteland/actors/gecko/animations/idle_lickeye.hkx", False, False),
]

GECKO_AUDIO_EXPORTS: dict[str, list[tuple[str, str]]] = {
    "gecko_attack": [
        ("npc_gecko_chomp_01.wav", "sound/fnv/fx/npc/gecko/chomp/npc_gecko_chomp_01.wav"),
        ("npc_gecko_chomp_02.wav", "sound/fnv/fx/npc/gecko/chomp/npc_gecko_chomp_02.wav"),
        ("npc_gecko_chomp_03.wav", "sound/fnv/fx/npc/gecko/chomp/npc_gecko_chomp_03.wav"),
        ("npc_gecko_claw_atk_vox_01.wav", "sound/fnv/fx/npc/gecko/claw_atk_vox/npc_gecko_claw_atk_vox_01.wav"),
        ("npc_gecko_claw_atk_vox_02.wav", "sound/fnv/fx/npc/gecko/claw_atk_vox/npc_gecko_claw_atk_vox_02.wav"),
        ("npc_gecko_claw_atk_vox_03.wav", "sound/fnv/fx/npc/gecko/claw_atk_vox/npc_gecko_claw_atk_vox_03.wav"),
    ],
    "gecko_hurt": [
        ("npc_gecko_painvox_01.wav", "sound/fnv/fx/npc/gecko/pain_vox/npc_gecko_painvox_01.wav"),
        ("npc_gecko_painvox_02.wav", "sound/fnv/fx/npc/gecko/pain_vox/npc_gecko_painvox_02.wav"),
        ("npc_geckosm_pain_01.wav", "sound/fnv/fx/npc/gecko/small/sm_pain/npc_geckosm_pain_01.wav"),
        ("npc_geckosm_pain_02.wav", "sound/fnv/fx/npc/gecko/small/sm_pain/npc_geckosm_pain_02.wav"),
    ],
    "gecko_death": [
        ("npc_gecko_death_01.wav", "sound/fnv/fx/npc/gecko/death/npc_gecko_death_01.wav"),
        ("npc_gecko_death_02.wav", "sound/fnv/fx/npc/gecko/death/npc_gecko_death_02.wav"),
        ("npc_gecko_death_03.wav", "sound/fnv/fx/npc/gecko/death/npc_gecko_death_03.wav"),
        ("npc_gecko_death_04.wav", "sound/fnv/fx/npc/gecko/death/npc_gecko_death_04.wav"),
    ],
}


def _extract() -> None:
    if str(PIPELINE_SRC) not in sys.path:
        sys.path.insert(0, str(PIPELINE_SRC))
    from src.archive.ba2_extractor import extract_ba2_entry_bytes, read_ba2_index

    EXTRACTED_DIR.mkdir(parents=True, exist_ok=True)
    pm_idx = read_ba2_index(PM_DIR / "ProjectMojave - Main.ba2")
    fnv_idx = read_ba2_index(FO4_DATA / "FalloutNV34_2 - Main.ba2")

    def extract_pm(rel: str) -> Path | None:
        key = rel.lower().replace("\\", "/")
        entry = pm_idx.get(key)
        if entry is None:
            print(f"[MISS PM] {rel}")
            return None
        dest = EXTRACTED_DIR / Path(*key.split("/"))
        if not dest.exists() or dest.stat().st_size == 0:
            dest.parent.mkdir(parents=True, exist_ok=True)
            dest.write_bytes(extract_ba2_entry_bytes(entry))
        return dest

    skel_nif = extract_pm("meshes/capitalwasteland/actors/gecko/characterassets/skeleton.nif")
    skel_hkx = extract_pm("meshes/capitalwasteland/actors/gecko/characterassets/skeleton.hkx")

    anims = []
    for clip, rel, loop, rev in EXTRA_GECKO_ANIMS:
        disk = extract_pm(rel)
        anims.append({
            "clip": clip,
            "source_hkx": rel,
            "path": str(disk) if disk else None,
            "loop": loop,
            "reverse": rev,
        })
        print(f"[extract] HKX {clip:20s} -> {'OK' if disk else 'MISSING'}")

    MANIFEST_PATH.parent.mkdir(parents=True, exist_ok=True)
    MANIFEST_PATH.write_text(json.dumps({
        "skeleton_nif": str(skel_nif) if skel_nif else None,
        "skeleton_hkx": str(skel_hkx) if skel_hkx else None,
        "animations": anims,
    }, indent=2), encoding="utf-8")

    # Extract Gecko FO4/FNV combat WAVs
    audio_count = 0
    for cat, entries in GECKO_AUDIO_EXPORTS.items():
        out_dir = AUDIO_FO4_OUT / cat
        out_dir.mkdir(parents=True, exist_ok=True)
        for out_name, ba2_rel in entries:
            entry = fnv_idx.get(ba2_rel.lower())
            if entry is None:
                print(f"[MISS AUD] {ba2_rel}")
                continue
            dst = out_dir / out_name
            dst.write_bytes(extract_ba2_entry_bytes(entry))
            audio_count += 1
    print(f"[extract] Extracted {audio_count} Gecko WAV files into {AUDIO_FO4_OUT}")


def _blender_export() -> None:
    import bpy  # type: ignore
    from mathutils import Matrix, Quaternion, Vector  # type: ignore

    if str(PYNIFLY_DIR) not in sys.path:
        sys.path.insert(0, str(PYNIFLY_DIR))
    if str(PYNIFLY_DIR.parent) not in sys.path:
        sys.path.insert(0, str(PYNIFLY_DIR.parent))

    from io_scene_nifly import blender_defs as BD  # type: ignore
    from io_scene_nifly.hkx import anim_fo4  # type: ignore
    from io_scene_nifly.pyn.pynifly import NifFile  # type: ignore

    manifest = json.loads(MANIFEST_PATH.read_text(encoding="utf-8"))
    skel_nif_path = Path(manifest["skeleton_nif"])
    skel_hkx_path = Path(manifest["skeleton_hkx"])

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.scene.render.fps = 30
    bpy.context.scene.render.fps_base = 1.0

    skel_hkx = anim_fo4.load_fo4_skeleton(str(skel_hkx_path))
    skel_nif = NifFile(str(skel_nif_path))
    BD.game_rotations = BD.game_rotations_none

    arm_data = bpy.data.armatures.new("GeckoArmature")
    arma = bpy.data.objects.new("GeckoArmature", arm_data)
    bpy.context.scene.collection.objects.link(arma)
    bpy.context.view_layer.objects.active = arma
    arma.select_set(True)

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

    # Minimal 1-triangle skin carrier so glTF exporter keeps all 67 joints cleanly.
    mesh_data = bpy.data.meshes.new("SkinCarrierMesh")
    mesh_data.from_pydata([(0.0, 0.0, 0.0), (0.01, 0.0, 0.0), (0.0, 0.01, 0.0)], [], [(0, 1, 2)])
    carrier = bpy.data.objects.new("SkinCarrier", mesh_data)
    bpy.context.scene.collection.objects.link(carrier)
    carrier.parent = arma
    vg = carrier.vertex_groups.new(name=root_name)
    vg.add([0, 1, 2], 1.0, "REPLACE")
    mod = carrier.modifiers.new("Armature", "ARMATURE")
    mod.object = arma

    def _bone_rest_local(bone) -> tuple[Quaternion, Vector]:
        if bone.parent is None:
            local = bone.matrix_local
        else:
            local = bone.parent.matrix_local.inverted() @ bone.matrix_local
        t, q, _ = local.decompose()
        return q, t

    arma.animation_data_create()
    pose_bones = arma.pose.bones
    rest_locals: dict[str, tuple[Quaternion, Vector, Quaternion]] = {}
    for bname in skel_hkx.bones:
        if bname in arma.data.bones:
            rq, rt = _bone_rest_local(arma.data.bones[bname])
            rest_locals[bname] = (rq, rt, rq.inverted())

    extra_clips_meta: dict[str, Any] = {}
    for ainfo in manifest["animations"]:
        clip_name = ainfo["clip"]
        hkx_str = ainfo.get("path")
        reverse_frames = bool(ainfo.get("reverse", False))
        if not hkx_str or not Path(hkx_str).exists():
            continue
        anim_data = anim_fo4.load_fo4_animation(hkx_str)
        if anim_data.num_frames <= 0:
            continue
        indices = anim_data.track_to_bone_indices
        track_bone_names = (
            [skel_hkx.bones[i] if 0 <= i < len(skel_hkx.bones) else "" for i in indices]
            if indices
            else skel_hkx.bones[: anim_data.num_tracks]
        )
        total_frames = anim_data.num_frames
        frame_indices = list(range(total_frames - 1, -1, -1)) if reverse_frames else list(range(total_frames))
        if reverse_frames and len(frame_indices) > 36:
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
        extra_clips_meta[clip_name] = {
            "source_hkx": Path(ainfo["source_hkx"]).name + (" [reversed]" if reverse_frames else ""),
            "frames": int(out_frame_count),
            "duration_sec": round(out_frame_count / 30.0, 4),
            "loop": bool(ainfo["loop"]),
            "events": events,
        }
        print(f"[blender] Keyed {clip_name:20s}: {out_frame_count:3d} frames, {keyed_bones} bones")

    arma.animation_data.action = None
    for pb in arma.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)

    bpy.ops.object.select_all(action="DESELECT")
    arma.select_set(True)
    carrier.select_set(True)
    bpy.context.view_layer.objects.active = arma
    bpy.ops.export_scene.gltf(
        filepath=str(OUT_GLB),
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
    )
    print(f"[blender] Exported {OUT_GLB} ({OUT_GLB.stat().st_size} bytes, {len(extra_clips_meta)} clips)")

    # Merge clip events into Gecko_FO4_Anims.animlib.json and GeckoTough_FO4_Anims.animlib.json
    for json_name in ("Gecko_FO4_Anims.animlib.json", "GeckoTough_FO4_Anims.animlib.json"):
        jp = CREATURES_OUT / json_name
        if jp.exists():
            data = json.loads(jp.read_text(encoding="utf-8"))
            clips = data.setdefault("clips", {})
            anims = data.setdefault("animations", [])
            for k, v in extra_clips_meta.items():
                clips[k] = v
                if k not in anims:
                    anims.append(k)
            jp.write_text(json.dumps(data, indent=2), encoding="utf-8")
            print(f"[blender] Updated {jp.name} -> {len(anims)} total clips")


def main() -> None:
    argv = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else sys.argv[1:]
    p = argparse.ArgumentParser()
    p.add_argument("--extract", action="store_true")
    p.add_argument("--blender", action="store_true")
    args = p.parse_args(argv)
    if args.extract:
        _extract()
    if args.blender:
        _blender_export()


if __name__ == "__main__":
    main()
