@tool
class_name FalloutAssetPlacementTool
extends RefCounted

## Interactive 3D placement tool for the Asset Palette with 3 seamless modes:
## 1. SINGLE: live ghost on cursor (Click=place, Shift+Scroll=scale, Ctrl+RMB drag=rotate,
##    Alt+Click&Drag=instant continuous line with live multi-ghost preview!)
## 2. LINE: click & drag continuous line placement with configurable gap/spacing, auto-align,
##    angle snap (Shift or toggle), and live 3D multi-ghost preview + guide line.
## 3. BRUSH (Asset Scatter): click/drag foliage & rock painter over a configurable radius with
##    density, min spacing, random scale/yaw/tilt, base sink, multi-asset pool, and Ctrl+drag erase.

enum PlacementMode {
	SINGLE = 0,
	LINE = 1,
	BRUSH = 2,
}

const TERRAIN_COLLISION_MASK := 1 << 19 # Layer 20: EditorTerrainCollider
const FO4_UNIT_SCALE := 0.0128
const MIN_SCALE_MULT := 0.15
const MAX_SCALE_MULT := 6.0
const SCALE_WHEEL_STEP := 1.08
const MAX_LINE_PIECES := 64

var placement_mode: int = PlacementMode.SINGLE
var active_asset_path := ""
var placement_yaw_deg := 0.0
var placement_scale_mult := 1.0

# Line placement parameters
var line_gap_m := 0.0 # Extra gap between adjacent pieces in meters (0.0 = seamless edge-to-edge; negative = overlap)
var line_auto_align := true
var line_snap_15 := false

# Asset Brush (scatter) parameters
var brush_pool: PackedStringArray = PackedStringArray()
var brush_radius := 4.0
var brush_density := 5
var brush_min_spacing := 1.30
var brush_scale_min := 0.80
var brush_scale_max := 1.25
var brush_random_yaw := true
var brush_max_tilt_deg := 4.0
var brush_sink_y := 0.05
var brush_solid_blocker := true
var brush_wall_cutout := false
var brush_wall_layer := false

# Callbacks wired by plugin.gd
var on_place_requested: Callable # (asset_path, pos, yaw_deg, scale_mult)
var on_line_place_requested: Callable # (asset_path, transforms: Array[Dictionary])
var on_brush_paint_step: Callable # (items: Array[Dictionary]) -> Array[Node3D]
var on_brush_erase_step: Callable # (center: Vector3, radius: float) -> Array[Node3D]
var on_brush_stroke_committed: Callable # (is_erase: bool, nodes: Array[Node3D], label: String)
var on_query_existing_positions: Callable # (center: Vector3, radius: float) -> PackedVector2Array
var on_cancel_requested: Callable
var on_transform_changed: Callable # (yaw_deg, scale_mult)
var on_brush_radius_changed: Callable # (radius)
var on_line_gap_changed: Callable # (gap_m)
var on_live_hint_changed: Callable # (text: String)

var _enabled := false
var _root: Node3D
var _ghost_root: Node3D
var _ghost_model_holder: Node3D
var _ghost_ring: MeshInstance3D
var _ghost_ring_mat: StandardMaterial3D
var _ghost_overlay_mat: StandardMaterial3D

var _base_scale := 1.0
var _base_ring_radius := 0.5
var _asset_size_x := 1.0
var _asset_size_z := 1.0
var _asset_long_is_z := false
var _cached_packed: PackedScene
var _cached_anchor := Vector3.ZERO

var _has_hit := false
var _last_hit_pos := Vector3.ZERO
var _rotating_rmb := false

# Active line drag state
var _line_dragging := false
var _line_start_pos := Vector3.ZERO
var _line_end_pos := Vector3.ZERO
var _line_preview_root: Node3D
var _line_guide_mi: MeshInstance3D
var _line_guide_mesh: ImmediateMesh
var _line_ghost_pool: Array[Node3D] = []
var _line_planned_items: Array[Dictionary] = []

# Active brush stroke state
var _brush_stroking := false
var _brush_erasing := false
var _brush_last_paint_pos := Vector3.ZERO
var _brush_stroke_nodes: Array[Node3D] = []
var _rng := RandomNumberGenerator.new()


func _init() -> void:
	_rng.randomize()


func bind_scene(root: Node3D) -> void:
	unbind()
	_root = root
	if _root == null or not is_instance_valid(_root):
		return
	_ensure_ghost_nodes()


func unbind() -> void:
	_cancel_active_drag_or_stroke(true)
	_enabled = false
	active_asset_path = ""
	_cached_packed = null
	_has_hit = false
	_rotating_rmb = false
	_clear_ghost_model()
	_clear_line_preview_nodes()
	if _ghost_root != null and is_instance_valid(_ghost_root):
		if _ghost_root.get_parent() != null:
			_ghost_root.get_parent().remove_child(_ghost_root)
		_ghost_root.free()
	_ghost_root = null
	_ghost_ring = null
	_ghost_ring_mat = null
	if _line_preview_root != null and is_instance_valid(_line_preview_root):
		if _line_preview_root.get_parent() != null:
			_line_preview_root.get_parent().remove_child(_line_preview_root)
		_line_preview_root.free()
	_line_preview_root = null
	_line_guide_mi = null
	_line_guide_mesh = null
	_root = null


