"""Export the locally installed weapon models and third-person FO4 animations.

Extract the two Alex archives under .local/weapon-pack-source before exporting
the 14 mm pistol. Run this script with Blender in background mode. The source
directories and game archives are read-only.
"""

import argparse
import importlib.util
from pathlib import Path
import sys

sys.dont_write_bytecode = True
ROOT = Path(__file__).resolve().parents[1]
PIPELINE = Path(r"D:\Dev\FalloutAssetPipeline")
DATA = Path(r"D:\SteamLibrary\steamapps\common\Fallout 4\Data")
VAULT = Path(r"D:\FalloutRemakeAssets\Mods\Vault13_FinalBuild\v13final\Data")
PYNIFLY = Path(r"C:\Users\VITOR\AppData\Roaming\Blender Foundation\Blender\5.2\scripts\addons\io_scene_nifly")
WORK = ROOT / ".local" / "weapon-pack-export"
STAGING = ROOT / ".local" / "weapon-pack-source"

sys.path.insert(0, str(PIPELINE))
from src.archive.ba2_extractor import extract_ba2_entry_bytes, read_ba2_index


PISTOL_MOUNT = "Weapons/10mmPistol/10mmRecieverDummy.nif"
MODELS = {
    "Mothman6520": (("vault", "Weapons/Mothman/6520Revolver", "Weapon/6520Revolver/Player"), (
        PISTOL_MOUNT, "6520Revolver_1.nif", "6520RevolverBarrel_1.nif", "6520RevolverGrip_1.nif",
    )),
    "DesertEagle": (("vault", "Weapons/TFDeagle", "weapons/Deagle/player"), (
        PISTOL_MOUNT, "TFDeagle.nif", "TFDeagleGrip.nif", "TFDeagleMag.nif",
    )),
    "Alex14mm": (("alex", "Alex127mmPistol", "Weapon/mauserpistol/Player"), (
        PISTOL_MOUNT, "127mmPistolReceiver_14mm.nif", "127mmPistolBarrel.nif",
        "127mmPistolGrip.nif", "127mmPistolMagazine_14mm.nif", "127mmPistolSights.nif",
    )),
    "Vault13SMG": (("vault", "Weapons/C110mmSMG", "Weapon/SubmachineGun/Player"), (
        "SMGReceiver.nif", "30Mag.nif", "BarrelFrame.nif", "SMGDefaultStock.nif", "Ironsights.nif",
    )),
    "Rangemaster": (("vault", "Weapons/Mothman/Rangemaster", "Weapon/Rangemaster/Player"), (
        "RangemasterReceiverStandard_1.nif", "RangemasterBarrelStandard_1.nif",
        "RangemasterMagStandard_1.nif", "RangemasterStockStandard_1.nif",
    )),
}
LONG_GUNS = ("Vault13SMG", "Rangemaster")

SOUND_ROOTS = {
    "Mothman6520": {
        **{f"Fire{i}": f"Handmade/PistolRevolverA/WPN_Handmade_RevolverPipeA_Fire_Player_0{i}.wav"
           for i in range(1, 4)},
        "Dry": "WPN_Pistol10mm_FireDry.wav",
        "Safety": "Mothman/6520Revolver/WPN_6520Revolver_Safety_01.wav",
        **{cue: f"Mothman/6520Revolver/Reload/WPN_6520Revolver_Reload_{cue}_01.wav"
           for cue in ("BoltOpen", "MagOut", "Charge", "MagIn", "BoltClose")},
    },
    "DesertEagle": {
        "Fire1": "PistolFortyFour/WPN_PistolFortyFour_Fire_2D.wav",
        "Dry": "WPN_Pistol10mm_FireDry.wav",
        **{cue: f"PistolCovert/WPN_PistolCovert_Reload_{cue}_01.wav"
           for cue in ("MagOut", "MagIn", "BoltClose")},
    },
    "Alex14mm": {
        "Fire1": "RifleHuntingA/WPN_Rifle_HuntingA_Fire_Player_01A.wav",
        "Dry": "Pistol10mm/WPN_Pistol10mm_Fire_Dry.wav",
        **{cue: f"Pistol10mm/Reload/WPN_Pistol10mm_Reload_{cue}_01.wav"
           for cue in ("MagOut", "MagIn", "BoltClose")},
    },
    "Vault13SMG": {
        "Fire1": "Pistol10mm/WPN_Pistol10mm_Fire_2D.wav",
        "Burst": "Pistol10mmAuto/WPN_Pistol10mm_Fire_Auto_0540rpm_LPM.wav",
        "Dry": "WPN_Pistol10mm_FireDry.wav",
        "MagOut": "10mmSMG/MagOut.wav",
        "MagIn": "10mmSMG/mag_in.wav",
        "BoltOpen": "RifleSubmachineGun/Reload/WPN_RifleSubmachineGun_Reload_BoltOpen_01.wav",
        "BoltClose": "10mmSMG/BoltSlap.wav",
        "EquipUp": "EquipUpGeneric/3rdPerson/WPN_RifleGeneric_3rdPerson_EquipUp_01.wav",
        "EquipDown": "EquipUpGeneric/3rdPerson/WPN_RifleGeneric_3rdPerson_EquipDown_01.wav",
    },
    "Rangemaster": {
        "Fire1": "RifleHuntingA/WPN_Rifle_HuntingA_Fire_Player_01A.wav",
        "Dry": "WPN_Pistol10mm_FireDry.wav",
        "EquipUp": "Rangemaster/WPN_Rangemaster_EquipUp_01.wav",
        "EquipDown": "EquipUpGeneric/3rdPerson/WPN_RifleGeneric_3rdPerson_EquipDown_01.wav",
        **{cue: f"Rangemaster/Reload/WPN_Rangemaster_Reload_{cue}_01.wav"
           for cue in ("MagOut", "MagIn", "BoltOpen", "BoltClose")},
    },
}


