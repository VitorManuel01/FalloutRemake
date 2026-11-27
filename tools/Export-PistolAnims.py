"""Build the local 10 mm animation library from the installed Fallout 4 BA2.

Run with Python and --extract --copy-model, then with Blender --background
--python tools/Export-PistolAnims.py -- --blender. Source assets are read-only.
"""
import importlib.util
from pathlib import Path
from shutil import copy2
import sys


def main() -> None:
    sys.dont_write_bytecode = True
    spec = importlib.util.spec_from_file_location(
        "fo4_clip_export", Path(__file__).with_name("Export-UnarmedKickAnims.py"))
    exporter = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(exporter)
    exporter.WORK_DIR = exporter.PROJECT_ROOT / ".local" / "pistol-animation-export"
    exporter.ANIM_EXTRACT_DIR = exporter.WORK_DIR / "Animations"
    exporter.OUT_GLB = exporter.PROJECT_ROOT / "Assets" / "Characters" / "Pistol_FO4_Anims.glb"
    exporter.OUT_JSON = exporter.OUT_GLB.with_suffix(".animlib.json")
    if "--copy-model" in sys.argv:
        sys.argv.remove("--copy-model")
        source = Path(r"D:\FalloutRemakeAssets\ProjectMojave\Props\Decor")
        destination = exporter.PROJECT_ROOT / "Assets" / "Weapons" / "Pistol10mm"
        destination.mkdir(parents=True, exist_ok=True)
        for name in ("10mmpistol.glb", "10mmstandardmag.glb"):
            target = destination / name
            if not target.exists():
                copy2(source / name, target)
    clips = (
        ("Pistol_Draw", "Pistol/Player/WPNEquip.hkx"),
        ("Pistol_Holster", "Pistol/Player/WPNUnEquip.hkx"),
        ("Pistol_Ready", "Pistol/Player/WPNIdleReady.hkx"),
        ("Pistol_Aim", "Pistol/Player/WPNIdleSighted.hkx"),
        ("Pistol_Walk", "Pistol/Player/WPNWalkForwardReady.hkx"),
        ("Pistol_Reload", "Pistol10mm/Player/WPNReload.hkx"),
    )
    exporter.CLIPS_SPEC = [
        (clip, "Weapon/" + path, "FO4_" + clip, 0.0, None) for clip, path in clips
    ]
    exporter.main()


if __name__ == "__main__":
    main()
