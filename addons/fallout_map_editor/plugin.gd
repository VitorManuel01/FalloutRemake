@tool
extends EditorPlugin

## FalloutRemake Hybrid Visual Map Editor Plugin.
## Light GDScript EditorPlugin (zero C# [Tool] overhead):
## - Exports faithful work scenes (.local/editor_scenes/*.scn) via headless TemplePreview
## - Lets you move/rotate/scale/swap/hide .map objects, dressing props, extra props, lights, and critters
## - Provides real-time native Terrain Brush (sculpt + PBR splat paint) + Hex Grid / Hex Brush + Critter Hex Snap
## - Saves clean Layer-2 deltas to maps_authored/<map>_e<elev>/overrides.json (+ .fhd + .png).

const _HexGrid := preload("res://addons/fallout_map_editor/hex_grid_helper.gd")
const _Serializer := preload("res://addons/fallout_map_editor/override_serializer.gd")
const _TerrainTool := preload("res://addons/fallout_map_editor/terrain_brush_tool.gd")
const _VoxelTool := preload("res://addons/fallout_map_editor/cave_voxel_brush_tool.gd")
const _HexTool := preload("res://addons/fallout_map_editor/hex_overlay_tool.gd")
const _PlacementTool := preload("res://addons/fallout_map_editor/asset_placement_tool.gd")
const _EditorDock := preload("res://addons/fallout_map_editor/editor_dock.gd")

const MAX_BRUSH_UNDO := 80
const FO4_UNIT_SCALE := 0.0128

var _dock: _EditorDock
var _terrain_tool: _TerrainTool
var _voxel_tool: _VoxelTool
var _hex_tool: _HexTool
var _placement_tool: _PlacementTool
var _bound_root: Node3D
var _brush_select_proxy: Node3D
var _selected_node: Node3D
var _brush_undo_stack: Array[Dictionary] = []
var _brush_redo_stack: Array[Dictionary] = []
var _tex_array_cache: Dictionary = {} # key -> { "albedo": Texture2DArray, "normal": Texture2DArray, "orm": Texture2DArray }
var _spawn_seq: int = 0


func _enter_tree() -> void:
	_terrain_tool = _TerrainTool.new()
	_voxel_tool = _VoxelTool.new()
	_hex_tool = _HexTool.new()
	_placement_tool = _PlacementTool.new()
	var ur := get_undo_redo()
	_terrain_tool.set_undo_redo(ur)
	_voxel_tool.set_undo_redo(ur)
	_hex_tool.set_undo_redo(ur)
	var rec_cb := Callable(self, "_on_brush_undo_recorded")
	_terrain_tool.on_undo_action_recorded = rec_cb
	_voxel_tool.on_undo_action_recorded = rec_cb
	_hex_tool.on_undo_action_recorded = rec_cb
	_terrain_tool.on_height_changed = Callable(self, "_on_terrain_height_changed")
	_voxel_tool.on_stroke_finished = Callable(self, "_on_voxel_stroke_finished")
	_voxel_tool.on_brush_yaw_changed = Callable(self, "_on_voxel_yaw_changed")
	_hex_tool.on_hex_stats_changed = Callable(self, "_on_hex_stats_changed")
	_placement_tool.on_place_requested = Callable(self, "_on_place_asset_at_cursor")
	_placement_tool.on_line_place_requested = Callable(self, "_on_place_line_assets")
	_placement_tool.on_brush_paint_step = Callable(self, "_on_brush_paint_step")
	_placement_tool.on_brush_erase_step = Callable(self, "_on_brush_erase_step")
	_placement_tool.on_brush_stroke_committed = Callable(self, "_on_brush_stroke_committed")
	_placement_tool.on_query_existing_positions = Callable(self, "_on_query_existing_extra_positions")
	_placement_tool.on_cancel_requested = Callable(self, "_on_cancel_asset_placement")
	_placement_tool.on_transform_changed = Callable(self, "_on_asset_placement_transform_changed")
	_placement_tool.on_brush_radius_changed = Callable(self, "_on_brush_radius_changed_from_tool")
	_placement_tool.on_line_gap_changed = Callable(self, "_on_line_gap_changed_from_tool")
	_placement_tool.on_live_hint_changed = Callable(self, "_on_placement_live_hint")
	_dock = _EditorDock.new()

	_dock.open_map_requested.connect(_on_open_map_requested)
	_dock.load_all_maps_requested.connect(_on_load_all_maps_requested)
	_dock.save_overrides_requested.connect(_on_save_overrides_requested)
	_dock.launch_game_requested.connect(_on_launch_game_requested)
	_dock.align_iso_camera_requested.connect(_on_align_iso_camera_requested)
	_dock.undo_requested.connect(_on_undo_requested)
	_dock.redo_requested.connect(_on_redo_requested)
	_dock.spawn_asset_requested.connect(_on_spawn_asset_requested)
	_dock.swap_selected_asset_requested.connect(_on_swap_selected_asset_requested)
	_dock.spawn_light_requested.connect(_on_spawn_light_requested)
	_dock.rescan_assets_requested.connect(_on_rescan_assets_requested)
	_dock.asset_placement_selected.connect(_on_asset_placement_selected)
	_dock.asset_placement_cleared.connect(_on_asset_placement_cleared)
	_dock.asset_placement_rotate_requested.connect(_on_asset_placement_rotate_requested)
	_dock.asset_placement_scale_reset_requested.connect(_on_asset_placement_scale_reset_requested)
	_dock.placement_mode_changed.connect(_on_placement_mode_changed)
	_dock.line_settings_changed.connect(_on_line_settings_changed)
	_dock.asset_brush_settings_changed.connect(_on_asset_brush_settings_changed)
	_dock.asset_brush_pool_changed.connect(_on_asset_brush_pool_changed)
	_dock.selected_flags_changed.connect(_on_selected_flags_changed)
	_dock.selected_rotate_requested.connect(_on_selected_rotate_requested)
	_dock.selected_ground_requested.connect(_on_selected_ground_requested)
	_dock.selected_reset_requested.connect(_on_selected_reset_requested)
	_dock.critter_snap_requested.connect(_on_critter_snap_requested)
	_dock.critter_rotate_hex_requested.connect(_on_critter_rotate_hex_requested)
	_dock.terrain_brush_changed.connect(_on_terrain_brush_changed)
	_dock.cave_voxel_init_requested.connect(_on_cave_voxel_init_requested)
	_dock.cave_voxel_brush_changed.connect(_on_cave_voxel_brush_changed)
	_dock.walls_layer_toggled.connect(_on_walls_layer_toggled)
	_dock.roofs_layer_toggled.connect(_on_roofs_layer_toggled)
	_dock.hex_overlay_changed.connect(_on_hex_overlay_changed)

	add_control_to_dock(DOCK_SLOT_RIGHT_UL, _dock)
	scene_changed.connect(_on_scene_changed)
	EditorInterface.get_selection().selection_changed.connect(_on_selection_changed)
	_on_scene_changed(EditorInterface.get_edited_scene_root())


func _exit_tree() -> void:
	if scene_changed.is_connected(_on_scene_changed):
		scene_changed.disconnect(_on_scene_changed)
	if EditorInterface.get_selection().selection_changed.is_connected(_on_selection_changed):
		EditorInterface.get_selection().selection_changed.disconnect(_on_selection_changed)
	if _terrain_tool != null:
		_terrain_tool.unbind()
	if _voxel_tool != null:
		_voxel_tool.unbind()
	if _hex_tool != null:
		_hex_tool.unbind()
	if _placement_tool != null:
		_placement_tool.unbind()
	_clear_undo_redo_stacks()
	_tex_array_cache.clear()
	if _brush_select_proxy != null and is_instance_valid(_brush_select_proxy):
		_brush_select_proxy.queue_free()
	_brush_select_proxy = null
	if _dock != null:
		remove_control_from_docks(_dock)
		_dock.queue_free()
		_dock = null


func _handles(object: Object) -> bool:
	return object is Node3D


func _input(event: InputEvent) -> void:
	if _bound_root == null or not is_instance_valid(_bound_root):
		return
	if not (event is InputEventKey):
		return
	var ke := event as InputEventKey
	if not ke.pressed or ke.echo or ke.alt_pressed:
		return
	var focus_owner := get_viewport().gui_get_focus_owner() if get_viewport() != null else null
	if focus_owner is LineEdit or focus_owner is TextEdit or focus_owner is CodeEdit:
		return

	if not ke.ctrl_pressed:
		if ke.keycode == KEY_ESCAPE and _placement_tool != null and _placement_tool.is_active():
			if _placement_tool.cancel_current_drag():
				if get_viewport() != null:
					get_viewport().set_input_as_handled()
				return
			_on_cancel_asset_placement()
			if get_viewport() != null:
				get_viewport().set_input_as_handled()
		return

	if ke.keycode == KEY_Z and not ke.shift_pressed:
		if _should_handle_plugin_undo(true):
			_undo_brush_action()
			if get_viewport() != null:
				get_viewport().set_input_as_handled()
	elif ke.keycode == KEY_Y or (ke.keycode == KEY_Z and ke.shift_pressed):
		if _should_handle_plugin_redo(true):
			_redo_brush_action()
			if get_viewport() != null:
				get_viewport().set_input_as_handled()