func is_active() -> bool:
	if not _enabled or _root == null or not is_instance_valid(_root):
		return false
	if not active_asset_path.is_empty():
		return true
	return placement_mode == PlacementMode.BRUSH and not brush_pool.is_empty()


func has_active_drag_or_stroke() -> bool:
	return _line_dragging or _brush_stroking


func cancel_current_drag() -> bool:
	if _line_dragging:
		_cancel_active_drag_or_stroke(false)
		_emit_live_hint("Linha cancelada.")
		return true
	if _brush_stroking:
		_cancel_active_drag_or_stroke(true)
		_emit_live_hint("Traço do brush finalizado.")
		return true
	return false


func clear() -> void:
	_cancel_active_drag_or_stroke(true)
	_enabled = false
	active_asset_path = ""
	_cached_packed = null
	_has_hit = false
	_rotating_rmb = false
	_clear_ghost_model()
	_clear_line_preview_nodes()
	if _ghost_root != null and is_instance_valid(_ghost_root):
		_ghost_root.visible = false


func activate_brush(initial_pos := Vector3.ZERO, has_initial_pos := false) -> bool:
	if _root == null or not is_instance_valid(_root):
		return false
	if _effective_brush_assets().is_empty():
		return false
	_ensure_ghost_nodes()
	_enabled = true
	if has_initial_pos:
		_last_hit_pos = initial_pos
		_has_hit = true
		if _ghost_root != null and is_instance_valid(_ghost_root):
			_ghost_root.position = initial_pos
	_refresh_visual_mode()
	return true


func set_mode(new_mode: int) -> void:
	_cancel_active_drag_or_stroke(true)
	placement_mode = clampi(new_mode, PlacementMode.SINGLE, PlacementMode.BRUSH)
	_refresh_visual_mode()


func set_brush_radius(radius: float, notify := false) -> void:
	brush_radius = clampf(radius, 0.5, 20.0)
	_apply_ghost_scale()
	if notify and on_brush_radius_changed.is_valid():
		on_brush_radius_changed.call(brush_radius)


func set_line_gap(gap_m: float, notify := false) -> void:
	line_gap_m = clampf(gap_m, -2.0, 12.0)
	if notify and on_line_gap_changed.is_valid():
		on_line_gap_changed.call(line_gap_m)


func set_yaw_deg(yaw_deg: float) -> void:
	placement_yaw_deg = fposmod(yaw_deg, 360.0)
	if _ghost_root != null and is_instance_valid(_ghost_root):
		_ghost_root.rotation_degrees.y = placement_yaw_deg


func rotate_yaw(delta_deg: float) -> void:
	set_yaw_deg(placement_yaw_deg + delta_deg)
	_notify_transform_changed()


func set_scale_mult(mult: float) -> void:
	placement_scale_mult = clampf(mult, MIN_SCALE_MULT, MAX_SCALE_MULT)
	_apply_ghost_scale()
	_notify_transform_changed()


func adjust_scale_factor(factor: float) -> void:
	set_scale_mult(placement_scale_mult * factor)


func _refresh_visual_mode() -> void:
	var in_brush := placement_mode == PlacementMode.BRUSH
	if _ghost_model_holder != null and is_instance_valid(_ghost_model_holder):
		_ghost_model_holder.visible = (not in_brush) and (not _line_dragging)
	_apply_ghost_scale()
	if _ghost_root != null and is_instance_valid(_ghost_root):
		_ghost_root.visible = is_active() and _has_hit and (not _line_dragging)


func _apply_ghost_scale() -> void:
	var s := _base_scale * placement_scale_mult
	if _ghost_model_holder != null and is_instance_valid(_ghost_model_holder):
		_ghost_model_holder.scale = Vector3(s, s, s)
	if _ghost_ring != null and is_instance_valid(_ghost_ring):
		if placement_mode == PlacementMode.BRUSH:
			var br := maxf(0.5, brush_radius)
			_ghost_ring.scale = Vector3(br, 0.30, br)
		else:
			var rr := maxf(0.15, _base_ring_radius * placement_scale_mult)
			_ghost_ring.scale = Vector3(rr, 0.16, rr)
	_update_ring_color(Input.is_key_pressed(KEY_CTRL) and placement_mode == PlacementMode.BRUSH)


func _update_ring_color(erasing: bool) -> void:
	if _ghost_ring_mat == null:
		return
	if erasing:
		_ghost_ring_mat.albedo_color = Color(1.0, 0.24, 0.20, 0.90)
	elif placement_mode == PlacementMode.LINE:
		_ghost_ring_mat.albedo_color = Color(0.24, 0.86, 1.0, 0.88)
	else:
		_ghost_ring_mat.albedo_color = Color(0.22, 1.0, 0.62, 0.85)


