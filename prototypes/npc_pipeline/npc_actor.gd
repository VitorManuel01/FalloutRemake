extends Node3D
## NPC humano reutilizável do pipeline Fallout 4 -> Godot (prova de conceito isolada; não integra o gameplay).
##
## - Modelo: GLB gerado por build_npc.py (malhas + Skeleton3D de 144 ossos, SEM animações).
## - Animações: AnimationLibrary compartilhadas por classe de arma ("Unarmed", "Spear", ...), geradas por
##   build_animation_libraries.gd. Nenhum clipe é duplicado por NPC.
## - Estados: AnimationTree com AnimationNodeStateMachine montada em código a partir das bibliotecas presentes.
## - Equipamento: a arma é um nó independente, preso a BoneAttachment3D (mão = osso Weapon, costas = osso Chest)
##   e troca de ponto de fixação nos eventos AttachHand/AttachBack das animações de equipar/guardar.

signal anim_event(name: String)

const FO4_UNIT_TO_METERS := 0.01428
const SKELETON_PATH := ^"HumanArmature/Skeleton3D"

var model: Node3D
var skeleton: Skeleton3D
var player: AnimationPlayer
var tree: AnimationTree
var playback: AnimationNodeStateMachinePlayback
var weapon: Node3D
var weapon_class := ""          ## classe da arma carregada ("Spear") ou "" se não houver
var armed := false
var apply_root_motion := true
var events_seen: Array[String] = []
var attach_jumps: Array = []
var weapon_length_units := 0.0
var auto_fidget := true            ## toca o gesto ocasional do idle armado (como o idle completo do FRM no FO2)
var fidget_interval := Vector2(6.0, 14.0)
var _idle_time := 0.0
var _next_fidget := 0.0
var _hand_slot: Node3D
var _back_slot: Node3D
var _machine := AnimationNodeStateMachine.new()

static func load_glb(path: String) -> Node3D:
	var doc := GLTFDocument.new()
	var state := GLTFState.new()
	if doc.append_from_file(path, state) != OK:
		return null
	return doc.generate_scene(state) as Node3D

## Monta o ator. `libraries`: {"Unarmed": AnimationLibrary, "Spear": AnimationLibrary}. `attachments`: bloco
## "attachments" do .animlib.json (matrizes locais da arma nos ossos Weapon e Chest).
func setup(model_scene: Node3D, libraries: Dictionary, attachments: Dictionary) -> bool:
	model = model_scene
	model.name = "Model"
	model.scale = Vector3.ONE * FO4_UNIT_TO_METERS
	add_child(model)
	skeleton = model.get_node_or_null(SKELETON_PATH) as Skeleton3D
	if skeleton == null:
		push_error("Skeleton3D não encontrado em %s" % SKELETON_PATH)
		return false
	for old in model.find_children("*", "AnimationPlayer", true, false):
		old.free()
	player = AnimationPlayer.new()
	player.name = "AnimationPlayer"
	model.add_child(player)
	for lib_name in libraries:
		player.add_animation_library(lib_name, libraries[lib_name])
	_hand_slot = _make_slot("Weapon", attachments.get("attach_hand", {}))
	_back_slot = _make_slot("Chest", attachments.get("attach_back", {}))
	_build_state_machine(libraries)
	tree = AnimationTree.new()
	tree.name = "AnimationTree"
	model.add_child(tree)
	tree.tree_root = _machine
	tree.anim_player = tree.get_path_to(player)
	tree.root_motion_track = NodePath("%s:Root" % SKELETON_PATH)
	tree.active = true
	playback = tree.get("parameters/playback")
	return true

## Verifica se uma biblioteca serve para este esqueleto: todo osso animado precisa existir no Skeleton3D.
func missing_bones(lib: AnimationLibrary) -> PackedStringArray:
	var missing := PackedStringArray()
	for clip in lib.get_animation_list():
		var anim := lib.get_animation(clip)
		for t in anim.get_track_count():
			if anim.track_get_type(t) == Animation.TYPE_METHOD:
				continue
			var bone := anim.track_get_path(t).get_concatenated_subnames()
			if skeleton.find_bone(bone) < 0 and not missing.has(bone):
				missing.append(bone)
	return missing