func _forward_3d_gui_input(viewport_camera: Camera3D, event: InputEvent) -> int:
	if _bound_root == null or not is_instance_valid(_bound_root):
		return AFTER_GUI_INPUT_PASS

	if _terrain_tool.is_active():
		return _terrain_tool.handle_3d_input(viewport_camera, event)

	if _voxel_tool.is_active():
		return _voxel_tool.handle_3d_input(viewport_camera, event)

	if _hex_tool.is_active():
		return _hex_tool.handle_3d_input(viewport_camera, event, _terrain_tool)

	if _placement_tool != null and _placement_tool.is_active():
		return _placement_tool.handle_3d_input(viewport_camera, event, _terrain_tool)

	# Auto-snap critters to nearest hex when the user finishes dragging them with the native W/E/R gizmo
	if event is InputEventMouseButton:
		var mb := event as InputEventMouseButton
		if mb.button_index == MOUSE_BUTTON_LEFT and not mb.pressed:
			if _selected_node != null and is_instance_valid(_selected_node) and String(_selected_node.get_meta("fo_kind", "")) == "critter":
				call_deferred("_deferred_snap_selected_critter")

	return AFTER_GUI_INPUT_PASS


func _deferred_snap_selected_critter() -> void:
	if _selected_node != null and is_instance_valid(_selected_node) and String(_selected_node.get_meta("fo_kind", "")) == "critter":
		var res := _hex_tool.snap_critter_node(_selected_node, _terrain_tool)
		if res.get("ok", false):
			_dock.update_selection(_selected_node)


func _on_scene_changed(scene_root: Node) -> void:
	_terrain_tool.unbind()
	_voxel_tool.unbind()
	_hex_tool.unbind()
	if _placement_tool != null:
		_placement_tool.unbind()
	if _brush_select_proxy != null and is_instance_valid(_brush_select_proxy):
		_brush_select_proxy.queue_free()
	_brush_select_proxy = null
	_bound_root = null
	_selected_node = null
	_clear_undo_redo_stacks()
	_dock.update_undo_counts(0, 0)
	_dock.reset_brush_ui()

	if scene_root is Node3D and scene_root.has_meta("fo_editor_scene"):
		_bound_root = scene_root as Node3D
		_brush_select_proxy = Node3D.new()
		_brush_select_proxy.name = "_FalloutBrushTarget"
		_bound_root.add_child(_brush_select_proxy)
		var map_stem := String(_bound_root.get_meta("fo_map_name", ""))
		var elev := int(_bound_root.get_meta("fo_elevation", 0))
		_restore_scene_gpu_resources(_bound_root)
		_terrain_tool.bind_scene(_bound_root)
		var has_vox := _voxel_tool.bind_scene(_bound_root)
		_hex_tool.bind_scene(_bound_root, _terrain_tool, _voxel_tool)
		if _placement_tool != null:
			_placement_tool.bind_scene(_bound_root)
			_sync_placement_settings_from_dock()
		_repair_editable_scene_nodes(_bound_root)
		_dock.sync_scene_header(map_stem, elev, _terrain_tool.get_layer_names(), has_vox, _voxel_tool.sync_hex_blockers)
		_dock.update_hex_stats(_hex_tool.get_stats())
		_dock.set_status("Mapa ativo: %s (E%d). Use W/E/R, Terrain Brush, Voxel Cave Brush ou Hex Brush e salve." % [map_stem, elev])
	else:
		_dock.update_selection(null)


func _on_selection_changed() -> void:
	var nodes := EditorInterface.get_selection().get_selected_nodes()
	_selected_node = null
	for n in nodes:
		if n is Node3D:
			var cur: Node = n
			while cur != null and cur != _bound_root:
				if cur is Node3D and cur.has_meta("fo_kind"):
					_selected_node = cur as Node3D
					break
				cur = cur.get_parent()
			if _selected_node != null:
				break
	_dock.update_selection(_selected_node)


func _on_load_all_maps_requested() -> void:
	_dock.set_status("Lendo catálogo completo de mapas RPU em headless...")
	var project_dir := ProjectSettings.globalize_path("res://")
	var args := PackedStringArray([
		"--headless",
		"--path", project_dir,
		"--audio-driver", "Dummy",
		"--",
		"--list-editor-maps"
	])
	var output := []
	var exit_code := OS.execute(OS.get_executable_path(), args, output, true)
	if exit_code != 0:
		var tail := String(output[0]).right(280) if output.size() > 0 else "exit %d" % exit_code
		_dock.set_status("Erro ao listar catálogo RPU (code %d): %s" % [exit_code, tail], true)
		return
	_dock.reload_map_catalog()
	_dock.set_status("Catálogo RPU carregado: %d mapas disponíveis no seletor!" % _dock._all_maps.size())


func _on_open_map_requested(map_stem: String, elevation: int) -> void:
	_dock.set_status("Exportando %s (E%d) em headless..." % [map_stem, elevation])
	var project_dir := ProjectSettings.globalize_path("res://")
	var out_res := "res://.local/editor_scenes/%s_e%d_work.scn" % [map_stem, elevation]
	var args := PackedStringArray([
		"--headless",
		"--path", project_dir,
		"--audio-driver", "Dummy",
		"--",
		"--export-editor-scene",
		"--editor-map", map_stem,
		"--editor-elev", str(elevation),
		"--editor-out", out_res
	])
	var output := []
	var exit_code := OS.execute(OS.get_executable_path(), args, output, true)
	if exit_code != 0:
		var tail := String(output[0]).right(320) if output.size() > 0 else "exit %d" % exit_code
		_dock.set_status("Erro ao exportar %s_e%d (code %d): %s" % [map_stem, elevation, exit_code, tail], true)
		push_error("FalloutMapEditor export failed: %s" % tail)
		return

	EditorInterface.get_resource_filesystem().scan()
	var cur_root := EditorInterface.get_edited_scene_root()
	if cur_root != null and cur_root.scene_file_path == out_res and EditorInterface.has_method("reload_scene_from_path"):
		EditorInterface.reload_scene_from_path(out_res)
	else:
		EditorInterface.open_scene_from_path(out_res)
	call_deferred("_ensure_bound_active_scene")
	_dock.set_status("Mapa %s (E%d) aberto com sucesso!" % [map_stem, elevation])


func _ensure_bound_active_scene() -> void:
	var cur_root := EditorInterface.get_edited_scene_root()
	if cur_root != null and cur_root != _bound_root:
		_on_scene_changed(cur_root)
	elif cur_root != null and cur_root == _bound_root:
		_restore_scene_gpu_resources(_bound_root)
		_repair_editable_scene_nodes(_bound_root)


func _on_save_overrides_requested() -> void:
	if _bound_root == null or not is_instance_valid(_bound_root):
		_dock.set_status("Abra um mapa pelo Fallout Map Editor antes de salvar.", true)
		return

	var res := _Serializer.save_scene_overrides(_bound_root, _hex_tool.blocked_hexes, _hex_tool.unblocked_hexes, _voxel_tool.sync_hex_blockers)
	if not res.get("ok", false):
		_dock.set_status(String(res.get("error", "Erro ao salvar overrides.")), true)
		return

	var tres := _terrain_tool.save_terrain_data()
	var vox_saved := _voxel_tool.save_voxels()
	var msg := "Salvo! Obj:%d | Extras:%d | Luzes:%d | Critters:%d | HexB:%d/%d" % [
		int(res["objects"]), int(res["extra_props"]), int(res["extra_lights"]),
		int(res["critters"]), int(res["hex_block"]), int(res["hex_unblock"])
	]
	if tres.get("height_saved", false):
		msg += " | Relevo(.fhd)"
	if tres.get("splat_saved", false):
		msg += " | Splat(.png)"
	if vox_saved:
		msg += " | Voxel(.fvox)"
	_dock.reload_map_catalog(String(_bound_root.get_meta("fo_map_name", "")))
	_dock.set_status(msg)
	print("FALLOUT_MAP_EDITOR_SAVED: ", msg, " -> ", res["path"])


func _on_launch_game_requested(map_stem: String, elevation: int) -> void:
	if _bound_root != null and is_instance_valid(_bound_root):
		_on_save_overrides_requested()
	var project_dir := ProjectSettings.globalize_path("res://")
	var args := PackedStringArray([
		"--path", project_dir,
		"--",
		"--editor-launch-map", map_stem,
		"--editor-elev", str(elevation)
	])
	OS.create_process(OS.get_executable_path(), args)
	_dock.set_status("Jogo iniciado em %s (E%d) com seus overrides." % [map_stem, elevation])


