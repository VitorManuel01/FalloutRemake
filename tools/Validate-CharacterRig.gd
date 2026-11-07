extends SceneTree
## Runtime import and CPU linear skinning: works with the headless dummy renderer.
## godot --headless --path WORK --script FILE -- MODEL.glb ...

const CLIPS = ["Attack_Spear_1", "Attack_Spear_Power", "Attack_Unarmed_1", "Attack_Unarmed_Power", "Combat_Spear_Idle", "Combat_Unarmed_Idle", "Death1", "Death2", "Dialogue_Idle", "Hit_React", "Idle", "RunForward", "WalkForward"]
var failures: Array[String] = []
var write_reports := true

func _initialize() -> void:
	call_deferred("run")

func check(ok: bool, message: String) -> void:
	if not ok:
		failures.append(message)
		push_error(message)

func collect(node: Node, kind: String, output: Array) -> void:
	if node.is_class(kind): output.append(node)
	for child in node.get_children(): collect(child, kind, output)

func run() -> void:
	var paths: Array[String] = []
	for argument in OS.get_cmdline_user_args():
		if argument == "--no-report": write_reports = false
		else: paths.append(argument)
	if paths.is_empty():
		check(false, "At least one GLB model path is required.")
	for path in paths:
		await validate(path)
	print("CHARACTER_RIG_VALIDATION_", "OK" if failures.is_empty() else "FAILED", " ", JSON.stringify(failures))
	quit(0 if failures.is_empty() else 1)