class GameAssets:
    def __init__(self, source):
        self.source = source
        self.loose = [VAULT] if source == "vault" else list(STAGING.iterdir()) if source == "alex" else []
        self.mod_archives = {
            "vault": [],
            "alex": sorted(STAGING.rglob("Alex127mmPistol - *.ba2")),
        }[source]
        self.indices = {}

    def file(self, raw_path):
        key = raw_path.replace(chr(92), "/").strip("/").lower()
        for directory in self.loose:
            if (path := directory / key).is_file():
                return path
        target = WORK / self.source / key
        if target.is_file():
            return target
        vanilla = {
            "meshes": ("Meshes",), "materials": ("Materials",),
            "textures": tuple(f"Textures{i}" for i in range(1, 10)),
            "sound": ("Sounds",),
        }
        archives = self.mod_archives + [DATA / f"Fallout4 - {name}.ba2" for name in vanilla.get(key.split("/")[0], ())]
        if "animations/" in key:
            archives += [DATA / "Fallout4 - Animations.ba2"]
        for archive in archives:
            if not archive.is_file():
                continue
            if archive not in self.indices:
                self.indices[archive] = read_ba2_index(archive)
            if entry := self.indices[archive].get(key):
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes(extract_ba2_entry_bytes(entry))
                return target
        raise FileNotFoundError(key)


