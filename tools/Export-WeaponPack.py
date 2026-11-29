"""Export the locally installed weapon models and third-person FO4 animations.

Extract the two Alex archives under .local/weapon-pack-source before exporting
the 14 mm pistol. Run this script with Blender in background mode. The source
directories and game archives are read-only.

The second pack reads Fallout 34, F34 Classic Weapons, Far Harbor, and the local
R91M archive. Its sound exports require 7-Zip and FFmpeg on PATH.
The third pack also reads Fallout NV 34 and the local CAWS and JMSFoundry archives.
"""

import argparse
import importlib.util
import json
import math
from pathlib import Path
import subprocess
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
RANGEMASTER_PARTS = (
    "RangemasterReceiverStandard_1.nif", "RangemasterBarrelStandard_1.nif",
    "RangemasterMagStandard_1.nif", "RangemasterStockStandard_1.nif",
)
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
    "Rangemaster": (("vault", "Weapons/Mothman/Rangemaster", "Weapon/Rangemaster/Player"), RANGEMASTER_PARTS),
    "RangemasterScoped": (("vault", "Weapons/Mothman/Rangemaster", ""),
                          (*RANGEMASTER_PARTS, "RangemasterScopeStandard_1.nif")),
    "MauserC96": (("classic", "Weapons/C96", "Weapon/MauserPistol/Player"), (
        PISTOL_MOUNT, "C96Receiver.nif", "C96Barrel01.nif", "C96Grips01.nif", "C96Sights01.nif",
    )),
    "DKS501": (("classic", "Weapons/ClassicSniper", "Weapon/HuntingRifle/Player"), (
        "Weapons/HandMade/Recievers/DummyReciever.nif", "reciever_std.nif", "stock_marksman.nif",
        "barrel_standard.nif", "MediumMag.nif", "flash_small.nif", "scope.nif",
    )),
    "RedRyder": (("classic", "Weapons/BBgunMica", "meshes/actors/dlc03/character/animations/LeverAction/Player"), (
        "Weapons/HuntingRifle/HuntingRifleDummyParent.nif", "BBreceiver.nif", "BBbarrel.nif", "BBstockLong.nif", "Irons.nif",
    )),
    "CaravanShotgun": (("classic", "F4NV/Weapons/CaravanShotgun", "Weapon/CaravanShotgun/Player"), (
        "Weapons/HandMade/Recievers/DummyReciever.nif", "Shotgun.nif", "ShotgunBarrelDamagedMedium.nif",
        "ShotgunStockShort.nif", "ShotgunNailSight.nif",
    )),
    "R91": (("fallout34", "F3/Weapons/2HandAutomatic", "Weapon/CombatShotgun/Player"), (
        "g3assaultrifle_w.nif",
    )),
    "RedRyderLE": (("falloutnv34", "FNV/Weapons/2HandRifle", ""), ("bbgununique_w.nif",)),
    "Pistol223": (("classic", "223pistol", "Weapon/223pistol/Player"), (
        PISTOL_MOUNT, "223pistol.nif", "PISTclassic1.nif",
    )),
    "CityKiller": (("jms", "1JMSmeshes/Weapons/JMSFoundary", "Weapon/CombatShotgun/Player"), ("CityKillerShotgun.nif",)),
    "CAWS": (("caws", "Weapons/CAWS", "Weapon/CAWS/Player"), (
        "Weapons/HandMade/Recievers/DummyReciever.nif", "Receiver.nif", "Magazine.nif", "ScopeShort.nif",
        "NullBarrel.nif", "BarrelExtension.nif",
    )),
    "TommyGun": (("vanilla", "Weapons/CombatShotgun", "Weapon/SubmachineGun/Player"), (
        "Weapons/HandMade/Recievers/DummyReciever.nif", "TGunReceiver.nif", "BarrelStandard.nif",
        "TGunGrip01.nif", "TGunDrumMagSmall.nif", "TGunsights.nif",
    )),
    "PipeRifle": (("vanilla", "Weapons/HandMade", "Weapon/PipeRifle/Player"), (
        "Weapons/HandMade/Recievers/DummyReciever.nif", "Weapons/HandMade/Recievers/PipeRifleBoltAction.nif",
        "Weapons/HandMade/Barrels/BullBarrel.nif", "Weapons/HandMade/Grips/PipeStock.nif",
        "Weapons/HandMade/Scopes/PipeRifleIronSights.nif",
    )),
    "P90c": (("p90", "P90", "Weapon/P90/Player"), (
        "Weapons/HandMade/Recievers/DummyReciever.nif", "P90receiverFinal3_1.nif", "Comp.nif",
        "P90mag2.nif", "ironsights_2.nif",
    )),
}
LONG_GUNS = ("Vault13SMG", "Rangemaster")
SECOND_PACK = ("R91", "CaravanShotgun", "MauserC96", "DKS501", "RedRyder")
THIRD_PACK = ("Pistol223", "CityKiller", "CAWS")
FOURTH_PACK = ("TommyGun",)
FIFTH_PACK = ("P90c", "PipeRifle")

