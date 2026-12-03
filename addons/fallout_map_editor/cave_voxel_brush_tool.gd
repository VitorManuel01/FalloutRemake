@tool
class_name FalloutCaveVoxelBrushTool
extends RefCounted

## Interactive 3D Voxel / SDF Cave Wall Sculpting Tool for addons/fallout_map_editor.
## Mirrors src/Geometry/CaveVoxelVolume.cs (chunked 16x16x16 Surface Nets + smooth SDF-gradient normals + FVOX ZLib format)
## so you can sculpt C-profile concave overhangs, deep niches, rock protrusions, arches, and through-holes
## directly in the Godot 3D viewport without Blender.

enum VoxelBrushMode {
	OFF = 0,
	CARVE_SPHERE = 1,
	CARVE_CONCAVE_TUNNEL = 2,
	ADD_ROCK = 3,
	SMOOTH = 4,
	ROUGHEN = 5,
	FLATTEN_TOP = 6,
	ADD_WALL_90 = 7,
}

const _Serializer := preload("res://addons/fallout_map_editor/override_serializer.gd")

const CHUNK_SIZE := 16
const VOXEL_COLLISION_MASK := 1 << 20   # Layer 21: EditorCaveVoxelCollider
const TERRAIN_COLLISION_MASK := 1 << 19 # Layer 20: EditorTerrainCollider

const CUBE_EDGES := [
	[0, 1], [2, 3], [4, 5], [6, 7],
	[0, 2], [1, 3], [4, 6], [5, 7],
	[0, 4], [1, 5], [2, 6], [3, 7]
]

var mode: int = VoxelBrushMode.OFF
var brush_radius: float = 1.6      # Largura X (semi-eixo horizontal X)
var brush_height: float = 1.21     # Altura Y (meia-altura nos pincéis 3D; 2*Y = altura coluna/túnel)
var brush_radius_z: float = 1.6    # Profundidade Z (semi-eixo horizontal Z; igual a X quando travado)
var brush_yaw_deg: float = 0.0     # Rotação horizontal do pincel (graus em torno de Y)
var brush_strength: float = 0.55
var sync_hex_blockers: bool = true
var on_stroke_finished: Callable
var on_brush_yaw_changed: Callable
var on_undo_action_recorded: Callable

var _root: Node3D
var _voxel_root: Node3D
var _cavern_mat: Material

var _voxel_size: float = 0.20
var _min_x: float = 0.0
var _min_y: float = -0.30
var _min_z: float = 0.0
var _size_x: int = 0
var _size_y: int = 0
var _size_z: int = 0
var _ceiling_y: float = 2.42
var _sdf := PackedFloat32Array()
var _loaded := false
var _dirty := false

var _chunk_nodes := {} # Vector3i -> MeshInstance3D
var _pending_collider_chunks := {} # Vector3i -> true

var _is_stroking := false
var _last_hit := Vector3.ZERO
var _last_stroke_pos := Vector3.ZERO
var _last_stroke_msec: int = 0
var _has_hit := false
var _cursor_sphere: MeshInstance3D
var _cursor_cylinder: MeshInstance3D
var _undo_redo: Object
var _stroke_before := {} # int voxel_idx -> float sdf before stroke
var _stroke_dirty_chunks := {} # Vector3i -> true


func set_undo_redo(ur: Object) -> void:
	_undo_redo = ur


static func fvox_path(map_name: String, elevation: int) -> String:
	return _Serializer.authored_dir(map_name, elevation).path_join("cave_walls.fvox")


func bind_scene(root: Node3D) -> bool:
	unbind()
	if root == null or not root.has_meta("fo_editor_scene"):
		return false
	_root = root
	_voxel_root = _find_voxel_root(root)
	if _voxel_root == null:
		return false

	var map_name := String(root.get_meta("fo_map_name", ""))
	var elev := int(root.get_meta("fo_elevation", 0))
	var path := fvox_path(map_name, elev)
	if not _load_fvox(path):
		return false

	# Index existing exported chunk MeshInstance3Ds & grab the shared FO4 triplanar ShaderMaterial
	for ch in _voxel_root.get_children():
		if ch is MeshInstance3D:
			var mi := ch as MeshInstance3D
			if _cavern_mat == null and mi.material_override != null:
				_cavern_mat = mi.material_override
			if mi.has_meta("fo_chunk"):
				_chunk_nodes[mi.get_meta("fo_chunk")] = mi

	var existing := _Serializer.load_existing_document(map_name, elev)
	sync_hex_blockers = bool(existing.get("sync_cave_voxel_blockers", true))

	_ensure_cursors()
	_dirty = false
	return true


func unbind() -> void:
	if _cursor_sphere != null and is_instance_valid(_cursor_sphere):
		_cursor_sphere.queue_free()
	if _cursor_cylinder != null and is_instance_valid(_cursor_cylinder):
		_cursor_cylinder.queue_free()
	_cursor_sphere = null
	_cursor_cylinder = null
	_root = null
	_voxel_root = null
	_cavern_mat = null
	_chunk_nodes.clear()
	_pending_collider_chunks.clear()
	_sdf = PackedFloat32Array()
	_loaded = false
	_dirty = false
	_is_stroking = false
	_has_hit = false
	_stroke_before.clear()
	_stroke_dirty_chunks.clear()


func has_voxels() -> bool:
	return _loaded and _voxel_root != null and is_instance_valid(_voxel_root)


