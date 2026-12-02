@tool
class_name FalloutHexOverlayTool
extends RefCounted

## Full-map hexagonal grid overlay, real navigation blocked-hex visualization, Hex Brush (block/unblock),
## and Critter hex-snapping for the Fallout Map Editor.

const _HexGrid := preload("res://addons/fallout_map_editor/hex_grid_helper.gd")
const _Serializer := preload("res://addons/fallout_map_editor/override_serializer.gd")
const _TerrainTool := preload("res://addons/fallout_map_editor/terrain_brush_tool.gd")
const _VoxelTool := preload("res://addons/fallout_map_editor/cave_voxel_brush_tool.gd")

enum HexBrushMode {
	OFF = 0,
	BLOCK = 1,
	UNBLOCK = 2,
	CLEAR = 3,
}

# Exact flat-top hex geometry matching src/Geometry/FalloutGrid.cs (apothem = 0.5, circumradius = 1 / sqrt(3))
const HEX_OUTLINE_R := 0.562
const HEX_FILL_R := 0.525
const MAX_FALLBACK_HEXES := 20000

const COL_FREE_LINE := Color(0.32, 0.84, 0.68, 0.36)
const COL_BLOCKED_LINE := Color(1.0, 0.28, 0.20, 0.88)
const COL_BLOCKED_FILL := Color(0.95, 0.18, 0.14, 0.34)
const COL_MANUAL_BLOCK_LINE := Color(1.0, 0.10, 0.10, 0.98)
const COL_MANUAL_BLOCK_FILL := Color(1.0, 0.08, 0.08, 0.50)
const COL_MANUAL_UNBLOCK_LINE := Color(0.18, 0.98, 0.42, 0.96)
const COL_MANUAL_UNBLOCK_FILL := Color(0.14, 0.92, 0.36, 0.38)
const COL_DOOR_LINE := Color(1.0, 0.68, 0.16, 0.94)
const COL_DOOR_FILL := Color(1.0, 0.62, 0.10, 0.36)
const COL_EXIT_LINE := Color(0.20, 0.78, 1.0, 0.94)
const COL_EXIT_FILL := Color(0.14, 0.68, 1.0, 0.36)
const COL_HAZARD_LINE := Color(0.76, 0.98, 0.18, 0.82)
const COL_HAZARD_FILL := Color(0.70, 0.94, 0.12, 0.26)

var brush_mode: int = HexBrushMode.OFF
var show_grid: bool = false
var blocked_hexes: Array = []
var unblocked_hexes: Array = []
var on_hex_stats_changed: Callable
var on_undo_action_recorded: Callable

var _root: Node3D
var _terrain_tool: _TerrainTool
var _voxel_tool: _VoxelTool
var _origin_x: float = 0.0
var _origin_z: float = 0.0

var _map_hexes: PackedInt32Array = PackedInt32Array()
var _has_nav_metadata: bool = false
var _base_blocked_set: Dictionary = {} # int -> true
var _voxel_blocked_set: Dictionary = {} # int -> true (live voxel preview delta)
var _exit_set: Dictionary = {} # int -> true
var _hazard_set: Dictionary = {} # int -> true
var _door_set: Dictionary = {} # int -> true

var _overlay_lines_node: MeshInstance3D
var _overlay_fill_node: MeshInstance3D
var _markers_lines_node: MeshInstance3D
var _markers_fill_node: MeshInstance3D
var _is_painting := false
var _grid_dirty := true
var _undo_redo: Object
var _stroke_blocked_before: Array = []
var _stroke_unblocked_before: Array = []


func set_undo_redo(ur: Object) -> void:
	_undo_redo = ur

# Precomputed flat-top unit hex corners (0, 60, 120, 180, 240, 300 deg)
var _ux: PackedFloat32Array = PackedFloat32Array()
var _uz: PackedFloat32Array = PackedFloat32Array()


func _init() -> void:
	_ux.resize(6)
	_uz.resize(6)
	for i in range(6):
		var a := float(i) * PI / 3.0
		_ux[i] = cos(a)
		_uz[i] = sin(a)


