"""FO4 fire effects -> data the Godot scene rebuilds (no Blender).

A FO4 fire is not a mesh: the campfire mesh carries an AddOnNode, whose ADDN record in Fallout4.esm names a particle NIF
(index 5 -> Effects\\MPSFireMed01.nif, 4 -> MPSFireSmall01.nif, 6 -> MPSSmokeFireMed01.nif), and a light NIF flickers.
Those particle systems (emitters, modifiers, effect shader) and the light curves do not survive a glTF export, so this
tool reads them from the NIFs as they are and writes:

  Assets/Effects/Fo4Fire/fo4_fire_fx.json   every particle system, its emitter, birth rate, modifiers, shader and
                                            alpha flags, node transforms (FO4 units), and the flicker light curves;
  Assets/Effects/Fo4Fire/*.dds              the source and palette (greyscale-to-palette) textures they use, byte for
                                            byte (Godot loads DDS directly).

Usage (python 3.12):
  python tools/Export-Fo4FireFx.py [--data "D:/SteamLibrary/steamapps/common/Fallout 4/Data"]
      [--pipeline D:/Dev/FalloutAssetPipeline] [--out Assets/Effects/Fo4Fire]

Block layouts follow NifSkope's nif.xml for 20.2.0.7 / BS 130; every block parsed must consume exactly its size.
"""
from __future__ import annotations

import argparse
import json
import struct
import sys
from pathlib import Path

PARTICLE_NIFS = {
    "MPSFireMed01": "Meshes/Effects/MPSFireMed01.nif",
    "MPSFireSmall01": "Meshes/Effects/MPSFireSmall01.nif",
    "MPSFireSmall02": "Meshes/Effects/MPSFireSmall02.nif",
    "MPSSmokeFireMed01": "Meshes/Effects/MPSSmokeFireMed01.nif",
    "FireFlickerLight01": "Meshes/Effects/FireFlickerLight01.nif",
    "SmokeStackSmall": "Meshes/Effects/SmokeStackSmall.nif",
    "SmokeStackSmallHalf": "Meshes/Effects/SmokeStackSmallHalf.nif",
    "MPSSwirlingSmoke": "Meshes/Effects/MPSSwirlingSmoke.nif",
}


class Reader:
    def __init__(self, data: bytes, offset: int = 0):
        self.b, self.o = data, offset

    def u8(self): v = self.b[self.o]; self.o += 1; return v
    def u16(self): v = struct.unpack_from("<H", self.b, self.o)[0]; self.o += 2; return v
    def u32(self): v = struct.unpack_from("<I", self.b, self.o)[0]; self.o += 4; return v
    def i32(self): v = struct.unpack_from("<i", self.b, self.o)[0]; self.o += 4; return v
    def f32(self): v = struct.unpack_from("<f", self.b, self.o)[0]; self.o += 4; return round(v, 6)
    def raw(self, n): v = self.b[self.o:self.o + n]; self.o += n; return v
    def vec(self, n): return [self.f32() for _ in range(n)]
    def export_string(self): n = self.u8(); return self.raw(n).rstrip(b"\0").decode("latin1")
    def sized(self): n = self.u32(); return self.raw(n).decode("latin1")


