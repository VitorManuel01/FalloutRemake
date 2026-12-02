@tool
class_name FalloutTerrainBrushTool
extends RefCounted

## Native real-time Sculpt & PBR Splat Paint brush for FalloutRemake maps.
## Writes lossless FHD1 height deltas (terrain_height_delta.fhd) readable in Pure .NET 8 (src/Geometry)
## and RGBA8 splatmaps (terrain_splat.png) directly consumed by the existing FO4 PBR map shaders.

enum BrushMode {
	OFF = 0,
	SCULPT_RAISE = 1,
	SCULPT_LOWER = 2,
	SCULPT_SMOOTH = 3,
	SCULPT_FLATTEN = 4,
	SCULPT_RESET = 5,
	PAINT_LAYER = 6,
	PAINT_RESET = 7,
}

const _Serializer := preload("res://addons/fallout_map_editor/override_serializer.gd")

const HEIGHT_GRID_RES := 129
const SPLAT_TEX_RES := 256
const TERRAIN_COLLISION_MASK := 1 << 19 # Layer 20: EditorTerrainCollider

var mode: int = BrushMode.OFF
var paint_layer_index: int = 0 # 0=Base Dirt, 1=R, 2=G, 3=B
var brush_radius: float = 2.5
var brush_strength: float = 0.35
var brush_falloff: float = 0.65

var _root: Node3D
var _terrain_node: MeshInstance3D
var _bounds: Vector4 = Vector4(-50.0, -50.0, 50.0, 50.0) # minX, minZ, maxX, maxZ
var _layer_names: PackedStringArray = PackedStringArray(["Base", "Layer R", "Layer G", "Layer B"])

var _height_deltas := PackedFloat32Array()
var _height_dirty := false
var _base_verts := PackedVector3Array()
var _cur_verts := PackedVector3Array()
var _cur_norms := PackedVector3Array()
var _orig_uvs := PackedVector2Array()
var _orig_tangents := PackedFloat32Array()
var _orig_colors := PackedColorArray()
var _orig_indices := PackedInt32Array()
var _mesh_cached := false

var _splat_image: Image
var _splat_tex: ImageTexture
var _splat_dirty := false

var _is_stroking := false
var _flatten_target_y := 0.0
var _cursor_ring: MeshInstance3D
var _last_hit_pos := Vector3.ZERO
var _has_hit := false
var _undo_redo: Object
var _stroke_height_before := PackedFloat32Array()
var _stroke_splat_before: Image
var _stroke_px0 := 999999
var _stroke_px1 := -1
var _stroke_pz0 := 999999
var _stroke_pz1 := -1
var on_height_changed: Callable
var on_undo_action_recorded: Callable


func set_undo_redo(ur: Object) -> void:
	_undo_redo = ur