func bind_scene(root: Node3D, terrain_tool: _TerrainTool = null, voxel_tool: _VoxelTool = null) -> void:
	unbind()
	if root == null or not root.has_meta("fo_editor_scene"):
		return
	_root = root
	_terrain_tool = terrain_tool
	_voxel_tool = voxel_tool
	_origin_x = float(root.get_meta("fo_origin_x", 0.0))
	_origin_z = float(root.get_meta("fo_origin_z", 0.0))

	var map_name := String(root.get_meta("fo_map_name", ""))
	var elev := int(root.get_meta("fo_elevation", 0))
	var existing := _Serializer.load_existing_document(map_name, elev)
	blocked_hexes = []
	unblocked_hexes = []
	if existing.has("hex_blocks") and typeof(existing["hex_blocks"]) == TYPE_DICTIONARY:
		var hb: Dictionary = existing["hex_blocks"]
		if hb.has("block") and hb["block"] is Array:
			for h in hb["block"]:
				blocked_hexes.append(int(h))
		if hb.has("unblock") and hb["unblock"] is Array:
			for h in hb["unblock"]:
				unblocked_hexes.append(int(h))

	_load_map_navigation_data()
	_ensure_visual_nodes()
	rebuild_markers()
	_grid_dirty = true
	if show_grid:
		rebuild_full_map_grid()


func unbind() -> void:
	for n in [_overlay_lines_node, _overlay_fill_node, _markers_lines_node, _markers_fill_node]:
		if n != null and is_instance_valid(n):
			n.queue_free()
	_overlay_lines_node = null
	_overlay_fill_node = null
	_markers_lines_node = null
	_markers_fill_node = null
	_root = null
	_terrain_tool = null
	_voxel_tool = null
	_map_hexes = PackedInt32Array()
	_has_nav_metadata = false
	_base_blocked_set.clear()
	_voxel_blocked_set.clear()
	_exit_set.clear()
	_hazard_set.clear()
	_door_set.clear()
	_is_painting = false
	_grid_dirty = true


func is_active() -> bool:
	return brush_mode != HexBrushMode.OFF and _root != null and is_instance_valid(_root)


func has_navigation_metadata() -> bool:
	return _has_nav_metadata


func get_stats() -> Dictionary:
	var manual_block_set := {}
	for h in blocked_hexes:
		manual_block_set[int(h)] = true
	var manual_unblock_set := {}
	for h in unblocked_hexes:
		manual_unblock_set[int(h)] = true

	var blocked_count := 0
	for h in _map_hexes:
		if manual_block_set.has(h):
			blocked_count += 1
		elif not manual_unblock_set.has(h) and (_base_blocked_set.has(h) or _voxel_blocked_set.has(h)):
			blocked_count += 1
	return {
		"total": _map_hexes.size(),
		"blocked": blocked_count,
		"manual_blocked": blocked_hexes.size(),
		"manual_unblocked": unblocked_hexes.size(),
		"has_nav": _has_nav_metadata,
	}


func set_show_grid(enabled: bool) -> void:
	show_grid = enabled
	if _overlay_lines_node != null and is_instance_valid(_overlay_lines_node):
		if enabled and _grid_dirty:
			rebuild_full_map_grid()
		_overlay_lines_node.visible = enabled
		_overlay_fill_node.visible = enabled
	# Hide standalone manual markers when full grid already draws them (prevents duplicate alpha stacking)
	if _markers_lines_node != null and is_instance_valid(_markers_lines_node):
		_markers_lines_node.visible = not enabled
		_markers_fill_node.visible = not enabled


func refresh_voxel_blocks(voxel_tool: _VoxelTool = null) -> void:
	if voxel_tool != null:
		_voxel_tool = voxel_tool
	_voxel_blocked_set.clear()
	if _voxel_tool != null and _voxel_tool.has_voxels() and _voxel_tool.sync_hex_blockers:
		for h in _map_hexes:
			if _exit_set.has(h) or _door_set.has(h):
				continue
			var pt := _HexGrid.hex_center_local(h, _origin_x, _origin_z)
			if _voxel_tool.is_hex_invaded_by_voxel(pt.x, pt.y):
				_voxel_blocked_set[h] = true
	_grid_dirty = true
	if show_grid:
		rebuild_full_map_grid()
	if on_hex_stats_changed.is_valid():
		on_hex_stats_changed.call()