class Nif:
    def __init__(self, data: bytes):
        r = Reader(data, data.index(b"\n") + 1)
        r.u32(); r.u8(); r.u32(); nblocks = r.u32()
        bsver = r.u32()
        if bsver != 130: raise ValueError(f"BS version {bsver}, expected 130 (FO4)")
        r.export_string(); r.export_string(); r.export_string(); r.export_string()
        types = [r.sized() for _ in range(r.u16())]
        index = [r.u16() & 0x7FFF for _ in range(nblocks)]
        sizes = [r.u32() for _ in range(nblocks)]
        nstr = r.u32(); r.u32()
        self.strings = [r.sized() for _ in range(nstr)]
        for _ in range(r.u32()): r.u32()
        self.data = data
        self.blocks: list[tuple[str, int, int]] = []
        o = r.o
        for i in range(nblocks):
            self.blocks.append((types[index[i]], o, sizes[i])); o += sizes[i]

    def string(self, r: Reader):
        i = r.i32()
        return self.strings[i] if 0 <= i < len(self.strings) else None

    def parse(self, i: int) -> dict:
        kind, offset, size = self.blocks[i]
        r = Reader(self.data, offset)
        fn = PARSERS.get(kind)
        out = {"index": i, "type": kind}
        if fn is None:
            out["unparsed"] = True
            return out
        out.update(fn(self, r))
        if r.o - offset != size:
            raise ValueError(f"block {i} {kind}: parsed {r.o - offset} of {size} bytes")
        return out


def net(n: Nif, r: Reader) -> dict:
    name = n.string(r)
    extra = [r.i32() for _ in range(r.u32())]
    return {"name": name, "extra": extra, "controller": r.i32()}


def avobject(n: Nif, r: Reader) -> dict:
    d = net(n, r)
    d["flags"] = r.u32()
    d["translation"] = r.vec(3)
    d["rotation"] = r.vec(9)  # row-major 3x3
    d["scale"] = r.f32()
    d["collision"] = r.i32()
    return d


def ninode(n, r):
    d = avobject(n, r)
    d["children"] = [r.i32() for _ in range(r.u32())]
    return d


def master_ps(n, r):
    d = ninode(n, r)
    d["max_emitter_objects"] = r.u16()
    d["particle_systems"] = [r.i32() for _ in range(r.u32())]
    return d


def particle_system(n, r):
    d = avobject(n, r)
    d["bound"] = r.vec(4)
    d["skin"] = r.i32()
    d["shader"] = r.i32()
    d["alpha"] = r.i32()
    d["vertex_desc"] = r.raw(8).hex()
    d["far_begin"], d["far_end"], d["near_begin"], d["near_end"] = r.u16(), r.u16(), r.u16(), r.u16()
    d["data"] = r.i32()
    d["world_space"] = bool(r.u8())
    d["modifiers"] = [r.i32() for _ in range(r.u32())]
    return d


def effect_shader(n, r):
    d = net(n, r)
    d["flags1"], d["flags2"] = r.u32(), r.u32()
    d["uv_offset"], d["uv_scale"] = r.vec(2), r.vec(2)
    d["source_texture"] = r.sized()
    d["texture_clamp_mode"], d["lighting_influence"], d["env_map_min_lod"], _ = r.u8(), r.u8(), r.u8(), r.u8()
    d["falloff_start_angle"], d["falloff_stop_angle"] = r.f32(), r.f32()
    d["falloff_start_opacity"], d["falloff_stop_opacity"] = r.f32(), r.f32()
    d["emissive_color"] = r.vec(4)
    d["emissive_multiple"] = r.f32()
    d["soft_falloff_depth"] = r.f32()
    d["greyscale_texture"] = r.sized()
    d["env_map_texture"], d["normal_texture"], d["env_mask_texture"] = r.sized(), r.sized(), r.sized()
    d["env_map_scale"] = r.f32()
    return d


def alpha_property(n, r):
    d = net(n, r)
    d["flags"] = r.u16()
    d["threshold"] = r.u8()
    return d


def modifier(n, r) -> dict:
    return {"name": n.string(r), "order": r.u32(), "target": r.i32(), "active": bool(r.u8())}


def emitter(n, r) -> dict:
    d = modifier(n, r)
    for k in ("speed", "speed_variation", "declination", "declination_variation", "planar_angle", "planar_angle_variation"):
        d[k] = r.f32()
    d["initial_color"] = r.vec(4)
    d["initial_radius"], d["radius_variation"], d["life_span"], d["life_span_variation"] = r.f32(), r.f32(), r.f32(), r.f32()
    return d


