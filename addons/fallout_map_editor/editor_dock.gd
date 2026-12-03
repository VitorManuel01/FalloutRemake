@tool
class_name FalloutMapEditorDock
extends PanelContainer

## Right-side Godot Editor dock for the FalloutRemake Hybrid Map Editor.

signal open_map_requested(map_stem: String, elevation: int)
signal load_all_maps_requested()
signal save_overrides_requested()
signal launch_game_requested(map_stem: String, elevation: int)
signal align_iso_camera_requested()
signal undo_requested()
signal redo_requested()
signal spawn_asset_requested(asset_path: String)
signal swap_selected_asset_requested(asset_path: String)
signal spawn_light_requested()
signal rescan_assets_requested()
signal asset_placement_selected(asset_path: String)
signal asset_placement_cleared()
signal asset_placement_rotate_requested(delta_deg: float)
signal asset_placement_scale_reset_requested()
signal placement_mode_changed(mode: int)
signal line_settings_changed(gap_m: float, auto_align: bool, snap_15: bool)
signal asset_brush_settings_changed(cfg: Dictionary)
signal asset_brush_pool_changed(pool: PackedStringArray)
signal selected_flags_changed(visible_flag: bool, solid_blocker: bool, wall_cutout: bool, cast_shadow: bool, wall_layer: bool)
signal selected_rotate_requested(delta_deg: float)
signal selected_ground_requested()
signal selected_reset_requested()
signal critter_snap_requested()
signal critter_rotate_hex_requested(delta_steps: int)
signal terrain_brush_changed(mode: int, layer_idx: int, radius: float, strength: float, falloff: float)
signal cave_voxel_init_requested(map_stem: String, elevation: int)
signal cave_voxel_brush_changed(mode: int, width_x: float, height_y: float, depth_z: float, yaw_deg: float, strength: float, sync_blockers: bool)
signal walls_layer_toggled(visible_flag: bool)
signal roofs_layer_toggled(visible_flag: bool)
signal hex_overlay_changed(show_grid: bool, brush_mode: int)

const KNOWN_MAPS := [
	{"stem": "klatoxcv", "label": "klatoxcv — Toxic Caves (Map 12)"},
	{"stem": "klagraz", "label": "klagraz — Klamath Grazing (Map 14)"},
	{"stem": "klatrap", "label": "klatrap — Klamath Trapping (Map 13)"},
	{"stem": "klacanyn", "label": "klacanyn — Klamath Canyon (Map 48)"},
	{"stem": "kladtwn", "label": "kladtwn — Klamath Downtown (Map 9)"},
	{"stem": "klamall", "label": "klamall — Klamath Mall (Map 10)"},
	{"stem": "klaratcv", "label": "klaratcv — Klamath Rat Caves (Map 11)"},
	{"stem": "arvillag", "label": "arvillag — Arroyo Village (Map 4)"},
	{"stem": "arbridge", "label": "arbridge — Arroyo Bridge (Map 5)"},
	{"stem": "argarden", "label": "argarden — Arroyo Garden (Map 35)"},
	{"stem": "artemple", "label": "artemple — Temple Entrance (Map 126)"},
	{"stem": "arcaves", "label": "arcaves — Temple of Trials (Map 3)"},
]

var _all_maps: Array[Dictionary] = []
var _filtered_maps: Array[Dictionary] = []
var _map_filter_edit: LineEdit
var _map_option: OptionButton
var _elev_option: OptionButton
var _status_label: Label
var _btn_undo: Button
var _btn_redo: Button

# Selection section
var _active_map_stem := ""
var _active_elevation := 0
var _sel_info_edit: TextEdit
var _btn_copy_info: Button
var _btn_copy_key: Button
var _btn_copy_pos: Button
var _sel_copy_full := ""
var _sel_copy_key := ""
var _sel_copy_pos := ""
var _sel_script_warning: Label
var _sel_visible_cb: CheckBox
var _sel_blocker_cb: CheckBox
var _sel_cutout_cb: CheckBox
var _sel_shadow_cb: CheckBox
var _sel_wall_layer_cb: CheckBox
var _critter_box: VBoxContainer
var _critter_hex_label: Label
var _updating_sel_ui := false

# Asset palette + 3D preview + Line & Asset Brush controls
const FO4_UNIT_SCALE := 0.0128
var _asset_filter_edit: LineEdit
var _asset_category_opt: OptionButton
var _asset_list: ItemList
var _asset_count_lbl: Label
var _asset_place_cb: CheckBox
var _place_mode_opt: OptionButton
var _asset_place_lbl: Label
var _btn_clear_asset_sel: Button
var _selected_palette_path := ""

# Line placement UI
var _line_settings_box: VBoxContainer
var _line_gap_slider: HSlider
var _line_gap_val: Label
var _line_align_cb: CheckBox
var _line_snap15_cb: CheckBox
var _updating_line_ui := false

# Asset Brush (scatter) UI
var _brush_settings_box: VBoxContainer
var _asset_brush_pool: PackedStringArray = PackedStringArray()
var _asset_brush_pool_list: ItemList
var _ab_radius_slider: HSlider
var _ab_radius_val: Label
var _ab_density_slider: HSlider
var _ab_density_val: Label
var _ab_spacing_slider: HSlider
var _ab_spacing_val: Label
var _ab_scale_min_slider: HSlider
var _ab_scale_min_val: Label
var _ab_scale_max_slider: HSlider
var _ab_scale_max_val: Label
var _ab_tilt_slider: HSlider
var _ab_tilt_val: Label
var _ab_sink_slider: HSlider
var _ab_sink_val: Label
var _ab_rand_yaw_cb: CheckBox
var _ab_blocker_cb: CheckBox
var _ab_cutout_cb: CheckBox
var _ab_wall_layer_cb: CheckBox
var _updating_ab_ui := false
var _preview_container: SubViewportContainer
var _preview_viewport: SubViewport
var _preview_camera: Camera3D
var _preview_pivot: Node3D
var _preview_model: Node3D
var _preview_info_lbl: Label
var _preview_path := ""
var _preview_yaw := 0.55
var _preview_pitch := -0.26
var _preview_zoom := 1.0
var _preview_dragging := false
var _all_assets: PackedStringArray = PackedStringArray()
var _filtered_assets: PackedStringArray = PackedStringArray()

# Terrain brush
var _brush_mode_opt: OptionButton
var _brush_layer_opt: OptionButton
var _brush_radius_slider: HSlider
var _brush_strength_slider: HSlider
var _brush_falloff_slider: HSlider
var _brush_radius_val: Label
var _brush_strength_val: Label

# Cave Voxel/SDF brush
var _voxel_status_lbl: Label
var _voxel_mode_opt: OptionButton
var _voxel_radius_slider: HSlider
var _voxel_height_slider: HSlider
var _voxel_depth_slider: HSlider
var _voxel_yaw_slider: HSlider
var _voxel_sphere_cb: CheckBox
var _voxel_lock_xz_cb: CheckBox
var _voxel_strength_slider: HSlider
var _voxel_radius_val: Label
var _voxel_height_val: Label
var _voxel_depth_val: Label
var _voxel_yaw_val: Label
var _voxel_strength_val: Label
var _voxel_sync_blockers_cb: CheckBox
var _walls_visible_cb: CheckBox
var _roofs_visible_cb: CheckBox
var _updating_voxel_ui := false

# Hex overlay
var _hex_grid_cb: CheckBox
var _hex_brush_opt: OptionButton
var _hex_stats_lbl: Label


func _init() -> void:
	name = "Fallout Map"
	custom_minimum_size = Vector2(290, 0)
	_build_ui()
	reload_map_catalog()
	_scan_assets()


func reload_map_catalog(select_stem := "") -> void:
	var prev_stem := select_stem if not select_stem.is_empty() else _get_selected_map_stem()
	_all_maps.clear()
	var seen := {}
	for m in KNOWN_MAPS:
		var stem := String(m["stem"])
		seen[stem] = true
		_all_maps.append({
			"stem": stem,
			"label": String(m["label"]),
			"known_3d": true,
			"has_authored": _map_has_authored_files(stem)
		})

	var cat_path := ProjectSettings.globalize_path("res://.local/editor_scenes/map_catalog.json")
	if FileAccess.file_exists(cat_path):
		var txt := FileAccess.get_file_as_string(cat_path)
		var parsed = JSON.parse_string(txt)
		if parsed is Array:
			for item in parsed:
				if not (item is Dictionary):
					continue
				var stem := String(item.get("stem", "")).strip_edges().to_lower()
				if stem.is_empty() or seen.has(stem):
					continue
				seen[stem] = true
				var mid := int(item.get("id", 0))
				var mname := String(item.get("name", stem))
				_all_maps.append({
					"stem": stem,
					"label": "%s — %s (Map %d)" % [stem, mname, mid],
					"known_3d": bool(item.get("known_3d", false)),
					"has_authored": _map_has_authored_files(stem)
				})
	_refresh_map_dropdown(prev_stem)


func _map_has_authored_files(stem: String) -> bool:
	var base := ProjectSettings.globalize_path("res://maps_authored")
	for e in range(3):
		var d := base.path_join("%s_e%d" % [stem, e])
		if FileAccess.file_exists(d.path_join("overrides.json")) \
			or FileAccess.file_exists(d.path_join("terrain_height_delta.fhd")) \
			or FileAccess.file_exists(d.path_join("terrain_splat.png")) \
			or FileAccess.file_exists(d.path_join("cave_walls.fvox")):
			return true
	return false


func _refresh_map_dropdown(prefer_stem := "") -> void:
	if _map_option == null:
		return
	var needle := _map_filter_edit.text.strip_edges().to_lower() if _map_filter_edit != null else ""
	_map_option.clear()
	_filtered_maps.clear()
	var sel_idx := 0
	for m in _all_maps:
		var stem := String(m["stem"])
		var label := String(m["label"])
		if not needle.is_empty() and stem.find(needle) == -1 and label.to_lower().find(needle) == -1:
			continue
		var display := ("★ " + label + " [Editado]") if bool(m.get("has_authored", false)) else label
		if stem == prefer_stem:
			sel_idx = _filtered_maps.size()
		_filtered_maps.append(m)
		_map_option.add_item(display)
	if _filtered_maps.size() > 0:
		_map_option.select(clampi(sel_idx, 0, _filtered_maps.size() - 1))


func _get_selected_map_stem() -> String:
	if _map_option != null and _map_option.selected >= 0 and _map_option.selected < _filtered_maps.size():
		return String(_filtered_maps[_map_option.selected]["stem"])
	if _map_filter_edit != null:
		var typed := _map_filter_edit.text.strip_edges().to_lower()
		if not typed.is_empty():
			return typed
	return "klatoxcv"