func validate(path: String) -> void:
	var failure_start := failures.size()
	var doc := GLTFDocument.new()
	var state := GLTFState.new()
	check(doc.append_from_file(path, state) == OK, path + ": glTF import")
	var scene := doc.generate_scene(state)
	check(scene != null, path + ": generate scene")
	if scene == null: return
	root.add_child(scene)
	var skeletons: Array = []; var players: Array = []; var meshes: Array = []
	collect(scene, "Skeleton3D", skeletons); collect(scene, "AnimationPlayer", players); collect(scene, "MeshInstance3D", meshes)
	check(skeletons.size() == 1 and players.size() == 1 and meshes.size() == 1, path + ": node hierarchy")
	if skeletons.size() != 1 or players.size() != 1 or meshes.size() != 1:
		scene.queue_free(); await process_frame; return
	var skeleton: Skeleton3D = skeletons[0]
	var player: AnimationPlayer = players[0]
	var instance: MeshInstance3D = meshes[0]
	check(skeleton.get_bone_count() == 143, path + ": 143 bones")
	check(instance.skin != null, path + ": Skin true")
	check(instance.get_node_or_null(instance.skeleton) == skeleton, path + ": mesh skeleton path")
	if instance.skin == null: return
	check(instance.skin.get_bind_count() == 143, path + ": 143 bind poses")
	var imported: Array = []
	for clip in player.get_animation_list():
		if clip != "RESET": imported.append(str(clip))
	check(imported.size() == 13, path + ": 13 animations")
	for clip in CLIPS: check(player.has_animation(clip), path + ": missing " + clip)
	var arrays: Array = instance.mesh.surface_get_arrays(0)
	var vertices: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var joints: PackedInt32Array = arrays[Mesh.ARRAY_BONES]
	var weights: PackedFloat32Array = arrays[Mesh.ARRAY_WEIGHTS]
	var indices: PackedInt32Array = arrays[Mesh.ARRAY_INDEX]
	check(indices.size()/3 >= 35000 and indices.size()/3 <= 60000, path + ": triangle budget")
	var influences: int = weights.size()/vertices.size()
	var bind_to_bone: Array[int] = []
	for b in instance.skin.get_bind_count():
		var name := instance.skin.get_bind_name(b)
		var bone := skeleton.find_bone(name) if name != &"" else instance.skin.get_bind_bone(b)
		check(bone >= 0, path + ": unresolved bind " + str(b))
		bind_to_bone.append(bone)
	var min_sum := 1.0; var max_sum := 1.0
	for v in vertices.size():
		var total := 0.0
		for k in influences:
			var w := weights[v*influences+k]
			check(is_finite(w) and w >= 0.0, path + ": invalid weight")
			total += w
		min_sum = minf(min_sum,total); max_sum = maxf(max_sum,total)
	check(min_sum > .9999 and max_sum < 1.0001, path + ": weight sums")
	var bind_rest_error := 0.0
	for b in bind_to_bone.size():
		var effective := skeleton.get_bone_global_rest(bind_to_bone[b]) * instance.skin.get_bind_pose(b)
		bind_rest_error=maxf(bind_rest_error,effective.origin.length())
		for axis in 3: bind_rest_error=maxf(bind_rest_error,(effective.basis[axis]-Basis.IDENTITY[axis]).length())
	check(bind_rest_error<.01,path + ": inverse binds disagree with skeleton rest")
	# Shared undirected edges avoid repeatedly checking each triangle three times.
	var edges: Array[Vector2i] = []; var seen := {}
	for tri in range(0,indices.size(),3):
		for k in 3:
			var a: int = indices[tri+k]; var b: int = indices[tri+(k+1)%3]
			var edge := Vector2i(mini(a,b),maxi(a,b))
			if not seen.has(edge): seen[edge]=true; edges.append(edge)
	var rest_lengths := PackedFloat32Array(); rest_lengths.resize(edges.size())
	for e in edges.size(): rest_lengths[e]=vertices[edges[e].x].distance_to(vertices[edges[e].y])
	var results := {}
	for clip in CLIPS:
		if not player.has_animation(clip): continue
		var animation := player.get_animation(clip)
		var samples := 61 if clip in ["Attack_Unarmed_1","Attack_Spear_1"] else 9
		var max_edge := 0.0; var max_ratio := 0.0; var max_radius := 0.0; var max_delta := 0.0
		var worst_edge := Vector2i.ZERO; var worst_time := 0.0
		var last := PackedVector3Array()
		player.play(clip)
		for sample in samples:
			player.seek(animation.length * sample / (samples-1),true)
			player.advance(0)
			skeleton.force_update_all_bone_transforms()
			var transforms: Array[Transform3D] = []
			for b in bind_to_bone.size(): transforms.append(skeleton.get_bone_global_pose(bind_to_bone[b]) * instance.skin.get_bind_pose(b))
			var posed := PackedVector3Array(); posed.resize(vertices.size())
			var center := skeleton.get_bone_global_pose(skeleton.find_bone("Pelvis")).origin
			for v in vertices.size():
				var point := Vector3.ZERO
				for k in influences:
					var at := v*influences+k
					if weights[at] > 0.0: point += (transforms[joints[at]] * vertices[v]) * weights[at]
				posed[v]=point
				check(point.is_finite(), path + ": nonfinite vertex in " + clip)
				max_radius=maxf(max_radius,point.distance_to(center))
				if not last.is_empty(): max_delta=maxf(max_delta,point.distance_to(last[v]))
			for e in edges.size():
				var length := posed[edges[e].x].distance_to(posed[edges[e].y])
				if length>max_edge:
					max_edge=length; worst_edge=edges[e]; worst_time=animation.length*sample/(samples-1)
				if rest_lengths[e]>.20: max_ratio=maxf(max_ratio,length/rest_lengths[e])
			last=posed
		results[clip]={"samples":samples,"length_seconds":animation.length,"max_edge":max_edge,"max_edge_ratio":max_ratio,"max_radius_from_pelvis":max_radius,"max_frame_displacement":max_delta}
		var debug_weights: Array = []
		for vertex in [worst_edge.x,worst_edge.y]:
			var w := {}
			for k in influences:
				var at: int=vertex*influences+k
				if weights[at]>0: w[skeleton.get_bone_name(bind_to_bone[joints[at]])]=weights[at]
			debug_weights.append(w)
		results[clip]["worst_edge"]={"vertices":[worst_edge.x,worst_edge.y],"rest":[str(vertices[worst_edge.x]),str(vertices[worst_edge.y])],"weights":debug_weights,"time_seconds":worst_time}
		check(max_radius<160 and max_edge<30 and max_ratio<12, path + ": uncontrolled vertices in " + clip + " " + JSON.stringify(results[clip]))
		print("CLIP_CHECK ", path.get_file(), " ", clip, " ", JSON.stringify(results[clip]))
	var report := {"file":path,"godot":Engine.get_version_info().string,"skin":instance.skin!=null,"bones":skeleton.get_bone_count(),"binds":instance.skin.get_bind_count(),"vertices":vertices.size(),"triangles":indices.size()/3,"weight_sum_min":min_sum,"weight_sum_max":max_sum,"bind_rest_max_error":bind_rest_error,"clips":results,"failures":failures.slice(failure_start)}
	if write_reports:
		var file := FileAccess.open(path+".godot-validation.json",FileAccess.WRITE)
		if file == null:
			check(false, path + ": cannot write validation report")
		else:
			file.store_string(JSON.stringify(report,"\t")); file.close()
	scene.queue_free(); await process_frame