func _on_align_iso_camera_requested() -> void:
	if _bound_root == null or not is_instance_valid(_bound_root):
		return
	var vp := EditorInterface.get_editor_viewport_3d(0)
	if vp == null:
		return
	var cam := vp.get_camera_3d()
	if cam == null:
		return
	var target := _selected_node.global_position if (_selected_node != null and is_instance_valid(_selected_node)) else Vector3.ZERO
	var yaw := deg_to_rad(-30.0)
	var pitch := atan(0.4804)
	var dist := 38.0
	var offset := Vector3(sin(yaw) * cos(pitch) * dist, sin(pitch) * dist, cos(yaw) * cos(pitch) * dist)
	cam.look_at_from_position(target + offset, target, Vector3.UP)
	_dock.set_status("Câmera alinhada à perspectiva isométrica do Fallout 2.")


func _on_rescan_assets_requested() -> void:
	var fs := EditorInterface.get_resource_filesystem()
	if fs != null:
		fs.scan()
	if _dock != null:
		_dock.rescan_assets()
		_dock.set_status("Lista de assets atualizada.")


func _select_single_node(node: Node3D) -> void:
	if Engine.is_editor_hint() and _bound_root != null and _bound_root == EditorInterface.get_edited_scene_root():
		var sel := EditorInterface.get_selection()
		if sel != null:
			sel.clear()
			if node != null and is_instance_valid(node) and node.is_inside_tree():
				sel.add_node(node)
	_selected_node = node if (node != null and is_instance_valid(node)) else null
	if _dock != null:
		_dock.update_selection(_selected_node)


func _clear_node_owners(node: Node) -> void:
	if node == null or not is_instance_valid(node):
		return
	node.owner = null
	# NEVER clear internal children's owner inside an instanced .glb PackedScene;
	# Godot's 3D viewport picker ignores MeshInstance3D nodes with owner == null!
	if not node.scene_file_path.is_empty():
		return
	for ch in node.get_children():
		_clear_node_owners(ch)


func _assign_node_owners(node: Node, owner_root: Node) -> void:
	if node == null or not is_instance_valid(node) or owner_root == null or not is_instance_valid(owner_root):
		return
	node.owner = owner_root
	# Preserve internal scene ownership inside instanced .glb scenes
	if not node.scene_file_path.is_empty():
		_repair_instanced_children_owners(node, node)
		return
	for ch in node.get_children():
		_assign_node_owners(ch, owner_root)


func _repair_instanced_children_owners(node: Node, scene_instance_root: Node) -> void:
	for ch in node.get_children():
		if ch.owner == null:
			ch.owner = scene_instance_root
		if ch.scene_file_path.is_empty():
			_repair_instanced_children_owners(ch, scene_instance_root)
		else:
			_repair_instanced_children_owners(ch, ch)


func _repair_editable_scene_nodes(node: Node) -> void:
	if node == null or not is_instance_valid(node):
		return
	if node.name == "BaseGeometry" and node.get_parent() == _bound_root:
		_set_edit_lock_recursive(node, true)
		return
	if node is Node3D and node.has_meta("fo_kind"):
		node.set_meta("_edit_group_", true)
		if node.has_meta("_edit_lock_"):
			node.remove_meta("_edit_lock_")
	if not node.scene_file_path.is_empty() and node != _bound_root:
		_repair_instanced_children_owners(node, node)
		return
	for ch in node.get_children():
		_repair_editable_scene_nodes(ch)


func _set_edit_lock_recursive(node: Node, locked: bool) -> void:
	if node == null or not is_instance_valid(node):
		return
	if node is Node3D:
		if locked:
			node.set_meta("_edit_lock_", true)
		elif node.has_meta("_edit_lock_"):
			node.remove_meta("_edit_lock_")
	if not node.scene_file_path.is_empty() and node != _bound_root:
		return
	for ch in node.get_children():
		_set_edit_lock_recursive(ch, locked)


func _restore_scene_gpu_resources(root: Node) -> void:
	var seen_mats := {}
	_restore_gpu_resources_walk(root, seen_mats)


func _restore_gpu_resources_walk(node: Node, seen_mats: Dictionary) -> void:
	if node == null or not is_instance_valid(node):
		return
	if node is MultiMeshInstance3D:
		var mmi := node as MultiMeshInstance3D
		if mmi.multimesh != null and mmi.has_meta("fo_mm_buffer"):
			var raw_buf: Variant = mmi.get_meta("fo_mm_buffer")
			if raw_buf is PackedFloat32Array:
				var buf: PackedFloat32Array = raw_buf
				if buf.size() > 0:
					var mm := mmi.multimesh
					var stride: int = 16 if mm.use_colors else 12
					var expected_count: int = buf.size() / stride
					if mm.instance_count != expected_count:
						mm.instance_count = expected_count
					mm.buffer = buf
					var vis_cnt: int = int(mmi.get_meta("fo_mm_visible_count", -1))
					if vis_cnt >= 0:
						mm.visible_instance_count = mini(vis_cnt, expected_count)
		_restore_material_tex_arrays(mmi.material_override, seen_mats)
		if mmi.multimesh != null and mmi.multimesh.mesh != null:
			for s in range(mmi.multimesh.mesh.get_surface_count()):
				_restore_material_tex_arrays(mmi.multimesh.mesh.surface_get_material(s), seen_mats)
	elif node is MeshInstance3D:
		var mi := node as MeshInstance3D
		_restore_material_tex_arrays(mi.material_override, seen_mats)
		if mi.mesh != null:
			for s in range(mi.mesh.get_surface_count()):
				_restore_material_tex_arrays(mi.get_surface_override_material(s), seen_mats)
				_restore_material_tex_arrays(mi.mesh.surface_get_material(s), seen_mats)
	if not node.scene_file_path.is_empty() and node != _bound_root:
		return
	for ch in node.get_children():
		_restore_gpu_resources_walk(ch, seen_mats)


func _restore_material_tex_arrays(mat: Material, seen_mats: Dictionary) -> void:
	if not (mat is ShaderMaterial):
		return
	var sm := mat as ShaderMaterial
	var mid := sm.get_instance_id()
	if seen_mats.has(mid):
		return
	seen_mats[mid] = true
	if not sm.has_meta("fo_tex_array_dir"):
		return
	var dir := String(sm.get_meta("fo_tex_array_dir", ""))
	var raw_stems = sm.get_meta("fo_tex_array_stems", PackedStringArray())
	var target_size := int(sm.get_meta("fo_tex_array_size", 1024))
	if dir.is_empty():
		return
	var stems := PackedStringArray()
	if raw_stems is PackedStringArray:
		stems = raw_stems
	elif raw_stems is Array:
		for s in raw_stems:
			stems.append(String(s))
	if stems.is_empty():
		return
	var bundle := _get_or_build_terrain_tex_arrays(dir, stems, target_size)
	if bundle.is_empty():
		return
	sm.set_shader_parameter("albedo_layers", bundle["albedo"])
	sm.set_shader_parameter("normal_layers", bundle["normal"])
	sm.set_shader_parameter("orm_layers", bundle["orm"])


func _get_or_build_terrain_tex_arrays(dir: String, stems: PackedStringArray, target_size: int) -> Dictionary:
	var key := "%s|%d|%s" % [dir, target_size, ",".join(stems)]
	if _tex_array_cache.has(key):
		return _tex_array_cache[key]
	var alb := _build_tex_array_from_pngs(dir, stems, target_size, "_albedo.png")
	var nrm := _build_tex_array_from_pngs(dir, stems, target_size, "_normal.png")
	var orm := _build_tex_array_from_pngs(dir, stems, target_size, "_orm.png")
	if alb == null or nrm == null or orm == null:
		return {}
	var bundle := {"albedo": alb, "normal": nrm, "orm": orm}
	_tex_array_cache[key] = bundle
	return bundle


func _build_tex_array_from_pngs(dir: String, stems: PackedStringArray, target_size: int, suffix: String) -> Texture2DArray:
	var slices: Array[Image] = []
	for stem in stems:
		var path := dir + stem + suffix
		if not ResourceLoader.exists(path):
			push_warning("FalloutMapEditor: missing terrain layer texture: " + path)
			return null
		var tex := ResourceLoader.load(path) as Texture2D
		if tex == null:
			return null
		var img := tex.get_image()
		if img == null or img.is_empty():
			return null
		if img.is_compressed():
			img.decompress()
		if img.get_format() != Image.FORMAT_RGB8:
			img.convert(Image.FORMAT_RGB8)
		if img.get_width() != target_size or img.get_height() != target_size:
			img.resize(target_size, target_size, Image.INTERPOLATE_BILINEAR)
		img.generate_mipmaps()
		slices.append(img)
	var arr := Texture2DArray.new()
	if arr.create_from_images(slices) != OK:
		return null
	return arr