func _exit_tree() -> void:
	_clear_preview_model()


func rescan_assets() -> void:
	_scan_assets()


func set_status(text: String, is_error := false) -> void:
	if _status_label == null:
		return
	_status_label.text = text
	_status_label.modulate = Color(1.0, 0.45, 0.45) if is_error else Color(0.72, 0.96, 0.78)


func sync_scene_header(map_stem: String, elevation: int, terrain_layers: PackedStringArray, has_cave_voxels := false, sync_voxel_blockers := true) -> void:
	_active_map_stem = map_stem
	_active_elevation = elevation
	var found := false
	for i in range(_filtered_maps.size()):
		if String(_filtered_maps[i]["stem"]) == map_stem:
			_map_option.select(i)
			found = true
			break
	if not found and not map_stem.is_empty():
		if _map_filter_edit != null and not _map_filter_edit.text.is_empty():
			_map_filter_edit.text = ""
		reload_map_catalog(map_stem)
	_elev_option.select(clampi(elevation, 0, 2))
	_brush_layer_opt.clear()
	for layer_name in terrain_layers:
		_brush_layer_opt.add_item(layer_name)
	if _brush_layer_opt.item_count == 0:
		_brush_layer_opt.add_item("Sem terreno editável")
	_voxel_sync_blockers_cb.button_pressed = sync_voxel_blockers
	_walls_visible_cb.button_pressed = true
	if _roofs_visible_cb != null:
		_roofs_visible_cb.button_pressed = true
	if has_cave_voxels:
		_voxel_status_lbl.text = "Volume SDF ativo (cave_walls.fvox) — pronto para esculpir em 3D!"
		_voxel_status_lbl.modulate = Color(0.72, 0.96, 0.78)
	else:
		_voxel_status_lbl.text = "Sem cave_walls.fvox (usando malha base). Clique abaixo para inicializar a partir do GLB."
		_voxel_status_lbl.modulate = Color(0.95, 0.85, 0.55)


func update_selection(node: Node3D) -> void:
	_updating_sel_ui = true
	_sel_script_warning.visible = false
	_critter_box.visible = false

	if node == null or not node.has_meta("fo_kind"):
		_sel_copy_full = ""
		_sel_copy_key = ""
		_sel_copy_pos = ""
		if _sel_info_edit != null:
			_sel_info_edit.text = "Nenhum objeto editável selecionado.\n(Selecione um nó em MapObjects, Dressing, ExtraProps, Critters ou ExtraLights.)"
		for btn in [_btn_copy_info, _btn_copy_key, _btn_copy_pos]:
			if btn != null:
				btn.disabled = true
		_sel_visible_cb.disabled = true
		_sel_blocker_cb.disabled = true
		_sel_cutout_cb.disabled = true
		_sel_shadow_cb.disabled = true
		_sel_wall_layer_cb.disabled = true
		_updating_sel_ui = false
		return

	var kind := String(node.get_meta("fo_kind", ""))
	var key := String(node.get_meta("fo_key", node.get_meta("fo_extra_id", node.name)))
	var map_tag := ("%s (E%d)" % [_active_map_stem, _active_elevation]) if not _active_map_stem.is_empty() else "Mapa"
	var lines := PackedStringArray([
		"Mapa: %s | Tipo: %s" % [map_tag, kind],
		"Chave: %s" % key,
		"Pos: (%.2f, %.2f, %.2f) | Rot: (%.1f, %.1f, %.1f)°" % [
			node.position.x, node.position.y, node.position.z,
			node.rotation_degrees.x, node.rotation_degrees.y, node.rotation_degrees.z
		],
		"Escala: (%.2f, %.2f, %.2f)" % [node.scale.x, node.scale.y, node.scale.z],
	])
	if node.has_meta("fo_asset_path"):
		lines.append("Asset: %s" % String(node.get_meta("fo_asset_path")))
	if kind == "critter":
		var c_hex := int(node.get_meta("fo_current_hex", node.get_meta("fo_base_hex", -1)))
		var c_dir := int(node.get_meta("fo_current_facing", node.get_meta("fo_base_facing", 0)))
		var c_scr := String(node.get_meta("fo_script_name", ""))
		var c_line := "Hex: %d | Dir F2: %d/5" % [c_hex, c_dir]
		if not c_scr.is_empty():
			c_line += " | Script: %s" % c_scr
		lines.append(c_line)
	elif kind == "extra_light" and node is OmniLight3D:
		var ol := node as OmniLight3D
		lines.append("Luz: cor=#%s | energia=%.2f | raio=%.2f" % [ol.light_color.to_html(false), ol.light_energy, ol.omni_range])

	var full_info := "\n".join(lines)
	_sel_copy_full = full_info
	_sel_copy_key = key
	_sel_copy_pos = "(%.2f, %.2f, %.2f) RotY: %.1f°" % [
		node.position.x, node.position.y, node.position.z, node.rotation_degrees.y
	]
	if _sel_info_edit != null:
		_sel_info_edit.text = full_info
	for btn in [_btn_copy_info, _btn_copy_key, _btn_copy_pos]:
		if btn != null:
			btn.disabled = false

	var is_prop := kind in ["map_object", "dressing", "extra_prop"]
	_sel_visible_cb.disabled = false
	_sel_visible_cb.button_pressed = node.visible
	_sel_blocker_cb.disabled = not is_prop
	_sel_blocker_cb.button_pressed = bool(node.get_meta("fo_solid_blocker", false))
	_sel_cutout_cb.disabled = not is_prop
	_sel_cutout_cb.button_pressed = bool(node.get_meta("fo_wall_cutout", false))
	_sel_shadow_cb.disabled = not is_prop
	_sel_shadow_cb.button_pressed = bool(node.get_meta("fo_cast_shadow", true))
	_sel_wall_layer_cb.disabled = kind != "extra_prop"
	_sel_wall_layer_cb.button_pressed = String(node.get_meta("fo_layer", "scenery")) == "wall"

	if kind == "critter":
		_critter_box.visible = true
		var cur_hex := int(node.get_meta("fo_current_hex", node.get_meta("fo_base_hex", -1)))
		var cur_dir := int(node.get_meta("fo_current_facing", node.get_meta("fo_base_facing", 0)))
		_critter_hex_label.text = "Hex: %d  |  Direção F2: %d / 5" % [cur_hex, cur_dir]
		if bool(node.get_meta("fo_has_script", false)):
			var scr := String(node.get_meta("fo_script_name", ""))
			_sel_script_warning.text = "Aviso: possui script .int (%s) — a posição inicial pode ser controlada pelo script." % scr
			_sel_script_warning.visible = true

	_updating_sel_ui = false


func reset_brush_ui() -> void:
	_brush_mode_opt.select(0)
	_voxel_mode_opt.select(0)
	_hex_brush_opt.select(0)
	if _place_mode_opt != null:
		_place_mode_opt.select(0)
		_update_placement_mode_panels()
	clear_asset_selection(false)