func bind_scene(root: Node3D) -> bool:
	unbind()
	if root == null or not root.has_meta("fo_editor_scene"):
		return false
	_root = root
	_terrain_node = _find_terrain_mesh(root)
	if _terrain_node == null or _terrain_node.mesh == null:
		return false

	_bounds = _terrain_node.get_meta("fo_terrain_bounds", Vector4(-50.0, -50.0, 50.0, 50.0))
	var raw_layers = _terrain_node.get_meta("fo_terrain_layers", [])
	if raw_layers is Array and raw_layers.size() > 0:
		_layer_names = PackedStringArray()
		for item in raw_layers:
			_layer_names.append(String(item))

	var map_name := String(root.get_meta("fo_map_name", ""))
	var elev := int(root.get_meta("fo_elevation", 0))

	# 1. Load existing height delta grid (or initialize zero grid over terrain XZ bounds)
	var fhd_path := _Serializer.height_delta_path(map_name, elev)
	var loaded := _Serializer.load_height_delta_fhd(fhd_path)
	if not loaded.is_empty() and int(loaded["width"]) == HEIGHT_GRID_RES and int(loaded["height"]) == HEIGHT_GRID_RES:
		_height_deltas = loaded["deltas"]
		_bounds = Vector4(loaded["min_x"], loaded["min_z"], loaded["max_x"], loaded["max_z"])
	else:
		_height_deltas = PackedFloat32Array()
		_height_deltas.resize(HEIGHT_GRID_RES * HEIGHT_GRID_RES)
		_height_deltas.fill(0.0)
		if not loaded.is_empty():
			# Resample legacy/different resolution grid cleanly into HEIGHT_GRID_RES
			_resample_loaded_fhd(loaded)

	_cache_terrain_mesh()

	# 2. Load existing splatmap PNG (or initialize transparent RGBA8 image)
	var splat_path := _Serializer.splat_png_path(map_name, elev)
	_splat_image = Image.create(SPLAT_TEX_RES, SPLAT_TEX_RES, false, Image.FORMAT_RGBA8)
	_splat_image.fill(Color(0.0, 0.0, 0.0, 0.0))
	if FileAccess.file_exists(splat_path):
		var disk_img := Image.new()
		if disk_img.load(splat_path) == OK:
			if disk_img.get_format() != Image.FORMAT_RGBA8:
				disk_img.convert(Image.FORMAT_RGBA8)
			if disk_img.get_width() != SPLAT_TEX_RES or disk_img.get_height() != SPLAT_TEX_RES:
				disk_img.resize(SPLAT_TEX_RES, SPLAT_TEX_RES, Image.INTERPOLATE_BILINEAR)
			_splat_image = disk_img
	_splat_tex = ImageTexture.create_from_image(_splat_image)
	_bind_splat_shader()
	_ensure_cursor_ring()
	_height_dirty = false
	_splat_dirty = false
	return true


func unbind() -> void:
	if _cursor_ring != null and is_instance_valid(_cursor_ring):
		_cursor_ring.queue_free()
	_cursor_ring = null
	_root = null
	_terrain_node = null
	_mesh_cached = false
	_is_stroking = false
	_has_hit = false
	_clear_stroke_buffers()


func has_terrain() -> bool:
	return _terrain_node != null and is_instance_valid(_terrain_node) and _mesh_cached


func get_layer_names() -> PackedStringArray:
	return _layer_names


func get_terrain_bounds() -> Vector4:
	return _bounds


func has_height_deltas() -> bool:
	if not has_terrain() or _height_deltas.is_empty():
		return false
	for d in _height_deltas:
		if absf(d) > 0.0005:
			return true
	return false


func set_mode(new_mode: int) -> void:
	if _is_stroking:
		_end_stroke()
	mode = new_mode
	_is_stroking = false
	_clear_stroke_buffers()
	if _cursor_ring != null and is_instance_valid(_cursor_ring):
		_cursor_ring.visible = (mode != BrushMode.OFF) and _has_hit


func is_active() -> bool:
	return mode != BrushMode.OFF and has_terrain()


func handle_3d_input(camera: Camera3D, event: InputEvent) -> int:
	if not is_active():
		return EditorPlugin.AFTER_GUI_INPUT_PASS

	if event is InputEventMouseMotion:
		var mm := event as InputEventMouseMotion
		if _is_stroking and (mm.button_mask & MOUSE_BUTTON_MASK_LEFT) == 0:
			_end_stroke()
		if _raycast_terrain(camera, mm.position):
			_update_cursor_ring()
			if _is_stroking:
				_apply_brush(_last_hit_pos)
				return EditorPlugin.AFTER_GUI_INPUT_STOP
		return EditorPlugin.AFTER_GUI_INPUT_PASS

	if event is InputEventMouseButton:
		var mb := event as InputEventMouseButton
		if mb.button_index == MOUSE_BUTTON_LEFT:
			if mb.pressed:
				if _raycast_terrain(camera, mb.position):
					_begin_stroke()
					_flatten_target_y = _sample_delta(_last_hit_pos.x, _last_hit_pos.z)
					_update_cursor_ring()
					_apply_brush(_last_hit_pos)
					return EditorPlugin.AFTER_GUI_INPUT_STOP
			else:
				if _is_stroking:
					_end_stroke()
					return EditorPlugin.AFTER_GUI_INPUT_STOP

	return EditorPlugin.AFTER_GUI_INPUT_PASS