func handle_3d_input(camera: Camera3D, event: InputEvent, terrain_tool: _TerrainTool) -> int:
	if not is_active():
		return EditorPlugin.AFTER_GUI_INPUT_PASS

	if event is InputEventMouseButton:
		var mb := event as InputEventMouseButton
		if mb.button_index == MOUSE_BUTTON_LEFT:
			if mb.pressed:
				var hit := _raycast_ground(camera, mb.position)
				if hit.get("ok", false):
					_is_painting = true
					_stroke_blocked_before = blocked_hexes.duplicate()
					_stroke_unblocked_before = unblocked_hexes.duplicate()
					_paint_hex_at(hit["pos"], terrain_tool)
					return EditorPlugin.AFTER_GUI_INPUT_STOP
			else:
				if _is_painting:
					_is_painting = false
					_commit_hex_stroke_undo()
					if show_grid and _grid_dirty:
						rebuild_full_map_grid()
					if on_hex_stats_changed.is_valid():
						on_hex_stats_changed.call()
					return EditorPlugin.AFTER_GUI_INPUT_STOP

	elif event is InputEventMouseMotion and _is_painting:
		var mm := event as InputEventMouseMotion
		if (mm.button_mask & MOUSE_BUTTON_MASK_LEFT) == 0:
			_is_painting = false
			_commit_hex_stroke_undo()
			if show_grid and _grid_dirty:
				rebuild_full_map_grid()
			if on_hex_stats_changed.is_valid():
				on_hex_stats_changed.call()
			return EditorPlugin.AFTER_GUI_INPUT_PASS
		var hit := _raycast_ground(camera, mm.position)
		if hit.get("ok", false):
			_paint_hex_at(hit["pos"], terrain_tool)
			return EditorPlugin.AFTER_GUI_INPUT_STOP

	return EditorPlugin.AFTER_GUI_INPUT_PASS


func _commit_hex_stroke_undo() -> void:
	if _root == null or not is_instance_valid(_root):
		return
	if blocked_hexes == _stroke_blocked_before and unblocked_hexes == _stroke_unblocked_before:
		return
	var before_b := _stroke_blocked_before.duplicate()
	var before_u := _stroke_unblocked_before.duplicate()
	var after_b := blocked_hexes.duplicate()
	var after_u := unblocked_hexes.duplicate()
	var do_cb := Callable(self, "_apply_hex_lists").bind(after_b, after_u)
	var undo_cb := Callable(self, "_apply_hex_lists").bind(before_b, before_u)
	if on_undo_action_recorded.is_valid():
		on_undo_action_recorded.call({"name": "Hex Brush: Editar Bloqueios", "do": do_cb, "undo": undo_cb})
	elif _undo_redo is UndoRedo:
		var ur2 := _undo_redo as UndoRedo
		ur2.create_action("Hex Brush: Editar Bloqueios")
		ur2.add_do_method(do_cb)
		ur2.add_undo_method(undo_cb)
		ur2.commit_action(false)


func _apply_hex_lists(new_blocked: Array, new_unblocked: Array) -> void:
	if _root == null or not is_instance_valid(_root):
		return
	blocked_hexes = new_blocked.duplicate()
	unblocked_hexes = new_unblocked.duplicate()
	_grid_dirty = true
	rebuild_markers()
	if show_grid:
		rebuild_full_map_grid()
	if on_hex_stats_changed.is_valid():
		on_hex_stats_changed.call()


func snap_critter_node(node: Node3D, terrain_tool: _TerrainTool) -> Dictionary:
	if _root == null or node == null:
		return {"ok": false}
	var hex := _HexGrid.hex_at_local(node.position.x, node.position.z, _origin_x, _origin_z)
	if hex < 0:
		return {"ok": false}
	var center := _HexGrid.hex_center_local(hex, _origin_x, _origin_z)
	var gy := terrain_tool.sample_terrain_y(center.x, center.y) if terrain_tool != null else 0.0
	var facing := _HexGrid.yaw_to_hex_facing(node.rotation.y)
	var snapped_yaw := _HexGrid.hex_facing_to_yaw(facing)
	node.position = Vector3(center.x, gy, center.y)
	node.rotation = Vector3(0.0, snapped_yaw, 0.0)
	node.set_meta("fo_current_hex", hex)
	node.set_meta("fo_current_facing", facing)
	return {"ok": true, "hex": hex, "facing": facing}