func _build_ui() -> void:
	var scroll := ScrollContainer.new()
	scroll.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	scroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
	add_child(scroll)

	var root_box := VBoxContainer.new()
	root_box.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	root_box.add_theme_constant_override("separation", 8)
	scroll.add_child(root_box)

	# --- 1. MAPA ---
	root_box.add_child(_section_header("1. Mapa e Ações (Todos os Mapas F2)"))

	var map_search_row := HBoxContainer.new()
	_map_filter_edit = LineEdit.new()
	_map_filter_edit.placeholder_text = "Filtrar ou digitar mapa (ex: klatoxcv, denbus1)..."
	_map_filter_edit.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_map_filter_edit.text_changed.connect(func(_t): _refresh_map_dropdown())
	var btn_all_maps := Button.new()
	btn_all_maps.text = "Catálogo RPU"
	btn_all_maps.tooltip_text = "Carrega todos os mapas da RPU (data/maps.txt) no seletor abaixo"
	btn_all_maps.pressed.connect(func(): load_all_maps_requested.emit())
	map_search_row.add_child(_map_filter_edit)
	map_search_row.add_child(btn_all_maps)
	root_box.add_child(map_search_row)

	var map_row := HBoxContainer.new()
	_map_option = OptionButton.new()
	_map_option.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	map_row.add_child(_map_option)

	_elev_option = OptionButton.new()
	_elev_option.add_item("E0")
	_elev_option.add_item("E1")
	_elev_option.add_item("E2")
	map_row.add_child(_elev_option)
	root_box.add_child(map_row)

	var btn_open := Button.new()
	btn_open.text = "Abrir Mapa no Editor"
	btn_open.pressed.connect(func():
		var stem := _get_selected_map_stem()
		if not stem.is_empty():
			open_map_requested.emit(stem, _elev_option.selected))
	root_box.add_child(btn_open)

	var action_row := HBoxContainer.new()
	var btn_save := Button.new()
	btn_save.text = "Salvar Overrides"
	btn_save.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	btn_save.pressed.connect(func(): save_overrides_requested.emit())
	action_row.add_child(btn_save)

	var btn_play := Button.new()
	btn_play.text = "Testar no Jogo"
	btn_play.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	btn_play.pressed.connect(func():
		var stem := _get_selected_map_stem()
		if not stem.is_empty():
			launch_game_requested.emit(stem, _elev_option.selected))
	action_row.add_child(btn_play)
	root_box.add_child(action_row)

	var btn_cam := Button.new()
	btn_cam.text = "Alinhar Câmera Isométrica F2"
	btn_cam.pressed.connect(func(): align_iso_camera_requested.emit())
	root_box.add_child(btn_cam)

	var ur_row := HBoxContainer.new()
	_btn_undo = Button.new()
	_btn_undo.text = "Desfazer (Ctrl+Z)"
	_btn_undo.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_btn_undo.pressed.connect(func(): undo_requested.emit())
	_btn_redo = Button.new()
	_btn_redo.text = "Refazer (Ctrl+Y)"
	_btn_redo.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_btn_redo.pressed.connect(func(): redo_requested.emit())
	ur_row.add_child(_btn_undo)
	ur_row.add_child(_btn_redo)
	root_box.add_child(ur_row)

	_status_label = Label.new()
	_status_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_status_label.text = "Pronto. Escolha um mapa e clique em 'Abrir Mapa no Editor'."
	root_box.add_child(_status_label)

	root_box.add_child(HSeparator.new())

	# --- 2. OBJETO SELECIONADO ---
	root_box.add_child(_section_header("2. Objeto Selecionado"))
	_sel_info_edit = TextEdit.new()
	_sel_info_edit.editable = false
	_sel_info_edit.selecting_enabled = true
	_sel_info_edit.context_menu_enabled = true
	_sel_info_edit.shortcut_keys_enabled = true
	_sel_info_edit.wrap_mode = TextEdit.LINE_WRAPPING_BOUNDARY
	_sel_info_edit.custom_minimum_size = Vector2(0, 108)
	_sel_info_edit.add_theme_font_size_override("font_size", 12)
	_sel_info_edit.tooltip_text = "Selecione qualquer parte do texto com o mouse e aperte Ctrl+C, ou use os botões abaixo para copiar direto."
	_sel_info_edit.text = "Nenhum objeto editável selecionado."
	root_box.add_child(_sel_info_edit)

	var copy_row := HBoxContainer.new()
	_btn_copy_info = Button.new()
	_btn_copy_info.text = "Copiar Info (IA)"
	_btn_copy_info.tooltip_text = "Copia Mapa, Tipo, Chave, Posição, Rotação, Escala e caminho completo do Asset"
	_btn_copy_info.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_btn_copy_info.disabled = true
	_btn_copy_info.pressed.connect(func(): _copy_to_clipboard(_sel_copy_full, "Info completa do objeto"))
	_btn_copy_key = Button.new()
	_btn_copy_key.text = "Chave"
	_btn_copy_key.tooltip_text = "Copia somente a Chave (fo_key / fo_extra_id)"
	_btn_copy_key.disabled = true
	_btn_copy_key.pressed.connect(func(): _copy_to_clipboard(_sel_copy_key, "Chave: " + _sel_copy_key))
	_btn_copy_pos = Button.new()
	_btn_copy_pos.text = "Pos"
	_btn_copy_pos.tooltip_text = "Copia somente Posição e RotY"
	_btn_copy_pos.disabled = true
	_btn_copy_pos.pressed.connect(func(): _copy_to_clipboard(_sel_copy_pos, "Posição: " + _sel_copy_pos))
	copy_row.add_child(_btn_copy_info)
	copy_row.add_child(_btn_copy_key)
	copy_row.add_child(_btn_copy_pos)
	root_box.add_child(copy_row)

	_sel_script_warning = Label.new()
	_sel_script_warning.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_sel_script_warning.modulate = Color(1.0, 0.85, 0.35)
	_sel_script_warning.visible = false
	root_box.add_child(_sel_script_warning)

	var cb_grid := GridContainer.new()
	cb_grid.columns = 2
	_sel_visible_cb = CheckBox.new()
	_sel_visible_cb.text = "Visível"
	_sel_blocker_cb = CheckBox.new()
	_sel_blocker_cb.text = "Solid Blocker"
	_sel_cutout_cb = CheckBox.new()
	_sel_cutout_cb.text = "Wall Cutout"
	_sel_shadow_cb = CheckBox.new()
	_sel_shadow_cb.text = "Cast Shadow"
	_sel_wall_layer_cb = CheckBox.new()
	_sel_wall_layer_cb.text = "Camada Wall"
	for cb in [_sel_visible_cb, _sel_blocker_cb, _sel_cutout_cb, _sel_shadow_cb, _sel_wall_layer_cb]:
		cb.disabled = true
		cb.toggled.connect(func(_v): _emit_selected_flags())
		cb_grid.add_child(cb)
	root_box.add_child(cb_grid)

	var quick_row := HBoxContainer.new()
	var btn_rot_l := Button.new()
	btn_rot_l.text = "-90°"
	btn_rot_l.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	btn_rot_l.pressed.connect(func(): selected_rotate_requested.emit(-90.0))
	var btn_rot_r := Button.new()
	btn_rot_r.text = "+90°"
	btn_rot_r.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	btn_rot_r.pressed.connect(func(): selected_rotate_requested.emit(90.0))
	var btn_ground := Button.new()
	btn_ground.text = "Chão"
	btn_ground.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	btn_ground.pressed.connect(func(): selected_ground_requested.emit())
	var btn_reset := Button.new()
	btn_reset.text = "Reset"
	btn_reset.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	btn_reset.pressed.connect(func(): selected_reset_requested.emit())
	for b in [btn_rot_l, btn_rot_r, btn_ground, btn_reset]:
		quick_row.add_child(b)
	root_box.add_child(quick_row)

	# Critter-specific hex controls
	_critter_box = VBoxContainer.new()
	_critter_box.visible = false
	_critter_hex_label = Label.new()
	_critter_box.add_child(_critter_hex_label)
	var crow := HBoxContainer.new()
	var btn_c_snap := Button.new()
	btn_c_snap.text = "Snap Hex"
	btn_c_snap.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	btn_c_snap.pressed.connect(func(): critter_snap_requested.emit())
	var btn_c_prev := Button.new()
	btn_c_prev.text = "◀ Dir"
	btn_c_prev.pressed.connect(func(): critter_rotate_hex_requested.emit(-1))
	var btn_c_next := Button.new()
	btn_c_next.text = "Dir ▶"
	btn_c_next.pressed.connect(func(): critter_rotate_hex_requested.emit(1))
	crow.add_child(btn_c_snap)
	crow.add_child(btn_c_prev)
	crow.add_child(btn_c_next)
	_critter_box.add_child(crow)
	root_box.add_child(_critter_box)

	root_box.add_child(HSeparator.new())

	# --- 3. TERRAIN BRUSH ---
	root_box.add_child(_section_header("3. Terrain Brush (Sculpt & Paint)"))
	_brush_mode_opt = OptionButton.new()
	_brush_mode_opt.add_item("Desligado (Gizmos W/E/R)")
	_brush_mode_opt.add_item("Sculpt: Subir (Raise)")
	_brush_mode_opt.add_item("Sculpt: Afundar (Lower)")
	_brush_mode_opt.add_item("Sculpt: Suavizar (Smooth)")
	_brush_mode_opt.add_item("Sculpt: Achatar (Flatten)")
	_brush_mode_opt.add_item("Sculpt: Reset para Base")
	_brush_mode_opt.add_item("Pintar Textura PBR")
	_brush_mode_opt.add_item("Reset Textura para Base")
	_brush_mode_opt.item_selected.connect(func(_i): _emit_brush_changed())
	root_box.add_child(_brush_mode_opt)

	_brush_layer_opt = OptionButton.new()
	_brush_layer_opt.add_item("Cave Dirt (Base)")
	_brush_layer_opt.add_item("Sandy Gravel (R)")
	_brush_layer_opt.add_item("Wet Toxic Mud (G)")
	_brush_layer_opt.add_item("Limestone Rock (B)")
	_brush_layer_opt.item_selected.connect(func(_i): _emit_brush_changed())
	root_box.add_child(_brush_layer_opt)

	var r_row := HBoxContainer.new()
	var r_lbl := Label.new()
	r_lbl.text = "Raio"
	_brush_radius_slider = HSlider.new()
	_brush_radius_slider.min_value = 0.5
	_brush_radius_slider.max_value = 12.0
	_brush_radius_slider.step = 0.25
	_brush_radius_slider.value = 2.5
	_brush_radius_slider.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_brush_radius_val = Label.new()
	_brush_radius_val.text = "2.5m"
	_brush_radius_slider.value_changed.connect(func(v):
		_brush_radius_val.text = "%.2fm" % v
		_emit_brush_changed())
	r_row.add_child(r_lbl)
	r_row.add_child(_brush_radius_slider)
	r_row.add_child(_brush_radius_val)
	root_box.add_child(r_row)

	var s_row := HBoxContainer.new()
	var s_lbl := Label.new()
	s_lbl.text = "Força"
	_brush_strength_slider = HSlider.new()
	_brush_strength_slider.min_value = 0.05
	_brush_strength_slider.max_value = 1.0
	_brush_strength_slider.step = 0.05
	_brush_strength_slider.value = 0.35
	_brush_strength_slider.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_brush_strength_val = Label.new()
	_brush_strength_val.text = "0.35"
	_brush_strength_slider.value_changed.connect(func(v):
		_brush_strength_val.text = "%.2f" % v
		_emit_brush_changed())
	s_row.add_child(s_lbl)
	s_row.add_child(_brush_strength_slider)
	s_row.add_child(_brush_strength_val)
	root_box.add_child(s_row)

	var f_row := HBoxContainer.new()
	var f_lbl := Label.new()
	f_lbl.text = "Suavidade"
	_brush_falloff_slider = HSlider.new()
	_brush_falloff_slider.min_value = 0.1
	_brush_falloff_slider.max_value = 1.0
	_brush_falloff_slider.step = 0.05
	_brush_falloff_slider.value = 0.65
	_brush_falloff_slider.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_brush_falloff_slider.value_changed.connect(func(_v): _emit_brush_changed())
	f_row.add_child(f_lbl)
	f_row.add_child(_brush_falloff_slider)
	root_box.add_child(f_row)

	root_box.add_child(HSeparator.new())

	# --- 3B. PAREDES DE CAVERNA 3D (VOXEL / SDF) ---
	root_box.add_child(_section_header("3B. Paredes de Caverna 3D (Voxel / SDF)"))
	_voxel_status_lbl = Label.new()
	_voxel_status_lbl.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_voxel_status_lbl.text = "Abra um mapa para editar paredes 3D Voxel/SDF."
	root_box.add_child(_voxel_status_lbl)

	var btn_init_vox := Button.new()
	btn_init_vox.text = "Inicializar Paredes Voxel (GLB -> SDF)"
	btn_init_vox.pressed.connect(func():
		var stem := _get_selected_map_stem()
		if not stem.is_empty():
			cave_voxel_init_requested.emit(stem, _elev_option.selected))
	root_box.add_child(btn_init_vox)

	_voxel_mode_opt = OptionButton.new()
	_voxel_mode_opt.add_item("Voxel Brush: Desligado")
	_voxel_mode_opt.add_item("Escavar 3D (Esfera / Elipsoide)")
	_voxel_mode_opt.add_item("Escavar Túnel Côncavo (Perfil 'C' + teto)")
	_voxel_mode_opt.add_item("Adicionar Rocha 3D (Esfera / Elipsoide)")
	_voxel_mode_opt.add_item("Suavizar 3D (Smooth)")
	_voxel_mode_opt.add_item("Detalhar Rocha 3D (Roughen)")
	_voxel_mode_opt.add_item("Aplanar Topo (Flatten Top)")
	_voxel_mode_opt.add_item("Preencher Parede 90° (Chão ao Teto)")
	_voxel_mode_opt.item_selected.connect(func(_i): _emit_voxel_changed())
	root_box.add_child(_voxel_mode_opt)

	var vr_row := HBoxContainer.new()
	var vr_lbl := Label.new()
	vr_lbl.text = "Largura X"
	vr_lbl.custom_minimum_size = Vector2(68, 0)
	_voxel_radius_slider = HSlider.new()
	_voxel_radius_slider.min_value = 0.25
	_voxel_radius_slider.max_value = 6.0
	_voxel_radius_slider.step = 0.05
	_voxel_radius_slider.value = 1.60
	_voxel_radius_slider.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_voxel_radius_val = Label.new()
	_voxel_radius_val.text = "1.60m"
	_voxel_radius_slider.value_changed.connect(func(v):
		_voxel_radius_val.text = "%.2fm" % v
		if not _updating_voxel_ui:
			_updating_voxel_ui = true
			if _voxel_sphere_cb != null and _voxel_sphere_cb.button_pressed:
				_voxel_height_slider.value = v
				_voxel_height_val.text = "%.2fm" % v
				_voxel_depth_slider.value = v
				_voxel_depth_val.text = "%.2fm" % v
			elif _voxel_lock_xz_cb != null and _voxel_lock_xz_cb.button_pressed:
				_voxel_depth_slider.value = v
				_voxel_depth_val.text = "%.2fm" % v
			_updating_voxel_ui = false
			_emit_voxel_changed())
	vr_row.add_child(vr_lbl)
	vr_row.add_child(_voxel_radius_slider)
	vr_row.add_child(_voxel_radius_val)
	root_box.add_child(vr_row)

	var vh_row := HBoxContainer.new()
	var vh_lbl := Label.new()
	vh_lbl.text = "Altura Y"
	vh_lbl.custom_minimum_size = Vector2(68, 0)
	_voxel_height_slider = HSlider.new()
	_voxel_height_slider.min_value = 0.20
	_voxel_height_slider.max_value = 6.0
	_voxel_height_slider.step = 0.05
	_voxel_height_slider.value = 1.21
	_voxel_height_slider.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_voxel_height_val = Label.new()
	_voxel_height_val.text = "1.21m"
	_voxel_height_slider.value_changed.connect(func(v):
		_voxel_height_val.text = "%.2fm" % v
		if not _updating_voxel_ui:
			_emit_voxel_changed())
	var btn_def_h := Button.new()
	btn_def_h.text = "Padrão"
	btn_def_h.tooltip_text = "Voltar Altura Y para 1.21m (teto padrão 2.42m)"
	btn_def_h.pressed.connect(func():
		_updating_voxel_ui = true
		if _voxel_sphere_cb != null and _voxel_sphere_cb.button_pressed:
			_voxel_sphere_cb.button_pressed = false
			_voxel_height_slider.editable = true
			_voxel_depth_slider.editable = not _voxel_lock_xz_cb.button_pressed
		_voxel_height_slider.value = 1.21
		_voxel_height_val.text = "1.21m"
		_updating_voxel_ui = false
		_emit_voxel_changed())
	vh_row.add_child(vh_lbl)
	vh_row.add_child(_voxel_height_slider)
	vh_row.add_child(_voxel_height_val)
	vh_row.add_child(btn_def_h)
	root_box.add_child(vh_row)

	var vz_row := HBoxContainer.new()
	var vz_lbl := Label.new()
	vz_lbl.text = "Profund. Z"
	vz_lbl.custom_minimum_size = Vector2(68, 0)
	_voxel_depth_slider = HSlider.new()
	_voxel_depth_slider.min_value = 0.25
	_voxel_depth_slider.max_value = 6.0
	_voxel_depth_slider.step = 0.05
	_voxel_depth_slider.value = 1.60
	_voxel_depth_slider.editable = false
	_voxel_depth_slider.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_voxel_depth_val = Label.new()
	_voxel_depth_val.text = "1.60m"
	_voxel_depth_slider.value_changed.connect(func(v):
		_voxel_depth_val.text = "%.2fm" % v
		if not _updating_voxel_ui:
			_emit_voxel_changed())
	vz_row.add_child(vz_lbl)
	vz_row.add_child(_voxel_depth_slider)
	vz_row.add_child(_voxel_depth_val)
	root_box.add_child(vz_row)

	_voxel_sphere_cb = CheckBox.new()
	_voxel_sphere_cb.text = "Esfera Normal (Travar X = Y = Z)"
	_voxel_sphere_cb.button_pressed = false
	_voxel_sphere_cb.toggled.connect(func(is_sphere):
		if _updating_voxel_ui:
			return
		_updating_voxel_ui = true
		if is_sphere:
			var r := _voxel_radius_slider.value
			_voxel_height_slider.value = r
			_voxel_height_val.text = "%.2fm" % r
			_voxel_depth_slider.value = r
			_voxel_depth_val.text = "%.2fm" % r
			_voxel_height_slider.editable = false
			_voxel_depth_slider.editable = false
		else:
			_voxel_height_slider.editable = true
			_voxel_depth_slider.editable = not _voxel_lock_xz_cb.button_pressed
		_updating_voxel_ui = false
		_emit_voxel_changed())
	root_box.add_child(_voxel_sphere_cb)

	_voxel_lock_xz_cb = CheckBox.new()
	_voxel_lock_xz_cb.text = "Travar X = Z (Circular — desmarque p/ oval)"
	_voxel_lock_xz_cb.button_pressed = true
	_voxel_lock_xz_cb.toggled.connect(func(locked):
		if _updating_voxel_ui:
			return
		_updating_voxel_ui = true
		if not _voxel_sphere_cb.button_pressed:
			_voxel_depth_slider.editable = not locked
		if locked:
			_voxel_depth_slider.value = _voxel_radius_slider.value
			_voxel_depth_val.text = "%.2fm" % _voxel_radius_slider.value
		_updating_voxel_ui = false
		_emit_voxel_changed())
	root_box.add_child(_voxel_lock_xz_cb)

	var vy_row := HBoxContainer.new()
	var vy_lbl := Label.new()
	vy_lbl.text = "Rotação Y"
	vy_lbl.custom_minimum_size = Vector2(68, 0)
	_voxel_yaw_slider = HSlider.new()
	_voxel_yaw_slider.min_value = -180.0
	_voxel_yaw_slider.max_value = 180.0
	_voxel_yaw_slider.step = 5.0
	_voxel_yaw_slider.value = 0.0
	_voxel_yaw_slider.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_voxel_yaw_val = Label.new()
	_voxel_yaw_val.text = "0°"
	_voxel_yaw_slider.value_changed.connect(func(v):
		_voxel_yaw_val.text = "%d°" % int(round(v))
		if not _updating_voxel_ui:
			_emit_voxel_changed())
	vy_row.add_child(vy_lbl)
	vy_row.add_child(_voxel_yaw_slider)
	vy_row.add_child(_voxel_yaw_val)
	root_box.add_child(vy_row)

	var rot_btns := HBoxContainer.new()
	var btn_rm15 := Button.new(); btn_rm15.text = "-15°"; btn_rm15.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	var btn_r0 := Button.new(); btn_r0.text = "0°"; btn_r0.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	var btn_rp15 := Button.new(); btn_rp15.text = "+15°"; btn_rp15.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	btn_rm15.pressed.connect(func(): set_voxel_yaw_deg(wrapf(_voxel_yaw_slider.value - 15.0, -180.0, 180.0), true))
	btn_r0.pressed.connect(func(): set_voxel_yaw_deg(0.0, true))
	btn_rp15.pressed.connect(func(): set_voxel_yaw_deg(wrapf(_voxel_yaw_slider.value + 15.0, -180.0, 180.0), true))
	rot_btns.add_child(btn_rm15); rot_btns.add_child(btn_r0); rot_btns.add_child(btn_rp15)
	root_box.add_child(rot_btns)
	var rot_hint := Label.new()
	rot_hint.text = "Atalho na viewport: Shift+Scroll ou [ / ] gira ±15°"
	rot_hint.add_theme_font_size_override("font_size", 11)
	root_box.add_child(rot_hint)

	var vs_row := HBoxContainer.new()
	var vs_lbl := Label.new()
	vs_lbl.text = "Força 3D"
	_voxel_strength_slider = HSlider.new()
	_voxel_strength_slider.min_value = 0.05
	_voxel_strength_slider.max_value = 1.0
	_voxel_strength_slider.step = 0.05
	_voxel_strength_slider.value = 0.55
	_voxel_strength_slider.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_voxel_strength_val = Label.new()
	_voxel_strength_val.text = "0.55"
	_voxel_strength_slider.value_changed.connect(func(v):
		_voxel_strength_val.text = "%.2f" % v
		_emit_voxel_changed())
	vs_row.add_child(vs_lbl)
	vs_row.add_child(_voxel_strength_slider)
	vs_row.add_child(_voxel_strength_val)
	root_box.add_child(vs_row)

	_voxel_sync_blockers_cb = CheckBox.new()
	_voxel_sync_blockers_cb.text = "Sincronizar Bloqueio de Hexes nas Paredes"
	_voxel_sync_blockers_cb.button_pressed = true
	_voxel_sync_blockers_cb.toggled.connect(func(_v): _emit_voxel_changed())
	root_box.add_child(_voxel_sync_blockers_cb)

	var vis_layers_row := HBoxContainer.new()
	_walls_visible_cb = CheckBox.new()
	_walls_visible_cb.text = "Paredes"
	_walls_visible_cb.tooltip_text = "Mostrar/ocultar camada de paredes (voxel e parede estrutural)"
	_walls_visible_cb.button_pressed = true
	_walls_visible_cb.toggled.connect(func(v): walls_layer_toggled.emit(v))
	vis_layers_row.add_child(_walls_visible_cb)

	_roofs_visible_cb = CheckBox.new()
	_roofs_visible_cb.text = "Tetos (Interiores)"
	_roofs_visible_cb.tooltip_text = "Desmarque para ocultar tetos de prédios, cabanas e tendas e clicar livremente nos móveis internos"
	_roofs_visible_cb.button_pressed = true
	_roofs_visible_cb.toggled.connect(func(v): roofs_layer_toggled.emit(v))
	vis_layers_row.add_child(_roofs_visible_cb)
	root_box.add_child(vis_layers_row)

	root_box.add_child(HSeparator.new())

	# --- 4. GRADE HEXAGONAL & HEX BRUSH ---
	root_box.add_child(_section_header("4. Grade Hexagonal e Bloqueio"))
	_hex_grid_cb = CheckBox.new()
	_hex_grid_cb.text = "Mostrar Grade Hexagonal (Mapa Todo)"
	_hex_grid_cb.toggled.connect(func(_v): _emit_hex_changed())
	root_box.add_child(_hex_grid_cb)

	_hex_stats_lbl = Label.new()
	_hex_stats_lbl.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_hex_stats_lbl.add_theme_font_size_override("font_size", 11)
	_hex_stats_lbl.text = "Ciano=livre | Vermelho=bloqueado | Verde=liberado | Laranja=porta | Amarelo=gosma | Azul=saída"
	root_box.add_child(_hex_stats_lbl)

	_hex_brush_opt = OptionButton.new()
	_hex_brush_opt.add_item("Hex Brush: Desligado")
	_hex_brush_opt.add_item("Hex Brush: Bloquear Hex (Vermelho)")
	_hex_brush_opt.add_item("Hex Brush: Liberar Hex (Verde)")
	_hex_brush_opt.add_item("Hex Brush: Limpar Override")
	_hex_brush_opt.item_selected.connect(func(_i): _emit_hex_changed())
	root_box.add_child(_hex_brush_opt)

	root_box.add_child(HSeparator.new())

	# --- 5. PALETA DE ASSETS 3D ---
	root_box.add_child(_section_header("5. Paleta de Assets (.glb) e Luzes"))
	var filter_row := HBoxContainer.new()
	_asset_category_opt = OptionButton.new()
	for cat in ["Todos", "ToxicCaves", "Klamath", "Arroyo", "Containers", "Furniture", "Props", "Nature", "Architecture"]:
		_asset_category_opt.add_item(cat)
	_asset_category_opt.item_selected.connect(func(_i): _refresh_asset_list())
	filter_row.add_child(_asset_category_opt)

	_asset_filter_edit = LineEdit.new()
	_asset_filter_edit.placeholder_text = "Buscar .glb..."
	_asset_filter_edit.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_asset_filter_edit.text_changed.connect(func(_t): _refresh_asset_list())
	filter_row.add_child(_asset_filter_edit)
	root_box.add_child(filter_row)

	_asset_list = ItemList.new()
	_asset_list.custom_minimum_size = Vector2(0, 150)
	_asset_list.item_selected.connect(func(idx):
		if idx >= 0 and idx < _filtered_assets.size():
			var path := _filtered_assets[idx]
			_selected_palette_path = path
			preview_asset(path)
			if _asset_place_cb != null and _asset_place_cb.button_pressed:
				_turn_off_brushes_for_placement()
				asset_placement_selected.emit(path))
	_asset_list.item_activated.connect(func(idx):
		if idx >= 0 and idx < _filtered_assets.size():
			spawn_asset_requested.emit(_filtered_assets[idx]))
	root_box.add_child(_asset_list)

	_asset_count_lbl = Label.new()
	_asset_count_lbl.add_theme_font_size_override("font_size", 11)
	_asset_count_lbl.modulate = Color(0.75, 0.78, 0.84)
	root_box.add_child(_asset_count_lbl)

	_build_asset_preview_panel(root_box)

	_asset_place_cb = CheckBox.new()
	_asset_place_cb.text = "Posicionar no Mouse (Clique no Mapa)"
	_asset_place_cb.button_pressed = true
	_asset_place_cb.toggled.connect(func(enabled):
		if enabled:
			var cur_mode := get_placement_mode()
			if not _selected_palette_path.is_empty():
				_turn_off_brushes_for_placement()
				asset_placement_selected.emit(_selected_palette_path)
			elif cur_mode == 2 and not _asset_brush_pool.is_empty():
				_turn_off_brushes_for_placement()
				placement_mode_changed.emit(2)
		else:
			asset_placement_cleared.emit())
	root_box.add_child(_asset_place_cb)

	_place_mode_opt = OptionButton.new()
	_place_mode_opt.add_item("Modo: Unitário (Clique | Alt+Arrastar = Linha)")
	_place_mode_opt.add_item("Modo: Linha Contínua (Clique e Arraste)")
	_place_mode_opt.add_item("Modo: Asset Brush (Scatter | Ctrl=Apagar)")
	_place_mode_opt.item_selected.connect(func(_idx):
		_update_placement_mode_panels()
		_emit_placement_mode_changed())
	root_box.add_child(_place_mode_opt)

	# --- LINE PLACEMENT CONTROLS (visible in Unitário & Linha Contínua) ---
	_line_settings_box = VBoxContainer.new()
	_line_settings_box.add_theme_constant_override("separation", 4)
	var lg_row := HBoxContainer.new()
	var lg_lbl := Label.new()
	lg_lbl.text = "Afastamento"
	lg_lbl.custom_minimum_size = Vector2(78, 0)
	_line_gap_slider = HSlider.new()
	_line_gap_slider.min_value = -2.0
	_line_gap_slider.max_value = 12.0
	_line_gap_slider.step = 0.05
	_line_gap_slider.value = 0.0
	_line_gap_slider.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_line_gap_slider.tooltip_text = "Espaço extra entre cada peça da linha (0.00m = encostado sem folga; negativo = sobrepõe; positivo = afasta)"
	_line_gap_val = Label.new()
	_line_gap_val.text = "0.00m"
	_line_gap_val.custom_minimum_size = Vector2(46, 0)
	_line_gap_slider.value_changed.connect(func(v):
		_line_gap_val.text = "%+.2fm" % v if absf(v) > 0.005 else "0.00m"
		if not _updating_line_ui:
			_emit_line_settings_changed())
	lg_row.add_child(lg_lbl)
	lg_row.add_child(_line_gap_slider)
	lg_row.add_child(_line_gap_val)
	_line_settings_box.add_child(lg_row)

	var gap_presets_row := HBoxContainer.new()
	for preset in [["-0.2m", -0.2], ["0m", 0.0], ["+0.5m", 0.5], ["+1.5m", 1.5], ["+3m", 3.0]]:
		var pb := Button.new()
		pb.text = String(preset[0])
		pb.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		var pval := float(preset[1])
		pb.pressed.connect(func():
			set_line_gap_ui(pval)
			_emit_line_settings_changed())
		gap_presets_row.add_child(pb)
	_line_settings_box.add_child(gap_presets_row)

	var line_flags_row := HBoxContainer.new()
	_line_align_cb = CheckBox.new()
	_line_align_cb.text = "Alinhar à Linha"
	_line_align_cb.button_pressed = true
	_line_align_cb.tooltip_text = "Rotaciona cada peça automaticamente ao longo da direção arrastada"
	_line_align_cb.toggled.connect(func(_v): _emit_line_settings_changed())
	_line_snap15_cb = CheckBox.new()
	_line_snap15_cb.text = "Snap 15° (ou Shift)"
	_line_snap15_cb.button_pressed = false
	_line_snap15_cb.tooltip_text = "Trava o ângulo da linha em incrementos de 15° (também funciona segurando Shift)"
	_line_snap15_cb.toggled.connect(func(_v): _emit_line_settings_changed())
	line_flags_row.add_child(_line_align_cb)
	line_flags_row.add_child(_line_snap15_cb)
	_line_settings_box.add_child(line_flags_row)

	var line_hint := Label.new()
	line_hint.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	line_hint.add_theme_font_size_override("font_size", 11)
	line_hint.modulate = Color(0.68, 0.88, 0.96)
	line_hint.text = "Linha: Alt+Arrastar (no Unitário) ou Arrastar (modo Linha) | Alt+Scroll = afastamento | Shift = snap 15° | Dir/Esc = cancela"
	_line_settings_box.add_child(line_hint)
	root_box.add_child(_line_settings_box)

	# --- ASSET BRUSH (SCATTER) CONTROLS ---
	_brush_settings_box = VBoxContainer.new()
	_brush_settings_box.add_theme_constant_override("separation", 4)
	_brush_settings_box.visible = false

	var pool_lbl := Label.new()
	pool_lbl.add_theme_font_size_override("font_size", 11)
	pool_lbl.modulate = Color(0.84, 0.92, 0.78)
	pool_lbl.text = "Pool do Brush (vazio = espalha o asset selecionado acima):"
	_brush_settings_box.add_child(pool_lbl)

	_asset_brush_pool_list = ItemList.new()
	_asset_brush_pool_list.custom_minimum_size = Vector2(0, 72)
	_asset_brush_pool_list.item_selected.connect(func(idx):
		if idx >= 0 and idx < _asset_brush_pool.size():
			preview_asset(_asset_brush_pool[idx])
			if _asset_place_cb != null and _asset_place_cb.button_pressed:
				_turn_off_brushes_for_placement()
				placement_mode_changed.emit(2))
	_brush_settings_box.add_child(_asset_brush_pool_list)

	var pool_btn_row := HBoxContainer.new()
	var btn_pool_add := Button.new()
	btn_pool_add.text = "+ Add Selecionado"
	btn_pool_add.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	btn_pool_add.pressed.connect(_on_brush_pool_add_selected)
	var btn_pool_rem := Button.new()
	btn_pool_rem.text = "Remover"
	btn_pool_rem.pressed.connect(_on_brush_pool_remove_selected)
	var btn_pool_clr := Button.new()
	btn_pool_clr.text = "Limpar"
	btn_pool_clr.pressed.connect(_on_brush_pool_clear)
	pool_btn_row.add_child(btn_pool_add)
	pool_btn_row.add_child(btn_pool_rem)
	pool_btn_row.add_child(btn_pool_clr)
	_brush_settings_box.add_child(pool_btn_row)

	var ab_r := _make_labeled_slider("Raio", 0.5, 20.0, 0.25, 4.0, "%.2fm")
	_ab_radius_slider = ab_r["slider"]
	_ab_radius_val = ab_r["val"]
	_ab_radius_slider.value_changed.connect(func(v):
		_ab_radius_val.text = "%.2fm" % v
		if not _updating_ab_ui:
			_emit_asset_brush_settings_changed())
	_brush_settings_box.add_child(ab_r["row"])

	var ab_d := _make_labeled_slider("Densidade", 1.0, 25.0, 1.0, 5.0, "%d")
	_ab_density_slider = ab_d["slider"]
	_ab_density_val = ab_d["val"]
	_ab_density_slider.value_changed.connect(func(v):
		_ab_density_val.text = "%d" % int(round(v))
		if not _updating_ab_ui:
			_emit_asset_brush_settings_changed())
	_brush_settings_box.add_child(ab_d["row"])

	var ab_sp := _make_labeled_slider("Dist. Mín", 0.2, 8.0, 0.1, 1.3, "%.2fm")
	_ab_spacing_slider = ab_sp["slider"]
	_ab_spacing_val = ab_sp["val"]
	_ab_spacing_slider.value_changed.connect(func(v):
		_ab_spacing_val.text = "%.2fm" % v
		if not _updating_ab_ui:
			_emit_asset_brush_settings_changed())
	_brush_settings_box.add_child(ab_sp["row"])

	var ab_smin := _make_labeled_slider("Escala Min", 0.25, 2.5, 0.05, 0.80, "%.2fx")
	_ab_scale_min_slider = ab_smin["slider"]
	_ab_scale_min_val = ab_smin["val"]
	_ab_scale_min_slider.value_changed.connect(func(v):
		_ab_scale_min_val.text = "%.2fx" % v
		if not _updating_ab_ui:
			_emit_asset_brush_settings_changed())
	_brush_settings_box.add_child(ab_smin["row"])

	var ab_smax := _make_labeled_slider("Escala Max", 0.25, 3.5, 0.05, 1.25, "%.2fx")
	_ab_scale_max_slider = ab_smax["slider"]
	_ab_scale_max_val = ab_smax["val"]
	_ab_scale_max_slider.value_changed.connect(func(v):
		_ab_scale_max_val.text = "%.2fx" % v
		if not _updating_ab_ui:
			_emit_asset_brush_settings_changed())
	_brush_settings_box.add_child(ab_smax["row"])

	var ab_tilt := _make_labeled_slider("Tilt Máx", 0.0, 20.0, 1.0, 4.0, "%d°")
	_ab_tilt_slider = ab_tilt["slider"]
	_ab_tilt_val = ab_tilt["val"]
	_ab_tilt_slider.value_changed.connect(func(v):
		_ab_tilt_val.text = "%d°" % int(round(v))
		if not _updating_ab_ui:
			_emit_asset_brush_settings_changed())
	_brush_settings_box.add_child(ab_tilt["row"])

	var ab_sink := _make_labeled_slider("Afundar Y", 0.0, 0.40, 0.01, 0.05, "%.2fm")
	_ab_sink_slider = ab_sink["slider"]
	_ab_sink_val = ab_sink["val"]
	_ab_sink_slider.value_changed.connect(func(v):
		_ab_sink_val.text = "%.2fm" % v
		if not _updating_ab_ui:
			_emit_asset_brush_settings_changed())
	_brush_settings_box.add_child(ab_sink["row"])

	var ab_flags := GridContainer.new()
	ab_flags.columns = 2
	_ab_rand_yaw_cb = CheckBox.new()
	_ab_rand_yaw_cb.text = "Rot Y Aleatória"
	_ab_rand_yaw_cb.button_pressed = true
	_ab_blocker_cb = CheckBox.new()
	_ab_blocker_cb.text = "Solid Blocker"
	_ab_blocker_cb.button_pressed = true
	_ab_cutout_cb = CheckBox.new()
	_ab_cutout_cb.text = "Wall Cutout"
	_ab_cutout_cb.button_pressed = false
	_ab_wall_layer_cb = CheckBox.new()
	_ab_wall_layer_cb.text = "Camada Wall"
	_ab_wall_layer_cb.button_pressed = false
	for cb in [_ab_rand_yaw_cb, _ab_blocker_cb, _ab_cutout_cb, _ab_wall_layer_cb]:
		cb.toggled.connect(func(_v):
			if not _updating_ab_ui:
				_emit_asset_brush_settings_changed())
		ab_flags.add_child(cb)
	_brush_settings_box.add_child(ab_flags)

	var ab_hint := Label.new()
	ab_hint.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	ab_hint.add_theme_font_size_override("font_size", 11)
	ab_hint.modulate = Color(0.70, 0.96, 0.78)
	ab_hint.text = "Brush: Clique/Arraste = espalhar | Ctrl+Arraste = apagar ExtraProps | Shift+Scroll ou [ ] = raio | Ctrl+Z = desfaz traço"
	_brush_settings_box.add_child(ab_hint)
	root_box.add_child(_brush_settings_box)

	_asset_place_lbl = Label.new()
	_asset_place_lbl.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_asset_place_lbl.add_theme_font_size_override("font_size", 11)
	_asset_place_lbl.modulate = Color(0.75, 0.78, 0.84)
	_asset_place_lbl.text = "Cursor normal — clique em objetos do mapa ou selecione um asset acima."
	root_box.add_child(_asset_place_lbl)

	var place_ctrl_row := HBoxContainer.new()
	_btn_clear_asset_sel = Button.new()
	_btn_clear_asset_sel.text = "Tirar Seleção (Esc)"
	_btn_clear_asset_sel.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_btn_clear_asset_sel.tooltip_text = "Desseleciona o asset da paleta e volta ao cursor normal para clicar em objetos do mapa"
	_btn_clear_asset_sel.pressed.connect(func(): clear_asset_selection(true))
	var btn_ghost_rot15 := Button.new()
	btn_ghost_rot15.text = "-15°"
	btn_ghost_rot15.tooltip_text = "Girar prévia no mouse -15° (ou Ctrl+Scroll / [ ])"
	btn_ghost_rot15.pressed.connect(func(): asset_placement_rotate_requested.emit(-15.0))
	var btn_ghost_rot90 := Button.new()
	btn_ghost_rot90.text = "+90°"
	btn_ghost_rot90.tooltip_text = "Girar prévia no mouse +90° (ou tecla R)"
	btn_ghost_rot90.pressed.connect(func(): asset_placement_rotate_requested.emit(90.0))
	var btn_ghost_scale1 := Button.new()
	btn_ghost_scale1.text = "1.0x"
	btn_ghost_scale1.tooltip_text = "Resetar escala no mouse para 1.00x (Shift+Scroll ajusta escala | tecla 0 reseta)"
	btn_ghost_scale1.pressed.connect(func(): asset_placement_scale_reset_requested.emit())
	place_ctrl_row.add_child(_btn_clear_asset_sel)
	place_ctrl_row.add_child(btn_ghost_rot15)
	place_ctrl_row.add_child(btn_ghost_rot90)
	place_ctrl_row.add_child(btn_ghost_scale1)
	root_box.add_child(place_ctrl_row)

	var spawn_row := HBoxContainer.new()
	var btn_spawn := Button.new()
	btn_spawn.text = "+ Adicionar Prop"
	btn_spawn.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	btn_spawn.pressed.connect(func():
		var sel := _asset_list.get_selected_items()
		if sel.size() > 0 and sel[0] < _filtered_assets.size():
			spawn_asset_requested.emit(_filtered_assets[sel[0]]))
	var btn_swap := Button.new()
	btn_swap.text = "Trocar Modelo"
	btn_swap.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	btn_swap.pressed.connect(func():
		var sel := _asset_list.get_selected_items()
		if sel.size() > 0 and sel[0] < _filtered_assets.size():
			swap_selected_asset_requested.emit(_filtered_assets[sel[0]]))
	spawn_row.add_child(btn_spawn)
	spawn_row.add_child(btn_swap)
	root_box.add_child(spawn_row)

	var light_row := HBoxContainer.new()
	var btn_light := Button.new()
	btn_light.text = "+ Adicionar Luz (OmniLight3D)"
	btn_light.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	btn_light.pressed.connect(func(): spawn_light_requested.emit())
	var btn_rescan := Button.new()
	btn_rescan.text = "Atualizar Lista"
	btn_rescan.pressed.connect(func():
		if rescan_assets_requested.get_connections().size() > 0:
			rescan_assets_requested.emit()
		else:
			_scan_assets())
	light_row.add_child(btn_light)
	light_row.add_child(btn_rescan)
	root_box.add_child(light_row)