RIFLE_EQUIP = {cue: f"EquipUpGeneric/3rdPerson/WPN_RifleGeneric_3rdPerson_{cue}_01.wav"
               for cue in ("EquipUp", "EquipDown")}
TOMMY_FIRE = "RifleSubmachineGun/WPN_RifleSubmachineGun_Fire_Auto_0660rpm_LPM.wav"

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
    "MauserC96": {
        **{f"Fire{i}": f"Mauser/C-96-{i}.wav" for i in range(1, 5)},
        "Dry": "Pistol10mm/WPN_Pistol10mm_Fire_Dry.wav",
        # The C96's authored third-person clip points at these three shared sounds.
        **{cue: f"Pistol10mm/Reload/WPN_Pistol10mm_Reload_{cue}_01.wav"
           for cue in ("MagOut", "MagIn", "BoltClose")},
    },
    "CaravanShotgun": {
        "Fire1": "ShotgunDoubleBarrel/WPN_Shotgun_DoubleBarrel_Fire_2D.wav",
        "Dry": "Pistol10mm/WPN_Pistol10mm_Fire_Dry.wav",
        "Raise": "Caravan Shotgun/weapon raise.wav",
        "ActionOpen": "Caravan Shotgun/action open.wav",
        "ShellInsert": "Caravan Shotgun/shell in.wav",
        "ActionClose": "Caravan Shotgun/action close.wav",
        "ReturnGrab": "Caravan Shotgun/return grab.wav",
        **RIFLE_EQUIP,
    },
    "R91": {
        "Fire1": "sound/f3/fx/wpn/rifleassaultg3/fire/wpn_rifleassaultg3_fire_2d.wav",
        "Dry": "sound/f3/fx/wpn/rifleassaultg3/jam/wpn_rifleassaultg3_jam.wav",
        "Burst": r"R91M\Sound\fx\wpn\r91\auto3.wav",
        **{cue: f"sound/f3/fx/wpn/rifleassaultg3/reload/wpn_rifleassaultg3_reload_{sample}.wav"
           for cue, sample in (("MagOut", "out"), ("MagIn", "in"), ("BoltClose", "chamber"))},
        **RIFLE_EQUIP,
    },
    "DKS501": {
        "Fire1": "RifleHuntingA/WPN_Rifle_HuntingA_Fire_Player_01A.wav",
        "Dry": "Pistol10mm/WPN_Pistol10mm_Fire_Dry.wav",
        **{cue: f"ClassicSniper/Reload/WPNDKS{cue}.wav" for cue in ("MagOut", "MagIn", "BoltOpen", "BoltClose")},
        **RIFLE_EQUIP,
    },
    "RedRyder": {
        "Fire1": "Syringer/WPN_Syringer_Fire_Player_01.wav",
        "Dry": "Pistol10mm/WPN_Pistol10mm_Fire_Dry.wav",
        **{cue: f"sound/fx/dlc03/wpn/riflelever/reload/wpn_riflelever_reload_{sample}_01.xwm"
           for cue, sample in (("ReloadStart", "start"), ("MagIn", "magin"), ("BoltOpen", "boltopen"), ("BoltClose", "boltclose"))},
        **RIFLE_EQUIP,
    },
    "Pistol223": {
        **{f"Fire{i}": f"223pistol/ThatGun shot{i}.wav" for i in (1, 2)},
        "Dry": "Pistol10mm/WPN_Pistol10mm_Fire_Dry.wav",
        **{cue: f"PistolFortyFour/Reload/WPN_PistolFortyFour_Reload_{cue}_01.wav"
           for cue in ("BoltOpen", "MagIn", "BoltClose", "Charge")},
    },
    "CityKiller": {
        "Fire1": "ShotgunCombat/WPN_ShotgunCombat_Fire_01_2Da.wav",
        "Burst": "ShotgunCombat/Auto/WPN_ShotgunCombat_Fire_Auto_0420rpm_LPM.wav",
        "Dry": "WPN_Pistol10mm_FireDry.wav",
        "EquipUp": "ShotgunCombat/WPN_ShotgunCombat_EquipUp_01.wav",
        "EquipDown": "ShotgunCombat/WPN_ShotgunCombat_EquipDown_01.wav",
        **{cue: f"ShotgunCombat/Reload/WPN_ShotgunCombat_Reload_{cue}_01.wav"
           for cue in ("MagOut", "MagIn", "BoltOpen", "BoltClose")},
    },
    "CAWS": {
        "Fire1": "CAWS/CAWSfire.wav",
        "Dry": "Pistol10mm/WPN_Pistol10mm_Fire_Dry.wav",
        **{cue: f"CAWS/{file}.wav" for cue, file in (
            ("MagOut", "MagOut"), ("MagIn", "MagIn"), ("BoltOpen", "BoltBack"),
            ("BoltClose", "BoltRelease"), ("EquipUp", "Equip"), ("EquipDown", "Unequip"))},
    },
    "TommyGun": {
        "Fire1": TOMMY_FIRE,
        "Burst": TOMMY_FIRE,
        "Dry": "WPN_Pistol10mm_FireDry.wav",
        "EquipUp": "WPN_SubmachineGun_EquipUp_01.wav",
        "EquipDown": RIFLE_EQUIP["EquipDown"],
        **{cue: f"RifleSubmachineGun/Reload/WPN_RifleSubmachineGun_Reload_{cue}_01.wav"
           for cue in ("MagOut", "MagIn", "BoltOpen", "BoltClose")},
    },
    "PipeRifle": {
        **{f"Fire{i}": f"Handmade/RiflePipeA/WPN_Handmade_RiflePipeA_Fire_Player_0{i}.wav"
           for i in range(1, 4)},
        "Dry": "WPN_Pistol10mm_FireDry.wav",
        "EquipUp": "Handmade/RifleBoltA/WPN_Handmade_RifleBoltA_EquipUp_01.wav",
        "EquipDown": RIFLE_EQUIP["EquipDown"],
        **{cue: f"Handmade/RiflePipeA/Reload/WPN_Handmade_RiflePipeA_Reload_{cue}_01.wav"
           for cue in ("BoltOpen", "MagIn", "BoltClose")},
    },
    "P90c": {
        "Fire1": "Ports/ump45_fp.wav",
        "Dry": "WPN_Pistol10mm_FireDry.wav",
        **{cue: f"Ports/P90/{sample}.wav" for cue, sample in (
            ("EquipUp", "uni_weapon_raise_01"), ("EquipDown", "uni_weapon_lower_01"),
            ("MagRelease", "ak47_magrelease"), ("MagOut", "clipout"), ("MagIn", "clipIn"),
            ("MagHit", "magtap"), ("BoltBack", "ump45_boltback"), ("BoltForward", "ump45_boltrelease"),
            ("Lower1", "cloth2"))},
    },
}