func is_active() -> bool:
	return mode != VoxelBrushMode.OFF and has_voxels()


func set_mode(new_mode: int) -> void:
	if _is_stroking:
		_commit_stroke_undo()
	mode = new_mode
	_is_stroking = false
	_stroke_before.clear()
	_stroke_dirty_chunks.clear()
	_update_cursors()


func set_walls_visible(visible_flag: bool) -> void:
	if _root == null or not is_instance_valid(_root):
		return
	var walls_node := _find_node_by_name_contains(_root, "SculptedWalls")
	if walls_node is Node3D:
		(walls_node as Node3D).visible = visible_flag
	elif _voxel_root != null and is_instance_valid(_voxel_root):
		_voxel_root.visible = visible_flag


func save_voxels() -> bool:
	if not has_voxels() or not _dirty:
		return false
	var map_name := String(_root.get_meta("fo_map_name", ""))
	var elev := int(_root.get_meta("fo_elevation", 0))
	var ok := _save_fvox(fvox_path(map_name, elev))
	if ok:
		_dirty = false
	return ok


func handle_3d_input(camera: Camera3D, event: InputEvent) -> int:
	if not is_active():
		return EditorPlugin.AFTER_GUI_INPUT_PASS

	if event is InputEventMouseMotion:
		var mm := event as InputEventMouseMotion
		if _is_stroking and (mm.button_mask & MOUSE_BUTTON_MASK_LEFT) == 0:
			_end_stroke()
		if _raycast_3d(camera, mm.position):
			_update_cursors()
			if _is_stroking:
				var now_ms := Time.get_ticks_msec()
				var min_step := maxf(0.10, minf(brush_radius, brush_radius_z) * 0.14)
				if _last_hit.distance_to(_last_stroke_pos) >= min_step or (now_ms - _last_stroke_msec) >= 60:
					_last_stroke_pos = _last_hit
					_last_stroke_msec = now_ms
					_apply_brush(_last_hit)
				return EditorPlugin.AFTER_GUI_INPUT_STOP
		return EditorPlugin.AFTER_GUI_INPUT_PASS

	if event is InputEventKey:
		var ke := event as InputEventKey
		if ke.pressed and not ke.ctrl_pressed and not ke.alt_pressed:
			if ke.keycode == KEY_BRACKETLEFT:
				_nudge_yaw(-15.0)
				return EditorPlugin.AFTER_GUI_INPUT_STOP
			elif ke.keycode == KEY_BRACKETRIGHT:
				_nudge_yaw(15.0)
				return EditorPlugin.AFTER_GUI_INPUT_STOP

	if event is InputEventMouseButton:
		var mb := event as InputEventMouseButton
		if mb.pressed and mb.shift_pressed and (mb.button_index == MOUSE_BUTTON_WHEEL_UP or mb.button_index == MOUSE_BUTTON_WHEEL_DOWN):
			_nudge_yaw(15.0 if mb.button_index == MOUSE_BUTTON_WHEEL_UP else -15.0)
			return EditorPlugin.AFTER_GUI_INPUT_STOP
		if mb.button_index == MOUSE_BUTTON_LEFT:
			if mb.pressed:
				if _raycast_3d(camera, mb.position):
					_begin_stroke()
					_update_cursors()
					_apply_brush(_last_hit)
					return EditorPlugin.AFTER_GUI_INPUT_STOP
			else:
				if _is_stroking:
					_end_stroke()
					return EditorPlugin.AFTER_GUI_INPUT_STOP

	return EditorPlugin.AFTER_GUI_INPUT_PASS


func _nudge_yaw(delta_deg: float) -> void:
	brush_yaw_deg = wrapf(brush_yaw_deg + delta_deg, -180.0, 180.0)
	_update_cursors()
	if on_brush_yaw_changed.is_valid():
		on_brush_yaw_changed.call(brush_yaw_deg)


func _begin_stroke() -> void:
	_is_stroking = true
	_last_stroke_pos = _last_hit
	_last_stroke_msec = Time.get_ticks_msec()
	_stroke_before.clear()
	_stroke_dirty_chunks.clear()


func _end_stroke() -> void:
	_is_stroking = false
	_rebuild_pending_colliders()
	_commit_stroke_undo()
	if on_stroke_finished.is_valid():
		on_stroke_finished.call()


func _voxel_action_name() -> String:
	match mode:
		VoxelBrushMode.CARVE_SPHERE:
			return "Voxel Cave: Escavar 3D"
		VoxelBrushMode.CARVE_CONCAVE_TUNNEL:
			return "Voxel Cave: Escavar Túnel Côncavo"
		VoxelBrushMode.ADD_ROCK:
			return "Voxel Cave: Adicionar Rocha 3D"
		VoxelBrushMode.SMOOTH:
			return "Voxel Cave: Suavizar 3D"
		VoxelBrushMode.ROUGHEN:
			return "Voxel Cave: Detalhar Rocha 3D"
		VoxelBrushMode.FLATTEN_TOP:
			return "Voxel Cave: Aplanar Topo"
		VoxelBrushMode.ADD_WALL_90:
			return "Voxel Cave: Preencher Parede 90°"
		_:
			return "Voxel Cave: Editar"


