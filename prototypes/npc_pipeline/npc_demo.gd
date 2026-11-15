extends Node3D
## Cena isolada de validação do pipeline de NPCs (não usa nem altera os sistemas do remake).
##
## Executa a sequência pedida para o Cameron e VERIFICA cada passo numericamente:
##   1 parado desarmado · 2 andando desarmado · 3 equipando a lança · 4 parado com a lança (pose do FO2: cabo no
##   chão, ponta para cima) · 5 andando com a lança · 6 estocada · 7 guardando a lança · 8 de volta ao desarmado.
##
## Argumentos (após `--`):
##   --npc-demo-config <json>   caminhos do modelo, bibliotecas e arma (padrão: res://prototypes/npc_pipeline/npc_demo_config.json)
##   --capture <pasta>          grava um PNG por passo (exige janela; use o lançador de desktop isolado)
##   --quit-after               encerra ao terminar (código 0 = todos os passos aprovados)

const NpcActor := preload("res://prototypes/npc_pipeline/npc_actor.gd")
const DEFAULT_CONFIG := "res://prototypes/npc_pipeline/npc_demo_config.json"

var actor: NpcActor
var label: Label
var camera: Camera3D
var capture_dir := ""
var failures: Array[String] = []
var spear_length_m := 0.0

func _ready() -> void:
	var args := OS.get_cmdline_user_args()
	capture_dir = _arg(args, "--capture", "")
	var cfg: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(_arg(args, "--npc-demo-config", DEFAULT_CONFIG)))
	_build_stage()
	var ok := _spawn(cfg)
	if ok:
		await _run_sequence()
	else:
		failures.append("setup")
	print("NPC_DEMO_OK" if failures.is_empty() else "NPC_DEMO_FAILED %s" % ", ".join(failures))
	if args.has("--quit-after"):
		get_tree().quit(0 if failures.is_empty() else 1)

func _spawn(cfg: Dictionary) -> bool:
	var libraries := {}
	var attachments := {}
	for lib_name in cfg["libraries"]:
		var lib: AnimationLibrary = load(cfg["libraries"][lib_name])
		if lib == null:
			push_error("biblioteca ausente: %s" % cfg["libraries"][lib_name])
			return false
		libraries[lib_name] = lib
		var meta_path: String = String(cfg["libraries"][lib_name]).get_basename() + ".animlib.json"
		var meta: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(meta_path))
		if not (meta.get("attachments", {}) as Dictionary).is_empty():
			attachments = meta["attachments"]
	var model := NpcActor.load_glb(ProjectSettings.globalize_path(cfg["model"]))
	if model == null:
		push_error("modelo ausente: %s" % cfg["model"])
		return false
	actor = NpcActor.new()
	actor.name = cfg.get("id", "Npc")
	add_child(actor)
	if not actor.setup(model, libraries, attachments):
		return false
	for lib_name in libraries:
		var missing := actor.missing_bones(libraries[lib_name])
		print("NPC_DEMO_LIBRARY %s clips=%d missing_bones=%d" % [lib_name, libraries[lib_name].get_animation_list().size(), missing.size()])
		_check("biblioteca %s compatível com o esqueleto" % lib_name, missing.is_empty())
	var spear_src := NpcActor.load_glb(ProjectSettings.globalize_path(cfg["weapon"]["model"]))
	_check("modelo da lança carregado", spear_src != null)
	if spear_src == null:
		return false
	var length_units: float = attachments["spear"]["length"]
	spear_length_m = length_units * NpcActor.FO4_UNIT_TO_METERS
	var spear := NpcActor.fit_long_weapon(spear_src, length_units, cfg["weapon"].get("tip_end", "auto"))
	print("NPC_DEMO_WEAPON_FIT %s" % spear.get_meta("fit"))
	var residual := NpcActor.shaft_residual(spear)
	print("NPC_DEMO_WEAPON_SHAFT_RESIDUAL %.4f un" % residual)
	_check("haste do modelo real centrada no eixo da lança (< 0,3 un)", residual < 0.3)
	actor.auto_fidget = false   # a demonstração dispara o gesto no momento certo, para ser determinística
	actor.give_weapon(spear, cfg["weapon"]["class"], length_units)
	# expressões faciais: as shape keys do FaceGen (fonemas/expressões do .tri do FO4) chegam como blend shapes
	var face_shapes := 0
	var jaw_ok := false
	for mesh_node in actor.model.find_children("*", "MeshInstance3D", true, false):
		var mi := mesh_node as MeshInstance3D
		if mi.get_blend_shape_count() > face_shapes:
			face_shapes = mi.get_blend_shape_count()
			var jaw := mi.find_blend_shape_by_name("JawOpen")
			if jaw >= 0:
				mi.set_blend_shape_value(jaw, 1.0)
				jaw_ok = is_equal_approx(mi.get_blend_shape_value(jaw), 1.0)
				mi.set_blend_shape_value(jaw, 0.0)
	print("NPC_DEMO_FACE blend_shapes=%d jaw_open_controllable=%s" % [face_shapes, jaw_ok])
	_check("expressões faciais disponíveis como blend shapes", face_shapes > 0 and jaw_ok)
	print("NPC_DEMO_SETUP bones=%d meshes=%d states=%s" % [actor.skeleton.get_bone_count(),
		actor.model.find_children("*", "MeshInstance3D", true, false).size(), actor.current_state()])
	return true