func _notify_transform_changed() -> void:
	if on_transform_changed.is_valid():
		on_transform_changed.call(placement_yaw_deg, placement_scale_mult)


func _emit_live_hint(msg: String) -> void:
	if on_live_hint_changed.is_valid():
		on_live_hint_changed.call(msg)


func set_asset(asset_path: String, initial_pos := Vector3.ZERO, has_initial_pos := false) -> bool:
	if asset_path.is_empty() or _root == null or not is_instance_valid(_root):
		clear()
		return false

	_cancel_active_drag_or_stroke(false)
	var is_new_asset := asset_path != active_asset_path
	_ensure_ghost_nodes()
	_clear_ghost_model()
	_clear_line_preview_nodes()

	var packed := ResourceLoader.load(asset_path) as PackedScene
	if packed == null:
		clear()
		return false

	var inst := packed.instantiate() as Node3D
	if inst == null:
		clear()
		return false

	var aabb := _compute_hierarchy_aabb(inst)
	var anchor := aabb.position + Vector3(aabb.size.x * 0.5, 0.0, aabb.size.z * 0.5)
	inst.position = -anchor

	var max_dim := maxf(aabb.size.x, maxf(aabb.size.y, aabb.size.z))
	var init_scale := 1.0
	if max_dim > 15.0:
		init_scale = minf(FO4_UNIT_SCALE, 8.0 / max_dim)

	_cached_packed = packed
	_cached_anchor = anchor
	_base_scale = init_scale
	_asset_size_x = maxf(0.10, aabb.size.x * init_scale)
	_asset_size_z = maxf(0.10, aabb.size.z * init_scale)
	_asset_long_is_z = _asset_size_z > _asset_size_x
	_base_ring_radius = maxf(0.35, maxf(_asset_size_x, _asset_size_z) * 0.54)
	if is_new_asset:
		placement_scale_mult = 1.0

	var holder := Node3D.new()
	holder.name = "GhostModel"
	holder.add_child(inst)
	_apply_ghost_visuals(holder)

	_ghost_root.add_child(holder)
	_ghost_model_holder = holder
	active_asset_path = asset_path
	_enabled = true

	_ghost_root.rotation_degrees.y = placement_yaw_deg
	if has_initial_pos:
		_last_hit_pos = initial_pos
		_has_hit = true
		_ghost_root.position = initial_pos
	_refresh_visual_mode()
	return true


func update_cursor_world_pos(world_pos: Vector3) -> void:
	_last_hit_pos = world_pos
	_has_hit = true
	if _ghost_root != null and is_instance_valid(_ghost_root):
		_ghost_root.position = world_pos
		_ghost_root.rotation_degrees.y = placement_yaw_deg
		_ghost_root.visible = is_active() and (not _line_dragging)


