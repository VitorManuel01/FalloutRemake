"""FO4 grenade explosions (plasma, EMP) -> data the Godot scene rebuilds (no Blender).

A FO4 explosion NIF is a particle effect driven by one NiControllerSequence ("SpecialIdle_AreaEffect"): each emitter's
birth rate and on/off state, the emitter nodes' motion, the light's colour/dimmer/radius and the shaders' emissive and
alpha are keyed on that timeline, and the particle systems' own controllers only blend it. This tool reuses the fire
exporter's NIF reader (tools/Export-Fo4FireFx.py) and adds what the explosions need:

  - the sequence (controlled blocks resolved to node, controller, controlled variable and key data);
  - the bool/point3/blend interpolators and their data;
  - NiPSysMeshEmitter and the BSTriShape vertices it emits from (positions and normals, node-local);
  - the extra node kinds (billboard, ordered) so world transforms resolve.

Writes Assets/Effects/Fo4Explosions/fo4_explosion_fx.json and the DDS textures the particle systems use, byte for byte.
Also the effect-shaded meshes (plasma cores, glows and flares; the EMP plane) with vertices, UVs, colours and
triangles, and the EMP's procedural lightning (BSProceduralLightningController rest values; the keyed ones are in the
sequence). The plasma's refraction meshes (lighting shader) are listed under not_rebuilt.

Usage (python 3.12):
  python tools/Export-Fo4ExplosionFx.py [--data "D:/SteamLibrary/steamapps/common/Fallout 4/Data"]
      [--pipeline D:/Dev/FalloutAssetPipeline] [--out Assets/Effects/Fo4Explosions]
"""
from __future__ import annotations

import argparse
import importlib.util
import json
import struct
import sys
from pathlib import Path

_spec = importlib.util.spec_from_file_location("fo4_fire_fx", Path(__file__).with_name("Export-Fo4FireFx.py"))
fx = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(fx)
Reader, Nif = fx.Reader, fx.Nif

EXPLOSION_NIFS = {
    "Plasma": "Meshes/Effects/ExplosionGrenadePlasma.nif",
    "Emp": "Meshes/Effects/ExplosionGrenadeEmp.nif",
}

# BSEffectShaderPropertyFloatController controlled variable (nif.xml EffectShaderControlledVariable).
EFFECT_FLOAT_VARIABLES = {0: "emissive_multiple", 1: "falloff_start_angle", 2: "falloff_stop_angle",
                          3: "falloff_start_opacity", 4: "falloff_stop_opacity", 5: "alpha", 6: "u_offset",
                          7: "u_scale", 8: "v_offset", 9: "v_scale"}


def bool_interp(n, r):
    return {"value": r.u8(), "data": r.i32()}


def point3_interp(n, r):
    return {"value": r.vec(3), "data": r.i32()}


def bool_data(n, r):
    count = r.u32()
    if count == 0: return {"interpolation": 0, "keys": []}
    kind = r.u32()
    keys = []
    for _ in range(count):
        key = {"time": r.f32(), "value": r.u8()}
        if kind == 3: key["tbc"] = r.vec(3)
        elif kind not in (1, 5): raise ValueError(f"bool key type {kind}")
        keys.append(key)
    return {"interpolation": kind, "keys": keys}


def pos_data(n, r):
    return fx.key_group(r, 3)


def blend_interp(width):
    def parse(n, r):
        d = {"flags": r.u8()}
        size = r.u8()
        d["weight_threshold"] = r.f32()
        if not d["flags"] & 1:  # not manager-controlled: the blend state follows
            r.u8(); r.u8(); r.u8(); r.u8()  # interp count, single index, high / next high priority
            r.f32(); r.f32(); r.f32(); r.f32()  # single time, high / next high weights sum, high ease spinner
            d["items"] = []
            for _ in range(size):
                d["items"].append({"interpolator": r.i32(), "weight": r.f32(), "normalized_weight": r.f32(),
                                   "priority": r.u8(), "ease_spinner": r.f32()})
        d["value"] = r.u8() if width == 0 else (r.f32() if width == 1 else r.vec(3))
        return d
    return parse


