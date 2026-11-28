"""Klamath creature pack (Blender 5.2 -> Godot 4 GLB), 3D creatures for the KLA-001 maps.

Animated rodents for the Klamath maps, sourced from Fallout 4 and the FalloutNV34 port installed in Fallout 4/Data:
  - KlamathRat.glb       (Rat, PID 0x0100000B: Mall, Rat Caves, Toxic Caves)  <- FalloutNV34 giant rat (fnv34giantrat)
  - KlamathMoleRat.glb   (Mole Rat, PID 0x0100006E: Rat Caves)                 <- Fallout 4 molerat
  - KlamathKeengRaat.glb (Keeng Ra'at, PID 0x01000135: Rat Caves)              <- Fallout 4 molerat brood mother
  - KlamathMrHandy.glb   (Weak Mr. Handy, PID 0x010000AC: Canyon)              <- Fallout 4 Mr. Handy + thruster (robot skeleton)
  - KlamathSentryBot.glb (Sentry Bot Mk II, PID 0x0100004E: Toxic Caves)       <- Fallout 4 Sentry Bot (createabot skeleton)
  - KlamathRepairBot.glb (Repair Bot, PID 0x01000049: Rat Caves)               <- Fallout 4 Protectron parts (createabot skeleton)
  - KlamathChildMale.glb / KlamathChildFemale.glb (Child PIDs 0x01000034/35: Downtown, Mall) <- Fallout 4 child head,
    hands, kid outfit and hair on the human skeleton; the grayscale hair is tinted (hair_color), as FaceGen would
A creature may list several NIFs on one skeleton (the modular robots). Skin groups named by side (LArm_1, Pt_LHandTurn)
go to the skeleton's generic slot bones (Arm1|2, LHandTurn) by base name and nearest head; bones are placed at the NIF
bind pose; a mesh bone with no skeleton bone folds its weights into its nearest mapped ancestor.
--out writes a trial export elsewhere than Assets/Creatures.
Same rig and animation path as tools/Export-ArroyoGeckoPack.py (PyNifly + anim_fo4 HKX tracks baked to NLA clips).
NEVER writes over an existing Assets/ file: an output that already exists is skipped.

Usage:
  1) python tools/Export-KlamathCreaturePack.py --extract
  2) "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b --factory-startup --python tools/Export-KlamathCreaturePack.py -- --blender --render
"""
from __future__ import annotations

import argparse
import json
import math
import sys
from pathlib import Path
from typing import Any

PROJECT_ROOT = Path(__file__).resolve().parent.parent
WORK_ROOT = PROJECT_ROOT / "work" / "klamath_creature_pipeline"
EXTRACTED_DIR = WORK_ROOT / "extracted"
PBR_TEX_DIR = WORK_ROOT / "pbr_textures"
PREVIEW_DIR = WORK_ROOT / "previews"

PIPELINE_SRC = Path(r"C:\Users\VITOR\.gemini\antigravity\worktrees\FalloutAssetPipeline\prl04_village_ui_audio")
PYNIFLY_DIR = Path(r"C:\Users\VITOR\AppData\Roaming\Blender Foundation\Blender\5.2\scripts\addons\io_scene_nifly")
FO4_DATA = Path(r"D:\SteamLibrary\steamapps\common\Fallout 4\Data")

CREATURES_OUT = PROJECT_ROOT / "Assets" / "Creatures"

BA2_SOURCES: list[Path] = [
    FO4_DATA / "Fallout4 - Meshes.ba2",
    FO4_DATA / "Fallout4 - Animations.ba2",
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
    FO4_DATA / "FalloutNV34 - Main.ba2",
    FO4_DATA / "FalloutNV34 - Textures.ba2",
    FO4_DATA / "FalloutNV34_2 - Textures.ba2",
    FO4_DATA / "F34_ClassicPowerArmor - Main.ba2",
    FO4_DATA / "F34_ClassicPowerArmor - Textures.ba2",
]