func rotate_critter_facing(node: Node3D, delta_steps: int) -> int:
	var cur := _HexGrid.yaw_to_hex_facing(node.rotation.y)
	var next := ((cur + delta_steps) % 6 + 6) % 6
	node.rotation = Vector3(0.0, _HexGrid.hex_facing_to_yaw(next), 0.0)
	node.set_meta("fo_current_facing", next)
	return next


func _load_map_navigation_data() -> void:
	_base_blocked_set.clear()
	_voxel_blocked_set.clear()
	_exit_set.clear()
	_hazard_set.clear()
	_door_set.clear()
	_has_nav_metadata = false

	if _root.has_meta("fo_nav_map_hexes"):
		var raw_map = _root.get_meta("fo_nav_map_hexes")
		if raw_map is PackedInt32Array and raw_map.size() > 0:
			_map_hexes = raw_map
			_has_nav_metadata = true
		elif raw_map is Array and raw_map.size() > 0:
			_map_hexes = PackedInt32Array()
			_map_hexes.resize(raw_map.size())
			for i in range(raw_map.size()):
				_map_hexes[i] = int(raw_map[i])
			_has_nav_metadata = true

	if _has_nav_metadata:
		_fill_int_set(_root.get_meta("fo_nav_base_blocked_hexes", PackedInt32Array()), _base_blocked_set)
		_fill_int_set(_root.get_meta("fo_nav_exit_hexes", PackedInt32Array()), _exit_set)
		_fill_int_set(_root.get_meta("fo_nav_hazard_hexes", PackedInt32Array()), _hazard_set)
		_fill_int_set(_root.get_meta("fo_nav_door_hexes", PackedInt32Array()), _door_set)
	else:
		# Fallback for older exported .scn files without fo_nav_map_hexes: cover the ENTIRE terrain/scene XZ bounds!
		_map_hexes = _collect_fallback_full_map_hexes()

	if _voxel_tool != null and _voxel_tool.has_voxels() and _voxel_tool.sync_hex_blockers:
		for h in _map_hexes:
			if _exit_set.has(h) or _door_set.has(h):
				continue
			var pt := _HexGrid.hex_center_local(h, _origin_x, _origin_z)
			if _voxel_tool.is_hex_invaded_by_voxel(pt.x, pt.y):
				_voxel_blocked_set[h] = true


static func _fill_int_set(raw, target: Dictionary) -> void:
	if raw is PackedInt32Array or raw is Array:
		for h in raw:
			target[int(h)] = true


func _collect_fallback_full_map_hexes() -> PackedInt32Array:
	var min_x := -45.0
	var min_z := -45.0
	var max_x := 45.0
	var max_z := 45.0
	if _terrain_tool != null and _terrain_tool.has_terrain():
		var b := _terrain_tool.get_terrain_bounds()
		min_x = b.x - 1.5
		min_z = b.y - 1.5
		max_x = b.z + 1.5
		max_z = b.w + 1.5

	var col_min := clampi(int(floor((min_x + _origin_x) / _HexGrid.COLUMN_STEP - 1.0 / 12.0)) - 1, 0, 199)
	var col_max := clampi(int(ceil((max_x + _origin_x) / _HexGrid.COLUMN_STEP - 1.0 / 12.0)) + 1, 0, 199)
	var row_min := clampi(int(floor(min_z + _origin_z)) - 1, 0, 199)
	var row_max := clampi(int(ceil(max_z + _origin_z)) + 1, 0, 199)

	var out := PackedInt32Array()
	for row in range(row_min, row_max + 1):
		var row_base := row * 200
		for col in range(col_min, col_max + 1):
			var tile := row_base + (199 - col)
			var pt := _HexGrid.hex_center_local(tile, _origin_x, _origin_z)
			if pt.x < min_x or pt.x > max_x or pt.y < min_z or pt.y > max_z:
				continue
			out.append(tile)
			if out.size() >= MAX_FALLBACK_HEXES:
				return out
	return out