def cylinder_emitter(n, r):
    d = emitter(n, r); d["emitter_object"] = r.i32(); d["radius"], d["height"] = r.f32(), r.f32(); return d


def sphere_emitter(n, r):
    d = emitter(n, r); d["emitter_object"] = r.i32(); d["radius"] = r.f32(); return d


def box_emitter(n, r):
    d = emitter(n, r); d["emitter_object"] = r.i32(); d["width"], d["height"], d["depth"] = r.f32(), r.f32(), r.f32(); return d


def age_death(n, r):
    d = modifier(n, r); d["spawn_on_death"] = bool(r.u8()); d["spawn_modifier"] = r.i32(); return d


def spawn(n, r):
    d = modifier(n, r)
    d["num_spawn_generations"] = r.u16(); d["percentage_spawned"] = r.f32()
    d["min_num_to_spawn"], d["max_num_to_spawn"] = r.u16(), r.u16()
    d["spawn_speed_variation"], d["spawn_dir_variation"], d["life_span"], d["life_span_variation"] = r.f32(), r.f32(), r.f32(), r.f32()
    return d


def simple_color(n, r):
    d = modifier(n, r)
    for k in ("fade_in_percent", "fade_out_percent", "color1_end_percent", "color1_start_percent", "color2_end_percent", "color2_start_percent"):
        d[k] = r.f32()
    d["colors"] = [r.vec(4) for _ in range(3)]
    return d


def subtex(n, r):
    d = modifier(n, r)
    for k in ("start_frame", "start_frame_fudge", "end_frame", "loop_start_frame", "loop_start_frame_fudge", "frame_count", "frame_count_fudge"):
        d[k] = r.f32()
    return d


def scale_mod(n, r):
    d = modifier(n, r); d["scales"] = [r.f32() for _ in range(r.u32())]; return d


def gravity(n, r):
    d = modifier(n, r)
    d["gravity_object"] = r.i32(); d["axis"] = r.vec(3)
    d["decay"], d["strength"] = r.f32(), r.f32()
    d["force_type"] = r.u32()  # 0 planar, 1 spherical
    d["turbulence"], d["turbulence_scale"] = r.f32(), r.f32()
    d["world_aligned"] = bool(r.u8())
    return d


def drag(n, r):
    d = modifier(n, r)
    d["drag_object"] = r.i32(); d["axis"] = r.vec(3)
    d["percentage"], d["range"], d["range_falloff"] = r.f32(), r.f32(), r.f32()
    return d


def rotation_mod(n, r):
    d = modifier(n, r)
    d["rotation_speed"], d["rotation_speed_variation"] = r.f32(), r.f32()
    d["rotation_angle"], d["rotation_angle_variation"] = r.f32(), r.f32()
    d["random_rot_speed_sign"], d["random_axis"] = bool(r.u8()), bool(r.u8())
    d["axis"] = r.vec(3)
    return d


def wind(n, r):
    d = modifier(n, r); d["strength"] = r.f32(); return d


def lod_mod(n, r):
    d = modifier(n, r)
    d["lod_begin_distance"], d["lod_end_distance"], d["end_emit_scale"], d["end_size"] = r.f32(), r.f32(), r.f32(), r.f32()
    return d


def plain_modifier(n, r):
    return modifier(n, r)


def bound_update(n, r):
    d = modifier(n, r); d["update_skip"] = r.u16(); return d


def time_controller(n, r) -> dict:
    return {"next": r.i32(), "flags": r.u16(), "frequency": r.f32(), "phase": r.f32(),
            "start_time": r.f32(), "stop_time": r.f32(), "target": r.i32()}


def single_interp_ctlr(n, r):
    d = time_controller(n, r); d["interpolator"] = r.i32(); return d


def modifier_ctlr(n, r):
    d = single_interp_ctlr(n, r); d["modifier_name"] = n.string(r); return d