func _clear_stroke_buffers() -> void:
	_stroke_height_before = PackedFloat32Array()
	_stroke_splat_before = null
	_stroke_px0 = 999999
	_stroke_px1 = -1
	_stroke_pz0 = 999999
	_stroke_pz1 = -1


func _begin_stroke() -> void:
	_is_stroking = true
	_clear_stroke_buffers()
	if _is_sculpt_mode():
		_stroke_height_before = _height_deltas.duplicate()
	elif (mode == BrushMode.PAINT_LAYER or mode == BrushMode.PAINT_RESET) and _splat_image != null:
		_stroke_splat_before = _splat_image.duplicate()


func _end_stroke() -> void:
	_is_stroking = false
	if _is_sculpt_mode():
		_rebuild_terrain_collider()
		_commit_height_undo()
		if on_height_changed.is_valid():
			on_height_changed.call()
	elif mode == BrushMode.PAINT_LAYER or mode == BrushMode.PAINT_RESET:
		_commit_splat_undo()
	_clear_stroke_buffers()


func _terrain_action_name() -> String:
	match mode:
		BrushMode.SCULPT_RAISE:
			return "Terrain Brush: Subir Terreno"
		BrushMode.SCULPT_LOWER:
			return "Terrain Brush: Afundar Terreno"
		BrushMode.SCULPT_SMOOTH:
			return "Terrain Brush: Suavizar Terreno"
		BrushMode.SCULPT_FLATTEN:
			return "Terrain Brush: Achatar Terreno"
		BrushMode.SCULPT_RESET:
			return "Terrain Brush: Resetar Altura"
		BrushMode.PAINT_LAYER:
			return "Terrain Brush: Pintar Textura"
		BrushMode.PAINT_RESET:
			return "Terrain Brush: Resetar Textura"
		_:
			return "Terrain Brush: Editar"


func _commit_height_undo() -> void:
	if _root == null or not is_instance_valid(_root):
		return
	if _stroke_height_before.size() != _height_deltas.size():
		return
	var indices := PackedInt32Array()
	var before_vals := PackedFloat32Array()
	var after_vals := PackedFloat32Array()
	var min_x := 1.0e20
	var min_z := 1.0e20
	var max_x := -1.0e20
	var max_z := -1.0e20

	for idx in range(_height_deltas.size()):
		var b := _stroke_height_before[idx]
		var a := _height_deltas[idx]
		if absf(a - b) > 0.000005:
			indices.append(idx)
			before_vals.append(b)
			after_vals.append(a)
			var gx := idx % HEIGHT_GRID_RES
			var gz := int(idx / HEIGHT_GRID_RES)
			var wx := lerpf(_bounds.x, _bounds.z, float(gx) / float(HEIGHT_GRID_RES - 1))
			var wz := lerpf(_bounds.y, _bounds.w, float(gz) / float(HEIGHT_GRID_RES - 1))
			if wx < min_x: min_x = wx
			if wx > max_x: max_x = wx
			if wz < min_z: min_z = wz
			if wz > max_z: max_z = wz

	if indices.is_empty():
		return
	var pad := 2.5
	var box := Vector4(min_x - pad, min_z - pad, max_x + pad, max_z + pad)
	var action_name := _terrain_action_name()
	var do_cb := Callable(self, "_apply_height_delta_patch").bind(indices, after_vals, box)
	var undo_cb := Callable(self, "_apply_height_delta_patch").bind(indices, before_vals, box)

	if on_undo_action_recorded.is_valid():
		on_undo_action_recorded.call({"name": action_name, "do": do_cb, "undo": undo_cb})
	elif _undo_redo is UndoRedo:
		var ur2 := _undo_redo as UndoRedo
		ur2.create_action(action_name)
		ur2.add_do_method(do_cb)
		ur2.add_undo_method(undo_cb)
		ur2.commit_action(false)