def unpack_third_pack_source(source):
    mods = Path(r"D:\FalloutRemakeAssets\Mods\Weapons")
    target = STAGING / source
    if source == "caws":
        folder = target / "CAWS_v1.0"
        names = tuple(folder / name for name in ("CAWS - Main.BA2", "CAWS - Textures.BA2"))
        if not all(path.is_file() for path in names):
            archive = next(mods.glob("CAWS_v1.0*.zip"))
            subprocess.run(["7z", "x", str(archive), f"-o{target}", "-y", "-ir!*.ba2"], check=True)
        return [], list(names)
    folder = target / "JMSFoundry Conversions + Update" / "JMSFoundary" / "Data"
    if not (folder / "meshes/1JMSmeshes/Weapons/JMSFoundary/CityKillerShotgun.nif").is_file():
        archive = next(mods.glob("JMSFoundry Conversions Plus Update*.7z"))
        subprocess.run(["7z", "x", str(archive), f"-o{target}", "-y", "-ir!*CityKiller*"], check=True)
    return [folder], []


class GameAssets:
    def __init__(self, source):
        self.source = source
        self.loose = [VAULT] if source == "vault" else list(STAGING.iterdir()) if source == "alex" else []
        self.mod_archives = {
            "vault": [],
            "alex": sorted(STAGING.rglob("Alex127mmPistol - *.ba2")),
            "classic": [DATA / "F34_ClassicWeapons - Main.ba2", *sorted(DATA.glob("F34_ClassicWeapons* - Textures.ba2")),
                        DATA / "DLCCoast - Main.ba2", DATA / "DLCCoast - Textures.ba2"],
            "fallout34": [*sorted(DATA.glob("Fallout34* - Main.ba2")), *sorted(DATA.glob("Fallout34* - Textures.ba2")),
                          DATA / "F34_ClassicWeapons - Main.ba2"],
            "falloutnv34": [DATA / "FalloutNV34 - Main.ba2", DATA / "FalloutNV34_4 - Textures.ba2"],
        }.get(source, [])
        if source in ("jms", "caws"):
            self.loose, self.mod_archives = unpack_third_pack_source(source)
        if source == "p90":
            folder = STAGING / "p90"
            if not (folder / "meshes/P90/P90receiverFinal3_1.nif").is_file():
                archive = Path(r"D:\FalloutRemakeAssets\Mods\Weapons\FN P90-22871-1-4-2.zip")
                subprocess.run(["7z", "x", str(archive), f"-o{folder}", "-y",
                                "-i!meshes/P90/*", "-i!materials/P90/*", "-i!textures/P90/*",
                                "-i!meshes/actors/character/animations/weapon/P90/*",
                                "-i!sound/fx/WPN/Ports/*", "-i!5-New Reload Sounds/sound/fx/WPN/Ports/P90/*"],
                               check=True)
            self.loose = [folder / "5-New Reload Sounds", folder]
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
    from mathutils import Matrix, Vector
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
        if name == "DKS501" and slot == "muzzle":
            transform = transform @ Matrix.Rotation(-math.pi / 2, 4, "Z")
        if name == "RedRyderLE":
            trigger_pivot = points["##bbtrigger"].translation
            transform = Matrix.Translation(Vector((0, 5.27634 - trigger_pivot.y, -.38094 - trigger_pivot.z)))
        mounts.update((key, transform @ pose) for key, pose in points.items() if not key.startswith("c-"))

        plans = {}
        shape_plans = {}
        for shape in scanned.shapes:
            if name == "RedRyderLE" and shape.name.lower() not in ("##bblever:0", "##bbtrigger:0", "bbgun:0", "plane01:0"):
                continue  # The loose cartridge carton belongs to the donor's original reload animation.
            material_path = shape.shader_name_normalized or shape.embedded_root_material_normalized
            if not material_path and not shape.embedded_textures_normalized:
                continue
            material = parse_material_file(assets.file(material_path)) if material_path else None
            texture_paths = material.textures_normalized if material else shape.embedded_textures_normalized
            textures = {slot: str(assets.file(path)) for slot, path in texture_paths.items()
                        if path and slot not in ("envmap", "environment")}
            plan = build_pbr_material_plan(shape, material, textures, config).to_dict()
            if name == "RedRyderLE" and shape.name.lower() == "plane01:0":
                plan["alpha_mode"] = "BLEND"
            plans[shape.name] = plan
            shape_plans[(shape.name, shape.vertex_count, shape.triangle_count)] = plan
        for obj in imported:
            if obj.type != "MESH":
                continue
            node_name = obj.get("pynNodeName", obj.name)
            plan = shape_plans.get((node_name, len(obj.data.vertices), len(obj.data.polygons)))
            if plan is None:
                plan = plans.get(node_name) or plans.get(node_name.rsplit(".", 1)[0])
            if plan is None:
                continue
            obj.data.materials.clear()
            material = bpy.data.materials.new(node_name + "_PBR")
            obj.data.materials.append(material)
            _rebuild_material_as_gltf_pbr(material, plan, str(WORK / "pbr"),
                                          config.export_options, images)
            parent_name = obj.parent.name.lower() if obj.parent else ""
            mesh_parts.append((obj, transform @ obj.matrix_world, slot, node_name.lower(), parent_name))

    ShaderImporter.import_material = original_import_material
    if not mesh_parts:
        raise ValueError(f"No renderable meshes in {name}")
    magazine = None
    if name not in ("CaravanShotgun", "MauserC96", "RedRyder", "RedRyderLE", "Pistol223", "PipeRifle"):
        magazine_name = "Mechanism_weaponmagazine" if name in ("TommyGun", "P90c") else "PistolMagazine"
        magazine = marker(magazine_name, point({"R91": "##g3clip", "CityKiller": "weaponmagazine"}.get(name, "p-mag")))
    native_bolt = name in ("R91", "DKS501", "MauserC96", "RedRyder", "TommyGun", "PipeRifle", "P90c")
    bolt = marker("Mechanism_weaponbolt" if native_bolt else "PistolSlide", point("##g3lever" if name == "R91" else "weaponbolt"))
    trigger = marker("PistolTrigger", point({"R91": "##g3trigger", "RedRyderLE": "##bbtrigger"}.get(name, "weapontrigger")))
    muzzle_pose = point("p-muzzle" if name == "CityKiller" else "p-projectilenode")
    if muzzle_pose is None:
        muzzle_pose = point("projectilenode")
    muzzle_mesh = {"CaravanShotgun": "shotgun_barrel_medium:0", "DKS501": "compensator_small",
                   "RedRyder": "4570barrellong:0", "RedRyderLE": "bbgun:0", "Pistol223": "framewea1",
                   "CityKiller": "citykiller", "TommyGun": "tgunbarrelstandard:0",
                   "PipeRifle": "bullbarrel:0"}.get(name)
    if muzzle_mesh and muzzle_pose is not None:
        geometry, placement, *_ = next(part for part in mesh_parts if part[3].strip() == muzzle_mesh)
        bore = Vector((0, 1, 0))
        vertices = [placement @ vertex.co for vertex in geometry.data.vertices]
        face = max(vertex.dot(bore) for vertex in vertices)
        position = muzzle_pose.translation.copy()
        if name == "CityKiller":
            # The generic projectile socket is below the crown. Center on the visible outer ring.
            rim = [v for v in vertices if v.y >= face - .08 and abs(v.x - .53) <= 1.2 and 3.75 < v.z < 6.18]
        elif name == "TommyGun":
            rim = [v for v in vertices if v.y >= face - .005]
        else:
            rim = []
        if rim:
            position.x = (min(v.x for v in rim) + max(v.x for v in rim)) / 2
            position.z = (min(v.z for v in rim) + max(v.z for v in rim)) / 2
        muzzle_pose = Matrix.Translation(position + bore * (face - position.dot(bore) + .002))
    muzzle = marker("PistolMuzzle", muzzle_pose)
    casing = None if name in ("RedRyder", "RedRyderLE", "Pistol223") else marker("PistolCasing",
        point({"R91": "shellcasingnode", "CityKiller": "weaponbolt"}.get(name, "p-casing")))
    sight = marker("PistolSight", point("##sightingnode" if name == "RedRyderLE" else "p-scope"))
    if muzzle is None:
        raise ValueError(f"Missing projectile marker for {name}: {list(mounts)}")

    mechanisms = {}

    def mechanism(bone):
        if bone not in mechanisms:
            mechanisms[bone] = marker("Mechanism_" + bone, point(bone))
        return mechanisms[bone]

    if name == "CaravanShotgun":
        hinge = mechanism("weaponmagazine")
        if hinge is None:
            raise ValueError(f"Missing break-action hinge for {name}")
        muzzle.parent = hinge
        muzzle.matrix_world = muzzle_pose
    if name == "RedRyderLE":
        mounts["weaponextra3"] = Matrix.Translation(point("##bblever").translation)
    for obj, pose, slot, label, parent in mesh_parts:
        attachment = magazine if slot == "mag" else bolt if "bolt" in parent or label == "slide" else trigger if "trigger" in parent or "trigger" in label else None
        if name == "R91":
            attachment = {"##g3clip:0": magazine, "##g3lever:0": bolt, "##g3trigger:0": trigger}.get(label)
        elif name == "CityKiller" and label.strip() == "ckillermag":
            attachment = magazine
        elif name == "RedRyderLE":
            attachment = {"##bblever:0": mechanism("weaponextra3"), "##bbtrigger:0": trigger}.get(label)
        elif name == "Pistol223":
            if parent == "parallel crane":
                parent = "weaponmagazinechild2"
            if parent == "weaponmagazine" or parent.startswith(("weaponmagazinechild", "weaponextra")):
                attachment = mechanism(parent)
        elif name == "RedRyder" and label == "leveractionbolt:0":
            attachment = bolt
        elif name == "PipeRifle" and label in ("piperiflebullet:0", "piperiflecasing:0"):
            attachment = mechanism("weaponmagazine")
        elif name == "P90c" and parent == "weaponextra1":
            attachment = mechanism(parent)
        elif name in ("Mothman6520", "RedRyder") and parent.startswith(("weaponmagazinechild", "weaponextra")):
            attachment = mechanism(parent)
        elif name == "CaravanShotgun":
            if slot == "barrel":
                attachment = hinge
            elif parent in ("weaponmagazine", "weaponmagazinechild1", "weaponmagazinechild2", "weaponextra1"):
                attachment = mechanism(parent)
            elif parent != "weapontrigger":
                attachment = None
        obj.parent = attachment
        obj.matrix_parent_inverse = Matrix.Identity(4)
        obj.matrix_world = pose
    bpy.ops.object.select_all(action="DESELECT")
    for obj in [*(row[0] for row in mesh_parts), magazine, bolt, trigger, muzzle, casing, sight, *mechanisms.values()]:
        if obj is not None:
            obj.select_set(True)
    out = output / (name + ".glb")
    out.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.export_scene.gltf(filepath=str(out), export_format="GLB", use_selection=True,
                              export_yup=True, export_animations=False, export_skins=False)
    print(f"WEAPON_MODEL_EXPORTED {name} meshes={len(mesh_parts)}", flush=True)