def controller_sequence(n, r):
    d = {"name": n.string(r)}
    count = r.u32(); r.u32()  # array grow by
    blocks = []
    for _ in range(count):
        blocks.append({"interpolator": r.i32(), "controller": r.i32(), "priority": r.u8(), "node": n.string(r),
                       "property_type": n.string(r), "controller_type": n.string(r), "controller_id": n.string(r),
                       "interpolator_id": n.string(r)})
    d["blocks"] = blocks
    d["weight"], d["text_keys"], d["cycle_type"] = r.f32(), r.i32(), r.u32()
    d["frequency"], d["start_time"], d["stop_time"] = r.f32(), r.f32(), r.f32()
    d["manager"] = r.i32(); d["accum_root"] = n.string(r)
    d["anim_note_arrays"] = [r.i32() for _ in range(r.u16())]
    return d


def controller_manager(n, r):
    d = fx.time_controller(n, r)
    d["cumulative"] = bool(r.u8())
    d["sequences"] = [r.i32() for _ in range(r.u32())]
    d["object_palette"] = r.i32()
    return d


def multi_target_transform(n, r):
    d = fx.time_controller(n, r); d["extra_targets"] = [r.i32() for _ in range(r.u16())]; return d


def light_color_ctlr(n, r):
    d = fx.single_interp_ctlr(n, r); d["target_color"] = r.u16(); return d


def billboard_node(n, r):
    d = fx.ninode(n, r); d["billboard_mode"] = r.u16(); return d


def ordered_node(n, r):
    d = fx.ninode(n, r); d["alpha_sort_bound"] = r.vec(4); d["static_bound"] = bool(r.u8()); return d


def mesh_emitter(n, r):
    d = fx.emitter(n, r)
    d["emitter_meshes"] = [r.i32() for _ in range(r.u32())]
    d["initial_velocity_type"] = r.u32()  # 0 vertex normals, 1 face normals, 2 emission axis
    d["emission_type"] = r.u32()  # 0 vertices, 1 face centre, 2 edge centre, 3 face surface, 4 edge surface
    d["emission_axis"] = r.vec(3)
    return d


def half(r):
    return round(struct.unpack("<e", r.raw(2))[0], 6)


def tri_shape(n, r):
    """BSTriShape (BS 130): node fields, bound, refs, the packed vertex buffer (positions and normals kept)."""
    d = fx.avobject(n, r)
    d["bound"] = r.vec(4)
    d["skin"], d["shader"], d["alpha"] = r.i32(), r.i32(), r.i32()
    desc = struct.unpack("<Q", r.raw(8))[0]
    ntris, nverts, size = r.u32(), r.u16(), r.u32()
    stride = (desc & 0xF) * 4
    attrs = (desc >> 44) & 0xFFF
    normal_offset = ((desc >> 16) & 0xF) * 4
    uv_offset = ((desc >> 8) & 0xF) * 4
    color_offset = ((desc >> 24) & 0xF) * 4
    full = bool(attrs & 0x400)
    d["vertex_attributes"] = attrs
    points, normals, uvs, colors = [], [], [], []
    if size:
        for _ in range(nverts):
            v = Reader(r.b, r.o)
            points.append(v.vec(3) if full else [half(v), half(v), half(v)])
            if attrs & 0x2:
                u = Reader(r.b, r.o + uv_offset); uvs.append([half(u), half(u)])
            if attrs & 0x8:
                nr = Reader(r.b, r.o + normal_offset)
                normals.append([round(nr.u8() / 255 * 2 - 1, 4) for _ in range(3)])
            if attrs & 0x20:
                cr = Reader(r.b, r.o + color_offset)
                colors.append([round(cr.u8() / 255, 4) for _ in range(4)])
            r.o += stride
        d["triangles"] = [[r.u16(), r.u16(), r.u16()] for _ in range(ntris)]
    d["points"], d["normals"], d["uvs"], d["colors"] = points, normals, uvs, colors
    return d