func _apply_height_delta_patch(indices: PackedInt32Array, values: PackedFloat32Array, box: Vector4) -> void:
	if not has_terrain():
		return
	var total := _height_deltas.size()
	for i in range(indices.size()):
		var idx := indices[i]
		if idx >= 0 and idx < total:
			_height_deltas[idx] = values[i]
	_height_dirty = true
	_refresh_terrain_mesh_box(box.x, box.y, box.z, box.w)
	_rebuild_terrain_collider()
	if on_height_changed.is_valid():
		on_height_changed.call()


func _commit_splat_undo() -> void:
	if _root == null or not is_instance_valid(_root):
		return
	if _stroke_splat_before == null or _splat_image == null or _stroke_px1 < _stroke_px0 or _stroke_pz1 < _stroke_pz0:
		return
	var rect := Rect2i(_stroke_px0, _stroke_pz0, _stroke_px1 - _stroke_px0 + 1, _stroke_pz1 - _stroke_pz0 + 1)
	var before_patch := _stroke_splat_before.get_region(rect)
	var after_patch := _splat_image.get_region(rect)
	if before_patch.get_data() == after_patch.get_data():
		return

	var action_name := _terrain_action_name()
	var do_cb := Callable(self, "_apply_splat_rect_patch").bind(rect, after_patch)
	var undo_cb := Callable(self, "_apply_splat_rect_patch").bind(rect, before_patch)
	if on_undo_action_recorded.is_valid():
		on_undo_action_recorded.call({"name": action_name, "do": do_cb, "undo": undo_cb})
	elif _undo_redo is UndoRedo:
		var ur2 := _undo_redo as UndoRedo
		ur2.create_action(action_name)
		ur2.add_do_method(do_cb)
		ur2.add_undo_method(undo_cb)
		ur2.commit_action(false)


func _apply_splat_rect_patch(rect: Rect2i, patch_img: Image) -> void:
	if _splat_image == null or _splat_tex == null or patch_img == null:
		return
	_splat_image.blit_rect(patch_img, Rect2i(Vector2i.ZERO, rect.size), rect.position)
	_splat_dirty = true
	_splat_tex.update(_splat_image)
	_bind_splat_shader()


func save_terrain_data() -> Dictionary:
	if _root == null or not has_terrain():
		return {"height_saved": false, "splat_saved": false}

	var map_name := String(_root.get_meta("fo_map_name", ""))
	var elev := int(_root.get_meta("fo_elevation", 0))
	var height_saved := false
	var splat_saved := false

	var has_nonzero_h := false
	for i in range(_height_deltas.size()):
		if absf(_height_deltas[i]) > 0.0001:
			has_nonzero_h = true
			break
	if has_nonzero_h or _height_dirty:
		var fhd_path := _Serializer.height_delta_path(map_name, elev)
		height_saved = _Serializer.save_height_delta_fhd(
			fhd_path, HEIGHT_GRID_RES, HEIGHT_GRID_RES,
			_bounds.x, _bounds.y, _bounds.z, _bounds.w, _height_deltas)
		_height_dirty = false

	var has_painted := false
	if _splat_image != null:
		for y in range(0, SPLAT_TEX_RES, 2):
			for x in range(0, SPLAT_TEX_RES, 2):
				if _splat_image.get_pixel(x, y).a > 0.004:
					has_painted = true
					break
			if has_painted:
				break
	if (has_painted or _splat_dirty) and _splat_image != null:
		var splat_path := _Serializer.splat_png_path(map_name, elev)
		DirAccess.make_dir_recursive_absolute(splat_path.get_base_dir())
		splat_saved = (_splat_image.save_png(splat_path) == OK)
		_splat_dirty = false

	return {"height_saved": height_saved, "splat_saved": splat_saved}


func sample_terrain_y(world_x: float, world_z: float) -> float:
	if not has_terrain():
		return 0.0
	return _sample_delta(world_x, world_z)


func _is_sculpt_mode() -> bool:
	return mode in [BrushMode.SCULPT_RAISE, BrushMode.SCULPT_LOWER, BrushMode.SCULPT_SMOOTH, BrushMode.SCULPT_FLATTEN, BrushMode.SCULPT_RESET]