func handle_3d_input(camera: Camera3D, event: InputEvent, terrain_tool) -> int:
	if not is_active():
		return EditorPlugin.AFTER_GUI_INPUT_PASS

	if event is InputEventKey:
		var ke := event as InputEventKey
		if ke.keycode == KEY_CTRL and placement_mode == PlacementMode.BRUSH:
			_update_ring_color(ke.pressed)
		if ke.pressed and not ke.echo and not ke.ctrl_pressed and not ke.alt_pressed:
			if ke.keycode == KEY_ESCAPE:
				if cancel_current_drag():
					return EditorPlugin.AFTER_GUI_INPUT_STOP
				if on_cancel_requested.is_valid():
					on_cancel_requested.call()
				return EditorPlugin.AFTER_GUI_INPUT_STOP
			if ke.keycode == KEY_BRACKETLEFT:
				if placement_mode == PlacementMode.BRUSH:
					set_brush_radius(brush_radius - 0.5, true)
				else:
					rotate_yaw(-15.0)
					if _line_dragging:
						_update_line_preview(terrain_tool, ke.shift_pressed)
				return EditorPlugin.AFTER_GUI_INPUT_STOP
			if ke.keycode == KEY_BRACKETRIGHT:
				if placement_mode == PlacementMode.BRUSH:
					set_brush_radius(brush_radius + 0.5, true)
				else:
					rotate_yaw(15.0)
					if _line_dragging:
						_update_line_preview(terrain_tool, ke.shift_pressed)
				return EditorPlugin.AFTER_GUI_INPUT_STOP
			if ke.keycode == KEY_R:
				rotate_yaw(-90.0 if ke.shift_pressed else 90.0)
				if _line_dragging:
					_update_line_preview(terrain_tool, false)
				return EditorPlugin.AFTER_GUI_INPUT_STOP
			if ke.keycode == KEY_0 or ke.keycode == KEY_KP_0 or ke.keycode == KEY_BACKSPACE:
				set_scale_mult(1.0)
				if _line_dragging:
					_update_line_preview(terrain_tool, false)
				return EditorPlugin.AFTER_GUI_INPUT_STOP

	# Right-click cancels an active line drag cleanly, or Ctrl+RMB drags smooth yaw rotation
	if event is InputEventMouseButton:
		var rmb := event as InputEventMouseButton
		if rmb.button_index == MOUSE_BUTTON_RIGHT:
			if rmb.pressed and _line_dragging:
				_cancel_active_drag_or_stroke(false)
				_emit_live_hint("Linha cancelada.")
				return EditorPlugin.AFTER_GUI_INPUT_STOP
			if rmb.pressed and rmb.ctrl_pressed and not rmb.alt_pressed and placement_mode != PlacementMode.BRUSH:
				_rotating_rmb = true
				return EditorPlugin.AFTER_GUI_INPUT_STOP
			if not rmb.pressed and _rotating_rmb:
				_rotating_rmb = false
				return EditorPlugin.AFTER_GUI_INPUT_STOP

	if _rotating_rmb and event is InputEventMouseMotion:
		var rmm := event as InputEventMouseMotion
		if (rmm.button_mask & MOUSE_BUTTON_MASK_RIGHT) == 0 and not Input.is_mouse_button_pressed(MOUSE_BUTTON_RIGHT):
			_rotating_rmb = false
		else:
			rotate_yaw(rmm.relative.x * 0.45)
			return EditorPlugin.AFTER_GUI_INPUT_STOP

	# Never interfere with plain right-click freelook or middle-click orbit (when not actively dragging line)
	if not _line_dragging and (Input.is_mouse_button_pressed(MOUSE_BUTTON_RIGHT) or Input.is_mouse_button_pressed(MOUSE_BUTTON_MIDDLE)):
		return EditorPlugin.AFTER_GUI_INPUT_PASS

	if event is InputEventMouseMotion:
		var mm := event as InputEventMouseMotion
		if placement_mode == PlacementMode.BRUSH:
			_update_ring_color(mm.ctrl_pressed)

		if _line_dragging:
			if (mm.button_mask & MOUSE_BUTTON_MASK_LEFT) == 0 and not Input.is_mouse_button_pressed(MOUSE_BUTTON_LEFT):
				_commit_line_drag()
				return EditorPlugin.AFTER_GUI_INPUT_STOP
			if _raycast_position(camera, mm.position, terrain_tool):
				_line_end_pos = _last_hit_pos
				_update_line_preview(terrain_tool, mm.shift_pressed)
			return EditorPlugin.AFTER_GUI_INPUT_STOP

		if _brush_stroking:
			if (mm.button_mask & MOUSE_BUTTON_MASK_LEFT) == 0 and not Input.is_mouse_button_pressed(MOUSE_BUTTON_LEFT):
				_commit_brush_stroke()
				return EditorPlugin.AFTER_GUI_INPUT_STOP
			if _raycast_position(camera, mm.position, terrain_tool):
				update_cursor_world_pos(_last_hit_pos)
				var step_dist := 0.25 if _brush_erasing else maxf(0.35, brush_radius * 0.45)
				if Vector2(_last_hit_pos.x, _last_hit_pos.z).distance_to(Vector2(_brush_last_paint_pos.x, _brush_last_paint_pos.z)) >= step_dist:
					_brush_last_paint_pos = _last_hit_pos
					_execute_brush_step(_last_hit_pos, terrain_tool)
			return EditorPlugin.AFTER_GUI_INPUT_STOP

		if _raycast_position(camera, mm.position, terrain_tool):
			update_cursor_world_pos(_last_hit_pos)
		return EditorPlugin.AFTER_GUI_INPUT_PASS

	if event is InputEventMouseButton:
		var mb := event as InputEventMouseButton
		if mb.button_index == MOUSE_BUTTON_WHEEL_UP or mb.button_index == MOUSE_BUTTON_WHEEL_DOWN:
			if mb.shift_pressed and not mb.ctrl_pressed and not mb.alt_pressed:
				if mb.pressed:
					if placement_mode == PlacementMode.BRUSH:
						var delta := 0.5 if mb.button_index == MOUSE_BUTTON_WHEEL_UP else -0.5
						set_brush_radius(brush_radius + delta, true)
					else:
						adjust_scale_factor(SCALE_WHEEL_STEP if mb.button_index == MOUSE_BUTTON_WHEEL_UP else (1.0 / SCALE_WHEEL_STEP))
						if _line_dragging:
							_update_line_preview(terrain_tool, false)
				return EditorPlugin.AFTER_GUI_INPUT_STOP
			if mb.ctrl_pressed and not mb.shift_pressed and not mb.alt_pressed and placement_mode != PlacementMode.BRUSH:
				if mb.pressed:
					rotate_yaw(15.0 if mb.button_index == MOUSE_BUTTON_WHEEL_UP else -15.0)
					if _line_dragging:
						_update_line_preview(terrain_tool, false)
				return EditorPlugin.AFTER_GUI_INPUT_STOP
			if mb.alt_pressed and not mb.ctrl_pressed and not mb.shift_pressed and placement_mode != PlacementMode.BRUSH:
				if mb.pressed:
					var dg := 0.25 if mb.button_index == MOUSE_BUTTON_WHEEL_UP else -0.25
					set_line_gap(line_gap_m + dg, true)
					if _line_dragging:
						_update_line_preview(terrain_tool, false)
					else:
						var gap_str := ("%+.2fm" % line_gap_m) if absf(line_gap_m) > 0.005 else "0.00m (encostado)"
						_emit_live_hint("Afastamento da Linha: %s" % gap_str)
				return EditorPlugin.AFTER_GUI_INPUT_STOP

		if mb.button_index == MOUSE_BUTTON_LEFT:
			if placement_mode == PlacementMode.BRUSH:
				if mb.pressed:
					if _raycast_position(camera, mb.position, terrain_tool):
						update_cursor_world_pos(_last_hit_pos)
						_begin_brush_stroke(_last_hit_pos, mb.ctrl_pressed, terrain_tool)
					return EditorPlugin.AFTER_GUI_INPUT_STOP
				else:
					if _brush_stroking:
						_commit_brush_stroke()
					return EditorPlugin.AFTER_GUI_INPUT_STOP

			# LINE mode OR Alt + Left-Click&Drag in SINGLE mode -> continuous line placement!
			var want_line := (placement_mode == PlacementMode.LINE and not mb.ctrl_pressed) \
				or (placement_mode == PlacementMode.SINGLE and mb.alt_pressed and not mb.ctrl_pressed)
			if mb.pressed and want_line:
				if not active_asset_path.is_empty() and _raycast_position(camera, mb.position, terrain_tool):
					_begin_line_drag(_last_hit_pos, terrain_tool, mb.shift_pressed)
				return EditorPlugin.AFTER_GUI_INPUT_STOP
			if not mb.pressed and _line_dragging:
				_commit_line_drag()
				return EditorPlugin.AFTER_GUI_INPUT_STOP

			# Standard SINGLE click placement
			if placement_mode == PlacementMode.SINGLE and not mb.alt_pressed and not mb.ctrl_pressed:
				if mb.pressed:
					if _raycast_position(camera, mb.position, terrain_tool):
						update_cursor_world_pos(_last_hit_pos)
						if on_place_requested.is_valid():
							on_place_requested.call(active_asset_path, _last_hit_pos, placement_yaw_deg, placement_scale_mult)
				return EditorPlugin.AFTER_GUI_INPUT_STOP

	return EditorPlugin.AFTER_GUI_INPUT_PASS