func _run_sequence() -> void:
	await _wait(0.6)
	# 1. parado e desarmado
	await _step(1, "Parado, desarmado (lança guardada nas costas)", 1.2)
	_check("1 estado Unarmed_Idle", actor.current_state() == "Unarmed_Idle")
	_check("1 lança nas costas", actor.weapon_slot() == "back")
	await _shot(1)
	# 2. caminhando desarmado
	var start := actor.global_position
	actor.locomotion("Walk")
	await _step(2, "Caminhando desarmado (root motion do Fallout 4)", 1.6)
	_check("2 estado Unarmed_Walk", actor.current_state() == "Unarmed_Walk")
	_check("2 deslocou > 0,8 m", actor.global_position.distance_to(start) > 0.8)
	await _shot(2)
	actor.locomotion("Idle")
	await _wait(0.6)
	# 3. equipando a lança
	actor.events_seen.clear()
	actor.equip()
	await _step(3, "Equipando a lança (FRM GC: saca por cima do ombro direito)", 0.75)
	_check("3 estado Spear_Equip", actor.current_state() == "Spear_Equip")
	_check("3 evento AttachHand", actor.events_seen.has("AttachHand"))
	_check("3 lança na mão", actor.weapon_slot() == "hand")
	_attach_check("3 troca costas→mão", "AttachHand")
	_grip_check(3)
	await _shot(3)
	await _wait(1.3)
	# 4. parado com a lança: pose do FO2 (cabo no chão ao lado do pé direito, ponta para cima)
	await _step(4, "Parado com a lança (FRM GA: cabo no chão, ponta para cima)", 0.8)
	var butt := actor.weapon.global_position
	var tip := actor.weapon.global_transform * Vector3(0, 0, spear_length_m / NpcActor.FO4_UNIT_TO_METERS)
	var dir := (tip - butt).normalized()
	print("NPC_DEMO_SPEAR_IDLE butt=%s tip=%s tilt_deg=%.1f" % [butt, tip, rad_to_deg(acos(clampf(dir.y, -1, 1)))])
	_check("4 estado Spear_Idle", actor.current_state() == "Spear_Idle")
	_check("4 cabo no chão (|y| < 6 cm)", absf(butt.y - actor.global_position.y) < 0.06)
	_check("4 ponta acima da cabeça (> 1,9 m)", tip.y - actor.global_position.y > 1.9)
	_check("4 inclinação 3–20 graus", dir.y > cos(deg_to_rad(20)) and dir.y < cos(deg_to_rad(3)))
	_grip_check(4)
	await _shot(4)
	# 4b. gesto ocasional do idle armado (FRM GA quadros 2–10: mão esquerda à testa)
	actor.fidget()
	await _wait(0.8)
	var head := actor.skeleton.global_transform * actor.skeleton.get_bone_global_pose(actor.skeleton.find_bone("Head")).origin
	var lhand := actor.skeleton.global_transform * actor.skeleton.get_bone_global_pose(actor.skeleton.find_bone("LArm_Hand")).origin
	print("NPC_DEMO_FIDGET state=%s mão_esq_cabeça=%.3f m" % [actor.current_state(), lhand.distance_to(head)])
	_check("4b gesto Spear_Idle_Fidget em curso", actor.current_state() == "Spear_Idle_Fidget")
	# o osso Head fica na base do crânio; o punho na têmpora esquerda fica, pelo projeto, a ~18 un (26 cm) dele
	_check("4b mão esquerda à altura da testa (acima do osso da cabeça e a < 30 cm dele)",
		lhand.y - head.y > 0.05 and lhand.distance_to(head) < 0.30)
	await _shot(40)
	await _wait(1.2)
	_check("4b gesto voltou a Spear_Idle", actor.current_state() == "Spear_Idle")
	# 5. caminhando com a lança
	start = actor.global_position
	actor.locomotion("Walk")
	await _step(5, "Caminhando com a lança (FRM GB: lança horizontal na altura do quadril)", 1.6)
	tip = actor.weapon.global_transform * Vector3(0, 0, spear_length_m / NpcActor.FO4_UNIT_TO_METERS)
	dir = (tip - actor.weapon.global_position).normalized()
	_check("5 estado Spear_Walk", actor.current_state() == "Spear_Walk")
	_check("5 deslocou > 0,8 m", actor.global_position.distance_to(start) > 0.8)
	_check("5 lança quase horizontal", absf(dir.y) < 0.35)
	_check("5 ponta para a frente", dir.dot(actor.global_basis.z) > 0.8 or dir.dot(-actor.global_basis.z) > 0.8)
	_grip_check(5)
	await _shot(5)
	actor.locomotion("Idle")
	await _wait(0.8)
	# 6. estocada
	actor.events_seen.clear()
	actor.attack()
	await _step(6, "Estocada (FRM GF: impacto a 0,3 s)", 0.42)
	_check("6 estado Spear_Attack_Thrust", actor.current_state() == "Spear_Attack_Thrust")
	_check("6 evento HitFrame", actor.events_seen.has("HitFrame"))
	_grip_check(6)
	await _shot(6)
	await _wait(1.0)
	_check("6 voltou a Spear_Idle", actor.current_state() == "Spear_Idle")
	# 7. guardando a lança
	actor.events_seen.clear()
	actor.unequip()
	await _step(7, "Guardando a lança (FRM GD)", 0.55)
	_check("7 estado Spear_Unequip", actor.current_state() == "Spear_Unequip")
	await _shot(7)
	await _wait(1.2)
	_check("7 evento AttachBack", actor.events_seen.has("AttachBack"))
	_check("7 lança nas costas", actor.weapon_slot() == "back")
	_attach_check("7 troca mão→costas", "AttachBack")
	# 8. de volta à postura desarmada
	await _step(8, "De volta à postura desarmada", 0.8)
	_check("8 estado Unarmed_Idle", actor.current_state() == "Unarmed_Idle")
	await _shot(8)