def export_model(name, assets, model_dir, parts, output):
    import bpy
    from mathutils import Matrix
    from src.blender.worker_convert_nif import _enable_pynifly, _rebuild_material_as_gltf_pbr
    from src.config_loader import PipelineConfig
    from src.discovery.bgsm_parser import parse_material_file
    from src.discovery.nif_scanner import scan_nif
    from src.materials.pbr_converter import build_pbr_material_plan

    config = PipelineConfig.load(PIPELINE / "config" / "pipeline_config.json")
    _enable_pynifly(str(PYNIFLY), str(WORK))
    # Rebuild material graphs from BGSMs after resolving every texture from its archive.
    from io_scene_nifly.nif.shader_io import ShaderImporter
    original_import_material = ShaderImporter.import_material
    ShaderImporter.import_material = lambda *args, **kwargs: None
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    images = {}
    mounts = {}
    mesh_parts = []

    def point(label):
        return mounts.get(label.lower())

    def marker(label, pose):
        if pose is None:
            return None
        node = bpy.data.objects.new(label, None)
        bpy.context.collection.objects.link(node)
        node.matrix_world = pose
        return node

    for part in parts:
        relative = part if "/" in part else f"{model_dir}/{part}"
        nif = assets.file("meshes/" + relative)
        scanned = scan_nif(nif, PYNIFLY)
        before = set(bpy.data.objects)
        bpy.ops.object.select_all(action="DESELECT")
        bpy.context.view_layer.objects.active = None
        bpy.ops.import_scene.pynifly(
            filepath=str(nif), rename_bones=False, rename_bones_niftools=False, rotate_bones_pretty=False,
            blender_xf=False, import_animations=False, import_collisions=False,
        )
        bpy.context.view_layer.update()
        imported = [obj for obj in bpy.data.objects if obj not in before]
        points = {obj.name.split("::")[-1].split(".")[0].lower(): obj.matrix_world.copy()
                  for obj in imported if obj.type == "EMPTY"}
        slots = [key[2:] for key in points if key.startswith("c-") and point("p-" + key[2:]) is not None]
        if mounts and not slots:
            raise ValueError(f"{nif.name} cannot attach: {list(points)}; parents {list(mounts)}")
        slot = slots[0] if slots else ""
        transform = point("p-" + slot) @ points["c-" + slot].inverted() if slot else Matrix.Identity(4)
        mounts.update((key, transform @ pose) for key, pose in points.items() if not key.startswith("c-"))

        plans = {}
        for shape in scanned.shapes:
            material_path = shape.shader_name_normalized or shape.embedded_root_material_normalized
            if not material_path:
                continue
            material = parse_material_file(assets.file(material_path))
            textures = {slot: str(assets.file(path)) for slot, path in material.textures_normalized.items()
                        if path and slot not in ("envmap", "environment")}
            plans[shape.name] = build_pbr_material_plan(shape, material, textures, config).to_dict()
        for obj in imported:
            if obj.type != "MESH":
                continue
            node_name = obj.get("pynNodeName", obj.name).rsplit(".", 1)[0]
            if node_name not in plans:
                continue
            obj.data.materials.clear()
            material = bpy.data.materials.new(node_name + "_PBR")
            obj.data.materials.append(material)
            _rebuild_material_as_gltf_pbr(material, plans[node_name], str(WORK / "pbr"),
                                          config.export_options, images)
            parent_name = obj.parent.name.lower() if obj.parent else ""
            mesh_parts.append((obj, transform @ obj.matrix_world, slot, node_name.lower(), parent_name))

    ShaderImporter.import_material = original_import_material
    if not mesh_parts:
        raise ValueError(f"No renderable meshes in {name}")
    magazine = marker("PistolMagazine", point("p-mag"))
    bolt = marker("PistolSlide", point("weaponbolt"))
    trigger = marker("PistolTrigger", point("weapontrigger"))
    muzzle_pose = point("p-projectilenode")
    muzzle = marker("PistolMuzzle", muzzle_pose if muzzle_pose is not None else point("projectilenode"))
    casing = marker("PistolCasing", point("p-casing"))
    sight = marker("PistolSight", point("p-scope"))
    if muzzle is None:
        raise ValueError(f"Missing projectile marker for {name}: {list(mounts)}")

    mechanisms = []
    for obj, pose, slot, label, parent in mesh_parts:
        attachment = magazine if slot == "mag" else bolt if "bolt" in parent or label == "slide" else trigger if "trigger" in parent or "trigger" in label else None
        if name == "Mothman6520" and parent.startswith(("weaponmagazinechild", "weaponextra")):
            attachment = marker("Mechanism_" + parent, point(parent))
            mechanisms.append(attachment)
        obj.parent = attachment
        obj.matrix_parent_inverse = Matrix.Identity(4)
        obj.matrix_world = pose
    bpy.ops.object.select_all(action="DESELECT")
    for obj in [*(row[0] for row in mesh_parts), magazine, bolt, trigger, muzzle, casing, sight, *mechanisms]:
        if obj is not None:
            obj.select_set(True)
    out = output / (name + ".glb")
    out.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.export_scene.gltf(filepath=str(out), export_format="GLB", use_selection=True,
                              export_yup=True, export_animations=False, export_skins=False)
    print(f"WEAPON_MODEL_EXPORTED {name} meshes={len(mesh_parts)}", flush=True)


