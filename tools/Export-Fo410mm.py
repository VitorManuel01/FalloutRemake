"""Extract the stock Fallout 4 10 mm model and its unmodified PCM sounds.

Run with Python --audio, and with Blender --background --factory-startup
--python tools/Export-Fo410mm.py -- --model. All game archives are read-only.
"""
import argparse
from pathlib import Path
import sys
import wave

sys.dont_write_bytecode = True
ROOT = Path(__file__).resolve().parents[1]
PIPELINE = Path(r"D:\Dev\FalloutAssetPipeline")
DATA = Path(r"D:\SteamLibrary\steamapps\common\Fallout 4\Data")
PYNIFLY = Path(r"C:\Users\VITOR\AppData\Roaming\Blender Foundation\Blender\5.2\scripts\addons\io_scene_nifly")
WORK = ROOT / ".local" / "fo4-10mm-native"
MODEL = ROOT / "Assets" / "Weapons" / "Pistol10mm" / "FO4_10mm.glb"
AUDIO = ROOT / "Assets" / "Audio" / "FO4" / "Pistol10mm"
SOUNDS = (
    "WPN_Pistol10mm_Fire_2D.wav", "WPN_Pistol10mm_Fire_Dry.wav",
    "WPN_Pistol10mm_EquipUp_01.wav", "WPN_Pistol10mm_EquipDown_01.wav",
    "Reload/WPN_Pistol10mm_Reload_MagOut_01.wav", "Reload/WPN_Pistol10mm_Reload_MagIn_01.wav",
    "Reload/WPN_Pistol10mm_Reload_BoltClose_01.wav",
)

sys.path.insert(0, str(PIPELINE))
from src.archive.ba2_extractor import extract_ba2_entry_bytes, read_ba2_index


def export_audio():
    index = read_ba2_index(DATA / "Fallout4 - Sounds.ba2")
    AUDIO.mkdir(parents=True, exist_ok=True)
    for name in SOUNDS:
        entry = index["sound/fx/wpn/pistol10mm/" + name.lower()]
        destination = AUDIO / Path(name).name
        destination.write_bytes(extract_ba2_entry_bytes(entry))
        with wave.open(str(destination), "rb") as sample:
            print(entry.original_name, sample.getframerate(), sample.getnchannels(), sample.getnframes(), flush=True)


def export_model():
    import bpy
    from mathutils import Matrix
    from src.blender.worker_convert_nif import _enable_pynifly, _rebuild_material_as_gltf_pbr
    from src.config_loader import PipelineConfig
    from src.discovery.bgsm_parser import parse_material_file
    from src.discovery.nif_scanner import scan_nif
    from src.materials.pbr_converter import build_pbr_material_plan

    # WEAP's default receiver mount and the stock OMOD receiver, pistol grip and standard magazine.
    config = PipelineConfig.load(PIPELINE / "config" / "pipeline_config.json")
    archives = ("Meshes", "Materials", *(f"Textures{i}" for i in range(1, 10)))
    indices = {}

    def extract(path):
        key = path.replace(chr(92), "/").lower().lstrip("/")
        target = WORK / key
        if target.exists():
            return target
        for archive in archives:
            if archive not in indices:
                indices[archive] = read_ba2_index(DATA / f"Fallout4 - {archive}.ba2")
            if key in indices[archive]:
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes(extract_ba2_entry_bytes(indices[archive][key]))
                return target
        raise FileNotFoundError(key)

    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    _enable_pynifly(str(PYNIFLY), str(WORK))
    images = {}

    def import_part(name):
        nif = extract(f"meshes/weapons/10mmpistol/{name}.nif")
        plans = {}
        for shape in scan_nif(nif).shapes:
            material_path = shape.shader_name_normalized or shape.embedded_root_material_normalized
            material = parse_material_file(extract(material_path))
            textures = {slot: str(extract(path)) for slot, path in material.textures_normalized.items() if path}
            plans[shape.name] = build_pbr_material_plan(shape, material, textures, config).to_dict()
        before = set(bpy.data.objects)
        bpy.ops.object.select_all(action="DESELECT")
        bpy.context.view_layer.objects.active = None
        bpy.ops.import_scene.pynifly(filepath=str(nif), rename_bones=False, rename_bones_niftools=False,
            rotate_bones_pretty=False, blender_xf=False, import_animations=False, import_collisions=False)
        bpy.context.view_layer.update()
        imported = {obj.name: obj for obj in bpy.data.objects if obj not in before}
        for obj in imported.values():
            if obj.type != "MESH":
                continue
            plan = plans[obj.get("pynNodeName", obj.name)]
            obj.data.materials.clear()
            material = bpy.data.materials.new(obj.name + "_PBR")
            obj.data.materials.append(material)
            _rebuild_material_as_gltf_pbr(material, plan, str(WORK / "pbr"), config.export_options, images)
        return imported

    def point(part, name):
        return next(obj.matrix_world.copy() for key, obj in part.items() if key.endswith("::" + name))

    mount = import_part("10mmrecieverdummy")
    receiver = import_part("10mmpistol")
    grip = import_part("10mmgrip")
    mag = import_part("10mmmag01")
    receiver_transform = point(mount, "P-Receiver") @ point(receiver, "C-Receiver").inverted()
    grip_transform = receiver_transform @ point(receiver, "P-Grip") @ point(grip, "C-Grip").inverted()
    magazine_seat = receiver_transform @ point(receiver, "P-Mag")
    magazine_transform = magazine_seat @ point(mag, "C-Mag").inverted()

    def marker(name, world):
        node = bpy.data.objects.new(name, None)
        bpy.context.collection.objects.link(node)
        node.matrix_world = world
        return node

    slide = marker("PistolSlide", receiver_transform @ receiver["WeaponBolt"].matrix_world)
    trigger = marker("PistolTrigger", receiver_transform @ receiver["WeaponTrigger"].matrix_world)
    magazine = marker("PistolMagazine", magazine_seat)
    markers = [slide, trigger, magazine,
        marker("PistolMuzzle", receiver_transform @ point(receiver, "P-ProjectileNode")),
        marker("PistolCasing", receiver_transform @ point(receiver, "P-Casing")),
        marker("PistolSight", receiver_transform @ point(receiver, "P-Scope"))]

    def assemble(part, transform, attach):
        meshes = []
        for name, obj in part.items():
            if obj.type != "MESH":
                continue
            pose = transform @ obj.matrix_world
            obj.parent = attach.get(name)
            obj.matrix_parent_inverse = Matrix.Identity(4)
            obj.matrix_world = pose
            meshes.append(obj)
        return meshes

    meshes = assemble(receiver, receiver_transform, {"Pistol10mmBolt:0": slide, "10mmTrigger:0": trigger})
    meshes += assemble(grip, grip_transform, {})
    meshes += assemble(mag, magazine_transform, {"Magazine:0": magazine})
    bpy.ops.object.select_all(action="DESELECT")
    for obj in meshes + markers:
        obj.select_set(True)
    MODEL.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.export_scene.gltf(filepath=str(MODEL), export_format="GLB", use_selection=True, export_yup=True,
        export_animations=False, export_skins=False)
    print(f"FO4_10MM_MODEL_OK {len(meshes)} native meshes; projectile, casing and magazine mounts from NIF", flush=True)


if __name__ == "__main__":
    arguments = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    parser = argparse.ArgumentParser()
    parser.add_argument("--audio", action="store_true")
    parser.add_argument("--model", action="store_true")
    options = parser.parse_args(arguments)
    if options.audio:
        export_audio()
    if options.model:
        export_model()