func _attach_spawned_node(parent: Node3D, node: Node3D) -> void:
	if parent == null or not is_instance_valid(parent) or node == null or not is_instance_valid(node):
		return
	if node.get_parent() == null:
		_clear_node_owners(node)
		parent.add_child(node)
	node.set_meta("_edit_group_", true)
	if _bound_root != null and is_instance_valid(_bound_root):
		_assign_node_owners(node, _bound_root)
	_select_single_node(node)


func _detach_spawned_node(parent: Node3D, node: Node3D) -> void:
	if node == null or not is_instance_valid(node):
		return
	if _selected_node == node:
		_select_single_node(null)
	_clear_node_owners(node)
	if parent != null and is_instance_valid(parent) and node.get_parent() == parent:
		parent.remove_child(node)
	elif node.get_parent() != null:
		node.get_parent().remove_child(node)
	if _placement_tool != null and _placement_tool.is_active():
		_ensure_node3d_selected_for_input()


func _attach_nodes_batch(parent: Node3D, nodes: Array) -> void:
	if parent == null or not is_instance_valid(parent):
		return
	for raw_n in nodes:
		if not (raw_n is Node3D) or not is_instance_valid(raw_n):
			continue
		var node := raw_n as Node3D
		if node.get_parent() == null:
			_clear_node_owners(node)
			parent.add_child(node)
		node.set_meta("_edit_group_", true)
		if _bound_root != null and is_instance_valid(_bound_root):
			_assign_node_owners(node, _bound_root)
	if _placement_tool != null and _placement_tool.is_active():
		_ensure_node3d_selected_for_input()


func _detach_nodes_batch(parent: Node3D, nodes: Array) -> void:
	for raw_n in nodes:
		if not (raw_n is Node3D) or not is_instance_valid(raw_n):
			continue
		var node := raw_n as Node3D
		if _selected_node == node:
			_select_single_node(null)
		_clear_node_owners(node)
		if parent != null and is_instance_valid(parent) and node.get_parent() == parent:
			parent.remove_child(node)
		elif node.get_parent() != null:
			node.get_parent().remove_child(node)
	if _placement_tool != null and _placement_tool.is_active():
		_ensure_node3d_selected_for_input()


func _ensure_extra_props_group() -> Node3D:
	if _bound_root == null or not is_instance_valid(_bound_root):
		return null
	var extras := _bound_root.get_node_or_null("ExtraProps") as Node3D
	if extras == null:
		extras = Node3D.new()
		extras.name = "ExtraProps"
		_bound_root.add_child(extras)
		extras.owner = _bound_root
	return extras


func _create_extra_prop_node(item: Dictionary) -> Node3D:
	var asset_path := String(item.get("asset_path", ""))
	if asset_path.is_empty():
		return null
	_spawn_seq += 1
	var prop_id := "%s_%d_%d" % [asset_path.get_file().get_basename(), Time.get_ticks_msec() % 100000, _spawn_seq]
	var node := _instantiate_bottom_centered_prop(asset_path, "ExtraProp_" + prop_id)
	if node == null:
		return null

	var pos_val: Variant = item.get("position", Vector3.ZERO)
	node.position = pos_val if pos_val is Vector3 else Vector3.ZERO

	var rot_val: Variant = item.get("rotation_deg", Vector3.ZERO)
	if rot_val is Vector3:
		var r3: Vector3 = rot_val
		node.rotation_degrees = Vector3(r3.x, fposmod(r3.y, 360.0), r3.z)
	else:
		node.rotation_degrees = Vector3(0.0, fposmod(float(item.get("yaw_deg", 0.0)), 360.0), 0.0)

	var clamped_mult := clampf(float(item.get("scale_mult", 1.0)), 0.05, 20.0)
	node.scale *= clamped_mult
	node.set_meta("fo_kind", "extra_prop")
	node.set_meta("fo_extra_id", prop_id)
	node.set_meta("fo_authored_by", "human")
	node.set_meta("fo_label", asset_path.get_file().get_basename())
	node.set_meta("fo_asset_path", asset_path)
	node.set_meta("fo_solid_blocker", bool(item.get("solid_blocker", true)))
	node.set_meta("fo_blocker_shrink", 0.16)
	node.set_meta("fo_wall_cutout", bool(item.get("wall_cutout", false)))
	node.set_meta("fo_cast_shadow", bool(item.get("cast_shadow", true)))
	node.set_meta("fo_layer", String(item.get("layer", "scenery")))
	return node


func _ensure_node3d_selected_for_input() -> void:
	if not Engine.is_editor_hint() or _bound_root == null or _bound_root != EditorInterface.get_edited_scene_root():
		return
	var sel := EditorInterface.get_selection()
	if sel == null:
		return
	for n in sel.get_selected_nodes():
		if n is Node3D and is_instance_valid(n):
			return
	_select_brush_proxy()


func _sync_placement_settings_from_dock() -> void:
	if _placement_tool == null or _dock == null:
		return
	var lcfg := _dock.get_line_settings()
	_placement_tool.set_line_gap(float(lcfg.get("gap_m", 0.0)), false)
	_placement_tool.line_auto_align = bool(lcfg.get("auto_align", true))
	_placement_tool.line_snap_15 = bool(lcfg.get("snap_15", false))
	_apply_asset_brush_cfg_to_tool(_dock.get_asset_brush_settings())
	_placement_tool.brush_pool = _dock.get_asset_brush_pool()
	_placement_tool.set_mode(_dock.get_placement_mode())


func _apply_asset_brush_cfg_to_tool(cfg: Dictionary) -> void:
	if _placement_tool == null:
		return
	_placement_tool.set_brush_radius(float(cfg.get("radius", 4.0)), false)
	_placement_tool.brush_density = int(cfg.get("density", 5))
	_placement_tool.brush_min_spacing = float(cfg.get("min_spacing", 1.3))
	_placement_tool.brush_scale_min = float(cfg.get("scale_min", 0.8))
	_placement_tool.brush_scale_max = float(cfg.get("scale_max", 1.25))
	_placement_tool.brush_max_tilt_deg = float(cfg.get("max_tilt_deg", 4.0))
	_placement_tool.brush_sink_y = float(cfg.get("sink_y", 0.05))
	_placement_tool.brush_random_yaw = bool(cfg.get("random_yaw", true))
	_placement_tool.brush_solid_blocker = bool(cfg.get("solid_blocker", true))
	_placement_tool.brush_wall_cutout = bool(cfg.get("wall_cutout", false))
	_placement_tool.brush_wall_layer = bool(cfg.get("wall_layer", false))


func _refresh_placement_dock_status() -> void:
	if _dock == null or _placement_tool == null:
		return
	var brush_active := _placement_tool.is_active() and _placement_tool.placement_mode == _PlacementTool.PlacementMode.BRUSH
	var shown_path := _placement_tool.active_asset_path if _placement_tool.is_active() else ""
	_dock.update_asset_placement_status(shown_path, _placement_tool.placement_yaw_deg, _placement_tool.placement_scale_mult, brush_active)


func _on_placement_mode_changed(mode: int) -> void:
	if _placement_tool == null:
		return
	_placement_tool.set_mode(mode)
	if mode == _PlacementTool.PlacementMode.BRUSH and _bound_root != null and is_instance_valid(_bound_root):
		var focus := _camera_ground_focus()
		var init_pos := Vector3(focus.x, _terrain_tool.sample_terrain_y(focus.x, focus.z), focus.z)
		if _placement_tool.activate_brush(init_pos, true):
			_ensure_node3d_selected_for_input()
			_dock.set_status("Asset Brush ativo! Clique/Arraste para espalhar | Ctrl+Arraste para apagar | Shift+Scroll ajusta raio.")
		else:
			_dock.set_status("Asset Brush: selecione um asset na lista acima ou adicione itens ao Pool do Brush.")
	elif mode == _PlacementTool.PlacementMode.LINE:
		if _placement_tool.is_active():
			_ensure_node3d_selected_for_input()
			_dock.set_status("Modo Linha Contínua ativo: clique e arraste no mapa | Alt+Scroll ajusta afastamento | Shift=snap 15°.")
		else:
			_dock.set_status("Modo Linha Contínua: selecione um asset na lista acima e arraste no mapa.")
	_refresh_placement_dock_status()


func _on_line_settings_changed(gap_m: float, auto_align: bool, snap_15: bool) -> void:
	if _placement_tool == null:
		return
	_placement_tool.set_line_gap(gap_m, false)
	_placement_tool.line_auto_align = auto_align
	_placement_tool.line_snap_15 = snap_15
	_refresh_placement_dock_status()


func _on_asset_brush_settings_changed(cfg: Dictionary) -> void:
	_apply_asset_brush_cfg_to_tool(cfg)
	_refresh_placement_dock_status()