def multi_target_emitter_ctlr(n, r):
    d = modifier_ctlr(n, r)
    d["visibility_interpolator"] = r.i32()
    d["max_emitters"] = r.u16(); d["master_particle_system"] = r.i32()
    return d


def emitter_ctlr(n, r):
    d = modifier_ctlr(n, r); d["visibility_interpolator"] = r.i32(); return d


def effect_float_ctlr(n, r):
    d = single_interp_ctlr(n, r); d["controlled_variable"] = r.u32(); return d


def float_interp(n, r):
    return {"value": r.f32(), "data": r.i32()}


def key_group(r: Reader, width: int) -> dict:
    count = r.u32()
    if count == 0: return {"interpolation": 0, "keys": []}
    kind = r.u32()
    keys = []
    for _ in range(count):
        t = r.f32(); v = r.vec(width) if width > 1 else r.f32()
        key = {"time": t, "value": v}
        if kind == 2: key["forward"] = r.vec(width) if width > 1 else r.f32(); key["backward"] = r.vec(width) if width > 1 else r.f32()
        elif kind == 3: key["tbc"] = r.vec(3)
        elif kind not in (1, 5): raise ValueError(f"key type {kind}")
        keys.append(key)
    return {"interpolation": kind, "keys": keys}


def float_data(n, r):
    return key_group(r, 1)


def transform_interp(n, r):
    return {"translation": r.vec(3), "rotation": r.vec(4), "scale": r.f32(), "data": r.i32()}


def transform_data(n, r):
    d = {}
    nrot = r.u32()
    if nrot:
        kind = r.u32()
        if kind != 4: raise ValueError(f"rotation key type {kind}")
        d["rotation_xyz"] = [key_group(r, 1) for _ in range(3)]
    d["translations"] = key_group(r, 3)
    d["scales"] = key_group(r, 1)
    return d


def point_light(n, r):
    d = avobject(n, r)
    d["dimmer"] = r.f32()
    d["ambient"], d["diffuse"], d["specular"] = r.vec(3), r.vec(3), r.vec(3)
    d["attenuation"] = r.vec(3)
    return d


def psys_data(n, r):
    """NiPSysData as Bethesda 20.2.0.7 writes it: no per-particle arrays, the subtexture atlas and the aspect setup."""
    d = {"group_id": r.i32(), "max_particles": r.u16()}
    r.u8(); r.u8()  # keep, compress flags
    r.u8(); r.u16(); r.u32(); r.u8()  # has vertices, BS data flags, material CRC, has normals
    d["bound"] = r.vec(4)
    r.u8(); r.u16(); r.i32()  # has vertex colors, consistency, additional data
    d["has_radii"] = bool(r.u8()); r.u16(); d["has_sizes"] = bool(r.u8())
    d["has_rotations"], d["has_rotation_angles"], d["has_rotation_axes"] = bool(r.u8()), bool(r.u8()), bool(r.u8())
    d["has_texture_indices"] = bool(r.u8())
    d["subtexture_offsets"] = [r.vec(4) for _ in range(r.u32())]  # (u, width, v, height)
    d["aspect_ratio"] = r.f32()
    d["aspect_flags"] = r.u16()  # bit 0 velocity orientation, 1 initial rotation from velocity, 8 speed to aspect
    d["speed_to_aspect_aspect2"], d["speed_to_aspect_speed1"], d["speed_to_aspect_speed2"] = r.f32(), r.f32(), r.f32()
    d["has_rotation_speeds"] = bool(r.u8())
    return d


def bsx(n, r):
    return {"name": n.string(r), "value": r.u32()}


def value_node(n, r):
    d = ninode(n, r); d["value"] = r.i32(); d["value_flags"] = r.u8(); return d