func give_weapon(visual: Node3D, klass: String, length_units := 0.0) -> void:
	weapon = visual
	weapon_length_units = length_units
	weapon_class = klass
	_back_slot.add_child(weapon)
	armed = false

func equip() -> void:
	if weapon != null and not armed:
		armed = true
		playback.travel("%s_Idle" % weapon_class)

func unequip() -> void:
	if armed:
		armed = false
		playback.travel("Unarmed_Idle")

func locomotion(mode: String) -> void:   ## "Idle", "Walk" ou "Run"
	playback.travel("%s_%s" % [weapon_class if armed else "Unarmed", mode])

func fidget() -> void:                ## gesto ocasional (mão à testa, FRM GA quadros 2–10)
	if armed and current_state() == "%s_Idle" % weapon_class and _machine.has_node("%s_Idle_Fidget" % weapon_class):
		playback.travel("%s_Idle_Fidget" % weapon_class)

func attack() -> void:
	playback.travel("Spear_Attack_Thrust" if armed else "Unarmed_Attack_Punch")

func current_state() -> String:
	return String(playback.get_current_node())

func weapon_slot() -> String:
	if weapon == null:
		return "none"
	return "hand" if weapon.get_parent() == _hand_slot else "back"

func _process(delta: float) -> void:
	if tree != null and auto_fidget and armed:
		if current_state() == "%s_Idle" % weapon_class:
			if _next_fidget <= 0.0:
				_next_fidget = randf_range(fidget_interval.x, fidget_interval.y)
			_idle_time += delta
			if _idle_time >= _next_fidget:
				_idle_time = 0.0
				_next_fidget = 0.0
				fidget()
		else:
			_idle_time = 0.0
	if tree != null and apply_root_motion:
		var motion := tree.get_root_motion_position() * FO4_UNIT_TO_METERS
		global_position += global_basis * motion

func _on_anim_event(event: String) -> void:
	events_seen.append(event)
	if weapon != null:
		var target: Node3D = _hand_slot if event == "AttachHand" else (_back_slot if event == "AttachBack" else null)
		if target != null and weapon.get_parent() != target:
			# salto visível na troca: distância entre cabo e ponta antes/depois de mudar o ponto de fixação
			var before := weapon.global_transform
			weapon.reparent(target, false)
			var after := weapon.global_transform
			var tip := Vector3(0, 0, weapon_length_units)
			attach_jumps.append({"event": event, "butt_m": (after.origin - before.origin).length(),
				"tip_m": (after * tip - before * tip).length()})
	anim_event.emit(event)

## Pegada: distância (m) da linha da haste até o ponto de empunhadura do FO4 (osso Weapon, dentro do punho) e
## até o centro dos dedos médios (palma fechada).
func grip_report() -> Dictionary:
	if weapon == null or weapon_slot() != "hand":
		return {}
	var o := weapon.global_transform.origin
	var axis := weapon.global_transform.basis.z.normalized()
	var weapon_pt := skeleton.global_transform * skeleton.get_bone_global_pose(skeleton.find_bone("Weapon")).origin
	var fingers := Vector3.ZERO
	var names := ["RArm_Finger22", "RArm_Finger32", "RArm_Finger42", "RArm_Finger52"]
	for n in names:
		fingers += skeleton.global_transform * skeleton.get_bone_global_pose(skeleton.find_bone(n)).origin
	fingers /= names.size()
	var dist := func(p: Vector3) -> float: return ((p - o) - axis * (p - o).dot(axis)).length()
	return {"weapon_bone_to_shaft_m": dist.call(weapon_pt), "fingers_to_shaft_m": dist.call(fingers)}