func _grip_check(step: int) -> void:
	var g := actor.grip_report()
	if g.is_empty():
		_check("%d lança na mão para medir a pegada" % step, false)
		return
	print("NPC_DEMO_GRIP_%d weapon_bone_to_shaft=%.4f m fingers_to_shaft=%.4f m" % [step, g["weapon_bone_to_shaft_m"], g["fingers_to_shaft_m"]])
	_check("%d haste passa pelo ponto de empunhadura (< 1 cm)" % step, g["weapon_bone_to_shaft_m"] < 0.01)
	_check("%d haste dentro do punho fechado (< 5 cm dos dedos)" % step, g["fingers_to_shaft_m"] < 0.05)

func _attach_check(what: String, event: String) -> void:
	var hits := actor.attach_jumps.filter(func(j): return j["event"] == event)
	if hits.is_empty():
		_check(what + " registrada", false)
		return
	var j: Dictionary = hits.back()
	print("NPC_DEMO_ATTACH_JUMP %s butt=%.4f m tip=%.4f m" % [event, j["butt_m"], j["tip_m"]])
	_check(what + " sem salto (< 2 cm no cabo e na ponta)", j["butt_m"] < 0.02 and j["tip_m"] < 0.02)

func _step(index: int, text: String, seconds: float) -> void:
	label.text = "%d/8 — %s" % [index, text]
	await _wait(seconds)
	print("NPC_DEMO_STEP_%d state=%s slot=%s pos=%s" % [index, actor.current_state(), actor.weapon_slot(), actor.global_position])