func _find_terrain_mesh(node: Node) -> MeshInstance3D:
	if node is MeshInstance3D and String(node.get_meta("fo_kind", "")) == "terrain":
		return node as MeshInstance3D
	for ch in node.get_children():
		var found := _find_terrain_mesh(ch)
		if found != null:
			return found
	return null


func _cache_terrain_mesh() -> void:
	_mesh_cached = false
	if _terrain_node == null or _terrain_node.mesh == null or _terrain_node.mesh.get_surface_count() == 0:
		return
	var arrays := _terrain_node.mesh.surface_get_arrays(0)
	if arrays.is_empty():
		return
	_cur_verts = arrays[Mesh.ARRAY_VERTEX].duplicate()
	_cur_norms = arrays[Mesh.ARRAY_NORMAL].duplicate()
	_orig_uvs = arrays[Mesh.ARRAY_TEX_UV].duplicate() if arrays[Mesh.ARRAY_TEX_UV] != null else PackedVector2Array()
	_orig_tangents = arrays[Mesh.ARRAY_TANGENT].duplicate() if arrays[Mesh.ARRAY_TANGENT] != null else PackedFloat32Array()
	_orig_colors = arrays[Mesh.ARRAY_COLOR].duplicate() if arrays[Mesh.ARRAY_COLOR] != null else PackedColorArray()
	_orig_indices = arrays[Mesh.ARRAY_INDEX].duplicate()

	# Reconstruct exact procedural base vertices by subtracting already-loaded height deltas
	_base_verts = _cur_verts.duplicate()
	for i in range(_base_verts.size()):
		var v := _base_verts[i]
		v.y -= _sample_delta(v.x, v.z)
		_base_verts[i] = v
	_mesh_cached = true


func _resample_loaded_fhd(loaded: Dictionary) -> void:
	var lw := int(loaded["width"])
	var lh := int(loaded["height"])
	var lmin_x := float(loaded["min_x"])
	var lmin_z := float(loaded["min_z"])
	var lmax_x := float(loaded["max_x"])
	var lmax_z := float(loaded["max_z"])
	var ld: PackedFloat32Array = loaded["deltas"]
	for gz in range(HEIGHT_GRID_RES):
		var wz := lerpf(_bounds.y, _bounds.w, float(gz) / float(HEIGHT_GRID_RES - 1))
		for gx in range(HEIGHT_GRID_RES):
			var wx := lerpf(_bounds.x, _bounds.z, float(gx) / float(HEIGHT_GRID_RES - 1))
			if wx < lmin_x or wx > lmax_x or wz < lmin_z or wz > lmax_z:
				continue
			var u := (wx - lmin_x) / maxf(0.001, lmax_x - lmin_x) * float(lw - 1)
			var v := (wz - lmin_z) / maxf(0.001, lmax_z - lmin_z) * float(lh - 1)
			var x0 := clampi(int(floor(u)), 0, lw - 2)
			var z0 := clampi(int(floor(v)), 0, lh - 2)
			var tx := clampf(u - float(x0), 0.0, 1.0)
			var tz := clampf(v - float(z0), 0.0, 1.0)
			var h00 := ld[z0 * lw + x0]
			var h10 := ld[z0 * lw + x0 + 1]
			var h01 := ld[(z0 + 1) * lw + x0]
			var h11 := ld[(z0 + 1) * lw + x0 + 1]
			_height_deltas[gz * HEIGHT_GRID_RES + gx] = lerpf(lerpf(h00, h10, tx), lerpf(h01, h11, tx), tz)


func _bind_splat_shader() -> void:
	if _terrain_node == null:
		return
	var mat := _terrain_node.material_override as ShaderMaterial
	if mat == null:
		return
	mat.set_shader_parameter("authored_splat_bounds", _bounds)
	mat.set_shader_parameter("authored_splat_map", _splat_tex)
	mat.set_shader_parameter("use_authored_splat", 1.0)