def animation_path(relative):
    return relative if relative.startswith("meshes/") else f"meshes/actors/character/animations/{relative}"


def export_animations(names, pack=""):
    spec = importlib.util.spec_from_file_location(
        "fo4_clip_export", Path(__file__).with_name("Export-UnarmedKickAnims.py"))
    exporter = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(exporter)
    exporter.WORK_DIR = WORK / f"animation-export{pack}"
    exporter.ANIM_EXTRACT_DIR = exporter.WORK_DIR / "Animations"
    filename = f"WeaponPack{pack}_FO4_Anims.glb"
    exporter.OUT_GLB = ROOT / "Assets" / "Characters" / filename
    exporter.OUT_JSON = exporter.OUT_GLB.with_suffix(".animlib.json")
    exporter.CLIPS_SPEC = []
    if "P90c" in names:
        # The P90 reload has 960 Hz keys. Sample at 60 Hz before building Blender's curves.
        exporter.HKX_SAMPLE_STRIDES["Weapon/P90/Player/WPNReload.hkx"] = 16
    def add_clip(assets, clip, relative):
        key = animation_path(relative)
        path = assets.file(key)
        local = exporter.ANIM_EXTRACT_DIR / key.split("/animations/", 1)[1]
        local.parent.mkdir(parents=True, exist_ok=True)
        local.write_bytes(path.read_bytes())
        exporter.CLIPS_SPEC.append((clip, local.relative_to(exporter.ANIM_EXTRACT_DIR).as_posix(), f"FO4_{clip}", 0.0, None))

    for name in names:
        (source, _, animation_dir), _ = MODELS[name]
        assets = GameAssets(source)
        add_clip(assets, name + "_Reload", f"{animation_dir}/WPNReload.hkx")
        if name in ("Vault13SMG", "R91", "CityKiller", "CAWS", "TommyGun", "P90c"):
            # These weapon-specific slave clips contain only weapon pose keys.
            # Use the third-person two-handed body clips from its shared FO4 behavior.
            add_clip(assets, name + "_Shot", "Player/WPNFireSingleReady.hkx")
            add_clip(assets, name + "_Burst", "Player/WPNFireAutoReady.hkx")
        elif name == "Pistol223":
            add_clip(assets, name + "_Shot", "Player/WPNFireSingleReady.hkx")
            add_clip(assets, name + "_Hammer", f"{animation_dir}/WPNFireSingleReadySlave.hkx")
        elif name in ("CaravanShotgun", "DKS501", "RedRyder", "PipeRifle"):
            add_clip(assets, name + "_Shot", "Player/WPNFireSingleReady.hkx")
            if name in ("DKS501", "RedRyder"):
                # Godot treats a _Cycle suffix as an import directive and strips it from the name.
                add_clip(assets, name + "_Chamber", f"{animation_dir}/WPNBoltChargeReady.hkx")
        else:
            add_clip(assets, name + "_Shot", f"{animation_dir}/WPNFireSingleReadySlave.hkx")
    if pack == "LongGuns":
        assets = GameAssets("vault")
        for action, clip in (("Draw", "WPNEquip"), ("Holster", "WPNUnEquip"), ("Ready", "WPNIdleReady"),
                             ("Aim", "WPNIdleSighted"), ("Walk", "WPNWalkForwardReady")):
            add_clip(assets, "LongGun_" + action, f"Player/{clip}.hkx")
    exporter._run_blender()
    if pack == "3":
        merge_pistol223_hammer(exporter.OUT_GLB, exporter.OUT_JSON)