func _commit_stroke_undo() -> void:
	var count := _stroke_before.size()
	if count == 0 or _root == null or not is_instance_valid(_root):
		_stroke_before.clear()
		_stroke_dirty_chunks.clear()
		return

	var indices := PackedInt32Array()
	var before_vals := PackedFloat32Array()
	var after_vals := PackedFloat32Array()
	indices.resize(count)
	before_vals.resize(count)
	after_vals.resize(count)

	var k := 0
	for v_idx in _stroke_before.keys():
		var idx_i := int(v_idx)
		indices[k] = idx_i
		before_vals[k] = float(_stroke_before[v_idx])
		after_vals[k] = _sdf[idx_i]
		k += 1

	var chunks := _stroke_dirty_chunks.keys()
	_stroke_before.clear()
	_stroke_dirty_chunks.clear()

	var action_name := _voxel_action_name()
	var do_cb := Callable(self, "_apply_voxel_delta").bind(indices, after_vals, chunks)
	var undo_cb := Callable(self, "_apply_voxel_delta").bind(indices, before_vals, chunks)
	if on_undo_action_recorded.is_valid():
		on_undo_action_recorded.call({"name": action_name, "do": do_cb, "undo": undo_cb})
	elif _undo_redo is UndoRedo:
		var ur2 := _undo_redo as UndoRedo
		ur2.create_action(action_name)
		ur2.add_do_method(do_cb)
		ur2.add_undo_method(undo_cb)
		ur2.commit_action(false)


func _apply_voxel_delta(indices: PackedInt32Array, values: PackedFloat32Array, chunks: Array) -> void:
	if not has_voxels():
		return
	var total := _sdf.size()
	for i in range(indices.size()):
		var idx := indices[i]
		if idx >= 0 and idx < total:
			_sdf[idx] = values[i]
	for ch_key in chunks:
		var ck := ch_key as Vector3i
		_rebuild_chunk_node(ck)
		_pending_collider_chunks[ck] = true
	_rebuild_pending_colliders()
	_dirty = true
	if on_stroke_finished.is_valid():
		on_stroke_finished.call()


func is_hex_invaded_by_voxel(local_x: float, local_z: float) -> bool:
	if not has_voxels() or not sync_hex_blockers:
		return false
	var max_x := _min_x + float(_size_x - 1) * _voxel_size
	var max_z := _min_z + float(_size_z - 1) * _voxel_size
	if local_x < _min_x or local_x > max_x or local_z < _min_z or local_z > max_z:
		return false
	return _sample_sdf(local_x, 0.55, local_z) < -0.10 or _sample_sdf(local_x, 1.15, local_z) < -0.10


func _find_voxel_root(node: Node) -> Node3D:
	if node is Node3D and String(node.get_meta("fo_kind", "")) == "cave_voxels":
		return node as Node3D
	for ch in node.get_children():
		var f := _find_voxel_root(ch)
		if f != null:
			return f
	return null


func _find_node_by_name_contains(node: Node, needle: String) -> Node:
	if String(node.name).find(needle) != -1:
		return node
	for ch in node.get_children():
		var f := _find_node_by_name_contains(ch, needle)
		if f != null:
			return f
	return null


func _ensure_cursors() -> void:
	if _root == null:
		return
	var mat := StandardMaterial3D.new()
	mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	mat.albedo_color = Color(1.0, 0.55, 0.18, 0.20)
	mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	mat.cull_mode = BaseMaterial3D.CULL_DISABLED
	mat.depth_draw_mode = BaseMaterial3D.DEPTH_DRAW_DISABLED
	mat.no_depth_test = true

	_cursor_sphere = MeshInstance3D.new()
	_cursor_sphere.name = "_FalloutCaveSphereCursor"
	var sm := SphereMesh.new()
	sm.radius = 1.0
	sm.height = 2.0
	sm.radial_segments = 24
	sm.rings = 12
	_cursor_sphere.mesh = sm
	_cursor_sphere.material_override = mat
	_cursor_sphere.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	_cursor_sphere.visible = false
	_root.add_child(_cursor_sphere)

	_cursor_cylinder = MeshInstance3D.new()
	_cursor_cylinder.name = "_FalloutCaveTunnelCursor"
	var cm := CylinderMesh.new()
	cm.top_radius = 0.85
	cm.bottom_radius = 0.85
	cm.height = _ceiling_y
	cm.radial_segments = 28
	_cursor_cylinder.mesh = cm
	_cursor_cylinder.material_override = mat
	_cursor_cylinder.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	_cursor_cylinder.visible = false
	_root.add_child(_cursor_cylinder)


func _update_cursors() -> void:
	var show := is_active() and _has_hit
	var is_column := mode in [VoxelBrushMode.CARVE_CONCAVE_TUNNEL, VoxelBrushMode.FLATTEN_TOP, VoxelBrushMode.ADD_WALL_90]
	var rx := clampf(brush_radius, 0.25, 12.0)
	var ry := clampf(brush_height, 0.20, 6.0)
	var rz := clampf(brush_radius_z, 0.25, 12.0)
	var yaw_rad := deg_to_rad(brush_yaw_deg)
	if _cursor_sphere != null and is_instance_valid(_cursor_sphere):
		_cursor_sphere.visible = show and not is_column
		_cursor_sphere.position = _last_hit
		_cursor_sphere.rotation = Vector3(0.0, yaw_rad, 0.0)
		_cursor_sphere.scale = Vector3(rx, ry, rz)
	if _cursor_cylinder != null and is_instance_valid(_cursor_cylinder):
		_cursor_cylinder.visible = show and is_column
		var col_h := clampf(ry * 2.0, 0.70, _ceiling_y) if (mode == VoxelBrushMode.CARVE_CONCAVE_TUNNEL or mode == VoxelBrushMode.ADD_WALL_90) else _ceiling_y
		_cursor_cylinder.position = Vector3(_last_hit.x, col_h * 0.5, _last_hit.z)
		_cursor_cylinder.rotation = Vector3(0.0, yaw_rad, 0.0)
		_cursor_cylinder.scale = Vector3(rx, col_h / maxf(0.1, _ceiling_y), rz)


