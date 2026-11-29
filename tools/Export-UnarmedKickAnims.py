"""Extracts & exports authentic Fallout 4 human Kick, KnockedDown and GetUp animations as a standalone
Godot 4 animation library (Assets/Characters/UnarmedKick_FO4_Anims.glb + .animlib.json), matching the
exact 144-bone BaseHumanMale skeleton used by Human_FO4_Anims.glb and WastelandSpear_FO4_Anims.glb.

Strictly reads from Fallout 4's official BA2:
    D:\\SteamLibrary\\steamapps\\common\\Fallout 4\\Data\\Fallout4 - Animations.ba2

Never modifies any pre-existing character .glb or .import files.

Usage:
    1) python tools/Export-UnarmedKickAnims.py --extract
    2) "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b --python tools/Export-UnarmedKickAnims.py -- --blender
"""
from __future__ import annotations

import argparse
import hashlib
import json
import struct
import sys
import zlib
from pathlib import Path
from unittest.mock import patch

PROJECT_ROOT = Path(__file__).resolve().parent.parent
WORK_DIR = PROJECT_ROOT / "work" / "unarmed_kick_anims"
ANIM_EXTRACT_DIR = WORK_DIR / "Animations"
FO4_ANIMS_BA2 = Path(r"D:\SteamLibrary\steamapps\common\Fallout 4\Data\Fallout4 - Animations.ba2")
BASE_BLEND = Path(r"D:\FalloutRemakeAssets\Characters\BaseHumanMale\BaseHumanMale.blend")
BASE_TOOLS = Path(r"D:\FalloutRemakeAssets\Characters\BaseHumanMale\tools")
OUT_GLB = PROJECT_ROOT / "Assets" / "Characters" / "UnarmedKick_FO4_Anims.glb"
OUT_JSON = OUT_GLB.with_suffix(".animlib.json")
HKX_SAMPLE_STRIDES: dict[str, int] = {}

# (target_clip_name, ba2_relative_under_Animations, action_name, default_hitframe_ratio, max_frames_trim)
CLIPS_SPEC: list[tuple[str, str, str, float, int | None]] = [
    ("Attack_Kick_1", "Paired/PairedFrontPushKick_AttackerLead.hkx", "FO4_Kick_FrontPush", 0.36, 36),
    ("Attack_Kick_Power", "Paired/PairedH2HLegKick_Lead.hkx", "FO4_Kick_LegPower", 0.38, 39),
    ("Attack_Kick_Door", "IdleKickDoor.hkx", "FO4_Kick_Door", 0.42, 42),
    ("KnockedDown", "H2H/CritBothLegsFallDown.hkx", "FO4_KnockedDown", 0.0, None),
    ("GetUp", "GetUp_Face_Up.hkx", "FO4_GetUp_FaceUp", 0.0, None),
]


def _extract_ba2() -> None:
    if not FO4_ANIMS_BA2.exists():
        raise FileNotFoundError(f"Fallout 4 Animations BA2 not found: {FO4_ANIMS_BA2}")
    wanted = {
        ("meshes\\actors\\character\\animations\\" + rel.replace("/", "\\")).lower(): rel
        for _, rel, _, _, _ in CLIPS_SPEC
    }
    ANIM_EXTRACT_DIR.mkdir(parents=True, exist_ok=True)
    with FO4_ANIMS_BA2.open("rb") as f:
        magic, ver, typ, fc, ntoff = struct.unpack("<4sI4sIQ", f.read(24))
        assert magic == b"BTDX" and typ == b"GNRL", f"Unexpected BA2 header: {magic} {typ}"
        # Read file records (36 bytes each for GNRL)
        records = []
        for _ in range(fc):
            # nameHash(4), ext(4), dirHash(4), unk(4), offset(8), packedSize(4), unpackedSize(4), align(4)
            nh, ext, dh, unk, offset, psize, usize, align = struct.unpack("<4s4sIIQIII", f.read(36))
            records.append((offset, psize, usize))
        f.seek(ntoff)
        found = 0
        for idx in range(fc):
            nlen = struct.unpack("<H", f.read(2))[0]
            name = f.read(nlen).decode("latin1")
            key = name.lower()
            if key in wanted:
                rel = wanted[key]
                offset, psize, usize = records[idx]
                cur = f.tell()
                f.seek(offset)
                raw = f.read(psize if psize > 0 else usize)
                data = zlib.decompress(raw) if psize > 0 else raw
                f.seek(cur)
                dst = ANIM_EXTRACT_DIR / rel
                dst.parent.mkdir(parents=True, exist_ok=True)
                dst.write_bytes(data)
                found += 1
                print(f"[extract] OK {rel} ({len(data)} bytes)")
        if found != len(wanted):
            missing = [r for k, r in wanted.items() if not (ANIM_EXTRACT_DIR / r).exists()]
            raise RuntimeError(f"Missing HKX entries in BA2: {missing}")