func update_hex_stats(stats: Dictionary) -> void:
	if _hex_stats_lbl == null:
		return
	var total := int(stats.get("total", 0))
	var blocked := int(stats.get("blocked", 0))
	var has_nav := bool(stats.get("has_nav", false))
	var prefix := "Mapa todo: %d hexes | Bloqueados: %d" % [total, blocked]
	if not has_nav and total > 0:
		prefix += " (re-exporte o mapa para ver bloqueios da navegação)"
	_hex_stats_lbl.text = prefix + "\nCiano=livre | Vermelho=bloqueado | Verde=liberado | Laranja=porta | Amarelo=gosma | Azul=saída"


func _section_header(title: String) -> Label:
	var lbl := Label.new()
	lbl.text = title
	lbl.add_theme_color_override("font_color", Color(0.95, 0.84, 0.55))
	return lbl


func _make_labeled_slider(label_text: String, min_v: float, max_v: float, step_v: float, init_v: float, fmt: String) -> Dictionary:
	var row := HBoxContainer.new()
	var lbl := Label.new()
	lbl.text = label_text
	lbl.custom_minimum_size = Vector2(72, 0)
	var slider := HSlider.new()
	slider.min_value = min_v
	slider.max_value = max_v
	slider.step = step_v
	slider.value = init_v
	slider.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	var val := Label.new()
	val.custom_minimum_size = Vector2(46, 0)
	if fmt.find("%d") != -1:
		val.text = fmt % int(round(init_v))
	else:
		val.text = fmt % init_v
	row.add_child(lbl)
	row.add_child(slider)
	row.add_child(val)
	return {"row": row, "slider": slider, "val": val}