def merge_pistol223_hammer(path, metadata_path):
    import struct

    # Fallout's animation graph combines a body shot with a separate .223 hammer track.
    data = path.read_bytes()
    json_size, = struct.unpack_from("<I", data, 12)
    gltf = json.loads(data[20:20 + json_size])
    shot = next(a for a in gltf["animations"] if a["name"] == "Pistol223_Shot")
    donor = next(a for a in gltf["animations"] if a["name"] == "Pistol223_Hammer")
    hammer = next(i for i, node in enumerate(gltf["nodes"]) if node.get("name") == "WeaponExtra1")
    authored = [channel for channel in donor["channels"] if channel["target"]["node"] == hammer]
    if not authored:
        raise ValueError("The .223 slave clip has no hammer track")
    shot["channels"] = [channel for channel in shot["channels"] if channel["target"]["node"] != hammer]
    for channel in authored:
        shot["samplers"].append(donor["samplers"][channel["sampler"]])
        shot["channels"].append({**channel, "sampler": len(shot["samplers"]) - 1})
    gltf["animations"].remove(donor)
    chunk = json.dumps(gltf, separators=(",", ":")).encode("utf-8")
    chunk += b" " * (-len(chunk) % 4)
    rest = data[20 + json_size:]
    header = struct.pack("<4sIII4s", b"glTF", 2, 20 + len(chunk) + len(rest), len(chunk), b"JSON")
    path.write_bytes(header + chunk + rest)
    metadata = json.loads(metadata_path.read_text(encoding="utf-8"))
    del metadata["clips"]["Pistol223_Hammer"]
    metadata_path.write_text(json.dumps(metadata, indent=1) + "\n", encoding="utf-8")