_RAT = "meshes/actors/fnv34giantrat/"
_MOLE = "meshes/actors/molerat/"
# (clip_name, rel_hkx_path, loop, reverse_frames)
RAT_ANIMATIONS: list[tuple[str, str, bool, bool]] = [
    ("Idle", _RAT + "animations/idle.hkx", True, False),
    ("IdleCombat", _RAT + "animations/idle_combathazard1.hkx", True, False),
    ("WalkForward", _RAT + "animations/walkforward.hkx", True, False),
    ("RunForward", _RAT + "animations/runforward.hkx", True, False),
    ("Attack1", _RAT + "animations/attack1.hkx", False, False),
    ("Attack2", _RAT + "animations/attack2.hkx", False, False),
    ("Attack3", _RAT + "animations/attack3.hkx", False, False),
    ("Hit_React", _RAT + "animations/forwardstaggersmall.hkx", False, False),
    ("Death1", _RAT + "animations/death1.hkx", False, False),
    ("Death2", _RAT + "animations/death2.hkx", False, False),
]
MOLE_ANIMATIONS: list[tuple[str, str, bool, bool]] = [
    ("Idle", _MOLE + "animations/idle.hkx", True, False),
    ("IdleCombat", _MOLE + "animations/idlecombat.hkx", True, False),
    ("WalkForward", _MOLE + "animations/walkforward.hkx", True, False),
    ("RunForward", _MOLE + "animations/runforward.hkx", True, False),
    ("Attack1", _MOLE + "animations/attack1.hkx", False, False),
    ("Attack2", _MOLE + "animations/attack2.hkx", False, False),
    ("Attack3", _MOLE + "animations/attack3.hkx", False, False),
    ("Hit_React", _MOLE + "animations/criticalhit_torso.hkx", False, False),
    ("Death1", _MOLE + "animations/death.hkx", False, False),
    ("Death2", _MOLE + "animations/death2.hkx", False, False),
]

_ROBOT = "meshes/actors/robot/"
_PARTS = _ROBOT + "parts/"
HANDY_ANIMATIONS: list[tuple[str, str, bool, bool]] = [
    ("Idle", _ROBOT + "animations/idle.hkx", True, False),
    ("IdleCombat", _ROBOT + "animations/idle_scanhigh.hkx", True, False),
    ("WalkForward", _ROBOT + "animations/injured/runforward.hkx", True, False),
    ("RunForward", _ROBOT + "animations/injured/runforward.hkx", True, False),
    ("Attack1", _ROBOT + "animations/claw/attack_1.hkx", False, False),
    ("Attack2", _ROBOT + "animations/claw/attack_2.hkx", False, False),
    ("Attack3", _ROBOT + "animations/sawblade/attack_1.hkx", False, False),
    ("Hit_React", _ROBOT + "animations/staggersmall.hkx", False, False),
    ("Death1", _ROBOT + "animations/death1.hkx", False, False),
    ("Death2", _ROBOT + "animations/death2.hkx", False, False),
]

_BOT = "meshes/actors/createabot/"
SENTRY_ANIMATIONS: list[tuple[str, str, bool, bool]] = [
    ("Idle", _BOT + "animations/sentrybot/idle.hkx", True, False),
    ("IdleCombat", _BOT + "animations/sentrybot/posea_idle1.hkx", True, False),
    ("WalkForward", _BOT + "animations/sentrybot/walkforward.hkx", True, False),
    ("RunForward", _BOT + "animations/sentrybot/runforward.hkx", True, False),
    ("Attack1", _BOT + "animations/sentrybot/rightarmautofire.hkx", False, False),
    ("Attack2", _BOT + "animations/sentrybot/leftarmsinglefire.hkx", False, False),
    ("Attack3", _BOT + "animations/sentrybot/meleeattackrightarm.hkx", False, False),
    ("Hit_React", _BOT + "animations/sentrybot/staggersmall.hkx", False, False),
    ("Death1", _BOT + "animations/sentrybot/unconsciousidle.hkx", False, False),
    ("Death2", _BOT + "animations/sentrybot/unconsciousidle.hkx", False, False),
]
PROTECTRON_ANIMATIONS: list[tuple[str, str, bool, bool]] = [
    ("Idle", _BOT + "animations/protectron/posea_idle1.hkx", True, False),
    ("IdleCombat", _BOT + "animations/protectron/combatidle.hkx", True, False),
    ("WalkForward", _BOT + "animations/protectron/walkforward.hkx", True, False),
    ("RunForward", _BOT + "animations/protectron/runforward.hkx", True, False),
    ("Attack1", _BOT + "animations/protectron/meleeattackrightarm.hkx", False, False),
    ("Attack2", _BOT + "animations/protectron/meleeattackleftarm.hkx", False, False),
    ("Attack3", _BOT + "animations/protectron/headsinglefire.hkx", False, False),
    ("Hit_React", _BOT + "animations/protectron/staggersmall.hkx", False, False),
    ("Death1", _BOT + "animations/protectron/deathranged.hkx", False, False),
    ("Death2", _BOT + "animations/protectron/deathranged2.hkx", False, False),
]

