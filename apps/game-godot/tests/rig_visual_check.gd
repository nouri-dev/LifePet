extends Node2D
## Visual rig check (v0.3.1): renders each character at deterministic
## animation phases from the real Pet node and saves one PNG per
## sample, so duplicate-arm / torn-chest artifacts can be compared
## before/after a rig change. Run under a virtual display:
##   LIFEPET_RIG_OUT=/tmp/rig-before xvfb-run -a godot \
##     --path apps/game-godot res://tests/rig_visual_check.tscn
## Samples per character: idle, walk-a (max arm swing one way),
## walk-b (max the other way), work pose, jump apex.

const PetScript := preload("res://scripts/pet.gd")
const CHARACTERS := ["lux", "pixel", "bolt", "ember"]


func _ready() -> void:
	var out := OS.get_environment("LIFEPET_RIG_OUT")
	if out == "":
		out = "/tmp/rig-check"
	DirAccess.make_dir_recursive_absolute(out)
	for character in CHARACTERS:
		await _capture_character(character, out)
	print("LIFEPET_RIG_CHECK_DONE ", out)
	get_tree().quit()


func _capture_character(character: String, out: String) -> void:
	var pet: Node2D = PetScript.new()
	pet.scale = Vector2(2.6, 2.6)
	pet.position = Vector2(640 - 90 * 2.6, 660 - 200 * 2.6)
	add_child(pet)
	pet.set_process(false)
	pet.character_id = character
	pet.mood = "happy"
	# [name, walking, working, time, jump]
	var samples := [
		["idle", false, false, 0.60, false],
		["walk-a", true, false, PI / 18.0, false], # sin(9t)=1: max swing
		["walk-b", true, false, PI / 6.0, false], # sin(9t)=-1
		["work", false, true, 0.60, false],
		["jump", true, false, PI / 18.0, true],
	]
	for sample in samples:
		pet.walking = sample[1]
		pet.working = sample[2]
		pet._time = sample[3]
		pet._jump_t = 0.31 if sample[4] else -1.0
		# Settle springs deterministically at the sampled phase.
		for i in range(30):
			pet._process(1.0 / 60.0)
			pet._time = sample[3]
			if sample[4]:
				pet._jump_t = 0.31
		await RenderingServer.frame_post_draw
		var image := get_viewport().get_texture().get_image()
		image.save_png("%s/%s-%s.png" % [out, character, sample[0]])
	pet.queue_free()
	await get_tree().process_frame