func _copy_to_clipboard(text: String, desc: String) -> void:
	if text.is_empty():
		return
	DisplayServer.clipboard_set(text)
	set_status("Copiado p/ área de transferência: " + desc)


func get_placement_mode() -> int:
	return _place_mode_opt.selected if _place_mode_opt != null else 0


func get_asset_brush_pool() -> PackedStringArray:
	return _asset_brush_pool.duplicate()


func get_line_settings() -> Dictionary:
	return {
		"gap_m": _line_gap_slider.value if _line_gap_slider != null else 0.0,
		"auto_align": _line_align_cb.button_pressed if _line_align_cb != null else true,
		"snap_15": _line_snap15_cb.button_pressed if _line_snap15_cb != null else false,
	}


func get_asset_brush_settings() -> Dictionary:
	return {
		"radius": _ab_radius_slider.value if _ab_radius_slider != null else 4.0,
		"density": int(round(_ab_density_slider.value)) if _ab_density_slider != null else 5,
		"min_spacing": _ab_spacing_slider.value if _ab_spacing_slider != null else 1.3,
		"scale_min": _ab_scale_min_slider.value if _ab_scale_min_slider != null else 0.8,
		"scale_max": _ab_scale_max_slider.value if _ab_scale_max_slider != null else 1.25,
		"max_tilt_deg": _ab_tilt_slider.value if _ab_tilt_slider != null else 4.0,
		"sink_y": _ab_sink_slider.value if _ab_sink_slider != null else 0.05,
		"random_yaw": _ab_rand_yaw_cb.button_pressed if _ab_rand_yaw_cb != null else true,
		"solid_blocker": _ab_blocker_cb.button_pressed if _ab_blocker_cb != null else true,
		"wall_cutout": _ab_cutout_cb.button_pressed if _ab_cutout_cb != null else false,
		"wall_layer": _ab_wall_layer_cb.button_pressed if _ab_wall_layer_cb != null else false,
	}


