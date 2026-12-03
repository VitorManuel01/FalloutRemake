@tool
class_name FalloutOverrideSerializer
extends RefCounted

## Reads and writes Layer-2 authored overrides (overrides.json + FHD1 terrain height deltas)
## strictly conforming to src/Geometry/MapAuthoringOverrides.cs (schema_version = 1).

const _HexGrid := preload("res://addons/fallout_map_editor/hex_grid_helper.gd")

const SCHEMA_VERSION := 1
const POS_EPS := 0.001
const ROT_EPS := 0.05
const SCALE_EPS := 0.0005


static func authored_dir(map_name: String, elevation: int) -> String:
	return ProjectSettings.globalize_path("res://maps_authored").path_join("%s_e%d" % [map_name.to_lower(), elevation])


static func overrides_json_path(map_name: String, elevation: int) -> String:
	return authored_dir(map_name, elevation).path_join("overrides.json")


static func height_delta_path(map_name: String, elevation: int) -> String:
	return authored_dir(map_name, elevation).path_join("terrain_height_delta.fhd")


static func splat_png_path(map_name: String, elevation: int) -> String:
	return authored_dir(map_name, elevation).path_join("terrain_splat.png")


static func load_existing_document(map_name: String, elevation: int) -> Dictionary:
	var path := overrides_json_path(map_name, elevation)
	if not FileAccess.file_exists(path):
		return {}
	var text := FileAccess.get_file_as_string(path)
	if text.is_empty():
		return {}
	var parsed = JSON.parse_string(text)
	return parsed if typeof(parsed) == TYPE_DICTIONARY else {}


static func _round4(v: float) -> float:
	return snapped(v, 0.0001)


static func _vec3_to_arr(v: Vector3) -> Array:
	return [_round4(v.x), _round4(v.y), _round4(v.z)]


static func _vec3_differs(a: Vector3, b: Vector3, eps: float) -> bool:
	return absf(a.x - b.x) > eps or absf(a.y - b.y) > eps or absf(a.z - b.z) > eps


static func _rot_differs(a: Vector3, b: Vector3) -> bool:
	for i in range(3):
		var d := absf(fposmod(a[i] - b[i] + 180.0, 360.0) - 180.0)
		if d > ROT_EPS:
			return true
	return false


static func _safe_id(raw: String, fallback: String) -> String:
	var out := ""
	for i in range(raw.length()):
		var ch := raw[i]
		if (ch >= "a" and ch <= "z") or (ch >= "A" and ch <= "Z") or (ch >= "0" and ch <= "9") or ch == "_" or ch == "-":
			out += ch
		else:
			out += "_"
	out = out.strip_edges()
	if out.is_empty():
		return fallback
	return out.substr(0, min(64, out.length()))


static func _color_to_hex(c: Color) -> String:
	return "#%02x%02x%02x" % [int(round(c.r * 255.0)), int(round(c.g * 255.0)), int(round(c.b * 255.0))]