def lightning_ctlr(n, r):
    """BSProceduralLightningController (BS 130): the keyed values come from the sequence; these are the rest values."""
    d = fx.time_controller(n, r)
    names = ("generation", "mutation", "subdivision", "num_branches", "num_branches_variation", "length",
             "length_variation", "width", "arc_offset")
    d["interpolators"] = {k: r.i32() for k in names}
    d["subdivisions"], d["num_branches"], d["num_branches_variation"] = r.u16(), r.u16(), r.u16()
    d["length"], d["length_variation"], d["width"], d["child_width_mult"], d["arc_offset"] = r.f32(), r.f32(), r.f32(), r.f32(), r.f32()
    d["fade_main_bolt"], d["fade_child_bolts"], d["animate_arc_offset"] = bool(r.u8()), bool(r.u8()), bool(r.u8())
    d["shader"] = r.i32()
    return d


def position_data(n, r):
    """BSPositionData: half floats. On the emitter shapes (whose BSTriShape stores no vertex buffer) they read as xyz
    triplets on the shape's surface, poles repeated; a trailing remainder that is not a whole triplet is dropped."""
    d = {"name": n.string(r)}
    d["values"] = [half(r) for _ in range(r.u32())]
    return d


EXTRA_PARSERS = {
    "NiBoolInterpolator": bool_interp, "NiBoolTimelineInterpolator": bool_interp, "NiBoolData": bool_data,
    "NiPoint3Interpolator": point3_interp, "NiPosData": pos_data,
    "NiBlendBoolInterpolator": blend_interp(0), "NiBlendFloatInterpolator": blend_interp(1),
    "NiBlendPoint3Interpolator": blend_interp(3),
    "NiControllerSequence": controller_sequence, "NiControllerManager": controller_manager,
    "NiMultiTargetTransformController": multi_target_transform,
    "NiVisController": fx.single_interp_ctlr, "NiLightRadiusController": fx.single_interp_ctlr,
    "NiLightColorController": light_color_ctlr,
    "NiPSysGravityStrengthCtlr": fx.modifier_ctlr, "NiPSysEmitterInitialRadiusCtlr": fx.modifier_ctlr,
    "NiBillboardNode": billboard_node, "BSOrderedNode": ordered_node,
    "NiPSysMeshEmitter": mesh_emitter, "BSTriShape": tri_shape, "BSPositionData": position_data,
    "BSProceduralLightningController": lightning_ctlr,
}
fx.PARSERS.update(EXTRA_PARSERS)

NODE_TYPES = ("NiNode", "BSMasterParticleSystem", "NiParticleSystem", "NiPointLight", "NiBillboardNode", "BSOrderedNode", "BSTriShape")
EMITTER_TYPES = ("NiPSysCylinderEmitter", "NiPSysSphereEmitter", "NiPSysBoxEmitter", "NiPSysMeshEmitter")


def keyed(blocks: list[dict], interp_index: int) -> dict:
    """An interpolator as {kind, value, keys?}: the constant it holds and, when it has data, its key group."""
    if interp_index < 0: return {"kind": "none"}
    interp = blocks[interp_index]
    t = interp["type"]
    kind = {"NiFloatInterpolator": "float", "NiBoolInterpolator": "bool", "NiBoolTimelineInterpolator": "bool",
            "NiPoint3Interpolator": "point3", "NiTransformInterpolator": "transform"}.get(t)
    if kind is None: raise ValueError(f"sequence interpolator {t}")
    out = {"kind": kind}
    if kind == "transform":
        out["rest"] = {k: interp[k] for k in ("translation", "rotation", "scale")}
        if interp["data"] >= 0:
            data = blocks[interp["data"]]
            out.update({k: data[k] for k in ("rotation_xyz", "translations", "scales") if k in data})
        return out
    out["value"] = interp["value"]
    if interp["data"] >= 0:
        data = blocks[interp["data"]]
        out["interpolation"], out["keys"] = data["interpolation"], data["keys"]
    return out