func set_line_gap_ui(gap_m: float) -> void:
	if _line_gap_slider == null:
		return
	_updating_line_ui = true
	var clamped := clampf(gap_m, _line_gap_slider.min_value, _line_gap_slider.max_value)
	_line_gap_slider.value = clamped
	if _line_gap_val != null:
		_line_gap_val.text = "%+.2fm" % clamped if absf(clamped) > 0.005 else "0.00m"
	_updating_line_ui = false


func set_asset_brush_radius_ui(radius: float) -> void:
	if _ab_radius_slider == null:
		return
	_updating_ab_ui = true
	var clamped := clampf(radius, _ab_radius_slider.min_value, _ab_radius_slider.max_value)
	_ab_radius_slider.value = clamped
	if _ab_radius_val != null:
		_ab_radius_val.text = "%.2fm" % clamped
	_updating_ab_ui = false


func set_placement_live_hint(text: String) -> void:
	if _asset_place_lbl == null:
		return
	_asset_place_lbl.text = text
	_asset_place_lbl.modulate = Color(0.45, 0.94, 1.0)


func _update_placement_mode_panels() -> void:
	var mode := get_placement_mode()
	if _line_settings_box != null:
		_line_settings_box.visible = (mode == 0 or mode == 1)
	if _brush_settings_box != null:
		_brush_settings_box.visible = (mode == 2)


