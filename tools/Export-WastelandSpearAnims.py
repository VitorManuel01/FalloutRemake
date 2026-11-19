"""Exports the Wasteland Spears mod attacks as a game animation library (test swap of the spear attacks).

    blender --background <ws_lr.blend> --python tools/Export-WastelandSpearAnims.py -- --out <Assets/Characters/WastelandSpear_FO4_Anims.glb>

Source: the mod's third-person 1HMSpear HKX (Wasteland Spears 1.02, "00J_Spear - Main.ba2"), imported with the asset
pipeline's import_fo4_animations.py and mirrored with mirror_actions.py (see docs/BACKLOG_MELHORIAS_2026-11-16.md, Bloco F).
Only attacks are exported: the mod has no draw, holster, idle or walk, so the game keeps its own for those.
The format follows Human_FO4_Anims (GLB with one NLA track per clip + .animlib.json with events from the Havok annotations),
so CreatureModels can load it the same way. Root motion is stripped: the game moves actors itself.
"""
import hashlib
import json
import sys
from pathlib import Path

import bpy
from mathutils import Matrix

argv = sys.argv[sys.argv.index("--") + 1:]
opt = dict(zip(argv[0::2], argv[1::2]))
OUT_GLB = Path(opt["--out"])
OUT_JSON = OUT_GLB.with_suffix(".animlib.json")

SOURCES = {
    "Attack_Spear_1": "WS_1HMSpear_AttackStandingA",
    "Attack_Spear_2": "WS_1HMSpear_AttackStandingB",
    "Attack_Spear_3": "WS_1HMSpear_AttackForwardA",
    "Attack_Spear_Power": "WS_1HMSpear_AttackStandingPower",
}
CLIPS = {**SOURCES, **{k + "_L": v + "_L" for k, v in SOURCES.items()}}
HKX = {
    "WS_1HMSpear_AttackStandingA": "1HMSpear/AttackStandingA.hkx",
    "WS_1HMSpear_AttackStandingB": "1HMSpear/AttackStandingB.hkx",
    "WS_1HMSpear_AttackForwardA": "1HMSpear/AttackForwardA.hkx",
    "WS_1HMSpear_AttackStandingPower": "1HMSpear/AttackStandingPower.hkx",
}

sys.path.insert(0, r"D:\FalloutRemakeAssets\Characters\BaseHumanMale\tools")
from build_humanoid_base import fix_glb_quaternion_continuity  # noqa: E402


def channelbags(act):
    if hasattr(act, "fcurves"):
        return [act]
    return [cb for layer in act.layers for strip in layer.strips for cb in strip.channelbags]


def strip_root_motion(act, suffix):
    a = act.copy()
    a.name = f"__exp_{suffix}_{act.name}"
    for cb in channelbags(a):
        for fc in [f for f in cb.fcurves if f.data_path == 'pose.bones["Root"].location']:
            cb.fcurves.remove(fc)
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


arm = bpy.data.objects["HumanArmature"]
fps = bpy.context.scene.render.fps / bpy.context.scene.render.fps_base
meshes = [o for o in bpy.data.objects if o.type == "MESH"]
carrier = next((o for o in meshes if o.name == "MaleEyes:0"), meshes[0])
for o in meshes:
    if o is not carrier:
        bpy.data.objects.remove(o, do_unlink=True)
carrier.data.materials.clear()
carrier.name = "SkinCarrier"
sig = skeleton_signature(arm)

ad = arm.animation_data or arm.animation_data_create()
ad.action = None
for t in list(ad.nla_tracks):
    ad.nla_tracks.remove(t)
for pb in arm.pose.bones:
    pb.matrix_basis = Matrix.Identity(4)

info = {}
for clip, action_name in CLIPS.items():
    orig = bpy.data.actions[action_name]
    act = strip_root_motion(orig, clip)
    track = ad.nla_tracks.new()
    track.name = clip
    strip = track.strips.new(clip, int(orig.frame_range[0]), act)
    strip.name = clip
    if hasattr(strip, "action_slot") and act.slots:
        strip.action_slot = act.slots[0]
    track.mute = True
    f0, f1 = orig.frame_range
    base = action_name[:-2] if action_name.endswith("_L") else action_name
    info[clip] = {
        "source_action": action_name,
        "frames": int(f1 - f0 + 1),
        "length_sec": round((f1 - f0) / fps, 5),
        "loop": False,
        "keep_root_motion": False,
        "events": [{"name": m.name, "time_sec": round((m.frame - f0) / fps, 5)} for m in sorted(orig.pose_markers, key=lambda m: m.frame)],
        "source": "Wasteland Spears 1.02: meshes/actors/Character/Animations/" + HKX[base] + (" (mirrored)" if action_name.endswith("_L") else ""),
    }

OUT_GLB.parent.mkdir(parents=True, exist_ok=True)
bpy.ops.object.select_all(action="DESELECT")
arm.select_set(True)
carrier.select_set(True)
bpy.context.view_layer.objects.active = arm
bpy.ops.export_scene.gltf(
    filepath=str(OUT_GLB), export_format="GLB", use_selection=True, export_apply=False, export_materials="NONE",
    export_yup=True, export_skins=True, export_def_bones=False, export_hierarchy_flatten_bones=False, export_leaf_bone=False,
    export_morph=False, export_animations=True, export_animation_mode="NLA_TRACKS", export_frame_range=False, export_frame_step=1,
    export_bake_animation=False, export_anim_slide_to_zero=True, export_optimize_animation_size=False, export_reset_pose_bones=True,
)
quat = fix_glb_quaternion_continuity(OUT_GLB)
OUT_JSON.write_text(json.dumps({
    "library": "WastelandSpear_FO4_Anims", "glb": OUT_GLB.name, "fps": fps, "skeleton": sig, "clips": info,
    "quaternion_fix": quat, "root_motion_bone": "Root",
}, indent=1, ensure_ascii=False), encoding="utf-8")
print(f"[export_wasteland_spear] OK {OUT_GLB} ({OUT_GLB.stat().st_size / 1e6:.2f} MB), {len(info)} clips, quat={quat}")
