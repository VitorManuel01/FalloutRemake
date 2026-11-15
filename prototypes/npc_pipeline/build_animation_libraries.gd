extends SceneTree
## Converte os GLBs de biblioteca de animação (exportados por export_animation_library.py) em recursos
## AnimationLibrary (.res) compartilháveis por todos os NPCs humanos com o mesmo esqueleto.
##
## Uso (headless):
##   godot --headless --path <projeto> --script res://prototypes/npc_pipeline/build_animation_libraries.gd -- \
##         --src <pasta com Human_*.glb e Human_*.animlib.json> [--out res://Assets/Characters/NpcPipeline/libraries]
##
## Para cada clipe: aplica loop conforme o .animlib.json e grava os eventos (AttachHand, AttachBack, HitFrame...)
## numa trilha de método que chama `_on_anim_event(nome)` no nó pai do modelo (o NpcActor).

const EVENT_TARGET := ^".."

func _init() -> void:
	var args := OS.get_cmdline_user_args()
	var src := _arg(args, "--src", "")
	var out := _arg(args, "--out", "res://Assets/Characters/NpcPipeline/libraries")
	if src.is_empty():
		push_error("--src ausente")
		quit(2)
		return
	DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(out))
	var ok := true
	for file in DirAccess.get_files_at(src):
		if not file.ends_with(".animlib.json"):
			continue
		var meta: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(src.path_join(file)))
		var lib := _build(src.path_join(meta["glb"]), meta)
		if lib == null:
			ok = false
			continue
		var path := out.path_join("human_%s.res" % String(meta["library"]).to_lower())
		var err := ResourceSaver.save(lib, path)
		var meta_out := FileAccess.open(out.path_join("human_%s.animlib.json" % String(meta["library"]).to_lower()), FileAccess.WRITE)
		meta_out.store_string(JSON.stringify(meta, "  "))
		meta_out.close()
		print("ANIMLIB_SAVED %s clips=%d err=%d" % [path, lib.get_animation_list().size(), err])
		ok = ok and err == OK
	print("ANIMLIB_BUILD_OK" if ok else "ANIMLIB_BUILD_FAILED")
	quit(0 if ok else 1)

func _build(glb: String, meta: Dictionary) -> AnimationLibrary:
	var doc := GLTFDocument.new()
	var state := GLTFState.new()
	if doc.append_from_file(glb, state) != OK:
		push_error("falha ao ler " + glb)
		return null
	var scene := doc.generate_scene(state)
	var player: AnimationPlayer = scene.find_children("*", "AnimationPlayer", true, false).front()
	var skeleton: Skeleton3D = scene.find_children("*", "Skeleton3D", true, false).front()
	var lib := AnimationLibrary.new()
	var clips: Dictionary = meta["clips"]
	for clip_name in clips:
		if not player.has_animation(clip_name):
			push_error("clipe ausente no GLB: " + clip_name)
			scene.free()
			return null
		var anim: Animation = player.get_animation(clip_name).duplicate(true)
		var info: Dictionary = clips[clip_name]
		anim.loop_mode = Animation.LOOP_LINEAR if info["loop"] else Animation.LOOP_NONE
		var events: Array = info.get("events", [])
		var wanted := events.filter(func(e): return String(e["name"]) in ["AttachHand", "AttachBack", "HitFrame", "preHitFrame", "attackStop"])
		if not wanted.is_empty():
			var track := anim.add_track(Animation.TYPE_METHOD)
			anim.track_set_path(track, EVENT_TARGET)
			for e in wanted:
				anim.track_insert_key(track, minf(float(e["time_sec"]), anim.length), {"method": &"_on_anim_event", "args": [String(e["name"])]})
		lib.add_animation(clip_name, anim)
	print("ANIMLIB_SOURCE %s bones=%d skeleton_path=%s first_track=%s" % [glb.get_file(), skeleton.get_bone_count(),
		scene.get_path_to(skeleton), lib.get_animation(lib.get_animation_list()[0]).track_get_path(0)])
	scene.free()
	return lib

func _arg(args: PackedStringArray, key: String, fallback: String) -> String:
	var i := args.find(key)
	return args[i + 1] if i >= 0 and i + 1 < args.size() else fallback