func rebuild_full_map_grid() -> void:
	if _overlay_lines_node == null or not is_instance_valid(_overlay_lines_node):
		return
	_grid_dirty = false

	var manual_block_set := {}
	for h in blocked_hexes:
		manual_block_set[int(h)] = true
	var manual_unblock_set := {}
	for h in unblocked_hexes:
		manual_unblock_set[int(h)] = true

	var use_terrain_y := _terrain_tool != null and _terrain_tool.has_height_deltas()
	var n := _map_hexes.size()
	if n == 0:
		_overlay_lines_node.mesh = null
		_overlay_fill_node.mesh = null
		return

	# Pass 1: count exact line vertices & fill triangle vertices for zero-reallocation packing
	var line_vert_count := 0
	var fill_vert_count := 0
	var states := PackedByteArray()
	states.resize(n)
	# State codes: 0=free, 1=base/voxel blocked, 2=manual block, 3=manual unblock, 4=door, 5=exit, 6=hazard
	for i in range(n):
		var h := _map_hexes[i]
		var st := 0
		if manual_block_set.has(h):
			st = 2
		elif manual_unblock_set.has(h):
			st = 3
		elif _door_set.has(h):
			st = 4
		elif _exit_set.has(h):
			st = 5
		elif _base_blocked_set.has(h) or _voxel_blocked_set.has(h):
			st = 1
		elif _hazard_set.has(h):
			st = 6
		states[i] = st
		line_vert_count += 16 if (st == 1 or st == 2) else 12 # 6 hex edges (+ 2 X diagonals for blocked)
		if st != 0:
			fill_vert_count += 18 # 6 triangles fan = 18 vertices

	var line_verts := PackedVector3Array()
	var line_cols := PackedColorArray()
	line_verts.resize(line_vert_count)
	line_cols.resize(line_vert_count)

	var fill_verts := PackedVector3Array()
	var fill_cols := PackedColorArray()
	fill_verts.resize(fill_vert_count)
	fill_cols.resize(fill_vert_count)

	var li := 0
	var fi := 0
	var ux := _ux
	var uz := _uz

	for i in range(n):
		var h := _map_hexes[i]
		var st := states[i]
		var pt := _HexGrid.hex_center_local(h, _origin_x, _origin_z)
		var base_y := (_terrain_tool.sample_terrain_y(pt.x, pt.y) if use_terrain_y else 0.0)
		var y_line := base_y + (0.075 if st != 0 else 0.055)
		var y_fill := base_y + 0.065

		var lcol := COL_FREE_LINE
		var fcol := Color.TRANSPARENT
		match st:
			1:
				lcol = COL_BLOCKED_LINE
				fcol = COL_BLOCKED_FILL
			2:
				lcol = COL_MANUAL_BLOCK_LINE
				fcol = COL_MANUAL_BLOCK_FILL
			3:
				lcol = COL_MANUAL_UNBLOCK_LINE
				fcol = COL_MANUAL_UNBLOCK_FILL
			4:
				lcol = COL_DOOR_LINE
				fcol = COL_DOOR_FILL
			5:
				lcol = COL_EXIT_LINE
				fcol = COL_EXIT_FILL
			6:
				lcol = COL_HAZARD_LINE
				fcol = COL_HAZARD_FILL

		var cx := pt.x
		var cz := pt.y

		# Hex perimeter (6 segments = 12 verts)
		for k in range(6):
			var nk := (k + 1) % 6
			line_verts[li] = Vector3(cx + ux[k] * HEX_OUTLINE_R, y_line, cz + uz[k] * HEX_OUTLINE_R)
			line_cols[li] = lcol
			li += 1
			line_verts[li] = Vector3(cx + ux[nk] * HEX_OUTLINE_R, y_line, cz + uz[nk] * HEX_OUTLINE_R)
			line_cols[li] = lcol
			li += 1

		# X diagonal cross on blocked hexes (4 verts)
		if st == 1 or st == 2:
			var xr := 0.30
			line_verts[li] = Vector3(cx - xr, y_line, cz - xr)
			line_cols[li] = lcol
			li += 1
			line_verts[li] = Vector3(cx + xr, y_line, cz + xr)
			line_cols[li] = lcol
			li += 1
			line_verts[li] = Vector3(cx + xr, y_line, cz - xr)
			line_cols[li] = lcol
			li += 1
			line_verts[li] = Vector3(cx - xr, y_line, cz + xr)
			line_cols[li] = lcol
			li += 1

		# Translucent hex fill for non-free hexes (6 triangles = 18 verts)
		if st != 0:
			var center_v := Vector3(cx, y_fill, cz)
			for k in range(6):
				var nk := (k + 1) % 6
				fill_verts[fi] = center_v
				fill_cols[fi] = fcol
				fi += 1
				fill_verts[fi] = Vector3(cx + ux[k] * HEX_FILL_R, y_fill, cz + uz[k] * HEX_FILL_R)
				fill_cols[fi] = fcol
				fi += 1
				fill_verts[fi] = Vector3(cx + ux[nk] * HEX_FILL_R, y_fill, cz + uz[nk] * HEX_FILL_R)
				fill_cols[fi] = fcol
				fi += 1

	var lines_mesh := ArrayMesh.new()
	var l_arr := []
	l_arr.resize(Mesh.ARRAY_MAX)
	l_arr[Mesh.ARRAY_VERTEX] = line_verts
	l_arr[Mesh.ARRAY_COLOR] = line_cols
	lines_mesh.add_surface_from_arrays(Mesh.PRIMITIVE_LINES, l_arr)
	_overlay_lines_node.mesh = lines_mesh
	_overlay_lines_node.visible = show_grid

	if fill_vert_count > 0:
		var fill_mesh := ArrayMesh.new()
		var f_arr := []
		f_arr.resize(Mesh.ARRAY_MAX)
		f_arr[Mesh.ARRAY_VERTEX] = fill_verts
		f_arr[Mesh.ARRAY_COLOR] = fill_cols
		fill_mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, f_arr)
		_overlay_fill_node.mesh = fill_mesh
		_overlay_fill_node.visible = show_grid
	else:
		_overlay_fill_node.mesh = null
		_overlay_fill_node.visible = false