def export_pack_grips(names, pack):
    sys.path.insert(0, str(PYNIFLY / "hkx"))
    from anim_fo4 import load_fo4_animation, load_fo4_skeleton

    path = Path(r"D:\FalloutRemakeAssets\Characters\BaseHumanMale\extracted\Meshes\Actors\Character\CharacterAssets\skeleton.hkx")
    skeleton = load_fo4_skeleton(str(path))
    poses = {}
    for name in names:
        (source, _, animation_dir), _ = MODELS[name]
        assets = GameAssets(source)
        assembly = animation_path(animation_dir)
        right = assets.file(f"{assembly}/WPNAssemblyPose.hkx")
        try:
            left = assets.file(f"{assembly}/WPNAssemblyPose_Left.hkx")
        except FileNotFoundError:
            left = assets.file(f"{assembly.removesuffix('/Player')}/WPNAssemblyPose_Left.hkx")

        poses[name] = {}
        for hand, pose in (("right", right), ("left", left)):
            clip = load_fo4_animation(str(pose))
            tracks = dict(zip(clip.track_to_bone_indices or range(len(clip.tracks)), clip.tracks))
            fingers = {bone: list(tracks[i].rotations[0]) for i, bone in enumerate(skeleton.bones)
                       if "Finger" in bone and i in tracks and tracks[i].rotations}
            if len(fingers) != 30:
                raise ValueError(f"Incomplete third-person finger pose for {name} ({hand})")
            poses[name][hand] = fingers
    output = ROOT / "Assets" / "Characters" / f"WeaponPack{pack}Grips_FO4.json"
    output.write_text(json.dumps(poses, separators=(",", ":")) + "\n", encoding="utf-8")


