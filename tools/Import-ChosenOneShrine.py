"""Optimize and export the custom Chosen One / Vault Dweller Stone Head Shrine into Assets/Arroyo/Overhaul/.

Reads (never modifies):
  D:\\FalloutRemakeAssets\\Architecture\\Arroyo\\chosen_one_head.glb
Writes:
  Assets/Arroyo/Overhaul/ArroyoChosenOneShrine.glb

Usage:
  "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" -b --factory-startup --python tools/Import-ChosenOneShrine.py
"""
from pathlib import Path
import bpy
from mathutils import Matrix, Vector

SRC_GLB = Path(r"D:\FalloutRemakeAssets\Architecture\Arroyo\chosen_one_head.glb")
OUT_GLB = Path(__file__).resolve().parent.parent / "Assets" / "Arroyo" / "Overhaul" / "ArroyoChosenOneShrine.glb"


def main() -> None:
    assert SRC_GLB.exists(), f"Missing source shrine GLB: {SRC_GLB}"
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=str(SRC_GLB))

    meshes = [o for o in bpy.data.objects if o.type == "MESH" and o.data and len(o.data.vertices) > 0]
    assert meshes, "No mesh objects found in chosen_one_head.glb"

    # Join if multiple meshes
    bpy.ops.object.select_all(action="DESELECT")
    for o in meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active

    # Bake world transform into mesh geometry, center XY at 0 and ground lowest Z at 0
    m_world = obj.matrix_world.copy()
    obj.parent = None
    obj.matrix_world = Matrix.Identity(4)
    obj.data.transform(m_world)

    pts = [v.co for v in obj.data.vertices]
    min_x = min(p.x for p in pts); max_x = max(p.x for p in pts)
    min_y = min(p.y for p in pts); max_y = max(p.y for p in pts)
    min_z = min(p.z for p in pts); max_z = max(p.z for p in pts)
    cx, cy = (min_x + max_x) * 0.5, (min_y + max_y) * 0.5
    obj.data.transform(Matrix.Translation(Vector((-cx, -cy, -min_z))))
    obj.data.update()

    # Decimate high-res 1.9M sculpt cleanly to ~40k triangles for instant Godot loading & 60 FPS
    poly_count = len(obj.data.polygons)
    if poly_count > 45000:
        target_ratio = max(0.015, min(1.0, 42000.0 / poly_count))
        mod = obj.modifiers.new(name="OptimizeShrine", type="DECIMATE")
        mod.decimate_type = "COLLAPSE"
        mod.ratio = target_ratio
        mod.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier=mod.name)
        print(f"[shrine] Decimated {poly_count:,} -> {len(obj.data.polygons):,} tris (ratio={target_ratio:.4f})")

    # Smooth normals so sculpted stone bevels catch Arroyo desert sunlight cleanly
    obj.data.polygons.foreach_set("use_smooth", [True] * len(obj.data.polygons))
    obj.data.update()

    # Downscale 4096px textures cleanly to 2048px (crisp relief, ~4x lighter VRAM/GLB)
    for img in bpy.data.images:
        w, h = img.size[:]
        if max(w, h) > 2048:
            img.scale(2048, 2048)
            img.pack()
            print(f"[shrine] Resized texture {img.name}: {w}x{h} -> 2048x2048")

    # Tune stone roughness/specular slightly if needed so stone looks authentically sun-weathered (not plastic)
    for mat in obj.data.materials:
        if mat and mat.use_nodes and mat.node_tree:
            for node in mat.node_tree.nodes:
                if node.type == "BSDF_PRINCIPLED":
                    if not node.inputs["Roughness"].is_linked:
                        node.inputs["Roughness"].default_value = 0.85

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
    print(f"[shrine] OK -> {OUT_GLB} ({OUT_GLB.stat().st_size // 1024:,} KB, tris={len(obj.data.polygons):,})")


if __name__ == "__main__":
    main()