func _on_asset_brush_pool_changed(pool: PackedStringArray) -> void:
	if _placement_tool == null:
		return
	_placement_tool.brush_pool = pool
	if _placement_tool.placement_mode == _PlacementTool.PlacementMode.BRUSH and not pool.is_empty() and _bound_root != null and is_instance_valid(_bound_root):
		var focus := _camera_ground_focus()
		var init_pos := Vector3(focus.x, _terrain_tool.sample_terrain_y(focus.x, focus.z), focus.z)
		if _placement_tool.activate_brush(init_pos, true):
			_ensure_node3d_selected_for_input()
	_refresh_placement_dock_status()


func _on_brush_radius_changed_from_tool(radius: float) -> void:
	if _dock != null:
		_dock.set_asset_brush_radius_ui(radius)
		_refresh_placement_dock_status()


func _on_line_gap_changed_from_tool(gap_m: float) -> void:
	if _dock != null:
		_dock.set_line_gap_ui(gap_m)
		_refresh_placement_dock_status()


func _on_placement_live_hint(text: String) -> void:
	if _dock != null:
		_dock.set_placement_live_hint(text)


func _on_asset_placement_selected(asset_path: String) -> void:
	if _bound_root == null or not is_instance_valid(_bound_root):
		_dock.set_status("Abra um mapa antes de posicionar assets no mouse.", true)
		return
	if _placement_tool == null:
		return
	_sync_placement_settings_from_dock()
	var focus := _camera_ground_focus()
	var init_pos := Vector3(focus.x, _terrain_tool.sample_terrain_y(focus.x, focus.z), focus.z)
	if not _placement_tool.set_asset(asset_path, init_pos, true):
		_dock.set_status("Não foi possível carregar prévia no mouse: " + asset_path.get_file(), true)
		return
	_ensure_node3d_selected_for_input()
	_refresh_placement_dock_status()
	if _placement_tool.placement_mode == _PlacementTool.PlacementMode.BRUSH:
		_dock.set_status("Asset Brush ativo (%s) — Clique/Arraste=pintar | Ctrl+Arraste=apagar | Shift+Scroll=raio | Esc=sair" % asset_path.get_file())
	elif _placement_tool.placement_mode == _PlacementTool.PlacementMode.LINE:
		_dock.set_status("Linha Contínua (%s) — Clique e Arraste | Alt+Scroll=afastamento | Shift=snap 15° | Esc=sair" % asset_path.get_file())
	else:
		_dock.set_status("Asset no mouse: %s — Clique=colocar | Alt+Arrastar=Linha | Shift+Scroll=escala | Ctrl+Dir=girar | Esc=sair" % asset_path.get_file())


func _on_asset_placement_cleared() -> void:
	if _placement_tool != null:
		_placement_tool.clear()
	if _dock != null:
		_dock.update_asset_placement_status("", 0.0, 1.0, false)
	if Engine.is_editor_hint() and _bound_root != null and _bound_root == EditorInterface.get_edited_scene_root():
		if not _is_any_brush_active():
			var sel := EditorInterface.get_selection()
			if sel != null:
				var nodes := sel.get_selected_nodes()
				if nodes.size() == 1 and nodes[0] == _brush_select_proxy:
					sel.clear()


func _on_cancel_asset_placement() -> void:
	if _dock != null:
		_dock.clear_asset_selection(false)
	_on_asset_placement_cleared()
	if _dock != null:
		_dock.set_status("Seleção removida — cursor normal ativo para clicar em objetos do mapa.")


func _on_asset_placement_rotate_requested(delta_deg: float) -> void:
	if _placement_tool != null and _placement_tool.is_active():
		_placement_tool.rotate_yaw(delta_deg)


func _on_asset_placement_scale_reset_requested() -> void:
	if _placement_tool != null and _placement_tool.is_active():
		_placement_tool.set_scale_mult(1.0)


func _on_asset_placement_transform_changed(_yaw_deg: float, _scale_mult: float) -> void:
	_refresh_placement_dock_status()


func _on_place_asset_at_cursor(asset_path: String, world_pos: Vector3, yaw_deg: float, scale_mult := 1.0) -> void:
	_spawn_asset_at(asset_path, world_pos, yaw_deg, scale_mult)


func _on_place_line_assets(asset_path: String, items: Array) -> void:
	if _bound_root == null or not is_instance_valid(_bound_root) or items.is_empty():
		return
	var extras := _ensure_extra_props_group()
	if extras == null:
		return
	var created: Array[Node3D] = []
	for raw_it in items:
		if not (raw_it is Dictionary):
			continue
		var node := _create_extra_prop_node(raw_it as Dictionary)
		if node != null:
			created.append(node)
	if created.is_empty():
		_dock.set_status("Falha ao instanciar linha para: " + asset_path.get_file(), true)
		return
	_attach_nodes_batch(extras, created)
	_on_brush_undo_recorded({
		"name": "Linha: %dx %s" % [created.size(), asset_path.get_file()],
		"owned_nodes": created,
		"undo": func(): _detach_nodes_batch(extras, created),
		"do": func(): _attach_nodes_batch(extras, created)
	})
	_refresh_placement_dock_status()
	_dock.set_status("Linha posicionada: %dx %s — Ctrl+Z desfaz toda a linha | Alt+Scroll ajusta afastamento" % [
		created.size(), asset_path.get_file()
	])


func _on_brush_paint_step(items: Array) -> Array:
	var created: Array[Node3D] = []
	if _bound_root == null or not is_instance_valid(_bound_root) or items.is_empty():
		return created
	var extras := _ensure_extra_props_group()
	if extras == null:
		return created
	for raw_it in items:
		if not (raw_it is Dictionary):
			continue
		var node := _create_extra_prop_node(raw_it as Dictionary)
		if node != null:
			created.append(node)
	if not created.is_empty():
		_attach_nodes_batch(extras, created)
	return created


func _on_brush_erase_step(center: Vector3, radius: float) -> Array:
	var removed: Array[Node3D] = []
	if _bound_root == null or not is_instance_valid(_bound_root):
		return removed
	var extras := _bound_root.get_node_or_null("ExtraProps") as Node3D
	if extras == null:
		return removed
	var r_sq := radius * radius
	var cx := center.x
	var cz := center.z
	for ch in extras.get_children():
		if not (ch is Node3D):
			continue
		var n := ch as Node3D
		if String(n.get_meta("fo_kind", "")) != "extra_prop":
			continue
		var dx := n.position.x - cx
		var dz := n.position.z - cz
		if dx * dx + dz * dz <= r_sq:
			removed.append(n)
	if not removed.is_empty():
		_detach_nodes_batch(extras, removed)
	return removed


func _on_brush_stroke_committed(is_erase: bool, nodes: Array, label: String) -> void:
	if _bound_root == null or not is_instance_valid(_bound_root) or nodes.is_empty():
		return
	var extras := _ensure_extra_props_group()
	if extras == null:
		return
	var batch := nodes.duplicate()
	if is_erase:
		_on_brush_undo_recorded({
			"name": label,
			"owned_nodes": batch,
			"undo": func(): _attach_nodes_batch(extras, batch),
			"do": func(): _detach_nodes_batch(extras, batch)
		})
		_dock.set_status("Borracha Brush: %d ExtraProps removidos — Ctrl+Z desfaz" % batch.size())
	else:
		_on_brush_undo_recorded({
			"name": label,
			"owned_nodes": batch,
			"undo": func(): _detach_nodes_batch(extras, batch),
			"do": func(): _attach_nodes_batch(extras, batch)
		})
		_dock.set_status("Asset Brush: %d props posicionados — Ctrl+Z desfaz o traço inteiro" % batch.size())
	_refresh_placement_dock_status()


func _on_query_existing_extra_positions(center: Vector3, radius: float) -> PackedVector2Array:
	var pts := PackedVector2Array()
	if _bound_root == null or not is_instance_valid(_bound_root):
		return pts
	var extras := _bound_root.get_node_or_null("ExtraProps") as Node3D
	if extras == null:
		return pts
	var r_sq := radius * radius
	var cx := center.x
	var cz := center.z
	for ch in extras.get_children():
		if ch is Node3D and (ch as Node3D).visible:
			var p := (ch as Node3D).position
			var dx := p.x - cx
			var dz := p.z - cz
			if dx * dx + dz * dz <= r_sq:
				pts.append(Vector2(p.x, p.z))
	return pts


func _on_spawn_asset_requested(asset_path: String) -> void:
	var focus := _camera_ground_focus()
	var pos := Vector3(focus.x, _terrain_tool.sample_terrain_y(focus.x, focus.z), focus.z)
	var same_ghost := _placement_tool != null and _placement_tool.is_active() and _placement_tool.active_asset_path == asset_path
	var yaw := _placement_tool.placement_yaw_deg if same_ghost else 0.0
	var smult := _placement_tool.placement_scale_mult if same_ghost else 1.0
	_spawn_asset_at(asset_path, pos, yaw, smult)