func _raycast_3d(camera: Camera3D, screen_pos: Vector2) -> bool:
	var origin := camera.project_ray_origin(screen_pos)
	var dir := camera.project_ray_normal(screen_pos)
	var space := _root.get_world_3d().direct_space_state
	if space != null:
		# First hit cave walls directly in 3D (supports overhangs, niches, arches, and vertical walls!)
		var q_vox := PhysicsRayQueryParameters3D.create(origin, origin + dir * 400.0, VOXEL_COLLISION_MASK)
		var hit_v := space.intersect_ray(q_vox)
		if not hit_v.is_empty():
			_last_hit = hit_v["position"]
			_has_hit = true
			return true
		# Fallback to floor terrain when sculpting tunnels/pillars from open air
		var q_ter := PhysicsRayQueryParameters3D.create(origin, origin + dir * 400.0, TERRAIN_COLLISION_MASK)
		var hit_t := space.intersect_ray(q_ter)
		if not hit_t.is_empty():
			var p: Vector3 = hit_t["position"]
			_last_hit = Vector3(p.x, 1.15 if mode == VoxelBrushMode.ADD_ROCK else 1.2, p.z)
			_has_hit = true
			return true

	var plane := Plane(Vector3.UP, 1.1)
	var pt = plane.intersects_ray(origin, dir)
	if pt != null:
		_last_hit = pt
		_has_hit = true
		return true
	_has_hit = false
	return false


func _idx(x: int, y: int, z: int) -> int:
	return (z * _size_y + y) * _size_x + x


func _get_voxel(x: int, y: int, z: int) -> float:
	var cx := clampi(x, 0, _size_x - 1)
	var cy := clampi(y, 0, _size_y - 1)
	var cz := clampi(z, 0, _size_z - 1)
	return _sdf[(cz * _size_y + cy) * _size_x + cx]


func _sample_sdf(wx: float, wy: float, wz: float) -> float:
	var gx := (wx - _min_x) / _voxel_size
	var gy := (wy - _min_y) / _voxel_size
	var gz := (wz - _min_z) / _voxel_size
	if gx < 0.0 or gy < 0.0 or gz < 0.0 or gx > float(_size_x - 1) or gy > float(_size_y - 1) or gz > float(_size_z - 1):
		return wy - _ceiling_y
	var x0 := clampi(int(floor(gx)), 0, _size_x - 2)
	var y0 := clampi(int(floor(gy)), 0, _size_y - 2)
	var z0 := clampi(int(floor(gz)), 0, _size_z - 2)
	var tx := clampf(gx - float(x0), 0.0, 1.0)
	var ty := clampf(gy - float(y0), 0.0, 1.0)
	var tz := clampf(gz - float(z0), 0.0, 1.0)

	var c000 := _get_voxel(x0, y0, z0)
	var c100 := _get_voxel(x0 + 1, y0, z0)
	var c010 := _get_voxel(x0, y0 + 1, z0)
	var c110 := _get_voxel(x0 + 1, y0 + 1, z0)
	var c001 := _get_voxel(x0, y0, z0 + 1)
	var c101 := _get_voxel(x0 + 1, y0, z0 + 1)
	var c011 := _get_voxel(x0, y0 + 1, z0 + 1)
	var c111 := _get_voxel(x0 + 1, y0 + 1, z0 + 1)

	var c00 := lerpf(c000, c100, tx)
	var c10 := lerpf(c010, c110, tx)
	var c01 := lerpf(c001, c101, tx)
	var c11 := lerpf(c011, c111, tx)
	return lerpf(lerpf(c00, c10, ty), lerpf(c01, c11, ty), tz)


func _sample_normal(wx: float, wy: float, wz: float) -> Vector3:
	var h := _voxel_size * 0.55
	var dx := _sample_sdf(wx + h, wy, wz) - _sample_sdf(wx - h, wy, wz)
	var dy := _sample_sdf(wx, wy + h, wz) - _sample_sdf(wx, wy - h, wz)
	var dz := _sample_sdf(wx, wy, wz + h) - _sample_sdf(wx, wy, wz - h)
	var v := Vector3(dx, dy, dz)
	return v.normalized() if v.length_squared() > 1e-10 else Vector3.UP


static func _smooth_falloff(t: float) -> float:
	if t >= 1.0:
		return 0.0
	if t <= 0.0:
		return 1.0
	return 0.5 * (1.0 + cos(t * PI))


static func _concave_profile_mult(wy: float, tunnel_h: float, ceiling_y: float = 2.42) -> float:
	var h := clampf(wy / maxf(0.5, tunnel_h), 0.0, 1.2)
	var open_top := tunnel_h >= ceiling_y - 0.05
	if wy >= tunnel_h - 0.16:
		return 0.78 if open_top else 0.0
	if h > 0.74:
		var t := clampf((h - 0.74) / 0.20, 0.0, 1.0)
		var top_r := 0.78 if open_top else 0.56
		return lerpf(1.08, top_r, t)
	if h >= 0.24:
		var u := (h - 0.24) / 0.50
		return 1.04 + 0.16 * sin(u * PI)
	var f := clampf(h / 0.24, 0.0, 1.0)
	return 0.80 + 0.24 * f


