"""Optimize, architecturally normalize, and export the custom Temple of Trials Entrance into Assets/Arroyo/Overhaul/.

Reads (never modifies):
  D:\\FalloutRemakeAssets\\Architecture\\Arroyo\\Fallout 2 Temple Of Trials Entrance.glb
Writes:
  Assets/Arroyo/Overhaul/ArroyoTempleEntrance.glb

Coordinate convention of the exported GLB (Godot Y-up, front facing +Z):
  - X = 0.0 : exact architectural symmetry axis (midpoint of Left/Right braziers, doorway & Vault Dweller face)
  - Y = 0.0 : ground base of the temple stairs & tower plinths
  - Z = 0.0 : exact centerline of the Left & Right stone brazier bowls (so placing the node at Fallout 2's
              brazier midpoint locks both braziers, central stairs and doorway directly onto the original hexes)

Usage:
  "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b --factory-startup --python tools/Import-ArroyoTempleEntrance.py
"""
from pathlib import Path
import math
import bpy
from mathutils import Matrix, Vector

SRC_GLB = Path(r"D:\FalloutRemakeAssets\Architecture\Arroyo\Fallout 2 Temple Of Trials Entrance.glb")
OUT_GLB = Path(__file__).resolve().parent.parent / "Assets" / "Arroyo" / "Overhaul" / "ArroyoTempleEntrance.glb"
TARGET_TRIS = 72000
TEX_MAX_SIZE = 2048


def measure_brazier_bowl(pts: list[Vector], side: int, min_y: float) -> tuple[float, float, float, float]:
    """Locate the stone brazier bowl center (x, y, rim_z, inner_z) on left (side=-1) or right (side=+1)."""
    # Outer brazier pedestals are the frontmost elevated features (near min_y, |x| in [0.17, 0.34], z in [0.06, 0.14])
    if side < 0:
        cand = [p for p in pts if -0.35 <= p.x <= -0.17 and p.y <= min_y + 0.085 and 0.065 <= p.z <= 0.14]
    else:
        cand = [p for p in pts if 0.16 <= p.x <= 0.34 and p.y <= min_y + 0.085 and 0.065 <= p.z <= 0.14]
    assert cand, f"Could not locate brazier bowl for side={side}"
    # Top rim ring (top 18% of height in this front pedestal region) isolates the circular bowl cleanly
    max_z = max(p.z for p in cand)
    rim = [p for p in cand if p.z >= max_z - 0.022]
    cx = (min(p.x for p in rim) + max(p.x for p in rim)) * 0.5
    cy = (min(p.y for p in rim) + max(p.y for p in rim)) * 0.5
    # Bowl interior floor height near (cx, cy)
    inner = [p.z for p in cand if (p.x - cx) ** 2 + (p.y - cy) ** 2 <= 0.018 ** 2]
    inner_z = min(inner) if inner else (max_z - 0.016)
    return cx, cy, max_z, inner_z


def tune_weathered_stone_textures() -> None:
    """Downscale 4K Tripo textures to 2K and ensure sun-weathered matte stone roughness (zero plastic sheen)."""
    for img in bpy.data.images:
        w, h = img.size[:]
        if w <= 0 or h <= 0:
            continue
        if max(w, h) > TEX_MAX_SIZE:
            img.scale(TEX_MAX_SIZE, TEX_MAX_SIZE)
            print(f"[temple-entrance] Resized texture {img.name}: {w}x{h} -> {TEX_MAX_SIZE}x{TEX_MAX_SIZE}")

        # Clamp metallic-roughness map so stone reads as authentic weathered Mojave sandstone/masonry
        # glTF ORM/MR packing: G = Roughness, B = Metallic
        name_l = img.name.lower()
        if name_l.endswith("_rm.jpg") or name_l.endswith("_rm.png") or "roughness" in name_l or "_rm" in name_l:
            try:
                import numpy as np  # Blender ships with numpy
                arr = np.empty(len(img.pixels), dtype=np.float32)
                img.pixels.foreach_get(arr)
                arr = arr.reshape((-1, 4))
                r_mean_before = float(arr[:, 1].mean())
                m_mean_before = float(arr[:, 2].mean())
                # Keep subtle mineral variation while ensuring matte stone (roughness 0.76..0.95, metallic 0.0)
                arr[:, 1] = np.clip(arr[:, 1] * 0.35 + 0.62, 0.76, 0.96)
                arr[:, 2] = np.clip(arr[:, 2] * 0.15, 0.0, 0.04)
                img.pixels.foreach_set(arr.ravel())
                img.update()
                print(
                    f"[temple-entrance] Tuned stone MR map {img.name}: "
                    f"roughness {r_mean_before:.2f}->{float(arr[:, 1].mean()):.2f}, "
                    f"metallic {m_mean_before:.2f}->{float(arr[:, 2].mean()):.2f}"
                )
            except Exception as exc:
                print(f"[temple-entrance] Warning tuning MR texture {img.name}: {exc}")
        img.pack()