func _make_slot(bone: String, spec: Dictionary) -> Node3D:
	var attach := BoneAttachment3D.new()
	attach.name = "Attach_" + bone
	skeleton.add_child(attach)
	attach.bone_name = bone
	var slot := Node3D.new()
	slot.name = "Slot"
	attach.add_child(slot)
	var rows: Array = spec.get("local_matrix_rows", [])
	if rows.size() == 4:
		# linhas da matriz 4x4 (convenção do Blender, coluna = eixo); o glTF só troca o eixo global, não o do osso
		var x := Vector3(rows[0][0], rows[1][0], rows[2][0])
		var y := Vector3(rows[0][1], rows[1][1], rows[2][1])
		var z := Vector3(rows[0][2], rows[1][2], rows[2][2])
		slot.transform = Transform3D(Basis(x, y, z), Vector3(rows[0][3], rows[1][3], rows[2][3]))
	return slot

func _build_state_machine(libraries: Dictionary) -> void:
	for lib_name in libraries:
		for clip in (libraries[lib_name] as AnimationLibrary).get_animation_list():
			var node := AnimationNodeAnimation.new()
			node.animation = "%s/%s" % [lib_name, clip]
			_machine.add_node(clip, node)
	_link("Start", "Unarmed_Idle", 0.0, true)
	for set_name in ["Unarmed", "Spear"]:
		_both("%s_Idle" % set_name, "%s_Walk" % set_name, 0.25)
		_both("%s_Walk" % set_name, "%s_Run" % set_name, 0.2)
		_both("%s_Idle" % set_name, "%s_Run" % set_name, 0.25)
	_link("Unarmed_Idle", "Unarmed_Attack_Punch", 0.12)
	_link("Unarmed_Attack_Punch", "Unarmed_Idle", 0.2, true)
	_link("Unarmed_Idle", "Spear_Equip", 0.2)
	_link("Spear_Equip", "Spear_Idle", 0.15, true)
	_link("Spear_Idle", "Spear_Attack_Thrust", 0.1)
	_link("Spear_Attack_Thrust", "Spear_Idle", 0.15, true)
	_link("Spear_Idle", "Spear_Unequip", 0.15)
	_link("Spear_Idle", "Spear_Idle_Fidget", 0.2)
	_link("Spear_Idle_Fidget", "Spear_Idle", 0.25, true)
	_link("Spear_Unequip", "Unarmed_Idle", 0.2, true)

func _both(a: String, b: String, xfade: float) -> void:
	_link(a, b, xfade)
	_link(b, a, xfade)

func _link(a: String, b: String, xfade: float, at_end := false) -> void:
	if (a != "Start" and not _machine.has_node(a)) or not _machine.has_node(b):
		return
	var t := AnimationNodeStateMachineTransition.new()
	t.xfade_time = xfade
	if at_end:
		t.switch_mode = AnimationNodeStateMachineTransition.SWITCH_MODE_AT_END
		t.advance_mode = AnimationNodeStateMachineTransition.ADVANCE_MODE_AUTO
	_machine.add_transition(a, b, t)

## Ajusta um modelo de arma longa à convenção do pipeline: origem no CABO, haste em +Z, ponta em +Z, comprimento
## em unidades do Fallout 4. A linha central é a da HASTE (mediana das fatias finas), não o centro da caixa: fitas,
## amarrações e lâminas assimétricas deslocam a caixa e tiravam a haste do punho (5,5 un na lança do Sketchfab).
## Ponta: extremidade cujo terço tem o maior raio máximo (a lâmina). `tip_end` = "high"/"low" força o lado.
static func fit_long_weapon(source: Node3D, length_units: float, tip_end := "auto") -> Node3D:
	var points := PackedVector3Array()
	_collect(source, Transform3D.IDENTITY, points)
	var wrapper := Node3D.new()
	wrapper.name = "WeaponVisual"
	if points.is_empty():
		return wrapper
	var box := AABB(points[0], Vector3.ZERO)
	for p in points:
		box = box.expand(p)
	var axis := box.get_longest_axis_index()
	var prof := _profile(points, axis, box.position[axis], box.size[axis])
	var tip_high: bool = prof["rmax_high"] >= prof["rmax_low"] if tip_end == "auto" else tip_end == "high"
	var dir := Vector3.ZERO
	dir[axis] = 1.0 if tip_high else -1.0
	var butt: Vector3 = prof["center"]
	butt[axis] = box.position[axis] if tip_high else box.position[axis] + box.size[axis]
	var rot := Basis(Quaternion(dir, Vector3(0, 0, 1))) if not dir.is_equal_approx(Vector3(0, 0, 1)) else Basis.IDENTITY
	var s := length_units / box.size[axis]
	var pivot := Node3D.new()
	pivot.name = "Fit"
	pivot.transform = Transform3D(rot.scaled(Vector3.ONE * s), Vector3.ZERO) * Transform3D(Basis.IDENTITY, -butt)
	wrapper.add_child(pivot)
	pivot.add_child(source)
	var bbox_c := box.get_center()
	var off := Vector3(prof["center"]) - bbox_c
	off[axis] = 0.0
	wrapper.set_meta("fit", {"axis": axis, "extent": box.size[axis], "tip_high": tip_high, "scale": s,
		"centerline_vs_bbox_units": off.length() * s, "shaft_radius_units": float(prof["shaft_r"]) * s})
	return wrapper