# --- LINE PLACEMENT IMPLEMENTATION ---

func _begin_line_drag(start_pos: Vector3, terrain_tool, shift_snap: bool) -> void:
	_line_dragging = true
	_line_start_pos = start_pos
	_line_end_pos = start_pos
	if _ghost_root != null and is_instance_valid(_ghost_root):
		_ghost_root.visible = false
	_ensure_line_preview_root()
	_update_line_preview(terrain_tool, shift_snap)


func _commit_line_drag() -> void:
	var items := _line_planned_items.duplicate(true)
	var asset := active_asset_path
	_line_dragging = false
	_line_planned_items.clear()
	_hide_line_preview()
	_refresh_visual_mode()
	if not items.is_empty() and not asset.is_empty() and on_line_place_requested.is_valid():
		on_line_place_requested.call(asset, items)


func _cancel_active_drag_or_stroke(commit_brush := false) -> void:
	if _line_dragging:
		_line_dragging = false
		_line_planned_items.clear()
		_hide_line_preview()
		_refresh_visual_mode()
	if _brush_stroking:
		if commit_brush:
			_commit_brush_stroke()
		else:
			_brush_stroking = false
			_brush_stroke_nodes.clear()


func compute_line_placements(start_pos: Vector3, end_pos: Vector3, terrain_tool, shift_snap := false) -> Dictionary:
	var delta_xz := Vector2(end_pos.x - start_pos.x, end_pos.z - start_pos.z)
	var dist := delta_xz.length()
	var dir_xz := Vector2(1.0, 0.0)
	if dist > 0.02:
		var ang := atan2(delta_xz.y, delta_xz.x)
		if line_snap_15 or shift_snap:
			var step_rad := deg_to_rad(15.0)
			ang = roundf(ang / step_rad) * step_rad
		dir_xz = Vector2(cos(ang), sin(ang))

	var snapped_end := Vector3(start_pos.x + dir_xz.x * dist, end_pos.y, start_pos.z + dir_xz.y * dist)
	var piece_yaw_deg := placement_yaw_deg
	if line_auto_align and dist > 0.02:
		var base_yaw_rad := atan2(dir_xz.x, dir_xz.y) if _asset_long_is_z else atan2(-dir_xz.y, dir_xz.x)
		piece_yaw_deg = fposmod(rad_to_deg(base_yaw_rad) + placement_yaw_deg, 360.0)

	var sx := _asset_size_x * placement_scale_mult
	var sz := _asset_size_z * placement_scale_mult
	var yaw_rad := deg_to_rad(piece_yaw_deg)
	var c := cos(yaw_rad)
	var s := sin(yaw_rad)
	# Exact projected bounding length of the scaled & rotated asset along dir_xz
	var proj_span := absf(dir_xz.x * c - dir_xz.y * s) * sx + absf(dir_xz.x * s + dir_xz.y * c) * sz
	var step := maxf(0.15, proj_span + line_gap_m)

	var count := 1
	if dist > step * 0.35:
		count = clampi(int(floor((dist + step * 0.35) / step)) + 1, 1, MAX_LINE_PIECES)

	var items: Array[Dictionary] = []
	for i in range(count):
		var px := start_pos.x + dir_xz.x * (float(i) * step)
		var pz := start_pos.z + dir_xz.y * (float(i) * step)
		var py := start_pos.y
		if terrain_tool != null and terrain_tool.has_terrain():
			py = terrain_tool.sample_terrain_y(px, pz)
		items.append({
			"asset_path": active_asset_path,
			"position": Vector3(px, py, pz),
			"rotation_deg": Vector3(0.0, piece_yaw_deg, 0.0),
			"scale_mult": placement_scale_mult,
		})

	return {
		"items": items,
		"step": step,
		"dist": dist,
		"yaw_deg": piece_yaw_deg,
		"snapped_end": snapped_end,
	}