def main() -> None:
    assert SRC_GLB.exists(), f"Missing source Temple Entrance GLB: {SRC_GLB}"
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=str(SRC_GLB))

    meshes = [o for o in bpy.data.objects if o.type == "MESH" and o.data and len(o.data.vertices) > 0]
    assert meshes, "No mesh objects found in source Temple Entrance GLB"

    bpy.ops.object.select_all(action="DESELECT")
    for o in meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    obj.name = "ArroyoTempleEntrance"

    # Bake world transform into mesh geometry
    m_world = obj.matrix_world.copy()
    obj.parent = None
    obj.matrix_world = Matrix.Identity(4)
    obj.data.transform(m_world)
    obj.data.update()

    # Measure raw bounds and locate Left/Right stone braziers for exact architectural origin
    raw_pts = [v.co.copy() for v in obj.data.vertices]
    min_y_raw = min(p.y for p in raw_pts)
    min_z_raw = min(p.z for p in raw_pts)
    # Shift Z to ground first so measure_brazier_bowl works in grounded coordinates
    grounded_pts = [Vector((p.x, p.y, p.z - min_z_raw)) for p in raw_pts]
    lx, ly, lz_rim, lz_in = measure_brazier_bowl(grounded_pts, side=-1, min_y=min_y_raw)
    rx, ry, rz_rim, rz_in = measure_brazier_bowl(grounded_pts, side=+1, min_y=min_y_raw)

    arch_cx = (lx + rx) * 0.5
    brazier_y = (ly + ry) * 0.5
    brazier_span = rx - lx
    print(f"[temple-entrance] Raw Left Brazier:  x={lx:+.4f}, y={ly:+.4f}, rim_z={lz_rim:.4f}, inner_z={lz_in:.4f}")
    print(f"[temple-entrance] Raw Right Brazier: x={rx:+.4f}, y={ry:+.4f}, rim_z={rz_rim:.4f}, inner_z={rz_in:.4f}")
    print(f"[temple-entrance] Arch centerX={arch_cx:+.4f}, brazierY={brazier_y:+.4f}, brazierSpan={brazier_span:.4f}")

    # Shift mesh so X=0 is exact architectural centerline, Y=0 (Godot Z=0) is exact brazier centerline, Z=0 is ground
    obj.data.transform(Matrix.Translation(Vector((-arch_cx, -brazier_y, -min_z_raw))))
    obj.data.update()

    # Measure normalized landmarks in GODOT coordinates (gx=bx, gy=bz, gz=-by)
    gpts = [Vector((v.co.x, v.co.z, -v.co.y)) for v in obj.data.vertices]
    gmin = Vector((min(p.x for p in gpts), min(p.y for p in gpts), min(p.z for p in gpts)))
    gmax = Vector((max(p.x for p in gpts), max(p.y for p in gpts), max(p.z for p in gpts)))
    gsize = gmax - gmin
    print(f"[temple-entrance] Godot BBox min=({gmin.x:+.4f},{gmin.y:+.4f},{gmin.z:+.4f}) max=({gmax.x:+.4f},{gmax.y:+.4f},{gmax.z:+.4f}) size=({gsize.x:.4f},{gsize.y:.4f},{gsize.z:.4f})")

    # Reference Fallout 2 brazier-to-brazier distance: 13.8564m (16 hex columns * sqrt(3)/2)
    ref_scale = 13.8564 / brazier_span
    print(f"[temple-entrance] Reference world scale (for 13.856m brazier span): S = {ref_scale:.4f}")
    print(f"[temple-entrance] At S={ref_scale:.2f}: width={gsize.x*ref_scale:.2f}m, height={gsize.y*ref_scale:.2f}m, depth={gsize.z*ref_scale:.2f}m")
    print(f"[temple-entrance] Brazier Godot locals (unit): L=({lx-arch_cx:+.4f}, {lz_rim:.4f}, {-(ly-brazier_y):+.4f}) R=({rx-arch_cx:+.4f}, {rz_rim:.4f}, {-(ry-brazier_y):+.4f})")
    print(f"[temple-entrance] Brazier bowls at S={ref_scale:.2f}: rimY={((lz_rim+rz_rim)*0.5)*ref_scale:.2f}m, innerY={((lz_in+rz_in)*0.5)*ref_scale:.2f}m")

    # Measure exact central staircase & doorway profile in Godot coordinates (X near 0)
    print("[temple-entrance] Center Stair/Doorway Profile (Godot Z from front to back):")
    z_steps = 22
    for i in range(z_steps):
        z0 = gmax.z - i * (gsize.z / z_steps)
        z1 = z0 - (gsize.z / z_steps)
        band = [p.y for p in gpts if abs(p.x) < 0.03 and z1 <= p.z <= z0]
        low = [y for y in band if y < 0.15]
        high = [y for y in band if y > 0.17]
        if low or high:
            ly_s = f"{max(low):.4f} ({max(low)*ref_scale:.2f}m)" if low else "none"
            hy_s = f"{min(high):.4f} ({min(high)*ref_scale:.2f}m)" if high else "none"
            zmid = 0.5 * (z0 + z1)
            print(f"  G_Z={zmid:+.4f} ({zmid*ref_scale:+6.2f}m) | floorY={ly_s:>17s} | archBotY={hy_s}")

    # Decimate high-res 1.92M Tripo sculpt cleanly to ~72k tris (razor-sharp face & masonry, instant load, 60+ FPS)
    poly_count = len(obj.data.polygons)
    if poly_count > TARGET_TRIS + 5000:
        target_ratio = max(0.015, min(1.0, float(TARGET_TRIS) / poly_count))
        mod = obj.modifiers.new(name="OptimizeTempleEntrance", type="DECIMATE")
        mod.decimate_type = "COLLAPSE"
        mod.ratio = target_ratio
        mod.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier=mod.name)
        print(f"[temple-entrance] Decimated {poly_count:,} -> {len(obj.data.polygons):,} tris (ratio={target_ratio:.4f})")

    # Smooth normals so sculpted stone reliefs & conical towers catch Arroyo's golden sun smoothly
    obj.data.polygons.foreach_set("use_smooth", [True] * len(obj.data.polygons))
    obj.data.update()

    tune_weathered_stone_textures()

    # Ensure Principled BSDF has non-glossy specular IOR level for stone
    for mat in obj.data.materials:
        if mat and mat.use_nodes and mat.node_tree:
            for node in mat.node_tree.nodes:
                if node.type == "BSDF_PRINCIPLED":
                    if "Specular IOR Level" in node.inputs and not node.inputs["Specular IOR Level"].is_linked:
                        node.inputs["Specular IOR Level"].default_value = 0.25

    OUT_GLB.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.gltf(
        filepath=str(OUT_GLB),
        export_format="GLB",
        use_selection=True,
        export_yup=True,
        export_apply=True,
        export_texcoords=True,
        export_normals=True,
        export_tangents=True,
        export_materials="EXPORT",
        export_image_format="WEBP",
        export_image_quality=90,
        export_animations=False,
    )
    print(f"[temple-entrance] OK -> {OUT_GLB} ({OUT_GLB.stat().st_size // 1024:,} KB, tris={len(obj.data.polygons):,})")


if __name__ == "__main__":
    main()