static func _rock_noise_3d(x: float, y: float, z: float) -> float:
	var a := sin(x * 1.9 + z * 1.3 + y * 2.1) * cos(z * 2.3 - x * 1.1)
	var b := sin(x * 4.3 - y * 3.7 + z * 3.9) * 0.5
	var c := cos(x * 7.1 + z * 6.7 - y * 5.3) * 0.25
	return (a + b + c) / 1.75


func _apply_brush(center: Vector3) -> void:
	var rx := clampf(brush_radius, 0.25, 12.0)
	var ry := clampf(brush_height, 0.20, 6.0)
	var rz := clampf(brush_radius_z, 0.25, 12.0)
	var s := clampf(brush_strength, 0.02, 1.0)
	var yaw_rad := deg_to_rad(brush_yaw_deg)
	var cos_y := cos(yaw_rad)
	var sin_y := sin(yaw_rad)
	var eff_rx := rx * 1.25 if mode == VoxelBrushMode.CARVE_CONCAVE_TUNNEL else rx
	var eff_rz := rz * 1.25 if mode == VoxelBrushMode.CARVE_CONCAVE_TUNNEL else rz
	var half_x := absf(cos_y) * eff_rx + absf(sin_y) * eff_rz
	var half_z := absf(sin_y) * eff_rx + absf(cos_y) * eff_rz
	var col_h := clampf(ry * 2.0, 0.70, _ceiling_y)
	var min_r3 := minf(rx, minf(ry, rz))

	var gx0 := clampi(int(floor((center.x - half_x - _min_x) / _voxel_size)) - 1, 1, _size_x - 2)
	var gx1 := clampi(int(ceil((center.x + half_x - _min_x) / _voxel_size)) + 1, 1, _size_x - 2)
	var gz0 := clampi(int(floor((center.z - half_z - _min_z) / _voxel_size)) - 1, 1, _size_z - 2)
	var gz1 := clampi(int(ceil((center.z + half_z - _min_z) / _voxel_size)) + 1, 1, _size_z - 2)
	var is_col := mode in [VoxelBrushMode.CARVE_CONCAVE_TUNNEL, VoxelBrushMode.FLATTEN_TOP, VoxelBrushMode.ADD_WALL_90]
	var gy0 := 0 if is_col else clampi(int(floor((center.y - ry - _min_y) / _voxel_size)) - 1, 0, _size_y - 1)
	var gy1 := (_size_y - 1) if is_col else clampi(int(ceil((center.y + ry - _min_y) / _voxel_size)) + 1, 0, _size_y - 1)

	var snapshot := _sdf.duplicate() if mode == VoxelBrushMode.SMOOTH else PackedFloat32Array()
	var dirty_chunks := {}

	for z in range(gz0, gz1 + 1):
		var wz := _min_z + float(z) * _voxel_size
		var dz := wz - center.z
		for y in range(gy0, gy1 + 1):
			var wy := _min_y + float(y) * _voxel_size
			var dy := wy - center.y
			var ny_r := dy / ry
			var ny_r2 := ny_r / ry
			var row := (z * _size_y + y) * _size_x
			for x in range(gx0, gx1 + 1):
				var wx := _min_x + float(x) * _voxel_size
				var dx := wx - center.x
				# Transform world offset (dx, dz) into brush-local rotated XZ frame
				var lx := dx * cos_y - dz * sin_y
				var lz := dx * sin_y + dz * cos_y
				var i := row + x
				var cur := _sdf[i]
				var next := cur

				match mode:
					VoxelBrushMode.CARVE_SPHERE:
						var nx_r := lx / rx
						var nz_r := lz / rz
						var k0 := sqrt(nx_r * nx_r + ny_r * ny_r + nz_r * nz_r)
						if k0 >= 1.0:
							continue
						var w := _smooth_falloff(k0)
						var target := min_r3
						if k0 > 1e-5:
							var nx_r2 := nx_r / rx
							var nz_r2 := nz_r / rz
							var k1 := sqrt(nx_r2 * nx_r2 + ny_r2 * ny_r2 + nz_r2 * nz_r2)
							target = k0 * (1.0 - k0) / maxf(k1, 1e-6)
						if target > cur:
							var step_m := (s * s * 0.34 + s * 0.03) * w
							next = minf(target, cur + step_m)

					VoxelBrushMode.CARVE_CONCAVE_TUNNEL:
						if wy > col_h:
							if col_h >= _ceiling_y - 0.02:
								var cx0 := lx / eff_rx
								var cz0 := lz / eff_rz
								if cx0 * cx0 + cz0 * cz0 < 1.0 and cur < wy - _ceiling_y:
									next = maxf(cur, wy - _ceiling_y)
							else:
								continue
						else:
							var mult := _concave_profile_mult(wy, col_h, _ceiling_y)
							if mult <= 0.01:
								continue
							var erx := rx * mult
							var erz := rz * mult
							var ux := lx / erx
							var uz := lz / erz
							var k0 := sqrt(ux * ux + uz * uz)
							if k0 >= 1.0:
								continue
							var w := _smooth_falloff(k0)
							var target := minf(erx, erz)
							if k0 > 1e-5:
								var k1 := sqrt((ux / erx) * (ux / erx) + (uz / erz) * (uz / erz))
								target = k0 * (1.0 - k0) / maxf(k1, 1e-6)
							if target > cur:
								var step_m := (s * s * 0.36 + s * 0.03) * w
								next = minf(target, cur + step_m)

					VoxelBrushMode.ADD_ROCK:
						var nx_r := lx / rx
						var nz_r := lz / rz
						var k0 := sqrt(nx_r * nx_r + ny_r * ny_r + nz_r * nz_r)
						if k0 >= 1.0:
							continue
						var w := _smooth_falloff(k0)
						var sd_rock := -min_r3
						if k0 > 1e-5:
							var nx_r2 := nx_r / rx
							var nz_r2 := nz_r / rz
							var k1 := sqrt(nx_r2 * nx_r2 + ny_r2 * ny_r2 + nz_r2 * nz_r2)
							sd_rock = k0 * (k0 - 1.0) / maxf(k1, 1e-6)
						var clamped_target := maxf(sd_rock, wy - _ceiling_y)
						if clamped_target < cur:
							var step_m := (s * s * 0.34 + s * 0.03) * w
							next = maxf(clamped_target, cur - step_m)
						if wy > _ceiling_y:
							next = maxf(next, wy - _ceiling_y)

					VoxelBrushMode.ADD_WALL_90:
						var ux := lx / rx
						var uz := lz / rz
						var k0 := sqrt(ux * ux + uz * uz)
						if k0 >= 1.0:
							continue
						if wy > _ceiling_y:
							if cur < wy - _ceiling_y:
								next = maxf(cur, wy - _ceiling_y)
							else:
								continue
						else:
							var w := _smooth_falloff(k0)
							var sd_2d := -minf(rx, rz)
							if k0 > 1e-5:
								var k1 := sqrt((ux / rx) * (ux / rx) + (uz / rz) * (uz / rz))
								sd_2d = k0 * (k0 - 1.0) / maxf(k1, 1e-6)
							var sd_col := maxf(sd_2d, wy - col_h)
							var step_m := (s * s * 0.38 + s * 0.03) * w
							if wy <= col_h:
								if sd_col < cur:
									next = maxf(sd_col, cur - step_m)
							elif cur < wy - col_h:
								next = minf(wy - col_h, cur + step_m * 0.5)

					VoxelBrushMode.SMOOTH:
						if y <= 0 or y >= _size_y - 1:
							continue
						var nx_r := lx / rx
						var nz_r := lz / rz
						var k0 := sqrt(nx_r * nx_r + ny_r * ny_r + nz_r * nz_r)
						if k0 >= 1.0:
							continue
						var w := _smooth_falloff(k0)
						var avg := (
							snapshot[_idx(x - 1, y, z)] + snapshot[_idx(x + 1, y, z)] +
							snapshot[_idx(x, y - 1, z)] + snapshot[_idx(x, y + 1, z)] +
							snapshot[_idx(x, y, z - 1)] + snapshot[_idx(x, y, z + 1)] +
							snapshot[i] * 2.0) / 8.0
						next = cur + (avg - cur) * clampf((s * s * 0.55 + s * 0.12) * w, 0.0, 1.0)

					VoxelBrushMode.ROUGHEN:
						if absf(cur) > _voxel_size * 3.8 or wy > _ceiling_y - 0.12:
							continue
						var nx_r := lx / rx
						var nz_r := lz / rz
						var k0 := sqrt(nx_r * nx_r + ny_r * ny_r + nz_r * nz_r)
						if k0 >= 1.0:
							continue
						var w := _smooth_falloff(k0)
						next = cur + _rock_noise_3d(wx, wy, wz) * ((s * s * 0.22 + s * 0.02) * w)

					VoxelBrushMode.FLATTEN_TOP:
						if wy < _ceiling_y - 0.80:
							continue
						var ux := lx / rx
						var uz := lz / rz
						var k0 := sqrt(ux * ux + uz * uz)
						if k0 >= 1.0:
							continue
						var w := _smooth_falloff(k0)
						var plane_sdf := wy - _ceiling_y
						var step_m := (s * s * 0.34 + s * 0.03) * w
						if wy > _ceiling_y and cur < plane_sdf:
							next = minf(plane_sdf, cur + step_m)
						elif wy <= _ceiling_y and cur < 0.35 and plane_sdf < cur:
							next = maxf(plane_sdf, cur - step_m)

				next = clampf(next, -8.0, 8.0)
				if absf(next - cur) > 0.00002:
					if _is_stroking and not _stroke_before.has(i):
						_stroke_before[i] = cur
					_sdf[i] = next
					for oz in range(-2, 3):
						for oy in range(-1, 2):
							for ox in range(-2, 3):
								var nx := clampi(x + ox, 0, _size_x - 2)
								var ny := clampi(y + oy, 0, _size_y - 2)
								var nz := clampi(z + oz, 0, _size_z - 2)
								var ck := Vector3i(nx / CHUNK_SIZE, ny / CHUNK_SIZE, nz / CHUNK_SIZE)
								dirty_chunks[ck] = true
								if _is_stroking:
									_stroke_dirty_chunks[ck] = true

	if dirty_chunks.size() > 0:
		_dirty = true
		for ch_key in dirty_chunks.keys():
			_rebuild_chunk_node(ch_key)
			_pending_collider_chunks[ch_key] = true


