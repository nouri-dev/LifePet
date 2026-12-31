extends Node2D
## Visual rig check (v0.3.1, extended v0.3.2): renders each character
## at deterministic animation phases from the real Pet node and saves
## one PNG per sample, so duplicate-arm / torn-chest / detached-head
## artifacts can be compared before/after a rig change and hunted in
## every bad moment: both arm-swing extremes, direction flip, work,
## sleep, hungry, sick, critical, mischief, lock, back view (door),
## jump apex and landing, ambient pose. Run under a virtual display:
##   LIFEPET_RIG_OUT=/tmp/rig-before xvfb-run -a godot \
##     --path apps/game-godot res://tests/rig_visual_check.tscn
## LIFEPET_RIG_CHARS=pixel,ember limits the characters captured.
## LIFEPET_RIG_STATE=<json> injects a Core state dict (Lux ability
## fields) into pet.set_mood_from_state for ability proof shots.

const PetScript := preload("res://scripts/pet.gd")
const CHARACTERS := ["lux", "pixel", "bolt", "ember"]


func _ready() -> void:
	var out := OS.get_environment("LIFEPET_RIG_OUT")
	if out == "":
		out = "/tmp/rig-check"
	DirAccess.make_dir_recursive_absolute(out)
	var chars: Array = CHARACTERS
	var only := OS.get_environment("LIFEPET_RIG_CHARS")
	if only != "":
		chars = only.split(",")
	for character in chars:
		await _capture_character(str(character), out)
	print("LIFEPET_RIG_CHECK_DONE ", out)
	get_tree().quit()


func _samples() -> Array:
	# name, overrides applied to the pet before settling
	return [
		["idle", {}],
		["walk-a", {"walking": true, "time": PI / 18.0}],
		["walk-b", {"walking": true, "time": PI / 6.0}],
		["walk-flip", {"walking": true, "time": PI / 18.0, "facing": -1.0}],
		["work", {"working": true}],
		["sleep", {"mood": "sleepy"}],
		["hungry", {"mood": "hungry"}],
		["sick", {"mood": "sick"}],
		["critical", {"mood": "critical"}],
		["mischief", {"mischief": true, "time": 0.49}],
		["lock", {"locked": true}],
		["back", {"back_view": true, "time": PI / 18.0}],
		["jump-apex", {"walking": true, "time": PI / 18.0, "jump_t": 0.31}],
		["jump-land", {"walking": true, "time": PI / 6.0, "jump_t": 0.58}],
		["ambient", {"ambient_pose": "happy", "time": 0.26}],
		["blink", {"blink_timer": 0.10}],
		["blink-open", {"blink_timer": 1.0}],
		["blink-half", {"blink_timer": 0.018}],
		["blink-closed", {"blink_timer": 0.10}],
		["walk-1", {"walking": true, "time": 0.0}],
		["walk-2", {"walking": true, "time": PI / 36.0}],
		["walk-3", {"walking": true, "time": PI / 18.0}],
		["walk-4", {"walking": true, "time": PI / 12.0}],
		["walk-5", {"walking": true, "time": PI / 9.0}],
		["walk-6", {"walking": true, "time": 5.0 * PI / 36.0}],
		["jump-1", {"walking": true, "time": PI / 18.0, "jump_t": 0.10}],
		["jump-2", {"walking": true, "time": PI / 18.0, "jump_t": 0.31}],
		["jump-3", {"walking": true, "time": PI / 18.0, "jump_t": 0.50}],
	]


func _capture_character(character: String, out: String) -> void:
	var pet: Node2D = PetScript.new()
	pet.scale = Vector2(2.6, 2.6)
	pet.position = Vector2(640 - 90 * 2.6, 660 - 200 * 2.6)
	add_child(pet)
	pet.set_process(false)
	pet.character_id = character
	var state_json := OS.get_environment("LIFEPET_RIG_STATE")
	if state_json != "":
		var parsed: Variant = JSON.parse_string(state_json)
		if typeof(parsed) == TYPE_DICTIONARY:
			pet.set_mood_from_state(parsed)
			pet.character_id = character
	for sample in _samples():
		var o: Dictionary = sample[1]
		pet.mood = str(o.get("mood", "happy"))
		pet.walking = bool(o.get("walking", false))
		pet.working = bool(o.get("working", false))
		pet.mischief = bool(o.get("mischief", false))
		pet.locked = bool(o.get("locked", false))
		pet.back_view = bool(o.get("back_view", false))
		pet.ambient_pose = str(o.get("ambient_pose", ""))
		pet.facing = float(o.get("facing", 1.0))
		var t := float(o.get("time", 0.60))
		var jump_t := float(o.get("jump_t", -1.0))
		# Settle springs deterministically at the sampled phase.
		for i in range(30):
			pet._process(1.0 / 60.0)
			pet._time = t
			pet._jump_t = jump_t
			pet._blink_timer = float(o.get("blink_timer", 1.0))
		var wait := float(OS.get_environment("LIFEPET_RIG_WAIT"))
		if wait > 0.0:
			await get_tree().create_timer(wait).timeout
		await RenderingServer.frame_post_draw
		var image := get_viewport().get_texture().get_image()
		image.save_png("%s/%s-%s.png" % [out, character, sample[0]])
	pet.queue_free()
	await get_tree().process_frame