func rebuild_markers() -> void:
	if _markers_lines_node == null or not is_instance_valid(_markers_lines_node):
		return
	var nb := blocked_hexes.size()
	var nu := unblocked_hexes.size()
	if nb == 0 and nu == 0:
		_markers_lines_node.mesh = null
		_markers_fill_node.mesh = null
		return

	var use_terrain_y := _terrain_tool != null and _terrain_tool.has_height_deltas()
	var line_verts := PackedVector3Array()
	var line_cols := PackedColorArray()
	var fill_verts := PackedVector3Array()
	var fill_cols := PackedColorArray()
	line_verts.resize(nb * 16 + nu * 12)
	line_cols.resize(nb * 16 + nu * 12)
	fill_verts.resize((nb + nu) * 18)
	fill_cols.resize((nb + nu) * 18)

	var li := 0
	var fi := 0
	var ux := _ux
	var uz := _uz

	for h in blocked_hexes:
		if not _HexGrid.is_valid_hex(int(h)):
			continue
		var pt := _HexGrid.hex_center_local(int(h), _origin_x, _origin_z)
		var base_y := (_terrain_tool.sample_terrain_y(pt.x, pt.y) if use_terrain_y else 0.0)
		var yl := base_y + 0.095
		var yf := base_y + 0.085
		for k in range(6):
			var nk := (k + 1) % 6
			line_verts[li] = Vector3(pt.x + ux[k] * HEX_OUTLINE_R, yl, pt.y + uz[k] * HEX_OUTLINE_R)
			line_cols[li] = COL_MANUAL_BLOCK_LINE
			li += 1
			line_verts[li] = Vector3(pt.x + ux[nk] * HEX_OUTLINE_R, yl, pt.y + uz[nk] * HEX_OUTLINE_R)
			line_cols[li] = COL_MANUAL_BLOCK_LINE
			li += 1
		var xr := 0.32
		line_verts[li] = Vector3(pt.x - xr, yl, pt.y - xr); line_cols[li] = COL_MANUAL_BLOCK_LINE; li += 1
		line_verts[li] = Vector3(pt.x + xr, yl, pt.y + xr); line_cols[li] = COL_MANUAL_BLOCK_LINE; li += 1
		line_verts[li] = Vector3(pt.x + xr, yl, pt.y - xr); line_cols[li] = COL_MANUAL_BLOCK_LINE; li += 1
		line_verts[li] = Vector3(pt.x - xr, yl, pt.y + xr); line_cols[li] = COL_MANUAL_BLOCK_LINE; li += 1
		var cv := Vector3(pt.x, yf, pt.y)
		for k in range(6):
			var nk := (k + 1) % 6
			fill_verts[fi] = cv; fill_cols[fi] = COL_MANUAL_BLOCK_FILL; fi += 1
			fill_verts[fi] = Vector3(pt.x + ux[k] * HEX_FILL_R, yf, pt.y + uz[k] * HEX_FILL_R); fill_cols[fi] = COL_MANUAL_BLOCK_FILL; fi += 1
			fill_verts[fi] = Vector3(pt.x + ux[nk] * HEX_FILL_R, yf, pt.y + uz[nk] * HEX_FILL_R); fill_cols[fi] = COL_MANUAL_BLOCK_FILL; fi += 1

	for h in unblocked_hexes:
		if not _HexGrid.is_valid_hex(int(h)):
			continue
		var pt := _HexGrid.hex_center_local(int(h), _origin_x, _origin_z)
		var base_y := (_terrain_tool.sample_terrain_y(pt.x, pt.y) if use_terrain_y else 0.0)
		var yl := base_y + 0.095
		var yf := base_y + 0.085
		for k in range(6):
			var nk := (k + 1) % 6
			line_verts[li] = Vector3(pt.x + ux[k] * HEX_OUTLINE_R, yl, pt.y + uz[k] * HEX_OUTLINE_R)
			line_cols[li] = COL_MANUAL_UNBLOCK_LINE
			li += 1
			line_verts[li] = Vector3(pt.x + ux[nk] * HEX_OUTLINE_R, yl, pt.y + uz[nk] * HEX_OUTLINE_R)
			line_cols[li] = COL_MANUAL_UNBLOCK_LINE
			li += 1
		var cv := Vector3(pt.x, yf, pt.y)
		for k in range(6):
			var nk := (k + 1) % 6
			fill_verts[fi] = cv; fill_cols[fi] = COL_MANUAL_UNBLOCK_FILL; fi += 1
			fill_verts[fi] = Vector3(pt.x + ux[k] * HEX_FILL_R, yf, pt.y + uz[k] * HEX_FILL_R); fill_cols[fi] = COL_MANUAL_UNBLOCK_FILL; fi += 1
			fill_verts[fi] = Vector3(pt.x + ux[nk] * HEX_FILL_R, yf, pt.y + uz[nk] * HEX_FILL_R); fill_cols[fi] = COL_MANUAL_UNBLOCK_FILL; fi += 1

	line_verts.resize(li)
	line_cols.resize(li)
	fill_verts.resize(fi)
	fill_cols.resize(fi)

	var lm := ArrayMesh.new()
	if li > 0:
		var la := []
		la.resize(Mesh.ARRAY_MAX)
		la[Mesh.ARRAY_VERTEX] = line_verts
		la[Mesh.ARRAY_COLOR] = line_cols
		lm.add_surface_from_arrays(Mesh.PRIMITIVE_LINES, la)
	_markers_lines_node.mesh = lm if li > 0 else null

	var fm := ArrayMesh.new()
	if fi > 0:
		var fa := []
		fa.resize(Mesh.ARRAY_MAX)
		fa[Mesh.ARRAY_VERTEX] = fill_verts
		fa[Mesh.ARRAY_COLOR] = fill_cols
		fm.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, fa)
	_markers_fill_node.mesh = fm if fi > 0 else null

	# While actively dragging with full grid visible, keep live markers visible on top until mouse release
	var show_m := (not show_grid) or _is_painting
	_markers_lines_node.visible = show_m
	_markers_fill_node.visible = show_m