def export_sounds(names):
    import wave
    for name in names:
        assets = GameAssets(MODELS[name][0][0])
        out = ROOT / "Assets" / "Audio" / "FO4" / "WeaponPack" / name
        out.mkdir(parents=True, exist_ok=True)
        for cue, relative in SOUND_ROOTS[name].items():
            dest = out / (cue + ".wav")
            if name == "R91" and cue == "Burst":
                archive = Path(r"D:\FalloutRemakeAssets\Mods\Weapons\R91M V1.6-7715-1-6.rar")
                src = WORK / "fallout34" / "R91M-auto3.wav"
                src.parent.mkdir(parents=True, exist_ok=True)
                src.write_bytes(subprocess.check_output(["7z", "e", "-so", str(archive), relative]))
            else:
                src = assets.file(relative if relative.startswith("sound/") else f"sound/fx/wpn/{relative}")
            if name == "TommyGun" and cue == "Fire1":
                # Fallout 4 only records this weapon firing automatically. Keep its final discharge and tail.
                write_native_burst(src, dest, rounds=1, first_marker_is_shot=True)
            elif cue == "Burst":
                rounds = {"R91": 8, "CityKiller": 3}.get(name, 10)
                write_native_burst(src, dest, rounds=rounds, first_marker_is_shot=name in ("R91", "TommyGun"))
            elif src.suffix.lower() == ".xwm":
                subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", str(src), "-c:a", "pcm_s16le", str(dest)], check=True)
            else:
                dest.write_bytes(src.read_bytes())
            with wave.open(str(dest), "rb") as sample:
                print(f"WEAPON_SOUND_EXPORTED {name}/{cue} {relative} {sample.getnframes()} samples", flush=True)