func _rebuild_chunk_node(ck: Vector3i) -> void:
	var mesh := _build_chunk_surface_nets(ck.x, ck.y, ck.z)
	var existing: MeshInstance3D = _chunk_nodes.get(ck, null)
	if mesh == null:
		if existing != null and is_instance_valid(existing):
			existing.queue_free()
		_chunk_nodes.erase(ck)
		return

	if existing == null or not is_instance_valid(existing):
		existing = MeshInstance3D.new()
		existing.name = "VoxelChunk_%d_%d_%d" % [ck.x, ck.y, ck.z]
		existing.material_override = _cavern_mat
		existing.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON
		existing.set_meta("fo_chunk", ck)
		_voxel_root.add_child(existing)
		existing.owner = _root
		_chunk_nodes[ck] = existing

	existing.mesh = mesh


func _rebuild_pending_colliders() -> void:
	for ck in _pending_collider_chunks.keys():
		var mi: MeshInstance3D = _chunk_nodes.get(ck, null)
		if mi == null or not is_instance_valid(mi) or mi.mesh == null:
			continue
		var old_col := mi.get_node_or_null("EditorCaveVoxelCollider")
		if old_col != null:
			old_col.queue_free()
		var shape := mi.mesh.create_trimesh_shape()
		if shape == null:
			continue
		var body := StaticBody3D.new()
		body.name = "EditorCaveVoxelCollider"
		body.collision_layer = VOXEL_COLLISION_MASK
		body.collision_mask = 0
		var cs := CollisionShape3D.new()
		cs.name = "VoxelShape"
		cs.shape = shape
		body.add_child(cs)
		mi.add_child(body)
	_pending_collider_chunks.clear()