func _ensure_cursor_ring() -> void:
	if _root == null:
		return
	var ring := MeshInstance3D.new()
	ring.name = "_FalloutBrushCursor"
	var torus := TorusMesh.new()
	torus.inner_radius = 0.94
	torus.outer_radius = 1.0
	torus.rings = 32
	torus.ring_segments = 8
	ring.mesh = torus
	var mat := StandardMaterial3D.new()
	mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	mat.albedo_color = Color(0.25, 0.92, 1.0, 0.85)
	mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	mat.no_depth_test = true
	ring.material_override = mat
	ring.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	ring.visible = false
	_root.add_child(ring)
	_cursor_ring = ring


func _update_cursor_ring() -> void:
	if _cursor_ring == null or not is_instance_valid(_cursor_ring):
		return
	_cursor_ring.visible = is_active() and _has_hit
	_cursor_ring.position = _last_hit_pos + Vector3(0.0, 0.08, 0.0)
	_cursor_ring.scale = Vector3(brush_radius, 0.25, brush_radius)
	var mat := _cursor_ring.material_override as StandardMaterial3D
	if mat != null:
		if _is_sculpt_mode():
			mat.albedo_color = Color(0.25, 0.92, 1.0, 0.85)
		else:
			mat.albedo_color = Color(1.0, 0.78, 0.22, 0.85)


func _raycast_terrain(camera: Camera3D, screen_pos: Vector2) -> bool:
	var ray_origin := camera.project_ray_origin(screen_pos)
	var ray_dir := camera.project_ray_normal(screen_pos)
	var space := _root.get_world_3d().direct_space_state
	if space != null:
		var query := PhysicsRayQueryParameters3D.create(ray_origin, ray_origin + ray_dir * 400.0, TERRAIN_COLLISION_MASK)
		var hit := space.intersect_ray(query)
		if not hit.is_empty():
			_last_hit_pos = hit["position"]
			_has_hit = true
			return true

	# Fallback mathematical intersection with Y=0 plane
	var plane := Plane(Vector3.UP, 0.0)
	var pt = plane.intersects_ray(ray_origin, ray_dir)
	if pt != null:
		_last_hit_pos = pt
		_has_hit = true
		return true
	_has_hit = false
	return false


func _sample_delta(wx: float, wz: float) -> float:
	if wx < _bounds.x or wx > _bounds.z or wz < _bounds.y or wz > _bounds.w:
		return 0.0
	var u := (wx - _bounds.x) / maxf(0.001, _bounds.z - _bounds.x) * float(HEIGHT_GRID_RES - 1)
	var v := (wz - _bounds.y) / maxf(0.001, _bounds.w - _bounds.y) * float(HEIGHT_GRID_RES - 1)
	var x0 := clampi(int(floor(u)), 0, HEIGHT_GRID_RES - 2)
	var z0 := clampi(int(floor(v)), 0, HEIGHT_GRID_RES - 2)
	var tx := clampf(u - float(x0), 0.0, 1.0)
	var tz := clampf(v - float(z0), 0.0, 1.0)
	var r0 := z0 * HEIGHT_GRID_RES
	var r1 := (z0 + 1) * HEIGHT_GRID_RES
	var h00 := _height_deltas[r0 + x0]
	var h10 := _height_deltas[r0 + x0 + 1]
	var h01 := _height_deltas[r1 + x0]
	var h11 := _height_deltas[r1 + x0 + 1]
	return lerpf(lerpf(h00, h10, tx), lerpf(h01, h11, tx), tz)


func _brush_weight(dist: float) -> float:
	if dist >= brush_radius:
		return 0.0
	var t := clampf(dist / maxf(0.05, brush_radius), 0.0, 1.0)
	var soft := clampf(brush_falloff, 0.05, 1.0)
	var inner := 1.0 - soft
	if t <= inner:
		return 1.0
	var u := (t - inner) / soft
	return 0.5 * (1.0 + cos(u * PI))


func _apply_brush(center: Vector3) -> void:
	if _is_sculpt_mode():
		_apply_sculpt_stroke(center)
	elif mode == BrushMode.PAINT_LAYER or mode == BrushMode.PAINT_RESET:
		_apply_paint_stroke(center)