PARSERS = {
    "NiNode": ninode, "BSMasterParticleSystem": master_ps, "NiParticleSystem": particle_system,
    "BSEffectShaderProperty": effect_shader, "NiAlphaProperty": alpha_property,
    "NiPSysCylinderEmitter": cylinder_emitter, "NiPSysSphereEmitter": sphere_emitter, "NiPSysBoxEmitter": box_emitter,
    "NiPSysAgeDeathModifier": age_death, "NiPSysSpawnModifier": spawn, "BSPSysSimpleColorModifier": simple_color,
    "BSPSysSubTexModifier": subtex, "BSPSysScaleModifier": scale_mod, "NiPSysGravityModifier": gravity,
    "NiPSysDragModifier": drag, "NiPSysRotationModifier": rotation_mod, "BSWindModifier": wind,
    "BSPSysLODModifier": lod_mod, "NiPSysPositionModifier": plain_modifier, "NiPSysBoundUpdateModifier": bound_update,
    "NiPSysUpdateCtlr": time_controller, "NiPSysModifierActiveCtlr": modifier_ctlr,
    "BSPSysMultiTargetEmitterCtlr": multi_target_emitter_ctlr, "NiPSysEmitterCtlr": emitter_ctlr,
    "BSEffectShaderPropertyFloatController": effect_float_ctlr, "BSEffectShaderPropertyColorController": effect_float_ctlr,
    "NiFloatInterpolator": float_interp, "NiFloatData": float_data,
    "NiTransformController": single_interp_ctlr, "NiTransformInterpolator": transform_interp, "NiTransformData": transform_data,
    "NiPointLight": point_light, "NiLightDimmerController": single_interp_ctlr, "BSXFlags": bsx, "NiPSysData": psys_data, "BSValueNode": value_node,
}
PARSERS = {k: v for k, v in PARSERS.items() if v is not None}


def describe(nif: Nif) -> dict:
    blocks = [nif.parse(i) for i in range(len(nif.blocks))]
    systems = []
    for b in blocks:
        if b["type"] != "NiParticleSystem": continue
        mods = [blocks[m] for m in b["modifiers"]]
        ctlrs, c = [], b["controller"]
        while c >= 0 and "next" in blocks[c]:
            ctlrs.append(blocks[c]); c = blocks[c]["next"]
        birth = next((blocks[x["interpolator"]] for x in ctlrs if x["type"] in ("BSPSysMultiTargetEmitterCtlr", "NiPSysEmitterCtlr")), None)
        shader = blocks[b["shader"]] if b["shader"] >= 0 else None
        shader_ctlrs, c = [], shader["controller"] if shader else -1
        while c >= 0:
            sc = dict(blocks[c]); interp = blocks[sc["interpolator"]]
            sc["interpolator_block"] = interp
            if interp.get("data", -1) >= 0: sc["curve"] = blocks[interp["data"]]
            shader_ctlrs.append(sc); c = sc["next"]
        systems.append({
            "name": b["name"], "world_space": b["world_space"], "transform": {k: b[k] for k in ("translation", "rotation", "scale")},
            "birth_rate": birth["value"] if birth else None, "shader": shader, "shader_controllers": shader_ctlrs,
            "alpha": blocks[b["alpha"]] if b["alpha"] >= 0 else None, "modifiers": mods,
            "data": blocks[b["data"]] if b["data"] >= 0 else None,
        })
    nodes = {b["index"]: {"name": b["name"], "translation": b["translation"], "rotation": b["rotation"], "scale": b["scale"],
                          "children": b.get("children", []) + b.get("particle_systems", [])}
             for b in blocks if b["type"] in ("NiNode", "BSMasterParticleSystem", "NiParticleSystem", "NiPointLight")}
    lights = []
    for b in blocks:
        if b["type"] != "NiPointLight": continue
        light = {k: b[k] for k in ("name", "dimmer", "ambient", "diffuse", "specular", "attenuation", "translation")}
        c = b["controller"]
        while c >= 0:
            ctl = blocks[c]; interp = blocks[ctl["interpolator"]]
            if ctl["type"] == "NiLightDimmerController" and interp["data"] >= 0:
                light["dimmer_curve"] = {"controller": {k: ctl[k] for k in ("frequency", "phase", "start_time", "stop_time", "flags")},
                                         **blocks[interp["data"]]}
            c = ctl["next"]
        lights.append(light)
    # Transform controllers on nodes (the light's parent jitters).
    node_motion = []
    for b in blocks:
        if b["type"] == "NiNode" and b["controller"] >= 0 and blocks[b["controller"]]["type"] == "NiTransformController":
            ctl = blocks[b["controller"]]; interp = blocks[ctl["interpolator"]]
            node_motion.append({"node": b["name"], "controller": {k: ctl[k] for k in ("frequency", "phase", "start_time", "stop_time", "flags")},
                                "rest": {k: interp[k] for k in ("translation", "rotation", "scale")},
                                **(blocks[interp["data"]] if interp["data"] >= 0 else {})})
    return {"systems": systems, "lights": lights, "node_motion": node_motion, "nodes": nodes}