_HUMAN = "meshes/actors/character/"
_HA = _HUMAN + "animations/"
CHILD_ANIMATIONS: list[tuple[str, str, bool, bool]] = [
    ("Idle", _HA + "mt/neutral/posea_idle1.hkx", True, False),
    ("IdleCombat", _HA + "h2h/idle.hkx", True, False),
    ("WalkForward", _HA + "mt/neutral/walkforward.hkx", True, False),
    ("RunForward", _HA + "mt/neutral/runforward.hkx", True, False),
    ("Attack1", _HA + "h2h/attackstandinga.hkx", False, False),
    ("Attack2", _HA + "h2h/attackstandingb.hkx", False, False),
    ("Attack3", _HA + "h2h/attackforwarda.hkx", False, False),
    ("Hit_React", _HA + "mt/neutral/hitchestfront.hkx", False, False),
    ("Death1", _HA + "deathback01.hkx", False, False),
    ("Death2", _HA + "deathchest01.hkx", False, False),
]
_CA = _HUMAN + "characterassets/"

_PA = "meshes/actors/powerarmor/"
_PAA = _PA + "animations/"
_CAPA = _PA + "capa/"
# Power armor plays its own clips, recorded on the power armor skeleton.
POWER_ARMOR_ANIMATIONS: list[tuple[str, str, bool, bool]] = [
    ("Idle", _PAA + "mt/posea_idle1.hkx", True, False),
    ("IdleCombat", _PAA + "h2h/idle.hkx", True, False),
    ("WalkForward", _PAA + "mt/walkforward.hkx", True, False),
    ("RunForward", _PAA + "mt/runforward.hkx", True, False),
    ("Attack1", _PAA + "h2h/attackstandinga.hkx", False, False),
    ("Attack2", _PAA + "h2h/attackstandingb.hkx", False, False),
    ("Attack3", _PAA + "h2h/attackforwarda.hkx", False, False),
    ("Hit_React", _PAA + "mt/hitchestfront.hkx", False, False),
    ("Death1", _PAA + "deaths/death_backward1.hkx", False, False),
    ("Death2", _PAA + "deaths/deathchest.hkx", False, False),
]