func _build_chunk_surface_nets(chunk_x: int, chunk_y: int, chunk_z: int) -> ArrayMesh:
	var x0 := chunk_x * CHUNK_SIZE
	var y0 := chunk_y * CHUNK_SIZE
	var z0 := chunk_z * CHUNK_SIZE
	var x1 := mini(x0 + CHUNK_SIZE, _size_x - 1)
	var y1 := mini(y0 + CHUNK_SIZE, _size_y - 1)
	var z1 := mini(z0 + CHUNK_SIZE, _size_z - 1)
	if x0 >= x1 or y0 >= y1 or z0 >= z1:
		return null

	var hx0 := maxi(0, x0 - 1)
	var hy0 := maxi(0, y0 - 1)
	var hz0 := maxi(0, z0 - 1)
	var dim_x := x1 - hx0
	var dim_y := y1 - hy0
	var dim_z := z1 - hz0

	var cell_to_vert := PackedInt32Array()
	cell_to_vert.resize(dim_x * dim_y * dim_z)
	cell_to_vert.fill(-1)

	var verts := PackedVector3Array()
	var norms := PackedVector3Array()
	var cols := PackedColorArray()
	var indices := PackedInt32Array()

	var cval := PackedFloat32Array()
	cval.resize(8)

	for cz in range(hz0, z1):
		for cy in range(hy0, y1):
			for cx in range(hx0, x1):
				var mask := 0
				for i in range(8):
					var v := _get_voxel(cx + (i & 1), cy + ((i >> 1) & 1), cz + ((i >> 2) & 1))
					cval[i] = v
					if v < 0.0:
						mask |= (1 << i)
				if mask == 0 or mask == 255:
					continue

				var sum := Vector3.ZERO
				var crossings := 0
				for e in range(12):
					var a: int = CUBE_EDGES[e][0]
					var b: int = CUBE_EDGES[e][1]
					var va := cval[a]
					var vb := cval[b]
					if (va < 0.0) == (vb < 0.0):
						continue
					var denom := va - vb
					var t := clampf(va / denom, 0.0, 1.0) if absf(denom) > 1e-7 else 0.5
					var pa := Vector3(float(a & 1), float((a >> 1) & 1), float((a >> 2) & 1))
					var pb := Vector3(float(b & 1), float((b >> 1) & 1), float((b >> 2) & 1))
					sum += pa.lerp(pb, t)
					crossings += 1
				if crossings == 0:
					continue

				var avg := sum / float(crossings)
				var wp := Vector3(
					_min_x + (float(cx) + avg.x) * _voxel_size,
					_min_y + (float(cy) + avg.y) * _voxel_size,
					_min_z + (float(cz) + avg.z) * _voxel_size)
				var nrm := _sample_normal(wp.x, wp.y, wp.z)
				var overhang := clampf(-nrm.y * 0.75 + (1.0 - absf(nrm.y)) * 0.22, 0.0, 1.0)
				var damp := clampf((0.55 - wp.y) / 0.55, 0.0, 1.0) * 0.55

				var slot := ((cz - hz0) * dim_y + (cy - hy0)) * dim_x + (cx - hx0)
				cell_to_vert[slot] = verts.size()
				verts.append(wp)
				norms.append(nrm)
				cols.append(Color(overhang, damp, 0.0, 1.0))

	if verts.is_empty():
		return null

	for z in range(z0, z1):
		for y in range(y0, y1):
			for x in range(x0, x1):
				var s0 := _get_voxel(x, y, z)
				if y > 0 and z > 0:
					var sx := _get_voxel(x + 1, y, z)
					if (s0 < 0.0) != (sx < 0.0):
						_emit_quad(verts, indices,
							cell_to_vert[((z - hz0) * dim_y + (y - hy0)) * dim_x + (x - hx0)],
							cell_to_vert[((z - hz0) * dim_y + (y - 1 - hy0)) * dim_x + (x - hx0)],
							cell_to_vert[((z - 1 - hz0) * dim_y + (y - 1 - hy0)) * dim_x + (x - hx0)],
							cell_to_vert[((z - 1 - hz0) * dim_y + (y - hy0)) * dim_x + (x - hx0)],
							Vector3(1.0 if s0 < 0.0 else -1.0, 0.0, 0.0))
				if x > 0 and z > 0:
					var sy := _get_voxel(x, y + 1, z)
					if (s0 < 0.0) != (sy < 0.0):
						_emit_quad(verts, indices,
							cell_to_vert[((z - hz0) * dim_y + (y - hy0)) * dim_x + (x - hx0)],
							cell_to_vert[((z - 1 - hz0) * dim_y + (y - hy0)) * dim_x + (x - hx0)],
							cell_to_vert[((z - 1 - hz0) * dim_y + (y - hy0)) * dim_x + (x - 1 - hx0)],
							cell_to_vert[((z - hz0) * dim_y + (y - hy0)) * dim_x + (x - 1 - hx0)],
							Vector3(0.0, 1.0 if s0 < 0.0 else -1.0, 0.0))
				if x > 0 and y > 0:
					var sz := _get_voxel(x, y, z + 1)
					if (s0 < 0.0) != (sz < 0.0):
						_emit_quad(verts, indices,
							cell_to_vert[((z - hz0) * dim_y + (y - hy0)) * dim_x + (x - hx0)],
							cell_to_vert[((z - hz0) * dim_y + (y - hy0)) * dim_x + (x - 1 - hx0)],
							cell_to_vert[((z - hz0) * dim_y + (y - 1 - hy0)) * dim_x + (x - 1 - hx0)],
							cell_to_vert[((z - hz0) * dim_y + (y - 1 - hy0)) * dim_x + (x - hx0)],
							Vector3(0.0, 0.0, 1.0 if s0 < 0.0 else -1.0))

	if indices.is_empty():
		return null

	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = verts
	arrays[Mesh.ARRAY_NORMAL] = norms
	arrays[Mesh.ARRAY_COLOR] = cols
	arrays[Mesh.ARRAY_INDEX] = indices
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return mesh