func _spawn_asset_at(asset_path: String, world_pos: Vector3, yaw_deg: float, scale_mult := 1.0) -> Node3D:
	if _bound_root == null or not is_instance_valid(_bound_root):
		_dock.set_status("Abra um mapa antes de adicionar props.", true)
		return null
	var extras := _ensure_extra_props_group()
	if extras == null:
		return null

	var node := _create_extra_prop_node({
		"asset_path": asset_path,
		"position": world_pos,
		"rotation_deg": Vector3(0.0, fposmod(yaw_deg, 360.0), 0.0),
		"scale_mult": scale_mult,
		"solid_blocker": true,
		"wall_cutout": false,
		"cast_shadow": true,
		"layer": "scenery",
	})
	if node == null:
		_dock.set_status("Não foi possível carregar asset: " + asset_path, true)
		return null

	var clamped_mult := clampf(scale_mult, 0.05, 20.0)
	_attach_spawned_node(extras, node)

	_on_brush_undo_recorded({
		"name": "Adicionar " + asset_path.get_file(),
		"owned_nodes": [node],
		"undo": func(): _detach_spawned_node(extras, node),
		"do": func(): _attach_spawned_node(extras, node)
	})
	_dock.set_status("Posicionado: %s (Rot %.0f° | Escala %.2fx) — Alt+Arrastar=Linha | Ctrl+Z desfaz | Esc sai" % [
		asset_path.get_file(), node.rotation_degrees.y, clamped_mult
	])
	return node


func _apply_swap_model_state(target: Node3D, attach_list: Array, detach_list: Array, target_scale: Vector3, had_meta: bool, asset_path: String) -> void:
	if target == null or not is_instance_valid(target):
		return
	for ch in detach_list:
		if ch is Node and is_instance_valid(ch):
			_clear_node_owners(ch)
			if ch.get_parent() == target:
				target.remove_child(ch)
	for ch in attach_list:
		if ch is Node and is_instance_valid(ch):
			if ch.get_parent() == null:
				_clear_node_owners(ch)
				target.add_child(ch)
			if _bound_root != null and is_instance_valid(_bound_root):
				_assign_node_owners(ch, _bound_root)
	target.set_meta("_edit_group_", true)
	target.scale = target_scale
	if had_meta:
		target.set_meta("fo_asset_path", asset_path)
	elif target.has_meta("fo_asset_path"):
		target.remove_meta("fo_asset_path")
	if _selected_node == target and _dock != null:
		_dock.update_selection(target)


func _on_swap_selected_asset_requested(asset_path: String) -> void:
	if _selected_node == null or not is_instance_valid(_selected_node):
		_dock.set_status("Selecione um objeto antes de trocar o modelo.", true)
		return
	var kind := String(_selected_node.get_meta("fo_kind", ""))
	if kind not in ["map_object", "dressing", "extra_prop"]:
		_dock.set_status("Troca de modelo só vale para objetos e props.", true)
		return

	var target := _selected_node
	var old_local_bounds := _compute_children_aabb(target)
	var old_width := maxf(0.15, maxf(old_local_bounds.size.x * absf(target.scale.x), old_local_bounds.size.z * absf(target.scale.z)))

	var packed := ResourceLoader.load(asset_path) as PackedScene
	if packed == null:
		_dock.set_status("Falha ao carregar: " + asset_path, true)
		return

	var inst := packed.instantiate() as Node3D
	if inst == null:
		return
	inst.name = "Model"
	var new_aabb := _compute_hierarchy_aabb(inst)
	var anchor := new_aabb.position + Vector3(new_aabb.size.x * 0.5, 0.0, new_aabb.size.z * 0.5)
	inst.position = -anchor

	var new_w := maxf(0.05, maxf(new_aabb.size.x, new_aabb.size.z))
	var s := old_width / new_w
	var new_scale := Vector3(s, s, s)

	var old_children: Array = target.get_children().duplicate()
	var new_children: Array = [inst]
	var old_scale := target.scale
	var had_old_asset := target.has_meta("fo_asset_path")
	var old_asset_path := String(target.get_meta("fo_asset_path", ""))

	_apply_swap_model_state(target, new_children, old_children, new_scale, true, asset_path)

	var owned: Array = []
	owned.append_array(old_children)
	owned.append_array(new_children)
	_on_brush_undo_recorded({
		"name": "Trocar modelo -> " + asset_path.get_file(),
		"owned_nodes": owned,
		"undo": func(): _apply_swap_model_state(target, old_children, new_children, old_scale, had_old_asset, old_asset_path),
		"do": func(): _apply_swap_model_state(target, new_children, old_children, new_scale, true, asset_path)
	})
	_dock.clear_asset_selection(false)
	_on_asset_placement_cleared()
	_dock.set_status("Modelo trocado para: " + asset_path.get_file() + " (Ctrl+Z para desfazer)")


func _on_spawn_light_requested() -> void:
	if _bound_root == null or not is_instance_valid(_bound_root):
		_dock.set_status("Abra um mapa antes de adicionar luzes.", true)
		return
	var grp := _bound_root.get_node_or_null("ExtraLights") as Node3D
	if grp == null:
		grp = Node3D.new()
		grp.name = "ExtraLights"
		_bound_root.add_child(grp)
		grp.owner = _bound_root

	var focus := _camera_ground_focus()
	var lid := "light_%d" % (Time.get_ticks_msec() % 100000)
	var l := OmniLight3D.new()
	l.name = "ExtraLight_" + lid
	l.position = Vector3(focus.x, 2.2 + _terrain_tool.sample_terrain_y(focus.x, focus.z), focus.z)
	l.light_color = Color("#ffbb66")
	l.light_energy = 1.4
	l.omni_range = 7.0
	l.omni_attenuation = 1.35
	l.shadow_enabled = false
	l.set_meta("fo_kind", "extra_light")
	l.set_meta("fo_extra_id", lid)
	l.set_meta("fo_authored_by", "human")
	_attach_spawned_node(grp, l)

	_on_brush_undo_recorded({
		"name": "Adicionar luz " + l.name,
		"owned_nodes": [l],
		"undo": func(): _detach_spawned_node(grp, l),
		"do": func(): _attach_spawned_node(grp, l)
	})
	_dock.set_status("Luz adicionada: " + l.name + " (Ctrl+Z para desfazer)")


func _apply_node_flags(target: Node3D, st: Dictionary) -> void:
	if target == null or not is_instance_valid(target):
		return
	target.visible = bool(st["visible"])
	target.set_meta("fo_solid_blocker", bool(st["blocker"]))
	target.set_meta("fo_wall_cutout", bool(st["cutout"]))
	target.set_meta("fo_cast_shadow", bool(st["shadow"]))
	target.set_meta("fo_layer", String(st["layer"]))
	if _selected_node == target and _dock != null:
		_dock.update_selection(target)


func _on_selected_flags_changed(visible_flag: bool, solid_blocker: bool, wall_cutout: bool, cast_shadow: bool, wall_layer: bool) -> void:
	if _selected_node == null or not is_instance_valid(_selected_node):
		return
	var target := _selected_node
	var before := {
		"visible": target.visible,
		"blocker": bool(target.get_meta("fo_solid_blocker", false)),
		"cutout": bool(target.get_meta("fo_wall_cutout", false)),
		"shadow": bool(target.get_meta("fo_cast_shadow", true)),
		"layer": String(target.get_meta("fo_layer", "scenery"))
	}
	var after := {
		"visible": visible_flag,
		"blocker": solid_blocker,
		"cutout": wall_cutout,
		"shadow": cast_shadow,
		"layer": "wall" if wall_layer else "scenery"
	}
	if before == after:
		return
	_apply_node_flags(target, after)
	_on_brush_undo_recorded({
		"name": "Flags de " + target.name,
		"undo": func(): _apply_node_flags(target, before),
		"do": func(): _apply_node_flags(target, after)
	})


func _on_cave_voxel_init_requested(map_stem: String, elevation: int) -> void:
	_dock.set_status("Inicializando volume Voxel/SDF para %s (E%d) a partir do GLB..." % [map_stem, elevation])
	var project_dir := ProjectSettings.globalize_path("res://")
	var args := PackedStringArray([
		"--headless",
		"--path", project_dir,
		"--audio-driver", "Dummy",
		"--",
		"--init-cave-voxels",
		"--editor-map", map_stem,
		"--editor-elev", str(elevation)
	])
	var output := []
	var exit_code := OS.execute(OS.get_executable_path(), args, output, true)
	if exit_code != 0:
		var tail := String(output[0]).right(320) if output.size() > 0 else "exit %d" % exit_code
		_dock.set_status("Erro ao inicializar voxels: %s" % tail, true)
		push_error("FalloutMapEditor init cave voxels failed: %s" % tail)
		return
	_on_open_map_requested(map_stem, elevation)