## Desvio residual da linha central da haste em relação ao eixo +Z do invólucro (unidades do FO4): mede o
## encaixe no modelo REAL, depois de aplicado. Deve ser ~0.
static func shaft_residual(wrapper: Node3D) -> float:
	var points := PackedVector3Array()
	for child in wrapper.get_children():
		_collect(child, Transform3D.IDENTITY, points)   # _collect já aplica o transform de cada nó
	if points.is_empty():
		return INF
	var box := AABB(points[0], Vector3.ZERO)
	for p in points:
		box = box.expand(p)
	var prof := _profile(points, 2, box.position.z, box.size.z)
	var c: Vector3 = prof["center"]
	return Vector2(c.x, c.y).length()

static func _profile(points: PackedVector3Array, axis: int, lo: float, extent: float) -> Dictionary:
	var others := [0, 1, 2]
	others.erase(axis)
	var n := 40
	var bins := []
	for i in n:
		bins.append([])
	for p in points:
		bins[clampi(int((p[axis] - lo) / extent * n), 0, n - 1)].append(p)
	var rows := []
	for k in n:
		var b: Array = bins[k]
		if b.size() < 3:
			continue
		var c0 := _median(b.map(func(p): return p[others[0]]))
		var c1 := _median(b.map(func(p): return p[others[1]]))
		var dists: Array = b.map(func(p): return Vector2(p[others[0]] - c0, p[others[1]] - c1).length())
		rows.append({"t": (k + 0.5) / n, "c0": c0, "c1": c1, "r": _median(dists), "rmax": dists.max()})
	var med_r := _median(rows.map(func(r): return r["r"]))
	var thin := rows.filter(func(r): return r["r"] <= 1.6 * med_r)
	var center := Vector3.ZERO
	center[others[0]] = _median(thin.map(func(r): return r["c0"]))
	center[others[1]] = _median(thin.map(func(r): return r["c1"]))
	var low := rows.filter(func(r): return r["t"] < 0.33).map(func(r): return r["rmax"])
	var high := rows.filter(func(r): return r["t"] > 0.67).map(func(r): return r["rmax"])
	return {"center": center, "shaft_r": _median(thin.map(func(r): return r["r"])),
		"rmax_low": low.max() if not low.is_empty() else 0.0, "rmax_high": high.max() if not high.is_empty() else 0.0}

static func _median(values: Array) -> float:
	if values.is_empty():
		return 0.0
	var v := values.duplicate()
	v.sort()
	return float(v[v.size() / 2])
static func _collect(node: Node, xf: Transform3D, out: PackedVector3Array) -> void:
	var local := xf
	if node is Node3D:
		local = xf * (node as Node3D).transform
	if node is MeshInstance3D and (node as MeshInstance3D).mesh != null:
		for v in (node as MeshInstance3D).mesh.get_faces():
			out.append(local * v)
	for child in node.get_children():
		_collect(child, local, out)