func _emit_placement_mode_changed() -> void:
	var mode := get_placement_mode()
	if mode != 0 or not _selected_palette_path.is_empty():
		_turn_off_brushes_for_placement()
	placement_mode_changed.emit(mode)


func _emit_line_settings_changed() -> void:
	if _line_gap_slider == null:
		return
	line_settings_changed.emit(
		_line_gap_slider.value,
		_line_align_cb.button_pressed,
		_line_snap15_cb.button_pressed)


func _emit_asset_brush_settings_changed() -> void:
	asset_brush_settings_changed.emit(get_asset_brush_settings())


func _on_brush_pool_add_selected() -> void:
	var path := _selected_palette_path
	if path.is_empty() and _asset_list != null:
		var sel := _asset_list.get_selected_items()
		if sel.size() > 0 and sel[0] < _filtered_assets.size():
			path = _filtered_assets[sel[0]]
	if path.is_empty():
		set_status("Selecione um asset .glb na lista acima antes de adicionar ao pool do Brush.", true)
		return
	if not _asset_brush_pool.has(path):
		_asset_brush_pool.append(path)
		_refresh_brush_pool_ui()
		asset_brush_pool_changed.emit(_asset_brush_pool.duplicate())
		set_status("Adicionado ao Pool do Brush (%d): %s" % [_asset_brush_pool.size(), path.get_file()])


func _on_brush_pool_remove_selected() -> void:
	if _asset_brush_pool_list == null:
		return
	var sel := _asset_brush_pool_list.get_selected_items()
	if sel.is_empty():
		return
	var idx := int(sel[0])
	if idx >= 0 and idx < _asset_brush_pool.size():
		_asset_brush_pool.remove_at(idx)
		_refresh_brush_pool_ui()
		asset_brush_pool_changed.emit(_asset_brush_pool.duplicate())


func _on_brush_pool_clear() -> void:
	_asset_brush_pool = PackedStringArray()
	_refresh_brush_pool_ui()
	asset_brush_pool_changed.emit(_asset_brush_pool.duplicate())


func _refresh_brush_pool_ui() -> void:
	if _asset_brush_pool_list == null:
		return
	_asset_brush_pool_list.clear()
	for p in _asset_brush_pool:
		_asset_brush_pool_list.add_item(p.get_file())


func _emit_selected_flags() -> void:
	if _updating_sel_ui:
		return
	selected_flags_changed.emit(
		_sel_visible_cb.button_pressed,
		_sel_blocker_cb.button_pressed,
		_sel_cutout_cb.button_pressed,
		_sel_shadow_cb.button_pressed,
		_sel_wall_layer_cb.button_pressed)


func update_undo_counts(undo_count: int, redo_count: int) -> void:
	if _btn_undo != null:
		_btn_undo.text = "Desfazer (%d) Ctrl+Z" % undo_count if undo_count > 0 else "Desfazer (Ctrl+Z)"
	if _btn_redo != null:
		_btn_redo.text = "Refazer (%d) Ctrl+Y" % redo_count if redo_count > 0 else "Refazer (Ctrl+Y)"


func set_voxel_yaw_deg(yaw_deg: float, emit_signal := false) -> void:
	if _voxel_yaw_slider == null:
		return
	_updating_voxel_ui = true
	_voxel_yaw_slider.value = clampf(yaw_deg, -180.0, 180.0)
	_voxel_yaw_val.text = "%d°" % int(round(_voxel_yaw_slider.value))
	_updating_voxel_ui = false
	if emit_signal:
		_emit_voxel_changed()


func clear_asset_selection(emit_signal := false) -> void:
	_selected_palette_path = ""
	if _asset_list != null:
		_asset_list.deselect_all()
	update_asset_placement_status("", 0.0)
	if emit_signal:
		asset_placement_cleared.emit()


func update_asset_placement_status(asset_path: String, yaw_deg: float, scale_mult := 1.0, active_brush := false) -> void:
	if _asset_place_lbl == null:
		return
	var mode := get_placement_mode()
	if asset_path.is_empty() and not active_brush:
		_asset_place_lbl.text = "Cursor normal — clique em objetos do mapa ou selecione um asset acima."
		_asset_place_lbl.modulate = Color(0.75, 0.78, 0.84)
		if _btn_clear_asset_sel != null:
			_btn_clear_asset_sel.text = "Tirar Seleção (Esc)"
			_btn_clear_asset_sel.modulate = Color(1.0, 1.0, 1.0)
	elif mode == 2 and active_brush:
		var pool_n := _asset_brush_pool.size()
		var src_lbl := ("Pool (%d assets)" % pool_n) if pool_n > 0 else asset_path.get_file()
		var r := _ab_radius_slider.value if _ab_radius_slider != null else 4.0
		_asset_place_lbl.text = "ASSET BRUSH: %s (Raio %.1fm) | Clique/Arraste=pintar | Ctrl+Arraste=apagar | Shift+Scroll=raio | Esc=sair" % [
			src_lbl, r
		]
		_asset_place_lbl.modulate = Color(0.45, 1.0, 0.65)
		if _btn_clear_asset_sel != null:
			_btn_clear_asset_sel.text = "✕ Sair do Brush (Esc)"
			_btn_clear_asset_sel.modulate = Color(1.0, 0.78, 0.45)
	elif mode == 1:
		var g := _line_gap_slider.value if _line_gap_slider != null else 0.0
		var gap_str := ("%+.2fm" % g) if absf(g) > 0.005 else "encostado"
		_asset_place_lbl.text = "LINHA CONTÍNUA: %s (Gap %s | Escala %.2fx) | Clique e Arraste | Alt+Scroll=afastamento | Shift=snap 15° | Esc=sair" % [
			asset_path.get_file(), gap_str, scale_mult
		]
		_asset_place_lbl.modulate = Color(0.45, 0.94, 1.0)
		if _btn_clear_asset_sel != null:
			_btn_clear_asset_sel.text = "✕ Tirar Seleção (Esc)"
			_btn_clear_asset_sel.modulate = Color(1.0, 0.78, 0.45)
	else:
		_asset_place_lbl.text = "NO MOUSE: %s (Rot %d° | Escala %.2fx) | Clique=colocar | Alt+Arrastar=Linha | Shift+Scroll=escala | Ctrl+Botão Dir=girar | Esc=sair" % [
			asset_path.get_file(), int(round(yaw_deg)), scale_mult
		]
		_asset_place_lbl.modulate = Color(0.45, 1.0, 0.65)
		if _btn_clear_asset_sel != null:
			_btn_clear_asset_sel.text = "✕ Tirar Seleção (Esc)"
			_btn_clear_asset_sel.modulate = Color(1.0, 0.78, 0.45)


func _turn_off_brushes_for_placement() -> void:
	if _brush_mode_opt != null and _brush_mode_opt.selected != 0:
		_brush_mode_opt.select(0)
		terrain_brush_changed.emit(0, max(0, _brush_layer_opt.selected), _brush_radius_slider.value, _brush_strength_slider.value, _brush_falloff_slider.value)
	if _voxel_mode_opt != null and _voxel_mode_opt.selected != 0:
		_voxel_mode_opt.select(0)
		cave_voxel_brush_changed.emit(0, _voxel_radius_slider.value, _voxel_height_slider.value, _voxel_depth_slider.value, _voxel_yaw_slider.value, _voxel_strength_slider.value, _voxel_sync_blockers_cb.button_pressed)
	if _hex_brush_opt != null and _hex_brush_opt.selected != 0:
		_hex_brush_opt.select(0)
		hex_overlay_changed.emit(_hex_grid_cb.button_pressed, 0)


func _emit_brush_changed() -> void:
	if _brush_mode_opt.selected != 0:
		asset_placement_cleared.emit()
		if _hex_brush_opt.selected != 0:
			_hex_brush_opt.select(0)
			hex_overlay_changed.emit(_hex_grid_cb.button_pressed, 0)
		if _voxel_mode_opt.selected != 0:
			_voxel_mode_opt.select(0)
			cave_voxel_brush_changed.emit(0, _voxel_radius_slider.value, _voxel_height_slider.value, _voxel_depth_slider.value, _voxel_yaw_slider.value, _voxel_strength_slider.value, _voxel_sync_blockers_cb.button_pressed)
	terrain_brush_changed.emit(
		_brush_mode_opt.selected,
		max(0, _brush_layer_opt.selected),
		_brush_radius_slider.value,
		_brush_strength_slider.value,
		_brush_falloff_slider.value)