static func _emit_quad(verts: PackedVector3Array, indices: PackedInt32Array, v0: int, v1: int, v2: int, v3: int, out_dir: Vector3) -> void:
	if v0 < 0 or v1 < 0 or v2 < 0 or v3 < 0:
		return
	var p0 := verts[v0]
	var p1 := verts[v1]
	var p2 := verts[v2]
	var fn := (p2 - p0).cross(p1 - p0)
	if fn.dot(out_dir) >= 0.0:
		indices.append(v0); indices.append(v1); indices.append(v2)
		indices.append(v0); indices.append(v2); indices.append(v3)
	else:
		indices.append(v0); indices.append(v3); indices.append(v2)
		indices.append(v0); indices.append(v2); indices.append(v1)


func _load_fvox(path: String) -> bool:
	_loaded = false
	if not FileAccess.file_exists(path):
		return false
	var f := FileAccess.open(path, FileAccess.READ)
	if f == null:
		return false
	var magic := f.get_buffer(4).get_string_from_ascii()
	if magic != "FVOX":
		f.close()
		return false
	var ver := f.get_32()
	if ver != 1:
		f.close()
		return false
	_voxel_size = f.get_float()
	_min_x = f.get_float()
	_min_y = f.get_float()
	_min_z = f.get_float()
	_size_x = f.get_32()
	_size_y = f.get_32()
	_size_z = f.get_32()
	_ceiling_y = f.get_float()
	var raw_len := f.get_32()
	var remaining := f.get_length() - f.get_position()
	var comp := f.get_buffer(remaining)
	f.close()

	var raw := comp.decompress(raw_len, FileAccess.COMPRESSION_DEFLATE)
	if raw.size() != raw_len:
		push_error("FalloutCaveVoxelBrush: failed to decompress FVOX payload (%d vs %d)." % [raw.size(), raw_len])
		return false

	var count := _size_x * _size_y * _size_z
	_sdf = PackedFloat32Array()
	_sdf.resize(count)
	for i in range(count):
		var q := raw.decode_s16(i * 2)
		_sdf[i] = float(q) * 0.001
	_loaded = true
	return true


func _save_fvox(path: String) -> bool:
	if not _loaded:
		return false
	var count := _sdf.size()
	var raw := PackedByteArray()
	raw.resize(count * 2)
	for i in range(count):
		var q := clampi(int(round(_sdf[i] * 1000.0)), -32767, 32767)
		raw.encode_s16(i * 2, q)

	var comp := raw.compress(FileAccess.COMPRESSION_DEFLATE)
	DirAccess.make_dir_recursive_absolute(path.get_base_dir())
	var f := FileAccess.open(path, FileAccess.WRITE)
	if f == null:
		return false
	f.store_buffer("FVOX".to_ascii_buffer())
	f.store_32(1)
	f.store_float(_voxel_size)
	f.store_float(_min_x)
	f.store_float(_min_y)
	f.store_float(_min_z)
	f.store_32(_size_x)
	f.store_32(_size_y)
	f.store_32(_size_z)
	f.store_float(_ceiling_y)
	f.store_32(raw.size())
	f.store_buffer(comp)
	f.close()
	return true