def export_animations(names, long_guns=False):
    spec = importlib.util.spec_from_file_location(
        "fo4_clip_export", Path(__file__).with_name("Export-UnarmedKickAnims.py"))
    exporter = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(exporter)
    exporter.WORK_DIR = WORK / ("long-gun-animation-export" if long_guns else "animation-export")
    exporter.ANIM_EXTRACT_DIR = exporter.WORK_DIR / "Animations"
    filename = "WeaponPackLongGuns_FO4_Anims.glb" if long_guns else "WeaponPack_FO4_Anims.glb"
    exporter.OUT_GLB = ROOT / "Assets" / "Characters" / filename
    exporter.OUT_JSON = exporter.OUT_GLB.with_suffix(".animlib.json")
    exporter.CLIPS_SPEC = []
    def add_clip(assets, clip, relative):
        path = assets.file(f"meshes/actors/character/animations/{relative}")
        local = exporter.ANIM_EXTRACT_DIR / relative
        local.parent.mkdir(parents=True, exist_ok=True)
        local.write_bytes(path.read_bytes())
        exporter.CLIPS_SPEC.append((clip, relative, f"FO4_{clip}", 0.0, None))

    for name in names:
        (source, _, animation_dir), _ = MODELS[name]
        assets = GameAssets(source)
        add_clip(assets, name + "_Reload", f"{animation_dir}/WPNReload.hkx")
        if name == "Vault13SMG":
            # The vanilla Thompson's weapon-specific slave contains only weapon pose keys.
            # Use the third-person two-handed body clips from its shared FO4 behavior.
            add_clip(assets, name + "_Shot", "Player/WPNFireSingleReady.hkx")
            add_clip(assets, name + "_Burst", "Player/WPNFireAutoReady.hkx")
        else:
            add_clip(assets, name + "_Shot", f"{animation_dir}/WPNFireSingleReadySlave.hkx")
    if long_guns:
        assets = GameAssets("vault")
        for action, clip in (("Draw", "WPNEquip"), ("Holster", "WPNUnEquip"), ("Ready", "WPNIdleReady"),
                             ("Aim", "WPNIdleSighted"), ("Walk", "WPNWalkForwardReady")):
            add_clip(assets, "LongGun_" + action, f"Player/{clip}.hkx")
    exporter._run_blender()


def export_sounds(names):
    import wave
    for name in names:
        assets = GameAssets(MODELS[name][0][0])
        out = ROOT / "Assets" / "Audio" / "FO4" / "WeaponPack" / name
        out.mkdir(parents=True, exist_ok=True)
        for cue, relative in SOUND_ROOTS[name].items():
            src = assets.file(f"sound/fx/wpn/{relative}")
            dest = out / (cue + ".wav")
            if cue == "Burst":
                write_native_burst(src, dest, rounds=10)
            else:
                dest.write_bytes(src.read_bytes())
            with wave.open(str(dest), "rb") as sample:
                print(f"WEAPON_SOUND_EXPORTED {name}/{cue} {relative} {sample.getnframes()} samples", flush=True)


def write_native_burst(source, destination, rounds):
    """Join the authored start and release at Bethesda's marked shot boundaries."""
    import struct
    import wave

    riff = source.read_bytes()
    offset = 12
    while offset + 8 < len(riff):
        chunk, length = struct.unpack_from("<4sI", riff, offset)
        body = offset + 8
        if chunk == b"cue ":
            count, = struct.unpack_from("<I", riff, body)
            markers = [struct.unpack_from("<I", riff, body + 24 + index * 24)[0] for index in range(count)]
            break
        offset = body + length + (length % 2)
    else:
        raise ValueError(f"No firing cues in {source}")
    if not 2 <= rounds <= len(markers):
        raise ValueError(f"Cannot assemble {rounds} rounds from {source}")
    with wave.open(str(source), "rb") as sample:
        params = sample.getparams()
        first_shots = sample.readframes(markers[rounds - 2])
        sample.setpos(markers[-1])
        last_shot_and_tail = sample.readframes(sample.getnframes() - markers[-1])
    with wave.open(str(destination), "wb") as sample:
        sample.setparams(params)
        sample.writeframes(first_shots + last_shot_and_tail)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--models", nargs="+", choices=MODELS)
    parser.add_argument("--animations", nargs="+", choices=MODELS)
    parser.add_argument("--sounds", nargs="+", choices=SOUND_ROOTS)
    options = parser.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:])
    for name in options.models or []:
        (source, directory, _), parts = MODELS[name]
        export_model(name, GameAssets(source), directory, parts, ROOT / "Assets" / "Weapons" / "WeaponPack")
    if options.animations:
        pistols = [name for name in options.animations if name not in LONG_GUNS]
        long_guns = [name for name in options.animations if name in LONG_GUNS]
        if pistols:
            export_animations(pistols)
        if long_guns:
            export_animations(long_guns, long_guns=True)
    if options.sounds:
        export_sounds(options.sounds)