func _select_brush_proxy() -> void:
	if _brush_select_proxy != null and is_instance_valid(_brush_select_proxy):
		EditorInterface.get_selection().clear()
		EditorInterface.get_selection().add_node(_brush_select_proxy)
	elif _bound_root != null and is_instance_valid(_bound_root):
		EditorInterface.get_selection().clear()
		EditorInterface.get_selection().add_node(_bound_root)


func _on_cave_voxel_brush_changed(mode: int, width_x: float, height_y: float, depth_z: float, yaw_deg: float, strength: float, sync_blockers: bool) -> void:
	var sync_changed := _voxel_tool.sync_hex_blockers != sync_blockers
	_voxel_tool.brush_radius = width_x
	_voxel_tool.brush_height = height_y
	_voxel_tool.brush_radius_z = depth_z
	_voxel_tool.brush_yaw_deg = yaw_deg
	_voxel_tool.brush_strength = strength
	_voxel_tool.sync_hex_blockers = sync_blockers
	_voxel_tool.set_mode(mode)
	if sync_changed and _hex_tool != null:
		_hex_tool.refresh_voxel_blocks(_voxel_tool)
	if mode != _VoxelTool.VoxelBrushMode.OFF and _bound_root != null and is_instance_valid(_bound_root):
		if not _voxel_tool.has_voxels():
			_dock.set_status("Inicialize o volume Voxel/SDF primeiro clicando em 'Inicializar Paredes Voxel'.", true)
			return
		_select_brush_proxy()


func _on_voxel_yaw_changed(yaw_deg: float) -> void:
	if _dock != null:
		_dock.set_voxel_yaw_deg(yaw_deg, false)


func _on_walls_layer_toggled(visible_flag: bool) -> void:
	_voxel_tool.set_walls_visible(visible_flag)
	if _bound_root != null and is_instance_valid(_bound_root):
		var extras := _bound_root.get_node_or_null("ExtraProps")
		if extras != null:
			for ch in extras.get_children():
				if ch is Node3D and String(ch.get_meta("fo_layer", "scenery")) == "wall":
					(ch as Node3D).visible = visible_flag
		var bg := _bound_root.get_node_or_null("BaseGeometry")
		if bg != null:
			_toggle_named_nodes_recursive(bg, ["KlamathWalls", "KlamathGrazingWalls", "KlamathTrappingWalls"], visible_flag)


func _on_roofs_layer_toggled(visible_flag: bool) -> void:
	if _bound_root == null or not is_instance_valid(_bound_root):
		return
	var bg := _bound_root.get_node_or_null("BaseGeometry")
	if bg != null:
		_toggle_named_nodes_recursive(bg, ["KlamathRoofs", "KlamathGrazingRoofs", "KlamathTrappingRoofs", "TentRoof", "CameronExitTunnelRoof"], visible_flag)


func _toggle_named_nodes_recursive(node: Node, names: Array, visible_flag: bool) -> void:
	if node is Node3D and names.has(String(node.name)):
		(node as Node3D).visible = visible_flag
		return
	for ch in node.get_children():
		_toggle_named_nodes_recursive(ch, names, visible_flag)


func _snapshot_node_state(target: Node3D) -> Dictionary:
	return {
		"pos": target.position,
		"rot": target.rotation_degrees,
		"scale": target.scale,
		"visible": target.visible,
		"has_blocker": target.has_meta("fo_solid_blocker"),
		"blocker": bool(target.get_meta("fo_solid_blocker", false)),
		"has_hex": target.has_meta("fo_current_hex"),
		"hex": int(target.get_meta("fo_current_hex", -1)),
		"has_facing": target.has_meta("fo_current_facing"),
		"facing": int(target.get_meta("fo_current_facing", 0))
	}


func _restore_node_state(target: Node3D, st: Dictionary) -> void:
	if target == null or not is_instance_valid(target):
		return
	target.position = st["pos"]
	target.rotation_degrees = st["rot"]
	target.scale = st["scale"]
	target.visible = bool(st["visible"])
	if bool(st["has_blocker"]):
		target.set_meta("fo_solid_blocker", bool(st["blocker"]))
	if bool(st["has_hex"]):
		target.set_meta("fo_current_hex", int(st["hex"]))
	if bool(st["has_facing"]):
		target.set_meta("fo_current_facing", int(st["facing"]))
	if _selected_node == target and _dock != null:
		_dock.update_selection(target)


func _on_selected_rotate_requested(delta_deg: float) -> void:
	if _selected_node == null or not is_instance_valid(_selected_node):
		return
	if String(_selected_node.get_meta("fo_kind", "")) == "critter":
		_on_critter_rotate_hex_requested(1 if delta_deg > 0 else -1)
		return
	var target := _selected_node
	var before := _snapshot_node_state(target)
	target.rotation_degrees.y = fposmod(target.rotation_degrees.y + delta_deg, 360.0)
	var after := _snapshot_node_state(target)
	_on_brush_undo_recorded({
		"name": "Girar " + target.name,
		"undo": func(): _restore_node_state(target, before),
		"do": func(): _restore_node_state(target, after)
	})
	_dock.update_selection(target)


func _on_selected_ground_requested() -> void:
	if _selected_node == null or not is_instance_valid(_selected_node):
		return
	var target := _selected_node
	var gy := _terrain_tool.sample_terrain_y(target.position.x, target.position.z)
	if is_equal_approx(target.position.y, gy):
		return
	var before := _snapshot_node_state(target)
	target.position.y = gy
	var after := _snapshot_node_state(target)
	_on_brush_undo_recorded({
		"name": "Assentar no chão " + target.name,
		"undo": func(): _restore_node_state(target, before),
		"do": func(): _restore_node_state(target, after)
	})
	_dock.update_selection(target)


func _on_selected_reset_requested() -> void:
	if _selected_node == null or not is_instance_valid(_selected_node):
		return
	var target := _selected_node
	var before := _snapshot_node_state(target)
	var kind := String(target.get_meta("fo_kind", ""))
	if kind in ["map_object", "dressing"]:
		target.position = target.get_meta("fo_base_pos", target.position)
		target.rotation_degrees = target.get_meta("fo_base_rot_deg", Vector3.ZERO)
		target.scale = target.get_meta("fo_base_scale", Vector3.ONE)
		target.visible = true
		target.set_meta("fo_solid_blocker", target.get_meta("fo_base_solid_blocker", false))
	elif kind == "critter":
		var base_hex := int(target.get_meta("fo_base_hex", -1))
		var base_dir := int(target.get_meta("fo_base_facing", 0))
		if base_hex >= 0 and _bound_root != null:
			var ox := float(_bound_root.get_meta("fo_origin_x", 0.0))
			var oz := float(_bound_root.get_meta("fo_origin_z", 0.0))
			var pt := _HexGrid.hex_center_local(base_hex, ox, oz)
			target.position = Vector3(pt.x, _terrain_tool.sample_terrain_y(pt.x, pt.y), pt.y)
			target.rotation = Vector3(0.0, _HexGrid.hex_facing_to_yaw(base_dir), 0.0)
			target.set_meta("fo_current_hex", base_hex)
			target.set_meta("fo_current_facing", base_dir)
			target.visible = true
	var after := _snapshot_node_state(target)
	if before != after:
		_on_brush_undo_recorded({
			"name": "Resetar " + target.name,
			"undo": func(): _restore_node_state(target, before),
			"do": func(): _restore_node_state(target, after)
		})
	_dock.update_selection(target)
	_dock.set_status("Posição restaurada para a base original.")


func _on_critter_snap_requested() -> void:
	if _selected_node == null or not is_instance_valid(_selected_node):
		return
	var target := _selected_node
	var before := _snapshot_node_state(target)
	var res := _hex_tool.snap_critter_node(target, _terrain_tool)
	if res.get("ok", false):
		var after := _snapshot_node_state(target)
		if before != after:
			_on_brush_undo_recorded({
				"name": "Snap Hex " + target.name,
				"undo": func(): _restore_node_state(target, before),
				"do": func(): _restore_node_state(target, after)
			})
		_dock.update_selection(target)
		_dock.set_status("Critter encaixado no hex %d (dir %d)." % [int(res["hex"]), int(res["facing"])])


func _on_critter_rotate_hex_requested(delta_steps: int) -> void:
	if _selected_node == null or not is_instance_valid(_selected_node):
		return
	var target := _selected_node
	var before := _snapshot_node_state(target)
	var dir := _hex_tool.rotate_critter_facing(target, delta_steps)
	var after := _snapshot_node_state(target)
	if before != after:
		_on_brush_undo_recorded({
			"name": "Direção Hex " + target.name,
			"undo": func(): _restore_node_state(target, before),
			"do": func(): _restore_node_state(target, after)
		})
	_dock.update_selection(target)
	_dock.set_status("Direção hexagonal ajustada para %d / 5." % dir)