def emitter_mesh(blocks: list[dict], mesh: dict) -> dict:
    """The points a mesh emitter emits from, node-local. With a vertex buffer: its vertices and normals. Without one
    (FO4's emitter shapes): the BSPositionData points, deduplicated, with normals pointing out from the shape's bound
    centre (inferred: every such shape in these NIFs is a sphere or a cap of one about that centre)."""
    if mesh["points"]:
        return {"node": mesh["index"], "name": mesh["name"], "points": mesh["points"], "normals": mesh["normals"], "normals_source": "vertex"}
    pos = next((blocks[e] for e in mesh["extra"] if blocks[e]["type"] == "BSPositionData"), None)
    if pos is None: raise ValueError(f"emitter mesh {mesh['name']} has neither vertices nor BSPositionData")
    v = pos["values"]
    seen, points = set(), []
    for i in range(0, len(v) - len(v) % 3, 3):
        p = (v[i], v[i + 1], v[i + 2])
        key = tuple(round(c, 2) for c in p)
        if key in seen: continue
        seen.add(key); points.append(list(p))
    c = mesh["bound"][:3]
    normals = []
    for p in points:
        d = [p[0] - c[0], p[1] - c[1], p[2] - c[2]]
        length = max((d[0] ** 2 + d[1] ** 2 + d[2] ** 2) ** 0.5, 1e-6)
        normals.append([round(x / length, 4) for x in d])
    return {"node": mesh["index"], "name": mesh["name"], "points": points, "normals": normals, "normals_source": "radial from bound centre",
            "bound": mesh["bound"]}