## Builds the clean diff document from an open MapEditorWorkScene and saves maps_authored/<map>_e<elev>/overrides.json.
static func save_scene_overrides(root: Node3D, hex_blocks_block: Array, hex_blocks_unblock: Array, sync_cave_voxel_blockers := true) -> Dictionary:
	if root == null or not root.has_meta("fo_editor_scene"):
		return {"ok": false, "error": "A cena aberta não é uma cena do Fallout Map Editor."}

	var map_name := String(root.get_meta("fo_map_name", ""))
	var map_id := int(root.get_meta("fo_map_id", 0))
	var elevation := int(root.get_meta("fo_elevation", 0))
	var origin_x := float(root.get_meta("fo_origin_x", 0.0))
	var origin_z := float(root.get_meta("fo_origin_z", 0.0))

	var existing := load_existing_document(map_name, elevation)
	var objects := {}
	if existing.has("objects") and typeof(existing["objects"]) == TYPE_DICTIONARY:
		# Preserve overrides for keys not present in this scene snapshot (e.g., different builder subset)
		for k in existing["objects"].keys():
			objects[k] = existing["objects"][k]

	# 1. Diff MapObjects and Dressing against their base transforms
	var seen_keys := {}
	for group_name in ["MapObjects", "Dressing"]:
		var grp := root.get_node_or_null(group_name)
		if grp == null:
			continue
		for child in grp.get_children():
			if not (child is Node3D) or not child.has_meta("fo_key"):
				continue
			var n3 := child as Node3D
			var key := String(n3.get_meta("fo_key"))
			seen_keys[key] = true

			var base_pos: Vector3 = n3.get_meta("fo_base_pos", Vector3.ZERO)
			var base_rot: Vector3 = n3.get_meta("fo_base_rot_deg", Vector3.ZERO)
			var base_scale: Vector3 = n3.get_meta("fo_base_scale", Vector3.ONE)
			var base_asset := String(n3.get_meta("fo_base_asset_path", ""))
			var cur_asset := String(n3.get_meta("fo_asset_path", base_asset))
			var base_solid := bool(n3.get_meta("fo_base_solid_blocker", false))
			var cur_solid := bool(n3.get_meta("fo_solid_blocker", base_solid))
			var cur_shrink := float(n3.get_meta("fo_blocker_shrink", 0.16))
			var cur_cutout := bool(n3.get_meta("fo_wall_cutout", false))
			var cur_shadow := bool(n3.get_meta("fo_cast_shadow", true))
			var hidden := not n3.visible

			var pos_changed := _vec3_differs(n3.position, base_pos, POS_EPS)
			var rot_changed := _rot_differs(n3.rotation_degrees, base_rot)
			var scale_changed := _vec3_differs(n3.scale, base_scale, SCALE_EPS)
			var asset_changed := cur_asset != base_asset and cur_asset.begins_with("res://")
			var solid_changed := cur_solid != base_solid

			if hidden or pos_changed or rot_changed or scale_changed or asset_changed or solid_changed:
				var entry := {
					"authored_by": "human",
					"hidden": hidden,
					"asset_path": cur_asset if asset_changed else null,
					"position": _vec3_to_arr(n3.position) if (pos_changed or asset_changed) else null,
					"rotation_deg": _vec3_to_arr(n3.rotation_degrees) if (rot_changed or asset_changed) else null,
					"scale": _vec3_to_arr(n3.scale) if (scale_changed or asset_changed) else null,
					"solid_blocker": cur_solid if solid_changed else null,
					"blocker_shrink": _round4(cur_shrink) if solid_changed else null,
					"wall_cutout": cur_cutout,
					"cast_shadow": cur_shadow
				}
				objects[key] = entry
			else:
				objects.erase(key)

	# 2. ExtraProps
	var extra_props := []
	var used_prop_ids := {}
	var extra_props_grp := root.get_node_or_null("ExtraProps")
	if extra_props_grp != null:
		var idx := 1
		for child in extra_props_grp.get_children():
			if not (child is Node3D) or not child.visible:
				continue
			var n3 := child as Node3D
			var asset_path := String(n3.get_meta("fo_asset_path", ""))
			if asset_path.is_empty() and n3.get_child_count() > 0:
				var first_ch := n3.get_child(0)
				if not first_ch.scene_file_path.is_empty():
					asset_path = first_ch.scene_file_path
			if asset_path.is_empty() or not asset_path.begins_with("res://"):
				continue
			var raw_id := String(n3.get_meta("fo_extra_id", n3.name))
			var clean_id := _safe_id(raw_id, "prop_%02d" % idx)
			while used_prop_ids.has(clean_id):
				idx += 1
				clean_id = "%s_%d" % [clean_id.substr(0, 56), idx]
			used_prop_ids[clean_id] = true
			n3.set_meta("fo_extra_id", clean_id)
			idx += 1

			extra_props.append({
				"id": clean_id,
				"authored_by": String(n3.get_meta("fo_authored_by", "human")),
				"label": String(n3.get_meta("fo_label", n3.name)),
				"asset_path": asset_path,
				"position": _vec3_to_arr(n3.position),
				"rotation_deg": _vec3_to_arr(n3.rotation_degrees),
				"scale": _vec3_to_arr(n3.scale),
				"solid_blocker": bool(n3.get_meta("fo_solid_blocker", true)),
				"blocker_shrink": _round4(float(n3.get_meta("fo_blocker_shrink", 0.16))),
				"wall_cutout": bool(n3.get_meta("fo_wall_cutout", false)),
				"cast_shadow": bool(n3.get_meta("fo_cast_shadow", true)),
				"layer": String(n3.get_meta("fo_layer", "scenery"))
			})

	# 3. ExtraLights
	var extra_lights := []
	var used_light_ids := {}
	var extra_lights_grp := root.get_node_or_null("ExtraLights")
	if extra_lights_grp != null:
		var lidx := 1
		for child in extra_lights_grp.get_children():
			if not (child is OmniLight3D) or not child.visible:
				continue
			var l := child as OmniLight3D
			var raw_id := String(l.get_meta("fo_extra_id", l.name))
			var clean_id := _safe_id(raw_id, "light_%02d" % lidx)
			while used_light_ids.has(clean_id):
				lidx += 1
				clean_id = "%s_%d" % [clean_id.substr(0, 56), lidx]
			used_light_ids[clean_id] = true
			l.set_meta("fo_extra_id", clean_id)
			lidx += 1

			extra_lights.append({
				"id": clean_id,
				"authored_by": String(l.get_meta("fo_authored_by", "human")),
				"position": _vec3_to_arr(l.position),
				"color": _color_to_hex(l.light_color),
				"energy": _round4(clampf(l.light_energy, 0.0, 32.0)),
				"range": _round4(clampf(l.omni_range, 0.1, 100.0)),
				"cast_shadow": l.shadow_enabled
			})

	# 4. Critters (hex-snapped overrides for existing .map critters)
	var critter_overrides := {}
	var critters_grp := root.get_node_or_null("Critters")
	if critters_grp != null:
		for child in critters_grp.get_children():
			if not (child is Node3D) or not child.has_meta("fo_key"):
				continue
			var n3 := child as Node3D
			var key := String(n3.get_meta("fo_key"))
			var base_hex := int(n3.get_meta("fo_base_hex", -1))
			var base_facing := int(n3.get_meta("fo_base_facing", 0))
			var cur_hex := _HexGrid.hex_at_local(n3.position.x, n3.position.z, origin_x, origin_z)
			if cur_hex < 0:
				cur_hex = base_hex
			var cur_facing := _HexGrid.yaw_to_hex_facing(n3.rotation.y)
			var hidden := not n3.visible

			if hidden or cur_hex != base_hex or cur_facing != base_facing:
				critter_overrides[key] = {
					"authored_by": "human",
					"spawn_hex": cur_hex if cur_hex != base_hex else null,
					"facing": cur_facing if cur_facing != base_facing else null,
					"hidden": hidden
				}

	# 5. Hex blocks
	var clean_block := []
	for h in hex_blocks_block:
		var hi := int(h)
		if _HexGrid.is_valid_hex(hi) and not clean_block.has(hi):
			clean_block.append(hi)
	clean_block.sort()
	var clean_unblock := []
	for h in hex_blocks_unblock:
		var hi := int(h)
		if _HexGrid.is_valid_hex(hi) and not clean_unblock.has(hi):
			clean_unblock.append(hi)
	clean_unblock.sort()

	var doc := {
		"schema_version": SCHEMA_VERSION,
		"map_name": map_name,
		"map_id": map_id,
		"elevation": elevation,
		"objects": objects,
		"extra_props": extra_props,
		"extra_lights": extra_lights,
		"critter_overrides": critter_overrides,
		"hex_blocks": {
			"block": clean_block,
			"unblock": clean_unblock
		},
		"sync_cave_voxel_blockers": sync_cave_voxel_blockers
	}

	var dir_path := authored_dir(map_name, elevation)
	DirAccess.make_dir_recursive_absolute(dir_path)
	var out_path := overrides_json_path(map_name, elevation)
	var f := FileAccess.open(out_path, FileAccess.WRITE)
	if f == null:
		return {"ok": false, "error": "Falha ao gravar %s" % out_path}
	f.store_string(JSON.stringify(doc, "  ") + "\n")
	f.close()

	return {
		"ok": true,
		"path": out_path,
		"objects": objects.size(),
		"extra_props": extra_props.size(),
		"extra_lights": extra_lights.size(),
		"critters": critter_overrides.size(),
		"hex_block": clean_block.size(),
		"hex_unblock": clean_unblock.size()
	}