func _update_line_preview(terrain_tool, shift_snap: bool) -> void:
	_ensure_line_preview_root()
	var plan := compute_line_placements(_line_start_pos, _line_end_pos, terrain_tool, shift_snap)
	var items: Array[Dictionary] = plan["items"]
	_line_planned_items = items

	var count := items.size()
	while _line_ghost_pool.size() < count:
		var g := _spawn_line_ghost_instance()
		if g == null:
			break
		_line_preview_root.add_child(g)
		_line_ghost_pool.append(g)

	var s := _base_scale * placement_scale_mult
	for i in range(_line_ghost_pool.size()):
		var g := _line_ghost_pool[i]
		if not is_instance_valid(g):
			continue
		if i < count:
			var it := items[i]
			g.position = it["position"]
			g.rotation_degrees = it["rotation_deg"]
			g.scale = Vector3(s, s, s)
			g.visible = true
		else:
			g.visible = false

	# Draw crisp 3D guide line connecting start -> end
	if _line_guide_mesh != null:
		_line_guide_mesh.clear_surfaces()
		var p0: Vector3 = items[0]["position"] + Vector3(0.0, 0.14, 0.0)
		var p1: Vector3 = plan["snapped_end"]
		if terrain_tool != null and terrain_tool.has_terrain():
			p1.y = terrain_tool.sample_terrain_y(p1.x, p1.z)
		p1.y += 0.14
		if p0.distance_to(p1) > 0.05:
			_line_guide_mesh.surface_begin(Mesh.PRIMITIVE_LINES)
			_line_guide_mesh.surface_add_vertex(p0)
			_line_guide_mesh.surface_add_vertex(p1)
			_line_guide_mesh.surface_end()
		if _line_guide_mi != null:
			_line_guide_mi.visible = true

	_line_preview_root.visible = true
	var gap_str := ("%+.2fm" % line_gap_m) if absf(line_gap_m) > 0.005 else "encostado"
	_emit_live_hint("Linha: %d peças | Comp %.1fm | Passo %.2fm (Gap %s) | Yaw %.0f° — Solte p/ colocar | Dir/Esc cancela" % [
		count, float(plan["dist"]), float(plan["step"]), gap_str, float(plan["yaw_deg"])
	])


func _spawn_line_ghost_instance() -> Node3D:
	if _cached_packed == null:
		return null
	var inst := _cached_packed.instantiate() as Node3D
	if inst == null:
		return null
	inst.position = -_cached_anchor
	var holder := Node3D.new()
	holder.add_child(inst)
	_apply_ghost_visuals(holder)
	return holder


func _ensure_line_preview_root() -> void:
	if _root == null or not is_instance_valid(_root):
		return
	if _line_preview_root == null or not is_instance_valid(_line_preview_root):
		_line_preview_root = Node3D.new()
		_line_preview_root.name = "_FalloutLinePreview"
		_line_preview_root.visible = false
		_root.add_child(_line_preview_root)
	if _line_guide_mi == null or not is_instance_valid(_line_guide_mi):
		_line_guide_mesh = ImmediateMesh.new()
		_line_guide_mi = MeshInstance3D.new()
		_line_guide_mi.name = "LineGuide"
		_line_guide_mi.mesh = _line_guide_mesh
		var lmat := StandardMaterial3D.new()
		lmat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
		lmat.albedo_color = Color(0.24, 0.94, 1.0, 0.95)
		lmat.no_depth_test = true
		_line_guide_mi.material_override = lmat
		_line_guide_mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		_line_preview_root.add_child(_line_guide_mi)


func _hide_line_preview() -> void:
	if _line_preview_root != null and is_instance_valid(_line_preview_root):
		_line_preview_root.visible = false
	for g in _line_ghost_pool:
		if is_instance_valid(g):
			g.visible = false
	if _line_guide_mesh != null:
		_line_guide_mesh.clear_surfaces()