func _on_terrain_brush_changed(mode: int, layer_idx: int, radius: float, strength: float, falloff: float) -> void:
	_terrain_tool.paint_layer_index = layer_idx
	_terrain_tool.brush_radius = radius
	_terrain_tool.brush_strength = strength
	_terrain_tool.brush_falloff = falloff
	_terrain_tool.set_mode(mode)
	if mode != _TerrainTool.BrushMode.OFF and _bound_root != null and is_instance_valid(_bound_root):
		_select_brush_proxy()


func _on_hex_overlay_changed(show_grid: bool, brush_mode: int) -> void:
	_hex_tool.brush_mode = brush_mode
	_hex_tool.set_show_grid(show_grid)
	_dock.update_hex_stats(_hex_tool.get_stats())
	if brush_mode != _HexTool.HexBrushMode.OFF and _bound_root != null and is_instance_valid(_bound_root):
		_select_brush_proxy()


func _on_voxel_stroke_finished() -> void:
	if _hex_tool != null:
		_hex_tool.refresh_voxel_blocks(_voxel_tool)


func _on_terrain_height_changed() -> void:
	if _hex_tool != null and _hex_tool.show_grid:
		_hex_tool.rebuild_full_map_grid()


func _on_hex_stats_changed() -> void:
	if _dock != null and _hex_tool != null:
		_dock.update_hex_stats(_hex_tool.get_stats())


func _is_any_brush_active() -> bool:
	return (_voxel_tool != null and _voxel_tool.is_active()) \
		or (_terrain_tool != null and _terrain_tool.is_active()) \
		or (_hex_tool != null and _hex_tool.is_active())


func _get_godot_scene_history() -> UndoRedo:
	if _bound_root == null or not is_instance_valid(_bound_root):
		return null
	if not Engine.is_editor_hint() or _bound_root != EditorInterface.get_edited_scene_root():
		return null
	var ur := get_undo_redo()
	if ur == null:
		return null
	var hid := ur.get_object_history_id(_bound_root)
	if hid < 0:
		return null
	return ur.get_history_undo_redo(hid)


func _current_godot_history_version() -> int:
	var hist := _get_godot_scene_history()
	return hist.get_version() if hist != null else -1


func _should_handle_plugin_undo(fallback_if_godot_empty := true) -> bool:
	if _brush_undo_stack.is_empty():
		return false
	if _is_any_brush_active():
		return true
	var hist := _get_godot_scene_history()
	var cur_ver := hist.get_version() if hist != null else -1
	var top_ver := int(_brush_undo_stack.back().get("godot_hist_ver", -1))
	if cur_ver == top_ver:
		return true
	return fallback_if_godot_empty and (hist == null or not hist.has_undo())


func _should_handle_plugin_redo(fallback_if_godot_empty := true) -> bool:
	if _brush_redo_stack.is_empty():
		return false
	if _is_any_brush_active():
		return true
	var hist := _get_godot_scene_history()
	var cur_ver := hist.get_version() if hist != null else -1
	var top_ver := int(_brush_redo_stack.back().get("godot_hist_ver", -1))
	if cur_ver == top_ver:
		return true
	return fallback_if_godot_empty and (hist == null or not hist.has_redo())


func _free_detached_nodes_in_entry(entry: Dictionary) -> void:
	var owned = entry.get("owned_nodes", [])
	if owned is Array:
		for n in owned:
			if n is Node and is_instance_valid(n) and not n.is_inside_tree() and n.get_parent() == null:
				n.free()


func _clear_stack_entries(stack: Array[Dictionary]) -> void:
	for entry in stack:
		_free_detached_nodes_in_entry(entry)
	stack.clear()


func _clear_undo_redo_stacks() -> void:
	_clear_stack_entries(_brush_undo_stack)
	_clear_stack_entries(_brush_redo_stack)


func _on_brush_undo_recorded(entry: Dictionary) -> void:
	entry["godot_hist_ver"] = _current_godot_history_version()
	_brush_undo_stack.append(entry)
	if _brush_undo_stack.size() > MAX_BRUSH_UNDO:
		var evicted: Dictionary = _brush_undo_stack.pop_front()
		_free_detached_nodes_in_entry(evicted)
	_clear_stack_entries(_brush_redo_stack)
	if _dock != null:
		_dock.update_undo_counts(_brush_undo_stack.size(), 0)


func _undo_brush_action() -> bool:
	if _brush_undo_stack.is_empty():
		return false
	var entry: Dictionary = _brush_undo_stack.pop_back()
	var undo_cb: Callable = entry.get("undo", Callable())
	if undo_cb.is_valid():
		undo_cb.call()
	_brush_redo_stack.append(entry)
	if _dock != null:
		_dock.update_undo_counts(_brush_undo_stack.size(), _brush_redo_stack.size())
		_dock.set_status("Desfeito: %s (restam %d)" % [String(entry.get("name", "Ação")), _brush_undo_stack.size()])
	return true


func _redo_brush_action() -> bool:
	if _brush_redo_stack.is_empty():
		return false
	var entry: Dictionary = _brush_redo_stack.pop_back()
	var do_cb: Callable = entry.get("do", Callable())
	if do_cb.is_valid():
		do_cb.call()
	_brush_undo_stack.append(entry)
	if _dock != null:
		_dock.update_undo_counts(_brush_undo_stack.size(), _brush_redo_stack.size())
		_dock.set_status("Refeito: %s (restam %d)" % [String(entry.get("name", "Ação")), _brush_redo_stack.size()])
	return true


func _on_undo_requested() -> void:
	if _bound_root == null or not is_instance_valid(_bound_root):
		return
	if _should_handle_plugin_undo(true):
		_undo_brush_action()
		return
	var hist := _get_godot_scene_history()
	if hist != null and hist.has_undo():
		var action_name := hist.get_current_action_name()
		hist.undo()
		_dock.set_status("Desfeito: %s" % action_name)
	else:
		_dock.set_status("Nada para desfazer.")


func _on_redo_requested() -> void:
	if _bound_root == null or not is_instance_valid(_bound_root):
		return
	if _should_handle_plugin_redo(true):
		_redo_brush_action()
		return
	var hist := _get_godot_scene_history()
	if hist != null and hist.has_redo():
		hist.redo()
		_dock.set_status("Refeito: %s" % hist.get_current_action_name())
	else:
		_dock.set_status("Nada para refazer.")


func _camera_ground_focus() -> Vector3:
	if Engine.is_editor_hint():
		var vp := EditorInterface.get_editor_viewport_3d(0)
		if vp != null and vp.get_camera_3d() != null:
			var cam := vp.get_camera_3d()
			var plane := Plane(Vector3.UP, 0.0)
			var hit = plane.intersects_ray(cam.global_position, -cam.global_transform.basis.z)
			if hit != null:
				return hit
	return Vector3.ZERO


func _instantiate_bottom_centered_prop(asset_path: String, node_name: String) -> Node3D:
	var packed := ResourceLoader.load(asset_path) as PackedScene
	if packed == null:
		return null
	var inst := packed.instantiate() as Node3D
	if inst == null:
		return null
	inst.name = "Model"
	var aabb := _compute_hierarchy_aabb(inst)
	var anchor := aabb.position + Vector3(aabb.size.x * 0.5, 0.0, aabb.size.z * 0.5)
	inst.position = -anchor

	# Auto-normalize FO4 Creation Engine NIF exports (1 FO4 unit = 0.0128m in FalloutRemake)
	var max_dim := maxf(aabb.size.x, maxf(aabb.size.y, aabb.size.z))
	var init_scale := 1.0
	if max_dim > 15.0:
		init_scale = minf(FO4_UNIT_SCALE, 8.0 / max_dim)

	var root := Node3D.new()
	root.name = node_name
	root.scale = Vector3(init_scale, init_scale, init_scale)
	root.add_child(inst)
	return root


func _compute_children_aabb(node: Node) -> AABB:
	var has := false
	var acc := AABB()
	for ch in node.get_children():
		var sub := _compute_hierarchy_aabb(ch, Transform3D.IDENTITY)
		if sub.size != Vector3.ZERO:
			acc = acc.merge(sub) if has else sub
			has = true
	return acc if has else AABB(Vector3.ZERO, Vector3.ONE)


func _compute_hierarchy_aabb(node: Node, parent_xform := Transform3D.IDENTITY) -> AABB:
	var has := false
	var acc := AABB()
	var cur_xform := parent_xform * (node as Node3D).transform if node is Node3D else parent_xform
	if node is MeshInstance3D:
		var mi := node as MeshInstance3D
		if mi.mesh != null:
			var local_box := mi.mesh.get_aabb()
			var transformed := cur_xform * local_box
			acc = transformed
			has = true
	for ch in node.get_children():
		var sub := _compute_hierarchy_aabb(ch, cur_xform)
		if sub.size != Vector3.ZERO:
			acc = acc.merge(sub) if has else sub
			has = true
	return acc if has else AABB(Vector3.ZERO, Vector3.ONE)
