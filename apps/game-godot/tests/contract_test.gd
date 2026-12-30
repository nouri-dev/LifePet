extends SceneTree

## Headless contract test: Godot appends intents and displays the
## brain's result; it computes NO pet rules.
## Run: godot --headless --path apps/game-godot \
##        --script res://tests/contract_test.gd
## Prints LIFEPET_CONTRACT_TEST_PASS and exits 0 on success.

const StateStoreScript := preload("res://scripts/state_store.gd")

var _failures := 0


func _check(condition: bool, label: String) -> void:
	if condition:
		print("PASS ", label)
	else:
		_failures += 1
		printerr("FAIL ", label)


func _init() -> void:
	var dir := OS.get_user_data_dir().path_join("lifepet-contract-test")
	DirAccess.make_dir_recursive_absolute(dir)
	var state_path := dir.path_join("state.json")
	var intents_path := dir.path_join("intents.jsonl")
	for p in [state_path, intents_path]:
		if FileAccess.file_exists(p):
			DirAccess.remove_absolute(p)

	# A state file as the brain would write it: pet outside, sulking.
	# The shell must not decide anything from these numbers.
	var state_file := FileAccess.open(state_path, FileAccess.WRITE)
	state_file.store_string(JSON.stringify({
		"State": {"Name": "Pixel", "Health": 80, "Hunger": 95,
			"Happiness": 5, "Energy": 10, "Level": 1,
			"Location": "OutsideDesktop"},
		"Settings": {"Language": "en"},
	}))
	state_file.close()
	OS.set_environment("LIFEPET_STATE", state_path)

	var store: RefCounted = StateStoreScript.new()
	_check(store.loaded, "state loaded")
	_check(store.location() == "OutsideDesktop", "location read")
	_check(not store.has_method("whistle_home_outcome"),
		"no mirrored whistle rule in shell")
	_check(not store.has_method("set_location"),
		"shell cannot write location directly")

	# Whistle button equivalent: append an intent, nothing else changes.
	var id: String = store.append_intent("whistle_home")
	_check(id != "", "intent id returned")
	_check(store.location() == "OutsideDesktop",
		"appending intent does not move the pet")
	var lines := FileAccess.get_file_as_string(intents_path).strip_edges().split("\n")
	_check(lines.size() == 1, "one intent line written")
	var intent: Variant = JSON.parse_string(lines[0])
	_check(typeof(intent) == TYPE_DICTIONARY, "intent line is JSON object")
	if typeof(intent) == TYPE_DICTIONARY:
		_check(int(intent.get("schemaVersion", 0)) == 1, "schemaVersion 1")
		_check(str(intent.get("id", "")) == id, "intent id matches")
		_check(str(intent.get("type", "")) == "whistle_home", "intent type")
		_check(str(intent.get("timestamp", "")) != "", "intent timestamp")

	# Second intent appends, ids stay unique.
	var id2: String = store.append_intent("send_outside")
	_check(id2 != "" and id2 != id, "second intent unique id")
	lines = FileAccess.get_file_as_string(intents_path).strip_edges().split("\n")
	_check(lines.size() == 2, "intents append, never overwrite")

	# Character picker equivalent: select_character intent carries the
	# pack id as payload; the shell does not switch anything itself.
	var id3: String = store.append_intent("select_character", {"characterId": "lux"})
	_check(id3 != "" and id3 != id and id3 != id2, "third intent unique id")
	lines = FileAccess.get_file_as_string(intents_path).strip_edges().split("\n")
	_check(lines.size() == 3, "select_character appends")
	var select_intent: Variant = JSON.parse_string(lines[2])
	_check(typeof(select_intent) == TYPE_DICTIONARY, "select intent is JSON object")
	if typeof(select_intent) == TYPE_DICTIONARY:
		_check(str(select_intent.get("type", "")) == "select_character",
			"select intent type")
		_check(str(select_intent.get("characterId", "")) == "lux",
			"select intent carries characterId")
	_check(store.character_id() == "pixel",
		"appending select intent does not switch character locally")
	_check(not store.has_method("set_character"),
		"shell cannot write character directly")

	# The brain answers (refused: sulking) by writing LastIntentResult;
	# the shell only reads and would display the reason key.
	var data: Dictionary = JSON.parse_string(
		FileAccess.get_file_as_string(state_path))
	data["LastIntentResult"] = {
		"IntentId": id, "Type": "whistle_home", "Accepted": false,
		"ReasonKey": "game.whistle.refusesMood",
		"Location": "OutsideDesktop",
		"ProcessedAt": "2026-12-30T18:00:00+03:30",
	}
	var out := FileAccess.open(state_path, FileAccess.WRITE)
	out.store_string(JSON.stringify(data))
	out.close()

	store.reload()
	var result: Dictionary = store.last_intent_result()
	_check(str(result.get("IntentId", "")) == id, "result id read back")
	_check(not bool(result.get("Accepted", true)), "refusal read back")
	_check(str(result.get("ReasonKey", "")) == "game.whistle.refusesMood",
		"reason key read back for display")

	# Shop/playground intents (v0.1.0): payloads only; the shell does
	# not touch coins, inventory or stats itself.
	var before_coins := int(store.state().get("Coins", 0))
	var buy_id: String = store.append_intent("buy_item", {"itemId": "apple"})
	var use_id: String = store.append_intent("use_item", {"itemId": "apple"})
	var play_id: String = store.append_intent("play", {"activityId": "swing"})
	_check(buy_id != "" and use_id != "" and play_id != "",
		"shop/play intents appended")
	lines = FileAccess.get_file_as_string(intents_path).strip_edges().split("\n")
	_check(lines.size() == 6, "buy/use/play append, never overwrite")
	var buy_intent: Variant = JSON.parse_string(lines[3])
	_check(typeof(buy_intent) == TYPE_DICTIONARY
		and str(buy_intent.get("type", "")) == "buy_item"
		and str(buy_intent.get("itemId", "")) == "apple",
		"buy intent carries itemId")
	var play_intent: Variant = JSON.parse_string(lines[5])
	_check(typeof(play_intent) == TYPE_DICTIONARY
		and str(play_intent.get("activityId", "")) == "swing",
		"play intent carries activityId")
	_check(int(store.state().get("Coins", 0)) == before_coins,
		"appending buy intent does not change coins locally")
	_check(not store.has_method("buy_item")
		and not store.has_method("spend_coins"),
		"shell has no economy rule methods")
	var main_source := FileAccess.get_file_as_string("res://scripts/main.gd")
	_check(main_source.contains("\"buy_item\"")
		and main_source.contains("\"play\""),
		"main.gd sends shop/play intents")

	# Lux textures must load without the editor import cache (fresh
	# clone, direct run): pet.gd reads PNGs from disk, never load().
	var pet_source := FileAccess.get_file_as_string("res://scripts/pet.gd")
	_check(not pet_source.contains("load(\"res://assets"),
		"pet.gd never load()s imported textures")
	var pet_script: GDScript = load("res://scripts/pet.gd")
	_check(pet_script.lux_texture("rig/head.png") != null,
		"rig texture loads without import cache")
	_check(pet_script.lux_texture("back.png") != null,
		"back texture loads without import cache")
	_check(pet_script.lux_texture("rig/no-such-layer.png") == null,
		"missing texture degrades to null, no crash")

	# Themed homes + ambient life (v0.2.0): four distinct homes,
	# ambient spots are display-only (no rule methods appear).
	for theme_func in ["_draw_lux_home", "_draw_pixel_home",
			"_draw_bolt_home", "_draw_ember_home"]:
		_check(main_source.contains(theme_func),
			"themed home exists: " + theme_func)
	_check(main_source.contains("AMBIENT_SPOTS")
		and main_source.contains("ambient.lux.reading"),
		"ambient home spots defined")
	_check(not main_source.contains("func _apply_ambient_effect"),
		"ambient activity computes no rules")
	_check(main_source.contains("_home_texture")
		and main_source.contains("assets/homes/%s-home.png"),
		"painted home backgrounds load from disk")
	_check(main_source.contains("_draw_home_props")
		and main_source.contains("assets/props/%s.png"),
		"Blender virtual-pen props layer into every home")
	for home_file in ["lux-home.png", "pixel-home.png",
			"bolt-home.png", "ember-home.png"]:
		_check(FileAccess.file_exists(
			"res://assets/homes/" + home_file),
			"painted home file exists: " + home_file)
	for prop_file in ["lux-skull.png", "lux-cauldron.png"]:
		_check(FileAccess.file_exists(
			"res://assets/props/" + prop_file),
			"virtual-pen prop file exists: " + prop_file)

	# v0.3.0 graphics rebuild: painted shop/playground, Blender props
	# and decor in every home, painted sprite packs for all characters.
	_check(main_source.contains("_environment_texture")
		and main_source.contains("assets/environments/%s.png"),
		"painted shop/playground backgrounds load from disk")
	for env_file in ["shop.png", "playground.png"]:
		_check(FileAccess.file_exists(
			"res://assets/environments/" + env_file),
			"painted environment file exists: " + env_file)
	for prop_file in ["lux-skull.png", "lux-cauldron.png", "lux-book.png",
			"lux-candles.png", "pixel-watering-can.png",
			"pixel-sprout-pot.png", "bolt-dock.png", "bolt-mini-robot.png",
			"ember-basket.png", "ember-log.png", "ember-lantern.png",
			"moon-lamp.png", "plant-pot.png", "star-rug.png",
			"toy-ball.png", "icon-apple.png", "icon-cake.png",
			"icon-star-candy.png", "icon-sprout-snack.png", "icon-star-rug.png"]:
		_check(FileAccess.file_exists(
			"res://assets/props/" + prop_file),
			"Blender prop file exists: " + prop_file)
	_check(pet_source.contains("character_texture")
		and pet_source.contains("_build_sprite_rig"),
		"painted sprite rigs for Pixel/Bolt/Ember")
	for character in ["pixel", "bolt", "ember"]:
		for pose in ["idle", "work", "sleep", "dead", "back"]:
			_check(pet_script.character_texture(
				character, pose + ".png") != null,
				"painted pose loads without import cache: "
				+ character + "/" + pose)
		_check(pet_script.character_texture(
			character, "rig/head.png") != null,
			"painted rig layer loads: " + character)
	var fa: Dictionary = JSON.parse_string(
		FileAccess.get_file_as_string("res://i18n/fa.json"))
	var en: Dictionary = JSON.parse_string(
		FileAccess.get_file_as_string("res://i18n/en.json"))
	_check(fa.size() == en.size(), "game i18n parity")
	for key in ["home.lux.name", "ambient.lux.throne",
			"character.bolt.greeting", "character.lux.stage.egg",
			"game.hungerHint"]:
		_check(fa.has(key) and en.has(key), "i18n key both languages: " + key)

	if _failures == 0:
		print("LIFEPET_CONTRACT_TEST_PASS")
		quit(0)
	else:
		printerr("LIFEPET_CONTRACT_TEST_FAIL ", _failures)
		quit(1)