## Binary FHD1 reader matching TerrainHeightDeltaGrid.FromBytes in C#.
static func load_height_delta_fhd(path: String) -> Dictionary:
	if not FileAccess.file_exists(path):
		return {}
	var f := FileAccess.open(path, FileAccess.READ)
	if f == null:
		return {}
	var magic := f.get_buffer(4).get_string_from_ascii()
	if magic != "FHD1":
		f.close()
		return {}
	var width := f.get_32()
	var height := f.get_32()
	var min_x := f.get_float()
	var min_z := f.get_float()
	var max_x := f.get_float()
	var max_z := f.get_float()
	var count := width * height
	var deltas := PackedFloat32Array()
	deltas.resize(count)
	for i in range(count):
		deltas[i] = f.get_float()
	f.close()
	return {
		"width": width,
		"height": height,
		"min_x": min_x,
		"min_z": min_z,
		"max_x": max_x,
		"max_z": max_z,
		"deltas": deltas
	}


## Binary FHD1 writer matching TerrainHeightDeltaGrid.ToBytes in C#.
static func save_height_delta_fhd(path: String, width: int, height: int, min_x: float, min_z: float, max_x: float, max_z: float, deltas: PackedFloat32Array) -> bool:
	var dir_path := path.get_base_dir()
	DirAccess.make_dir_recursive_absolute(dir_path)
	var f := FileAccess.open(path, FileAccess.WRITE)
	if f == null:
		return false
	f.store_buffer("FHD1".to_ascii_buffer())
	f.store_32(width)
	f.store_32(height)
	f.store_float(min_x)
	f.store_float(min_z)
	f.store_float(max_x)
	f.store_float(max_z)
	for i in range(deltas.size()):
		f.store_float(clampf(deltas[i], -50.0, 50.0))
	f.close()
	return true