def _run_blender() -> None:
    import bpy  # type: ignore
    from mathutils import Matrix  # type: ignore

    sys.path.insert(0, str(BASE_TOOLS))
    import build_humanoid_base as B  # type: ignore

    bpy.ops.wm.open_mainfile(filepath=str(BASE_BLEND))
    arm = bpy.data.objects["HumanArmature"]
    skel_hkx = B.anim_fo4.load_fo4_skeleton(str(B.CHAR_ASSETS_DIR / "skeleton.hkx"))

    B.ANIM_DIR = ANIM_EXTRACT_DIR
    B.ANIMATION_CATALOG = [("UnarmedKick", rel, act_name) for _, rel, act_name, _, _ in CLIPS_SPEC]
    load_animation = B.anim_fo4.load_fo4_animation
    load_motion = B.parse_extracted_motion

    def sample_stride(path):
        relative = Path(path).relative_to(ANIM_EXTRACT_DIR).as_posix()
        return HKX_SAMPLE_STRIDES.get(relative, 1)

    def load_sampled_animation(path):
        animation = load_animation(path)
        stride = sample_stride(path)
        if stride == 1:
            return animation
        if (animation.num_frames - 1) % stride:
            raise ValueError(f"Sampling stride {stride} would skip the last frame of {path}")
        for track in animation.tracks:
            track.translations = track.translations[::stride]
            track.rotations = track.rotations[::stride]
            track.scales = track.scales[::stride]
        animation.num_frames = (animation.num_frames - 1) // stride + 1
        animation.frame_duration *= stride
        return animation

    def load_sampled_motion(path):
        motion = load_motion(path)
        stride = sample_stride(path)
        if motion and stride > 1:
            motion["samples"] = motion["samples"][::stride]
        return motion

    with patch.object(B.anim_fo4, "load_fo4_animation", load_sampled_animation), \
         patch.object(B, "parse_extracted_motion", load_sampled_motion):
        reports = B.import_all_animations(arm, skel_hkx)
    source_timing = {report["action_name"]: report for report in reports}
    for r in reports:
        print(f"[blender] Imported {r['action_name']}: frames={r['frames']}, dur={r['duration_sec']:.2f}s, anns={r.get('annotations', [])}")

    fps = bpy.context.scene.render.fps / bpy.context.scene.render.fps_base
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    carrier = next((o for o in meshes if o.name == "MaleEyes:0"), meshes[0])
    for o in meshes:
        if o is not carrier:
            bpy.data.objects.remove(o, do_unlink=True)
    carrier.data.materials.clear()
    carrier.name = "SkinCarrier"

    def channelbags(act):
        if hasattr(act, "fcurves"):
            return [act]
        return [cb for layer in act.layers for strip in layer.strips for cb in strip.channelbags]

    def strip_root_xy(act, suffix: str, keep_z: bool = False):
        a = act.copy()
        a.name = f"__exp_{suffix}_{act.name}"
        for cb in channelbags(a):
            for fc in list(cb.fcurves):
                if fc.data_path == 'pose.bones["Root"].location':
                    if not keep_z or fc.array_index in (0, 1):
                        cb.fcurves.remove(fc)
                elif fc.data_path == 'pose.bones["Root"].rotation_quaternion':
                    # Keep in-place facing for combat kicks/knockdowns (no root yaw spin drift)
                    pass
        return a

    def skeleton_signature(a) -> dict:
        rows = []
        for b in a.data.bones:
            m = b.matrix_local if b.parent is None else b.parent.matrix_local.inverted() @ b.matrix_local
            rows.append((b.name, b.parent.name if b.parent else "", [round(v, 3) for r in m for v in r]))
        names = sorted(r[0] for r in rows)
        return {
            "bone_count": len(rows),
            "names_sha1": hashlib.sha1("\n".join(names).encode()).hexdigest(),
            "rest_sha1": hashlib.sha1(json.dumps(sorted(rows), separators=(",", ":")).encode()).hexdigest(),
        }

    sig = skeleton_signature(arm)
    ad = arm.animation_data or arm.animation_data_create()
    ad.action = None
    for t in list(ad.nla_tracks):
        ad.nla_tracks.remove(t)
    for pb in arm.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)

    info = {}
    for clip_name, rel, act_name, hit_ratio, max_frames in CLIPS_SPEC:
        if act_name not in bpy.data.actions:
            print(f"[blender] WARN missing action {act_name}")
            continue
        orig = bpy.data.actions[act_name]
        f0, f1 = orig.frame_range
        if max_frames is not None and (f1 - f0) > max_frames:
            f1 = f0 + max_frames
        timing = source_timing.get(act_name)
        source_fps = (timing["frames"] - 1) / timing["duration_sec"] if timing and timing["duration_sec"] > 0 else fps
        uses_native_fps = abs(source_fps - fps) > .01
        length_sec = (f1 - f0) / (source_fps if uses_native_fps else fps)
        keep_z = clip_name in ("KnockedDown", "GetUp")
        act = strip_root_xy(orig, clip_name, keep_z=keep_z)
        if max_frames is not None:
            for cb in channelbags(act):
                for fc in cb.fcurves:
                    for idx in range(len(fc.keyframe_points) - 1, -1, -1):
                        if fc.keyframe_points[idx].co[0] > f1 + 0.01:
                            fc.keyframe_points.remove(fc.keyframe_points[idx], fast=True)
                    fc.update()
        track = ad.nla_tracks.new()
        track.name = clip_name
        strip = track.strips.new(clip_name, int(f0), act)
        strip.name = clip_name
        strip.action_frame_start = f0
        strip.action_frame_end = f1
        strip.frame_end = f1
        if uses_native_fps:
            strip.scale = fps / source_fps
        if hasattr(strip, "action_slot") and act.slots:
            strip.action_slot = act.slots[0]
        track.mute = True

        events = [
            {"name": m.name, "time_sec": round((m.frame - f0) / fps, 5)}
            for m in sorted(orig.pose_markers, key=lambda m: m.frame)
            if m.frame <= f1 + 0.01
        ]
        if uses_native_fps:
            events = [{"name": entry["text"], "time_sec": entry["time"]}
                      for entry in timing.get("annotations", []) if entry["time"] <= length_sec + .001]
        if hit_ratio > 0 and not any(e["name"].lower() == "hitframe" for e in events):
            events.append({"name": "HitFrame", "time_sec": round(length_sec * hit_ratio, 4)})
        info[clip_name] = {
            "source_action": act_name,
            "frames": int(f1 - f0 + 1),
            "length_sec": round(length_sec, 5),
            "loop": False,
            "keep_root_motion": False,
            "events": events,
            "source": "Meshes/Actors/Character/Animations/" + rel,
        }

    OUT_GLB.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True)
    carrier.select_set(True)
    bpy.context.view_layer.objects.active = arm
    bpy.ops.export_scene.gltf(
        filepath=str(OUT_GLB),
        export_format="GLB",
        use_selection=True,
        export_apply=False,
        export_materials="NONE",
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
    )
    quat = B.fix_glb_quaternion_continuity(OUT_GLB)
    OUT_JSON.write_text(
        json.dumps(
            {
                "library": "UnarmedKick_FO4_Anims",
                "glb": OUT_GLB.name,
                "fps": fps,
                "skeleton": sig,
                "clips": info,
                "quaternion_fix": quat,
                "root_motion_bone": "Root",
            },
            indent=1,
            ensure_ascii=False,
        ),
        encoding="utf-8",
    )
    print(f"[blender] OK {OUT_GLB} ({OUT_GLB.stat().st_size / 1e6:.2f} MB), {len(info)} clips, quat={quat}")


def main() -> None:
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    ap = argparse.ArgumentParser()
    ap.add_argument("--extract", action="store_true")
    ap.add_argument("--blender", action="store_true")
    args = ap.parse_args(argv)
    if args.extract:
        _extract_ba2()
    if args.blender:
        _run_blender()


if __name__ == "__main__":
    main()