func _check(what: String, passed: bool) -> void:
	print("NPC_DEMO_CHECK %s: %s" % [what, "OK" if passed else "FALHOU"])
	if not passed:
		failures.append(what)

func _wait(seconds: float) -> void:
	await get_tree().create_timer(seconds).timeout

func _shot(index: int) -> void:
	camera.global_position = actor.global_position + actor.global_basis * Vector3(-1.9, 1.35, -3.3)  # o modelo olha para -Z
	camera.look_at(actor.global_position + Vector3(0, 1.05, 0))
	if capture_dir.is_empty() or DisplayServer.get_name() == "headless":
		return
	await RenderingServer.frame_post_draw
	DirAccess.make_dir_recursive_absolute(capture_dir)
	get_viewport().get_texture().get_image().save_png(capture_dir.path_join("npc_demo_step_%d.png" % index))
	if index == 40:
		var head_pt := actor.skeleton.global_transform * actor.skeleton.get_bone_global_pose(actor.skeleton.find_bone("Head")).origin
		camera.global_position = head_pt + actor.global_basis * Vector3(0.35, 0.05, -0.75)
		camera.look_at(head_pt)
		await RenderingServer.frame_post_draw
		get_viewport().get_texture().get_image().save_png(capture_dir.path_join("npc_demo_step_4b_fidget_face.png"))
	if index in [3, 4, 5, 6, 7]:
		# close da mão direita (lado direito-frontal do personagem, que olha para -Z)
		var hand := actor.skeleton.global_transform * actor.skeleton.get_bone_global_pose(actor.skeleton.find_bone("RArm_Hand")).origin
		camera.global_position = hand + actor.global_basis * Vector3(0.55, 0.18, -0.62)
		camera.look_at(hand)
		await RenderingServer.frame_post_draw
		get_viewport().get_texture().get_image().save_png(capture_dir.path_join("npc_demo_step_%d_hand.png" % index))

func _build_stage() -> void:
	var env := WorldEnvironment.new()
	env.environment = Environment.new()
	env.environment.background_mode = Environment.BG_COLOR
	env.environment.background_color = Color(0.36, 0.40, 0.46)
	env.environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.environment.ambient_light_color = Color(0.75, 0.78, 0.85)
	env.environment.ambient_light_energy = 0.7
	add_child(env)
	var sun := DirectionalLight3D.new()
	sun.rotation_degrees = Vector3(-48, 35, 0)
	sun.shadow_enabled = true
	add_child(sun)
	var floor_mesh := MeshInstance3D.new()
	var plane := PlaneMesh.new()
	plane.size = Vector2(40, 40)
	floor_mesh.mesh = plane
	var mat := StandardMaterial3D.new()
	mat.albedo_color = Color(0.52, 0.47, 0.40)
	floor_mesh.material_override = mat
	add_child(floor_mesh)
	camera = Camera3D.new()
	camera.fov = 38
	add_child(camera)
	camera.global_position = Vector3(1.9, 1.35, 3.1)
	camera.look_at(Vector3(0, 1.05, 0))
	camera.current = true
	var layer := CanvasLayer.new()
	add_child(layer)
	label = Label.new()
	label.position = Vector2(24, 18)
	label.add_theme_font_size_override("font_size", 26)
	layer.add_child(label)

func _arg(args: PackedStringArray, key: String, fallback: String) -> String:
	var i := args.find(key)
	return args[i + 1] if i >= 0 and i + 1 < args.size() else fallback