def textures_of(spec: dict) -> set[str]:
    out = set()
    for s in spec["systems"]:
        sh = s["shader"] or {}
        for k in ("source_texture", "greyscale_texture"):
            if sh.get(k): out.add(sh[k])
    return out


def dds_info(raw: bytes) -> dict:
    """Size and pixel format of a DDS (legacy FourCC or DX10 DXGI format)."""
    if raw[:4] != b"DDS ": raise ValueError("not a DDS")
    height, width = struct.unpack_from("<II", raw, 12)
    mips = struct.unpack_from("<I", raw, 28)[0]
    fourcc = raw[84:88]
    fmt = fourcc.decode("latin1") if any(fourcc) else "uncompressed"
    if fourcc == b"DX10": fmt = f"DXGI {struct.unpack_from('<I', raw, 128)[0]}"
    return {"size": [width, height], "mips": mips, "format": fmt}


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--data", default=r"D:/SteamLibrary/steamapps/common/Fallout 4/Data")
    ap.add_argument("--pipeline", default=r"D:/Dev/FalloutAssetPipeline")
    ap.add_argument("--out", default="Assets/Effects/Fo4Fire")
    a = ap.parse_args()
    sys.path.insert(0, a.pipeline)
    from src.archive.ba2_extractor import read_ba2_index, extract_ba2_entry_bytes  # type: ignore

    data = Path(a.data)
    index = {}
    for pattern in ("Fallout4 - Meshes.ba2", "Fallout4 - Textures*.ba2"):
        for archive in sorted(data.glob(pattern)):
            for e in read_ba2_index(archive).values():
                index[e.original_name.replace("/", "\\").lower()] = e

    def read(path: str) -> bytes:
        e = index.get(path.replace("/", "\\").lower())
        if e is None: raise FileNotFoundError(path)
        return extract_ba2_entry_bytes(e)

    out = Path(a.out); out.mkdir(parents=True, exist_ok=True)
    result, textures = {"source": "Fallout 4 (BA2), parsed by tools/Export-Fo4FireFx.py", "units": "FO4 units (1 unit = 1.4285 cm)", "effects": {}}, set()
    for key, path in PARTICLE_NIFS.items():
        spec = describe(Nif(read(path)))
        result["effects"][key] = spec
        textures |= textures_of(spec)
        print(f"{key}: {len(spec['systems'])} particle systems, {len(spec['lights'])} lights")
    result["textures"] = {}
    for tex in sorted(textures):
        raw = read(tex if tex.lower().startswith("textures") else "textures\\" + tex)
        name = Path(tex.replace("\\", "/")).name
        (out / name).write_bytes(raw)
        info = dds_info(raw)
        result["textures"][tex] = {"file": name, **info}
        print(f"  {tex} -> {name} {info}")
    (out / "fo4_fire_fx.json").write_text(json.dumps(result, indent=1), encoding="utf-8")
    return 0


if __name__ == "__main__":
    sys.exit(main())