func _clear_line_preview_nodes() -> void:
	for g in _line_ghost_pool:
		if is_instance_valid(g):
			if g.get_parent() != null:
				g.get_parent().remove_child(g)
			g.free()
	_line_ghost_pool.clear()
	_hide_line_preview()


# --- ASSET BRUSH (SCATTER & ERASE) IMPLEMENTATION ---

func _effective_brush_assets() -> PackedStringArray:
	if not brush_pool.is_empty():
		return brush_pool
	var fallback := PackedStringArray()
	if not active_asset_path.is_empty():
		fallback.append(active_asset_path)
	return fallback


func _begin_brush_stroke(center: Vector3, erasing: bool, terrain_tool) -> void:
	_brush_stroking = true
	_brush_erasing = erasing
	_brush_last_paint_pos = center
	_brush_stroke_nodes.clear()
	_update_ring_color(erasing)
	_execute_brush_step(center, terrain_tool)


func _execute_brush_step(center: Vector3, terrain_tool) -> void:
	if _brush_erasing:
		if on_brush_erase_step.is_valid():
			var removed: Variant = on_brush_erase_step.call(center, brush_radius)
			if removed is Array:
				for n in removed:
					if n is Node3D:
						_brush_stroke_nodes.append(n)
		_emit_live_hint("Borracha Brush (Raio %.1fm): %d removidos neste traço..." % [brush_radius, _brush_stroke_nodes.size()])
		return

	var pool := _effective_brush_assets()
	if pool.is_empty() or not on_brush_paint_step.is_valid():
		return

	var existing_xz := PackedVector2Array()
	if on_query_existing_positions.is_valid():
		var res: Variant = on_query_existing_positions.call(center, brush_radius + brush_min_spacing)
		if res is PackedVector2Array:
			existing_xz = res

	var candidates := generate_scatter_candidates(center, pool, existing_xz, terrain_tool)
	if candidates.is_empty():
		return
	var created: Variant = on_brush_paint_step.call(candidates)
	if created is Array:
		for n in created:
			if n is Node3D:
				_brush_stroke_nodes.append(n)
	_emit_live_hint("Asset Brush (Raio %.1fm | Pool %d): %d colocados neste traço..." % [
		brush_radius, pool.size(), _brush_stroke_nodes.size()
	])


func generate_scatter_candidates(center: Vector3, pool: PackedStringArray, existing_xz: PackedVector2Array, terrain_tool) -> Array[Dictionary]:
	var items: Array[Dictionary] = []
	if pool.is_empty():
		return items

	var occupied: Array[Vector2] = []
	for pt in existing_xz:
		occupied.append(pt)

	var min_sp_sq := brush_min_spacing * brush_min_spacing
	var s_min := minf(brush_scale_min, brush_scale_max)
	var s_max := maxf(brush_scale_min, brush_scale_max)
	var max_attempts := maxi(brush_density * 4, brush_density)
	var target_count := clampi(brush_density, 1, 40)

	for _attempt in range(max_attempts):
		if items.size() >= target_count:
			break
		var r := sqrt(_rng.randf()) * brush_radius
		var ang := _rng.randf() * TAU
		var px := center.x + cos(ang) * r
		var pz := center.z + sin(ang) * r
		var cand_xz := Vector2(px, pz)

		var too_close := false
		if brush_min_spacing > 0.01:
			for occ in occupied:
				if cand_xz.distance_squared_to(occ) < min_sp_sq:
					too_close = true
					break
		if too_close:
			continue

		var py := center.y
		if terrain_tool != null and terrain_tool.has_terrain():
			py = terrain_tool.sample_terrain_y(px, pz)
		py -= brush_sink_y

		var asset_path := pool[_rng.randi_range(0, pool.size() - 1)]
		var yaw_deg := _rng.randf_range(0.0, 360.0) if brush_random_yaw else placement_yaw_deg
		var tilt_x := _rng.randf_range(-brush_max_tilt_deg, brush_max_tilt_deg) if brush_max_tilt_deg > 0.01 else 0.0
		var tilt_z := _rng.randf_range(-brush_max_tilt_deg, brush_max_tilt_deg) if brush_max_tilt_deg > 0.01 else 0.0
		var smult := _rng.randf_range(s_min, s_max) * placement_scale_mult

		occupied.append(cand_xz)
		items.append({
			"asset_path": asset_path,
			"position": Vector3(px, py, pz),
			"rotation_deg": Vector3(tilt_x, yaw_deg, tilt_z),
			"scale_mult": smult,
			"solid_blocker": brush_solid_blocker,
			"wall_cutout": brush_wall_cutout,
			"layer": "wall" if brush_wall_layer else "scenery",
		})
	return items