func _apply_sculpt_stroke(center: Vector3) -> void:
	var span_x := maxf(0.001, _bounds.z - _bounds.x)
	var span_z := maxf(0.001, _bounds.w - _bounds.y)
	var min_gx := clampi(int(floor((center.x - brush_radius - _bounds.x) / span_x * float(HEIGHT_GRID_RES - 1))), 0, HEIGHT_GRID_RES - 1)
	var max_gx := clampi(int(ceil((center.x + brush_radius - _bounds.x) / span_x * float(HEIGHT_GRID_RES - 1))), 0, HEIGHT_GRID_RES - 1)
	var min_gz := clampi(int(floor((center.z - brush_radius - _bounds.y) / span_z * float(HEIGHT_GRID_RES - 1))), 0, HEIGHT_GRID_RES - 1)
	var max_gz := clampi(int(ceil((center.z + brush_radius - _bounds.y) / span_z * float(HEIGHT_GRID_RES - 1))), 0, HEIGHT_GRID_RES - 1)

	var snapshot := _height_deltas.duplicate() if mode == BrushMode.SCULPT_SMOOTH else PackedFloat32Array()
	var step := brush_strength * 0.14
	var changed := false

	for gz in range(min_gz, max_gz + 1):
		var wz := lerpf(_bounds.y, _bounds.w, float(gz) / float(HEIGHT_GRID_RES - 1))
		for gx in range(min_gx, max_gx + 1):
			var wx := lerpf(_bounds.x, _bounds.z, float(gx) / float(HEIGHT_GRID_RES - 1))
			var dist := Vector2(wx - center.x, wz - center.z).length()
			var w := _brush_weight(dist)
			if w <= 0.0001:
				continue
			var idx := gz * HEIGHT_GRID_RES + gx
			var cur := _height_deltas[idx]
			var next := cur
			match mode:
				BrushMode.SCULPT_RAISE:
					next = cur + step * w
				BrushMode.SCULPT_LOWER:
					next = cur - step * w
				BrushMode.SCULPT_FLATTEN:
					next = lerpf(cur, _flatten_target_y, clampf(brush_strength * 0.45 * w, 0.0, 1.0))
				BrushMode.SCULPT_RESET:
					next = lerpf(cur, 0.0, clampf(brush_strength * 0.55 * w, 0.0, 1.0))
					if absf(next) < 0.002:
						next = 0.0
				BrushMode.SCULPT_SMOOTH:
					var sum := 0.0
					var cnt := 0.0
					for oz in range(-1, 2):
						for ox in range(-1, 2):
							var nx := clampi(gx + ox, 0, HEIGHT_GRID_RES - 1)
							var nz := clampi(gz + oz, 0, HEIGHT_GRID_RES - 1)
							sum += snapshot[nz * HEIGHT_GRID_RES + nx]
							cnt += 1.0
					next = lerpf(cur, sum / cnt, clampf(brush_strength * 0.5 * w, 0.0, 1.0))
			next = clampf(next, -12.0, 12.0)
			if absf(next - cur) > 0.00001:
				_height_deltas[idx] = next
				changed = true

	if changed:
		_height_dirty = true
		_refresh_terrain_mesh(center)


func _refresh_terrain_mesh(center: Vector3) -> void:
	var pad_r := brush_radius + 2.5
	_refresh_terrain_mesh_box(center.x - pad_r, center.z - pad_r, center.x + pad_r, center.z + pad_r)


func _refresh_terrain_mesh_box(min_x: float, min_z: float, max_x: float, max_z: float) -> void:
	for i in range(_cur_verts.size()):
		var bv := _base_verts[i]
		if bv.x >= min_x and bv.x <= max_x and bv.z >= min_z and bv.z <= max_z:
			_cur_verts[i] = Vector3(bv.x, bv.y + _sample_delta(bv.x, bv.z), bv.z)

	# Recompute normals smoothly using finite-difference slope from height grid + base normal blend
	var eps := 0.35
	for i in range(_cur_verts.size()):
		var bv := _base_verts[i]
		if bv.x >= min_x and bv.x <= max_x and bv.z >= min_z and bv.z <= max_z:
			var dhx := (_sample_delta(bv.x + eps, bv.z) - _sample_delta(bv.x - eps, bv.z)) / (2.0 * eps)
			var dhz := (_sample_delta(bv.x, bv.z + eps) - _sample_delta(bv.x, bv.z - eps)) / (2.0 * eps)
			_cur_norms[i] = Vector3(-dhx, 1.0, -dhz).normalized()

	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = _cur_verts
	arrays[Mesh.ARRAY_NORMAL] = _cur_norms
	if _orig_tangents.size() > 0:
		arrays[Mesh.ARRAY_TANGENT] = _orig_tangents
	if _orig_uvs.size() > 0:
		arrays[Mesh.ARRAY_TEX_UV] = _orig_uvs
	if _orig_colors.size() > 0:
		arrays[Mesh.ARRAY_COLOR] = _orig_colors
	arrays[Mesh.ARRAY_INDEX] = _orig_indices

	var new_mesh := ArrayMesh.new()
	new_mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	_terrain_node.mesh = new_mesh