func _emit_voxel_changed() -> void:
	if _voxel_mode_opt.selected != 0:
		asset_placement_cleared.emit()
		if _brush_mode_opt.selected != 0:
			_brush_mode_opt.select(0)
			terrain_brush_changed.emit(0, max(0, _brush_layer_opt.selected), _brush_radius_slider.value, _brush_strength_slider.value, _brush_falloff_slider.value)
		if _hex_brush_opt.selected != 0:
			_hex_brush_opt.select(0)
			hex_overlay_changed.emit(_hex_grid_cb.button_pressed, 0)
	cave_voxel_brush_changed.emit(
		_voxel_mode_opt.selected,
		_voxel_radius_slider.value,
		_voxel_height_slider.value,
		_voxel_depth_slider.value,
		_voxel_yaw_slider.value,
		_voxel_strength_slider.value,
		_voxel_sync_blockers_cb.button_pressed)


func _emit_hex_changed() -> void:
	if _hex_brush_opt.selected != 0:
		asset_placement_cleared.emit()
		if _brush_mode_opt.selected != 0:
			_brush_mode_opt.select(0)
			terrain_brush_changed.emit(0, max(0, _brush_layer_opt.selected), _brush_radius_slider.value, _brush_strength_slider.value, _brush_falloff_slider.value)
		if _voxel_mode_opt.selected != 0:
			_voxel_mode_opt.select(0)
			cave_voxel_brush_changed.emit(0, _voxel_radius_slider.value, _voxel_height_slider.value, _voxel_depth_slider.value, _voxel_yaw_slider.value, _voxel_strength_slider.value, _voxel_sync_blockers_cb.button_pressed)
	hex_overlay_changed.emit(_hex_grid_cb.button_pressed, _hex_brush_opt.selected)


func _scan_assets() -> void:
	_all_assets = PackedStringArray()
	_walk_assets_dir("res://Assets")
	_all_assets.sort()
	_refresh_asset_list()


func _walk_assets_dir(dir_path: String) -> void:
	var d := DirAccess.open(dir_path)
	if d == null:
		return
	d.list_dir_begin()
	var name := d.get_next()
	while not name.is_empty():
		if not name.begins_with("."):
			var full := dir_path.path_join(name)
			if d.current_is_dir():
				if name != "Testes" and name != "Characters":
					_walk_assets_dir(full)
			else:
				var lower := name.to_lower()
				if lower.ends_with(".glb") or lower.ends_with(".gltf"):
					_all_assets.append(full)
		name = d.get_next()
	d.list_dir_end()


func _refresh_asset_list() -> void:
	_asset_list.clear()
	_filtered_assets = PackedStringArray()
	var cat := _asset_category_opt.get_item_text(_asset_category_opt.selected) if _asset_category_opt.selected > 0 else ""
	var needle := _asset_filter_edit.text.strip_edges().to_lower()
	var total_matches := 0
	for path in _all_assets:
		if not cat.is_empty() and path.findn("/" + cat + "/") == -1 and path.findn(cat) == -1:
			continue
		if not needle.is_empty() and path.to_lower().find(needle) == -1:
			continue
		total_matches += 1
		if _filtered_assets.size() < 600:
			_filtered_assets.append(path)
			_asset_list.add_item(path.get_file() + "   (" + path.get_base_dir().replace("res://Assets/", "") + ")")
	if _asset_count_lbl != null:
		if total_matches > _filtered_assets.size():
			_asset_count_lbl.text = "Mostrando %d de %d assets (use a busca para filtrar)" % [_filtered_assets.size(), total_matches]
		else:
			_asset_count_lbl.text = "%d assets disponíveis (duplo clique adiciona no mapa)" % _filtered_assets.size()


func _build_asset_preview_panel(parent: Control) -> void:
	_preview_container = SubViewportContainer.new()
	_preview_container.custom_minimum_size = Vector2(0, 165)
	_preview_container.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_preview_container.stretch = true
	_preview_container.mouse_filter = Control.MOUSE_FILTER_STOP
	_preview_container.tooltip_text = "Arraste com o botão esquerdo para girar 360° | Shift+Scroll aproxima/afasta | Duplo clique reseta ângulo"
	_preview_container.gui_input.connect(_on_preview_gui_input)
	_preview_container.resized.connect(_request_preview_render)

	_preview_viewport = SubViewport.new()
	_preview_viewport.own_world_3d = true
	_preview_viewport.transparent_bg = false
	_preview_viewport.msaa_3d = Viewport.MSAA_2X
	_preview_viewport.render_target_update_mode = SubViewport.UPDATE_ONCE
	_preview_container.add_child(_preview_viewport)

	var env := Environment.new()
	env.background_mode = Environment.BG_COLOR
	env.background_color = Color(0.11, 0.12, 0.145)
	env.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.ambient_light_color = Color(0.68, 0.72, 0.78)
	env.ambient_light_energy = 0.85
	var we := WorldEnvironment.new()
	we.environment = env
	_preview_viewport.add_child(we)

	var key_light := DirectionalLight3D.new()
	key_light.rotation_degrees = Vector3(-38.0, 35.0, 0.0)
	key_light.light_energy = 1.3
	key_light.light_color = Color(1.0, 0.96, 0.90)
	_preview_viewport.add_child(key_light)

	var fill_light := DirectionalLight3D.new()
	fill_light.rotation_degrees = Vector3(-18.0, -145.0, 0.0)
	fill_light.light_energy = 0.55
	fill_light.light_color = Color(0.76, 0.86, 1.0)
	_preview_viewport.add_child(fill_light)

	_preview_pivot = Node3D.new()
	_preview_pivot.name = "PreviewPivot"
	_preview_viewport.add_child(_preview_pivot)

	_preview_camera = Camera3D.new()
	_preview_camera.fov = 38.0
	_preview_camera.near = 0.05
	_preview_camera.far = 40.0
	_preview_camera.current = true
	_preview_viewport.add_child(_preview_camera)
	_update_preview_camera()

	parent.add_child(_preview_container)

	_preview_info_lbl = Label.new()
	_preview_info_lbl.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_preview_info_lbl.add_theme_font_size_override("font_size", 11)
	_preview_info_lbl.modulate = Color(0.82, 0.88, 0.95)
	_preview_info_lbl.text = "Prévia 3D: clique num asset acima (arraste para girar 360°)."
	parent.add_child(_preview_info_lbl)


func _clear_preview_model() -> void:
	if _preview_model != null and is_instance_valid(_preview_model):
		if _preview_model.get_parent() != null:
			_preview_model.get_parent().remove_child(_preview_model)
		_preview_model.free()
	_preview_model = null


func preview_asset(asset_path: String) -> bool:
	_preview_path = asset_path
	_clear_preview_model()
	if asset_path.is_empty() or _preview_pivot == null:
		return false

	var packed := ResourceLoader.load(asset_path) as PackedScene
	if packed == null:
		if _preview_info_lbl != null:
			_preview_info_lbl.text = "Falha ao carregar prévia: " + asset_path.get_file()
		return false

	var inst := packed.instantiate() as Node3D
	if inst == null:
		if _preview_info_lbl != null:
			_preview_info_lbl.text = "Cena inválida para prévia: " + asset_path.get_file()
		return false

	var aabb := _compute_preview_aabb(inst)
	var raw_size := aabb.size
	var max_dim := maxf(raw_size.x, maxf(raw_size.y, raw_size.z))
	var norm_scale := 1.75 / maxf(max_dim, 0.001)

	var holder := Node3D.new()
	holder.name = "PreviewHolder"
	holder.scale = Vector3(norm_scale, norm_scale, norm_scale)
	inst.position = -aabb.get_center()
	holder.add_child(inst)
	_preview_pivot.add_child(holder)
	_preview_model = holder

	_preview_yaw = 0.55
	_preview_pitch = -0.26
	_preview_zoom = 1.0
	_update_preview_camera()
	_request_preview_render()
	call_deferred("_request_preview_render")

	var is_fo4 := max_dim > 15.0
	var disp_scale := minf(FO4_UNIT_SCALE, 8.0 / max_dim) if is_fo4 else 1.0
	var disp := raw_size * disp_scale
	if _preview_info_lbl != null:
		var tag := " (escala FO4)" if is_fo4 else ""
		_preview_info_lbl.text = "%s  |  %.2f × %.2f × %.2f m%s  — arraste p/ girar" % [
			asset_path.get_file(), disp.x, disp.y, disp.z, tag
		]
	return true


func _update_preview_camera() -> void:
	if _preview_camera == null:
		return
	var dist := 2.95 * _preview_zoom
	var cy := cos(_preview_pitch)
	var eye := Vector3(
		sin(_preview_yaw) * cy * dist,
		-sin(_preview_pitch) * dist,
		cos(_preview_yaw) * cy * dist
	)
	_preview_camera.transform = Transform3D(Basis.looking_at(-eye.normalized(), Vector3.UP), eye)


func _request_preview_render() -> void:
	if _preview_viewport != null and is_instance_valid(_preview_viewport):
		_preview_viewport.render_target_update_mode = SubViewport.UPDATE_ONCE


func _on_preview_gui_input(event: InputEvent) -> void:
	if event is InputEventMouseButton:
		var mb := event as InputEventMouseButton
		if mb.button_index == MOUSE_BUTTON_LEFT:
			if mb.pressed and mb.double_click:
				_preview_yaw = 0.55
				_preview_pitch = -0.26
				_preview_zoom = 1.0
				_update_preview_camera()
				_request_preview_render()
				_preview_container.accept_event()
				return
			_preview_dragging = mb.pressed
			_preview_container.accept_event()
		elif mb.pressed and mb.shift_pressed and (mb.button_index == MOUSE_BUTTON_WHEEL_UP or mb.button_index == MOUSE_BUTTON_WHEEL_DOWN):
			_preview_zoom = clampf(_preview_zoom * (0.88 if mb.button_index == MOUSE_BUTTON_WHEEL_UP else 1.14), 0.45, 2.6)
			_update_preview_camera()
			_request_preview_render()
			_preview_container.accept_event()
	elif event is InputEventMouseMotion and _preview_dragging:
		var mm := event as InputEventMouseMotion
		_preview_yaw -= mm.relative.x * 0.012
		_preview_pitch = clampf(_preview_pitch - mm.relative.y * 0.010, -1.22, 1.22)
		_update_preview_camera()
		_request_preview_render()
		_preview_container.accept_event()


func _compute_preview_aabb(node: Node, parent_xform := Transform3D.IDENTITY) -> AABB:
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
		var sub := _compute_preview_aabb(ch, cur_xform)
		if sub.size != Vector3.ZERO:
			acc = acc.merge(sub) if has else sub
			has = true
	return acc if has else AABB(Vector3(-0.5, -0.5, -0.5), Vector3.ONE)