CREATURES: dict[str, dict[str, Any]] = {
    "KlamathEnclavePowerArmor": {
        "skeleton_nif": _PA + "characterassets/skeleton.nif",
        "skeleton_hkx": _PA + "characterassets/skeleton.hkx",
        "nif": [_PA + "characterassets/frame.nif", _CAPA + "pa_capa_body.nif", _CAPA + "pa_capa_helmet.nif",
                _CAPA + "pa_capa_larm.nif", _CAPA + "pa_capa_rarm.nif", _CAPA + "pa_capa_lleg.nif", _CAPA + "pa_capa_rleg.nif"],
        # The CAPA NIFs carry every optional mod (Tesla coils, air tanks, alternate eyes) with an Alpha_* material that
        # keeps it invisible until an object mod swaps it; the frame carries the pilot's vault suit and bare hands. The plain armor
        # leaves them all out.
        "drop_shapes": ["Tesla", "Balloon", "EyeG", "EyeS", "EyeV", "basesuit", "BaseMaleHands"],
        "raw_greyscale": True,
        # The CAPA's casing is a worn grayscale metal; its black paint palette flattens it, so the grayscale is kept.
        # The frame is FO4's bright silver and red; under the armor it reads as dark structure, as in the game's light.
        "tint_shapes": {"PAFrame01": (0.3, 0.3, 0.32)},
        "rebind_shapes": True,
        "animations": POWER_ARMOR_ANIMATIONS,
    },
    "KlamathChildMale": {
        "skeleton_nif": _CA + "skeleton.nif",
        "skeleton_hkx": _CA + "skeleton.hkx",
        "nif": [_CA + "childmalehead.nif", _CA + "childhands.nif", _CA + "faceparts/malechildeyes.nif",
                _CA + "faceparts/malechildmouth.nif", "meshes/clothes/kidoutfit01/outfitkid.nif",
                _CA + "hair/male/boyhair01.nif"],
        "hair_color": (0.22, 0.15, 0.1),
        "animations": CHILD_ANIMATIONS,
    },
    "KlamathChildFemale": {
        "skeleton_nif": _CA + "skeleton.nif",
        "skeleton_hkx": _CA + "skeleton.hkx",
        "nif": [_CA + "childfemalehead.nif", _CA + "childhands.nif", _CA + "faceparts/femalechildeyes.nif",
                _CA + "faceparts/femalechildmouth.nif", "meshes/clothes/kidoutfit02/outfitkid.nif",
                _CA + "hair/female/girlhair01.nif"],
        "hair_color": (0.42, 0.27, 0.16),
        "animations": CHILD_ANIMATIONS,
    },
    "KlamathSentryBot": {
        "skeleton_nif": _BOT + "characterassets/skeleton.nif",
        "skeleton_hkx": _BOT + "characterassets/skeleton.hkx",
        "nif": _BOT + "characterassets/sentrybot.nif",
        "animations": SENTRY_ANIMATIONS,
    },
    "KlamathRepairBot": {
        "skeleton_nif": _BOT + "characterassets/skeleton.nif",
        "skeleton_hkx": _BOT + "characterassets/skeleton.hkx",
        "nif": [_PARTS + "torsoprotectron.nif", _PARTS + "legsprotectron.nif", _PARTS + "armleftprotectron.nif",
                _PARTS + "armrightprotectron.nif", _PARTS + "headprotectron.nif", _PARTS + "handleftprotectronclaw.nif",
                _PARTS + "handrightprotectronclaw.nif"],
        "animations": PROTECTRON_ANIMATIONS,
    },
    "KlamathMrHandy": {
        "skeleton_nif": _ROBOT + "characterassets/skeleton.nif",
        "skeleton_hkx": _ROBOT + "characterassets/skeleton.hkx",
        "nif": [_ROBOT + "characterassets/mrhandy.nif", _PARTS + "legshandythruster.nif"],
        "animations": HANDY_ANIMATIONS,
    },
    "KlamathRat": {
        "skeleton_nif": _RAT + "characterassets/skeleton.nif",
        "skeleton_hkx": _RAT + "characterassets/skeleton.hkx",
        "nif": "meshes/fnv/creatures/nvgiantrat/nvgiantrat.nif",
        "animations": RAT_ANIMATIONS,
    },
    "KlamathMoleRat": {
        "skeleton_nif": _MOLE + "characterassets/skeleton.nif",
        "skeleton_hkx": _MOLE + "characterassets/skeleton.hkx",
        "nif": _MOLE + "characterassets/molerat.nif",
        "animations": MOLE_ANIMATIONS,
    },
    "KlamathKeengRaat": {
        "skeleton_nif": _MOLE + "characterassets/skeleton.nif",
        "skeleton_hkx": _MOLE + "characterassets/skeleton.hkx",
        "nif": _MOLE + "characterassets/broodmother.nif",
        "animations": MOLE_ANIMATIONS,
    },
}