def write_native_burst(source, destination, rounds, first_marker_is_shot=False):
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
    if not 1 <= rounds <= len(markers):
        raise ValueError(f"Cannot assemble {rounds} rounds from {source}")
    with wave.open(str(source), "rb") as sample:
        params = sample.getparams()
        first_shots = sample.readframes(markers[rounds - 1 if first_marker_is_shot else rounds - 2]) if rounds > 1 else b""
        sample.setpos(markers[-1])
        last_shot_and_tail = sample.readframes(sample.getnframes() - markers[-1])
    with wave.open(str(destination), "wb") as sample:
        sample.setparams(params)
        sample.writeframes(first_shots + last_shot_and_tail)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--models", nargs="+", choices=MODELS)
    parser.add_argument("--animations", nargs="+", choices=[name for name, (source, _) in MODELS.items() if source[2]])
    parser.add_argument("--sounds", nargs="+", choices=SOUND_ROOTS)
    parser.add_argument("--second-pack-grips", action="store_true")
    parser.add_argument("--third-pack-grips", action="store_true")
    parser.add_argument("--fourth-pack-grips", action="store_true")
    parser.add_argument("--fifth-pack-grips", action="store_true")
    options = parser.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:])
    for name in options.models or []:
        (source, directory, _), parts = MODELS[name]
        export_model(name, GameAssets(source), directory, parts, ROOT / "Assets" / "Weapons" / "WeaponPack")
    if options.animations:
        pistols = [name for name in options.animations
                   if name not in LONG_GUNS + SECOND_PACK + THIRD_PACK + FOURTH_PACK + FIFTH_PACK]
        long_guns = [name for name in options.animations if name in LONG_GUNS]
        second_pack = [name for name in options.animations if name in SECOND_PACK]
        if pistols:
            export_animations(pistols)
        if long_guns:
            export_animations(long_guns, "LongGuns")
        if second_pack:
            export_animations(SECOND_PACK, "2")
        if any(name in THIRD_PACK for name in options.animations):
            export_animations(THIRD_PACK, "3")
        if any(name in FOURTH_PACK for name in options.animations):
            export_animations(FOURTH_PACK, "4")
        if any(name in FIFTH_PACK for name in options.animations):
            export_animations(FIFTH_PACK, "5")
    if options.sounds:
        export_sounds(options.sounds)
    if options.second_pack_grips:
        export_pack_grips(SECOND_PACK, "2")
    if options.third_pack_grips:
        export_pack_grips(THIRD_PACK, "3")
    if options.fourth_pack_grips:
        export_pack_grips(FOURTH_PACK, "4")
    if options.fifth_pack_grips:
        export_pack_grips(FIFTH_PACK, "5")