func _commit_brush_stroke() -> void:
	var was_erase := _brush_erasing
	var nodes := _brush_stroke_nodes.duplicate()
	_brush_stroking = false
	_brush_erasing = false
	_brush_stroke_nodes.clear()
	_update_ring_color(Input.is_key_pressed(KEY_CTRL) and placement_mode == PlacementMode.BRUSH)
	if not nodes.is_empty() and on_brush_stroke_committed.is_valid():
		var lbl := ("Brush Apagar (%d props)" if was_erase else "Asset Brush (%d props)") % nodes.size()
		on_brush_stroke_committed.call(was_erase, nodes, lbl)


# --- GHOST & RAYCAST HELPERS ---

func _ensure_ghost_nodes() -> void:
	if _ghost_overlay_mat == null:
		_ghost_overlay_mat = StandardMaterial3D.new()
		_ghost_overlay_mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
		_ghost_overlay_mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
		_ghost_overlay_mat.albedo_color = Color(0.18, 0.96, 0.56, 0.28)
		_ghost_overlay_mat.cull_mode = BaseMaterial3D.CULL_DISABLED
		_ghost_overlay_mat.no_depth_test = false

	if _ghost_root == null or not is_instance_valid(_ghost_root):
		_ghost_root = Node3D.new()
		_ghost_root.name = "_FalloutAssetPlacementGhost"
		_ghost_root.visible = false
		_root.add_child(_ghost_root)

	if _ghost_ring == null or not is_instance_valid(_ghost_ring):
		_ghost_ring = MeshInstance3D.new()
		_ghost_ring.name = "FootprintRing"
		var cyl := CylinderMesh.new()
		cyl.top_radius = 1.0
		cyl.bottom_radius = 1.0
		cyl.height = 0.06
		cyl.radial_segments = 40
		cyl.cap_top = false
		cyl.cap_bottom = false
		_ghost_ring.mesh = cyl
		_ghost_ring_mat = StandardMaterial3D.new()
		_ghost_ring_mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
		_ghost_ring_mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
		_ghost_ring_mat.albedo_color = Color(0.22, 1.0, 0.62, 0.85)
		_ghost_ring_mat.cull_mode = BaseMaterial3D.CULL_DISABLED
		_ghost_ring_mat.no_depth_test = true
		_ghost_ring.material_override = _ghost_ring_mat
		_ghost_ring.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		_ghost_ring.position = Vector3(0.0, 0.05, 0.0)
		_ghost_root.add_child(_ghost_ring)


func _clear_ghost_model() -> void:
	if _ghost_model_holder != null and is_instance_valid(_ghost_model_holder):
		if _ghost_model_holder.get_parent() != null:
			_ghost_model_holder.get_parent().remove_child(_ghost_model_holder)
		_ghost_model_holder.free()
	_ghost_model_holder = null


func _apply_ghost_visuals(node: Node) -> void:
	if node is GeometryInstance3D:
		var gi := node as GeometryInstance3D
		gi.material_overlay = _ghost_overlay_mat
		gi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	if node is CollisionObject3D:
		var co := node as CollisionObject3D
		co.collision_layer = 0
		co.collision_mask = 0
	for ch in node.get_children():
		_apply_ghost_visuals(ch)


func _raycast_position(camera: Camera3D, screen_pos: Vector2, terrain_tool) -> bool:
	if camera == null or _root == null or not is_instance_valid(_root):
		return false
	var ray_origin := camera.project_ray_origin(screen_pos)
	var ray_dir := camera.project_ray_normal(screen_pos)
	if _root.is_inside_tree():
		var w3d := _root.get_world_3d()
		if w3d != null and w3d.direct_space_state != null:
			var query := PhysicsRayQueryParameters3D.create(ray_origin, ray_origin + ray_dir * 400.0, TERRAIN_COLLISION_MASK)
			var hit := w3d.direct_space_state.intersect_ray(query)
			if not hit.is_empty():
				var hp: Vector3 = hit["position"]
				if terrain_tool != null and terrain_tool.has_terrain():
					hp.y = terrain_tool.sample_terrain_y(hp.x, hp.z)
				_last_hit_pos = hp
				_has_hit = true
				return true

	var plane := Plane(Vector3.UP, 0.0)
	var pt: Variant = plane.intersects_ray(ray_origin, ray_dir)
	if pt is Vector3:
		var p3: Vector3 = pt
		if terrain_tool != null and terrain_tool.has_terrain():
			p3.y = terrain_tool.sample_terrain_y(p3.x, p3.z)
		_last_hit_pos = p3
		_has_hit = true
		return true
	return false


func _compute_hierarchy_aabb(node: Node, parent_xform := Transform3D.IDENTITY) -> AABB:
	var has := false
	var acc := AABB()
	var cur_xform := parent_xform * (node as Node3D).transform if node is Node3D else parent_xform
	if node is MeshInstance3D:
		var mi := node as MeshInstance3D
		if mi.mesh != null:
			var transformed := cur_xform * mi.mesh.get_aabb()
			acc = transformed
			has = true
	for ch in node.get_children():
		var sub := _compute_hierarchy_aabb(ch, cur_xform)
		if sub.size != Vector3.ZERO:
			acc = acc.merge(sub) if has else sub
			has = true
	return acc if has else AABB(Vector3.ZERO, Vector3.ONE)