def _extract_all(only: str = "all") -> None:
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

    manifest_path = WORK_ROOT / "extract_manifest.json"
    manifest: dict[str, Any] = json.loads(manifest_path.read_text(encoding="utf-8")) if (only != "all" and manifest_path.exists()) else {"creatures": {}}
    for cname, spec in CREATURES.items():
        if only not in ("all", cname):
            continue
        skel_nif = extract_one(spec["skeleton_nif"])
        skel_hkx = extract_one(spec["skeleton_hkx"])
        anims_out = []
        for clip, rel, loop, rev, *names_skel in spec["animations"]:
            disk = extract_one(rel)
            # A clip authored on another skeleton (power armor playing the character clips) names its tracks through it.
            names_disk = extract_one(names_skel[0]) if names_skel else None
            anims_out.append({"clip": clip, "source_hkx": rel, "path": str(disk) if disk else None, "loop": loop, "reverse": rev,
                              "names_skeleton": str(names_disk) if names_disk else None})
        nif_list = spec["nif"] if isinstance(spec["nif"], list) else [spec["nif"]]
        meshes = [extract_nif_tree(n) for n in nif_list]
        manifest["creatures"][cname] = {
            "skeleton_nif": str(skel_nif) if skel_nif else None,
            "skeleton_hkx": str(skel_hkx) if skel_hkx else None,
            "meshes": meshes,
            "hair_color": spec.get("hair_color"),
            "drop_shapes": spec.get("drop_shapes", []),
            "raw_greyscale": spec.get("raw_greyscale", False),
            "tint_shapes": spec.get("tint_shapes", {}),
            "rebind_shapes": spec.get("rebind_shapes", False),
            "animations": anims_out,
        }
        print(f"[extract] {cname}: nifs={sum(1 for m in meshes if m['nif'])}/{len(meshes)}, skel={bool(skel_nif and skel_hkx)}, "
              f"tex={sum(len(m['textures']) for m in meshes)}, anims={sum(1 for a in anims_out if a['path'])}/{len(anims_out)}")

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
        raw_greyscale: bool = False,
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
                    if raw_greyscale:
                        pdict["grayscale_to_palette_color"] = False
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

    def _tint_shapes(cname: str, meshes: list[Any], tints: dict[str, Any]) -> None:
        """Multiplies the base color texture of the shapes named by prefix (baked into a copy, so glTF keeps it)."""
        done: dict[tuple[str, tuple], Any] = {}
        for obj in meshes:
            tint = next((tuple(t) for prefix, t in tints.items() if obj.name.lower().startswith(prefix.lower())), None)
            if tint is None:
                continue
            for mat in obj.data.materials:
                if not (mat and mat.node_tree):
                    continue
                bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
                base = bsdf.inputs["Base Color"] if bsdf else None
                if base is None or not base.is_linked or base.links[0].from_node.type != "TEX_IMAGE":
                    continue
                node = base.links[0].from_node
                key = (node.image.name, tint)
                if key not in done:
                    src = node.image
                    w, h = src.size[0], src.size[1]
                    px = np.array(src.pixels[:], dtype=np.float32).reshape((h, w, 4))
                    for c in range(3):
                        px[:, :, c] *= tint[c]
                    stem = Path(src.name).stem
                    tinted = bpy.data.images.new(f"{stem}_tint", w, h, alpha=True)
                    tinted.colorspace_settings.name = src.colorspace_settings.name
                    tinted.pixels.foreach_set(px.ravel())
                    tinted.filepath_raw = str(PBR_TEX_DIR / f"{cname}_{stem}_tint.png")
                    tinted.file_format = "PNG"
                    tinted.save()
                    done[key] = tinted
                node.image = done[key]
                print(f"[blender] {cname}: {obj.name} base color tinted {tint}")

    def _tint_hair(cname: str, meshes: list[Any], ginfo: dict[str, Any]) -> None:
        """FO4 hair is a grayscale texture the game tints with the FaceGen hair color: bake the tint, keep the alpha as a cutout."""
        gray = next((tx for m in ginfo["meshes"] for tx in m["textures"] if "grayscale_d" in Path(tx).name.lower()), None)
        if gray is None:
            print(f"[WARN] {cname}: no grayscale hair texture to tint")
            return
        img = bpy.data.images.load(gray, check_existing=False)
        w, h = img.size[0], img.size[1]
        px = np.array(img.pixels[:], dtype=np.float32).reshape((h, w, 4))
        r, g, b = ginfo["hair_color"]
        px[:, :, 0] *= r; px[:, :, 1] *= g; px[:, :, 2] *= b
        tinted = bpy.data.images.new(f"{cname}_hair_d", w, h, alpha=True)
        tinted.pixels.foreach_set(px.ravel())
        out_png = PBR_TEX_DIR / f"{cname}_hair_d.png"
        tinted.filepath_raw = str(out_png)
        tinted.file_format = "PNG"
        tinted.save()
        bpy.data.images.remove(img)
        mat = bpy.data.materials.new(f"{cname}_Hair")
        mat.use_nodes = True
        nodes, links = mat.node_tree.nodes, mat.node_tree.links
        bsdf = next(n for n in nodes if n.type == "BSDF_PRINCIPLED")
        tex = nodes.new("ShaderNodeTexImage")
        tex.image = tinted
        cut = nodes.new("ShaderNodeMath")
        cut.operation = "GREATER_THAN"
        cut.inputs[1].default_value = 0.42
        links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
        links.new(tex.outputs["Alpha"], cut.inputs[0])
        links.new(cut.outputs[0], bsdf.inputs["Alpha"])
        bsdf.inputs["Roughness"].default_value = 0.7
        hair = [m for m in meshes if "hair" in m.name.lower()]
        for obj in hair:
            for i in range(len(obj.data.materials)):
                obj.data.materials[i] = mat
        print(f"[blender] {cname}: hair tinted {tuple(round(c, 2) for c in (r, g, b))} on {[m.name for m in hair]}")

    def _export_creature(cname: str, ginfo: dict[str, Any]) -> None:
        print(f"\n[blender] === Exporting animated creature: {cname} ===")
        _clear_scene()
        for old_act in list(bpy.data.actions):
            bpy.data.actions.remove(old_act)
        _enable_pynifly(str(PYNIFLY_DIR), str(EXTRACTED_DIR))
        bpy.context.scene.render.fps = 30
        bpy.context.scene.render.fps_base = 1.0

        skel_nif = Path(ginfo["skeleton_nif"])
        skel_hkx_path = Path(ginfo["skeleton_hkx"])
        mesh_nifs = [Path(m["nif"]) for m in ginfo["meshes"]]

        arma, skel_hkx = _build_unified_armature(cname, skel_hkx_path, skel_nif)

        # Import NIF with create_bones=True into a temporary armature so PyNifly preserves
        # ALL skin weights (including uppercase SPINE1 / SPINE2 that differ in case from skeleton.hkx).
        for mesh_nif in mesh_nifs:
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
        dropped_groups: set[str] = set()

        # FO4 robots: the skeleton names its modular slots generically (Arm1|0, EyeArm1|2, C-Head) while a body's NIF
        # names them by side (LArm_1, MEyeArm1, HEAD). Such a skin group goes to the slot bone with the same base name
        # whose rest head is nearest to the NIF bone's, each slot bone taken once.
        def _base_name(name: str, from_nif: bool) -> str:
            n = name.lower().split("|")[0]
            for prefix in ("c-", "pt_"):
                if n.startswith(prefix):
                    n = n[len(prefix):]
            n = n.replace("_", "")
            if from_nif and len(n) > 1 and n[0] in "lmr" and n[1:].startswith(("arm", "eyearm")):
                n = n[1:]
            return n

        nif_heads: dict[str, Any] = {}
        nif_parents: dict[str, str] = {}
        for other in bpy.data.objects:
            if other is not arma and other.type == "ARMATURE":
                for b in other.data.bones:
                    nif_heads.setdefault(b.name, other.matrix_world @ b.head_local)
                    if b.parent is not None:
                        nif_parents.setdefault(b.name, b.parent.name)
        slot_bones: dict[str, list[str]] = {}
        for b in arma.data.bones:
            slot_bones.setdefault(_base_name(b.name, False), []).append(b.name)
        slot_taken: dict[str, str] = {}

        def _slot_for(group: str) -> str | None:
            if group in slot_taken:
                return slot_taken[group]
            head = nif_heads.get(group)
            free = [c for c in slot_bones.get(_base_name(group, True), []) if c not in slot_taken.values()]
            if head is None or not free:
                return None
            best = min(free, key=lambda c: (arma.data.bones[c].head_local - head).length)
            slot_taken[group] = best
            return best

        folded_groups: dict[str, str] = {}

        def _ancestor_for(group: str) -> str | None:
            parent = nif_parents.get(group)
            while parent is not None:
                hit = bone_lower.get(parent.lower()) or _slot_for(parent)
                if hit:
                    return hit
                parent = nif_parents.get(parent)
            return None

        def _merge_group(obj, vg, target: str) -> None:
            dest = obj.vertex_groups.get(target) or obj.vertex_groups.new(name=target)
            idx = vg.index
            for v in obj.data.vertices:
                for g in v.groups:
                    if g.group == idx and g.weight > 0.0:
                        dest.add([v.index], g.weight, "ADD")
            obj.vertex_groups.remove(vg)

        # The skeleton's reference pose is not always the pose the meshes were bound in (the createabot robots): the
        # armature's bones move to the NIF's bind pose, so the skin sits where it was authored. The clips are keyed as
        # deltas from each bone's rest, so the animated local transforms stay the HKX ones.
        bind: dict[str, Any] = {}
        for other in bpy.data.objects:
            if other is arma or other.type != "ARMATURE":
                continue
            for b in other.data.bones:
                target = bone_lower.get(b.name.lower()) or _slot_for(b.name)
                if target and target not in bind:
                    bind[target] = other.matrix_world @ b.matrix_local
        moved = 0
        if bind:
            bpy.ops.object.select_all(action="DESELECT")
            bpy.context.view_layer.objects.active = arma
            arma.select_set(True)
            bpy.ops.object.mode_set(mode="EDIT")
            try:
                for name, mx in bind.items():
                    eb = arma.data.edit_bones.get(name)
                    if eb is None:
                        continue
                    if (eb.matrix.to_translation() - mx.to_translation()).length > 0.5:
                        moved += 1
                    length = eb.length
                    eb.matrix = mx
                    eb.length = max(length, 0.5)
            finally:
                bpy.ops.object.mode_set(mode="OBJECT")
        print(f"[blender] {cname}: {len(bind)} bones placed at the NIF bind pose ({moved} moved more than 0.5 units)")
        # Each FO4 shape carries its own skin bind, and one NIF may bind the same bone in several places (the CAPA legs).
        # With rebind_shapes, a shape whose bind differs from the armature's rest is deformed into that rest (its import
        # armature posed at the unified rest, the skin applied), so every shape follows the same bones.
        rebound = 0
        for obj in [o for o in bpy.data.objects if o.type == "MESH" and ginfo.get("rebind_shapes")]:
            mod = next((m for m in obj.modifiers if m.type == "ARMATURE" and m.object is not None and m.object is not arma), None)
            if mod is None:
                continue
            own = mod.object
            used = {vg.name for vg in obj.vertex_groups}
            worst = 0.0
            for b in own.data.bones:
                target = bone_lower.get(b.name.lower()) or _slot_for(b.name)
                if b.name in used and target in arma.data.bones:
                    worst = max(worst, ((own.matrix_world @ b.matrix_local).to_translation()
                                        - (arma.matrix_world @ arma.data.bones[target].matrix_local).to_translation()).length)
            if worst <= 0.5:
                continue
            for pb in own.pose.bones:
                pb.matrix_basis.identity()
            # Parents first: each bone's pose matrix is set in armature space once its parent is posed.
            depth = lambda b: 0 if b.parent is None else 1 + depth(b.parent)
            for pb in sorted(own.pose.bones, key=lambda pb: depth(pb.bone)):
                target = bone_lower.get(pb.name.lower()) or _slot_for(pb.name)
                if target in arma.data.bones:
                    pb.matrix = own.matrix_world.inverted() @ arma.matrix_world @ arma.data.bones[target].matrix_local
                    bpy.context.view_layer.update()
            bpy.ops.object.select_all(action="DESELECT")
            bpy.context.view_layer.objects.active = obj
            obj.select_set(True)
            bpy.ops.object.modifier_apply(modifier=mod.name)
            obj.modifiers.new("Armature", "ARMATURE").object = arma
            for pb in own.pose.bones:
                pb.matrix_basis.identity()
            rebound += 1
        if rebound:
            print(f"[blender] {cname}: {rebound} shapes re-bound from their own skin bind to the armature rest")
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
            # Shapes the game hides or draws as effects (a glow card with no texture in the port) are left out by name.
            dropped = any(low_name.startswith(d.lower()) for d in ginfo.get("drop_shapes", []))
            if dropped:
                print(f"[blender] {cname}: shape {obj.name} left out")
            if excl or is_gore or dropped or obj.type != "MESH":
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
                elif (slot := _slot_for(vg.name)) is not None and obj.vertex_groups.get(slot) is None:
                    vg.name = slot
                elif (owner := _ancestor_for(vg.name)) is not None:
                    folded_groups[vg.name] = owner
                    _merge_group(obj, vg, owner)
                else:
                    dropped_groups.add(vg.name)
                    obj.vertex_groups.remove(vg)
            arm_mods = [m for m in obj.modifiers if m.type == "ARMATURE"]
            if arm_mods:
                arm_mods[0].object = arma
            else:
                m = obj.modifiers.new("Armature", "ARMATURE")
                m.object = arma
            visual_meshes.append(obj)

        if slot_taken:
            far = {g: round((arma.data.bones[s].head_local - nif_heads[g]).length, 1) for g, s in slot_taken.items()}
            print(f"[blender] {cname}: {len(slot_taken)} skin groups mapped to skeleton slots, worst rest offset {max(far.values())}: "
                  f"{sorted(slot_taken.items())[:12]}")
        if folded_groups:
            print(f"[blender] {cname}: {len(folded_groups)} skin groups folded into their nearest skeleton ancestor: {sorted(folded_groups.items())[:30]}")
        if dropped_groups:
            print(f"[blender] {cname}: {len(dropped_groups)} skin groups with no bone in the armature: {sorted(g for g in dropped_groups if not g.startswith('FO4 Seg'))[:60]}")
        _pbr_rebuild_for_nifs(mesh_nifs, raw_greyscale=bool(ginfo.get("raw_greyscale")))
        if ginfo.get("hair_color"):
            _tint_hair(cname, visual_meshes, ginfo)
        if ginfo.get("tint_shapes"):
            _tint_shapes(cname, visual_meshes, ginfo["tint_shapes"])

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

        names_cache: dict[str, Any] = {}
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

            names_from = skel_hkx
            if ainfo.get("names_skeleton"):
                names_from = names_cache.get(ainfo["names_skeleton"])
                if names_from is None:
                    names_from = names_cache[ainfo["names_skeleton"]] = anim_fo4.load_fo4_skeleton(ainfo["names_skeleton"])
            indices = anim_data.track_to_bone_indices
            if indices:
                track_bone_names = [names_from.bones[i] if 0 <= i < len(names_from.bones) else "" for i in indices]
            else:
                track_bone_names = names_from.bones[: anim_data.num_tracks]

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

            print(f"[blender] {cname} {clip_name}: {keyed_bones}/{anim_data.num_tracks} tracks keyed, {out_frame_count} frames")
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
        if render_previews and "Death1" in created_actions:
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
        if out_glb.exists() or out_json.exists():
            print(f"[blender] {out_glb.name} already exists: not overwritten (remove it by hand to re-export).")
            return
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

    for cname, cinfo in manifest["creatures"].items():
        if only not in ("all", cname):
            continue
        if not (cinfo.get("meshes") and all(m.get("nif") for m in cinfo["meshes"]) and cinfo.get("skeleton_hkx") and cinfo.get("skeleton_nif")):
            print(f"[WARN] {cname}: missing extracted sources, skipped")
            continue
        _export_creature(cname, cinfo)


def main() -> None:
    argv = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else sys.argv[1:]
    ap = argparse.ArgumentParser()
    ap.add_argument("--extract", action="store_true")
    ap.add_argument("--blender", action="store_true")
    ap.add_argument("--only", default="all", choices=["all", *CREATURES.keys()])
    ap.add_argument("--render", action="store_true")
    ap.add_argument("--out", default=None, help="output directory instead of Assets/Creatures (trial exports)")
    args = ap.parse_args(argv)
    if args.extract:
        _extract_all(args.only)
    if args.out:
        global CREATURES_OUT
        CREATURES_OUT = Path(args.out)
    if args.blender:
        _run_blender(args.only, args.render)


if __name__ == "__main__":
    main()