def describe(nif: Nif) -> dict:
    blocks = [nif.parse(i) for i in range(len(nif.blocks))]
    by_name = {b["name"]: b for b in blocks if "name" in b and b["type"] in NODE_TYPES}

    seq = next(b for b in blocks if b["type"] == "NiControllerSequence")
    timeline = []
    for cb in seq["blocks"]:
        entry = {k: cb[k] for k in ("node", "controller_type", "controller_id", "interpolator_id", "property_type")}
        if cb["controller_type"] == "BSEffectShaderPropertyFloatController":
            entry["variable"] = EFFECT_FLOAT_VARIABLES.get(int(cb["controller_id"]), cb["controller_id"])
        elif cb["controller_type"] == "BSEffectShaderPropertyColorController":
            entry["variable"] = "emissive_color"
        entry.update(keyed(blocks, cb["interpolator"]))
        timeline.append(entry)

    systems = []
    for b in blocks:
        if b["type"] != "NiParticleSystem": continue
        mods = [dict(blocks[m]) for m in b["modifiers"]]
        for m in mods:
            if m["type"] == "NiPSysMeshEmitter":
                m["meshes"] = []
                for mi in m["emitter_meshes"]:
                    m["meshes"].append(emitter_mesh(blocks, blocks[mi]))
        shader = blocks[b["shader"]] if b["shader"] >= 0 else None
        systems.append({
            "name": b["name"], "world_space": b["world_space"], "transform": {k: b[k] for k in ("translation", "rotation", "scale")},
            "birth_rate": None, "shader": shader, "shader_controllers": [],
            "alpha": blocks[b["alpha"]] if b["alpha"] >= 0 else None, "modifiers": mods,
            "data": blocks[b["data"]] if b["data"] >= 0 else None,
        })

    nodes = {b["index"]: {"name": b["name"], "type": b["type"], "translation": b["translation"], "rotation": b["rotation"],
                          "scale": b["scale"], "children": b.get("children", []) + b.get("particle_systems", []),
                          **({"billboard_mode": b["billboard_mode"]} if "billboard_mode" in b else {})}
             for b in blocks if b["type"] in NODE_TYPES}

    lights = []
    for b in blocks:
        if b["type"] != "NiPointLight": continue
        lights.append({k: b[k] for k in ("name", "dimmer", "ambient", "diffuse", "specular", "attenuation", "translation")})

    # The shaded meshes (not emitter sources): effect-shader ones are rebuilt; the refraction ones (lighting shader) not.
    emitter_sources = {mi for s in systems for m in s["modifiers"] if m["type"] == "NiPSysMeshEmitter" for mi in m["emitter_meshes"]}
    meshes, skipped = [], []
    for b in blocks:
        if b["type"] != "BSTriShape" or b["index"] in emitter_sources or not b["points"]: continue
        shader = blocks[b["shader"]] if b["shader"] >= 0 else {}
        if shader.get("type") != "BSEffectShaderProperty":
            skipped.append({"node": b["index"], "name": b["name"], "vertices": len(b["points"]), "shader": shader.get("type")})
            continue
        meshes.append({"node": b["index"], "name": b["name"], "points": b["points"], "normals": b["normals"], "uvs": b["uvs"],
                       "colors": b["colors"], "triangles": b["triangles"], "shader": shader,
                       "alpha": blocks[b["alpha"]] if b["alpha"] >= 0 else None})
    # Procedural lightning: the controller on a node whose child shape (no vertices) carries the bolt's shader.
    lightning = []
    for b in blocks:
        if b["type"] != "BSProceduralLightningController": continue
        target = blocks[b["target"]]
        shape = next((blocks[c] for c in target.get("children", []) if c >= 0 and blocks[c]["type"] == "BSTriShape"), None)
        lightning.append({"node": target["index"], "name": target["name"], "shape": shape["name"] if shape else None,
                          **{k: b[k] for k in ("start_time", "stop_time", "subdivisions", "num_branches", "num_branches_variation",
                                               "length", "length_variation", "width", "child_width_mult", "arc_offset",
                                               "fade_main_bolt", "fade_child_bolts", "animate_arc_offset")},
                          "shader": blocks[b["shader"]] if b["shader"] >= 0 else None,
                          "alpha": blocks[shape["alpha"]] if shape and shape["alpha"] >= 0 else None})

    return {"systems": systems, "lights": lights, "node_motion": [], "nodes": nodes,
            "sequence": {"name": seq["name"], "cycle_type": seq["cycle_type"], "frequency": seq["frequency"],
                         "start_time": seq["start_time"], "stop_time": seq["stop_time"], "blocks": timeline},
            "meshes": meshes, "lightning": lightning, "not_rebuilt": {"meshes": skipped}}


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--data", default=r"D:/SteamLibrary/steamapps/common/Fallout 4/Data")
    ap.add_argument("--pipeline", default=r"D:/Dev/FalloutAssetPipeline")
    ap.add_argument("--out", default="Assets/Effects/Fo4Explosions")
    ap.add_argument("--dry-run", action="store_true", help="parse and print, write nothing")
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

    out = Path(a.out)
    result = {"source": "Fallout 4 (BA2), parsed by tools/Export-Fo4ExplosionFx.py", "units": "FO4 units (1 unit = 1.4285 cm)", "effects": {}}
    textures: set[str] = set()
    for key, path in EXPLOSION_NIFS.items():
        spec = describe(Nif(read(path)))
        result["effects"][key] = spec
        textures |= fx.textures_of(spec)
        for shaded in spec["meshes"] + spec["lightning"]:
            for k in ("source_texture", "greyscale_texture"):
                if (shaded["shader"] or {}).get(k): textures.add(shaded["shader"][k])
        print(f"{key}: {len(spec['systems'])} particle systems, {len(spec['meshes'])} meshes, {len(spec['lightning'])} lightning bolts, "
              f"{len(spec['lights'])} lights, {len(spec['sequence']['blocks'])} sequence blocks, {len(spec['not_rebuilt']['meshes'])} meshes not rebuilt")
    result["textures"] = {}
    if not a.dry_run: out.mkdir(parents=True, exist_ok=True)
    for tex in sorted(textures):
        raw = read(tex if tex.lower().startswith("textures") else "textures\\" + tex)
        name = Path(tex.replace("\\", "/")).name
        info = fx.dds_info(raw)
        result["textures"][tex] = {"file": name, **info}
        print(f"  {tex} -> {name} {info}")
        if not a.dry_run: (out / name).write_bytes(raw)
    if not a.dry_run:
        (out / "fo4_explosion_fx.json").write_text(json.dumps(result, indent=1), encoding="utf-8")
    return 0


if __name__ == "__main__":
    sys.exit(main())