func _rebuild_terrain_collider() -> void:
	if _terrain_node == null or _terrain_node.mesh == null:
		return
	var old_col := _terrain_node.get_node_or_null("EditorTerrainCollider")
	if old_col != null:
		var shape_node := old_col.get_node_or_null("TerrainShape") as CollisionShape3D
		if shape_node != null:
			shape_node.shape = _terrain_node.mesh.create_trimesh_shape()


func _apply_paint_stroke(center: Vector3) -> void:
	if _splat_image == null or _splat_tex == null:
		return
	var span_x := maxf(0.001, _bounds.z - _bounds.x)
	var span_z := maxf(0.001, _bounds.w - _bounds.y)
	var min_px := clampi(int(floor((center.x - brush_radius - _bounds.x) / span_x * float(SPLAT_TEX_RES - 1))), 0, SPLAT_TEX_RES - 1)
	var max_px := clampi(int(ceil((center.x + brush_radius - _bounds.x) / span_x * float(SPLAT_TEX_RES - 1))), 0, SPLAT_TEX_RES - 1)
	var min_pz := clampi(int(floor((center.z - brush_radius - _bounds.y) / span_z * float(SPLAT_TEX_RES - 1))), 0, SPLAT_TEX_RES - 1)
	var max_pz := clampi(int(ceil((center.z + brush_radius - _bounds.y) / span_z * float(SPLAT_TEX_RES - 1))), 0, SPLAT_TEX_RES - 1)

	var target := Color(0.0, 0.0, 0.0, 1.0)
	if mode == BrushMode.PAINT_RESET:
		target = Color(0.0, 0.0, 0.0, 0.0)
	elif paint_layer_index == 1:
		target = Color(1.0, 0.0, 0.0, 1.0)
	elif paint_layer_index == 2:
		target = Color(0.0, 1.0, 0.0, 1.0)
	elif paint_layer_index == 3:
		target = Color(0.0, 0.0, 1.0, 1.0)

	var changed := false
	for pz in range(min_pz, max_pz + 1):
		var wz := lerpf(_bounds.y, _bounds.w, float(pz) / float(SPLAT_TEX_RES - 1))
		for px in range(min_px, max_px + 1):
			var wx := lerpf(_bounds.x, _bounds.z, float(px) / float(SPLAT_TEX_RES - 1))
			var dist := Vector2(wx - center.x, wz - center.z).length()
			var w := _brush_weight(dist)
			if w <= 0.0001:
				continue
			var alpha := clampf(brush_strength * 0.45 * w, 0.0, 1.0)
			var cur := _splat_image.get_pixel(px, pz)
			var next := cur.lerp(target, alpha)
			if mode == BrushMode.PAINT_RESET and next.a < 0.01:
				next = Color(0.0, 0.0, 0.0, 0.0)
			_splat_image.set_pixel(px, pz, next)
			if px < _stroke_px0: _stroke_px0 = px
			if px > _stroke_px1: _stroke_px1 = px
			if pz < _stroke_pz0: _stroke_pz0 = pz
			if pz > _stroke_pz1: _stroke_pz1 = pz
			changed = true

	if changed:
		_splat_dirty = true
		_splat_tex.update(_splat_image)
		_bind_splat_shader()