func _paint_hex_at(pos: Vector3, _terrain_tool_arg: _TerrainTool) -> void:
	var hex := _HexGrid.hex_at_local(pos.x, pos.z, _origin_x, _origin_z)
	if hex < 0:
		return
	var changed := false
	match brush_mode:
		HexBrushMode.BLOCK:
			if unblocked_hexes.has(hex):
				unblocked_hexes.erase(hex)
				changed = true
			if not blocked_hexes.has(hex):
				blocked_hexes.append(hex)
				changed = true
		HexBrushMode.UNBLOCK:
			if blocked_hexes.has(hex):
				blocked_hexes.erase(hex)
				changed = true
			if not unblocked_hexes.has(hex):
				unblocked_hexes.append(hex)
				changed = true
		HexBrushMode.CLEAR:
			if blocked_hexes.has(hex):
				blocked_hexes.erase(hex)
				changed = true
			if unblocked_hexes.has(hex):
				unblocked_hexes.erase(hex)
				changed = true
	if changed:
		_grid_dirty = true
		rebuild_markers()


func _ensure_visual_nodes() -> void:
	var line_mat := StandardMaterial3D.new()
	line_mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	line_mat.vertex_color_use_as_albedo = true
	line_mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	line_mat.depth_draw_mode = BaseMaterial3D.DEPTH_DRAW_DISABLED
	line_mat.no_depth_test = false
	line_mat.render_priority = 3

	var fill_mat := StandardMaterial3D.new()
	fill_mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	fill_mat.vertex_color_use_as_albedo = true
	fill_mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	fill_mat.cull_mode = BaseMaterial3D.CULL_DISABLED
	fill_mat.depth_draw_mode = BaseMaterial3D.DEPTH_DRAW_DISABLED
	fill_mat.no_depth_test = false
	fill_mat.render_priority = 2

	_overlay_lines_node = MeshInstance3D.new()
	_overlay_lines_node.name = "_FalloutHexGridLines"
	_overlay_lines_node.material_override = line_mat
	_overlay_lines_node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	_overlay_lines_node.visible = show_grid
	_root.add_child(_overlay_lines_node)

	_overlay_fill_node = MeshInstance3D.new()
	_overlay_fill_node.name = "_FalloutHexGridFill"
	_overlay_fill_node.material_override = fill_mat
	_overlay_fill_node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	_overlay_fill_node.visible = show_grid
	_root.add_child(_overlay_fill_node)

	_markers_lines_node = MeshInstance3D.new()
	_markers_lines_node.name = "_FalloutHexManualLines"
	_markers_lines_node.material_override = line_mat
	_markers_lines_node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	_markers_lines_node.visible = not show_grid
	_root.add_child(_markers_lines_node)

	_markers_fill_node = MeshInstance3D.new()
	_markers_fill_node.name = "_FalloutHexManualFill"
	_markers_fill_node.material_override = fill_mat
	_markers_fill_node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	_markers_fill_node.visible = not show_grid
	_root.add_child(_markers_fill_node)


func _raycast_ground(camera: Camera3D, screen_pos: Vector2) -> Dictionary:
	var ray_origin := camera.project_ray_origin(screen_pos)
	var ray_dir := camera.project_ray_normal(screen_pos)
	var space := _root.get_world_3d().direct_space_state
	if space != null:
		var query := PhysicsRayQueryParameters3D.create(ray_origin, ray_origin + ray_dir * 400.0, _TerrainTool.TERRAIN_COLLISION_MASK)
		var hit := space.intersect_ray(query)
		if not hit.is_empty():
			return {"ok": true, "pos": hit["position"]}
	var plane := Plane(Vector3.UP, 0.0)
	var pt = plane.intersects_ray(ray_origin, ray_dir)
	if pt != null:
		return {"ok": true, "pos": pt}
	return {"ok": false}
