class_name StateStore
extends RefCounted

## Shared state contract between the WPF desktop shell and this Godot
## game world. Both read/write the SAME JSON file:
##   Windows: %APPDATA%/LifePet/state.json
##   Override (tests/dev): environment variable LIFEPET_STATE
## Shape (owned by LifePet.Core PersistedData):
##   { "State": { "Name": ..., "Health": 80, "Hunger": 30,
##                "Happiness": 70, "Energy": 80, "Level": 1,
##                "Location": "Home" | "OutsideDesktop" | "SleepingOnApp",
##                ... },
##     "Settings": { "Language": "fa", ... }, ... }
## ONE CENTRAL BRAIN: this shell never computes pet rules. It only
## appends intents (whistle_home / send_outside) to intents.jsonl next
## to state.json; LifePet.Core (hosted by the desktop shell) applies the
## rules exactly once per intent id and writes LastIntentResult back
## into state.json for display/animation here. Contract:
## docs/api-contracts-fa.md. The only field this shell still writes
## directly is Settings.Language, preserving everything else.

var path: String = ""
var data: Dictionary = {}
var loaded: bool = false


func _init() -> void:
	path = _resolve_path()
	reload()


static func _resolve_path() -> String:
	var override := OS.get_environment("LIFEPET_STATE")
	if override != "":
		return override
	if OS.has_feature("windows"):
		var appdata := OS.get_environment("APPDATA")
		if appdata != "":
			return appdata.path_join("LifePet").path_join("state.json")
	# Dev fallback on Linux/macOS: next to Godot's user data.
	return OS.get_user_data_dir().path_join("lifepet-state.json")


func reload() -> bool:
	loaded = false
	if not FileAccess.file_exists(path):
		data = {}
		return false
	var text := FileAccess.get_file_as_string(path)
	var parsed: Variant = JSON.parse_string(text)
	if typeof(parsed) != TYPE_DICTIONARY:
		data = {}
		return false
	data = parsed
	loaded = true
	return true


func save() -> bool:
	var dir := path.get_base_dir()
	if dir != "" and not DirAccess.dir_exists_absolute(dir):
		DirAccess.make_dir_recursive_absolute(dir)
	var tmp := path + ".tmp"
	var file := FileAccess.open(tmp, FileAccess.WRITE)
	if file == null:
		return false
	file.store_string(JSON.stringify(data, "\t"))
	file.close()
	# Write-then-replace, same as the desktop shell.
	if FileAccess.file_exists(path):
		DirAccess.remove_absolute(path)
	return DirAccess.rename_absolute(tmp, path) == OK


func state() -> Dictionary:
	if not data.has("State") or typeof(data["State"]) != TYPE_DICTIONARY:
		data["State"] = {}
	return data["State"]


func settings() -> Dictionary:
	if not data.has("Settings") or typeof(data["Settings"]) != TYPE_DICTIONARY:
		data["Settings"] = {}
	return data["Settings"]


func location() -> String:
	return str(state().get("Location", "OutsideDesktop"))


## Selected character pack id as persisted by the brain. The shell only
## renders it; switching goes through a select_character intent.
func character_id() -> String:
	return str(state().get("CharacterId", "pixel"))


func language() -> String:
	return str(settings().get("Language", "fa"))


func set_language(code: String) -> void:
	settings()["Language"] = code
	save()


## ------------------------------------------------------------ intents
## Append-only intent lines for the brain. No rule computation here:
## whether the pet comes home is decided by LifePet.Core alone.

var _intent_counter := 0


func intents_path() -> String:
	return path.get_base_dir().path_join("intents.jsonl")


## Appends one intent and returns its unique id ("" on failure).
## `extra` carries intent payload fields (e.g. characterId); the brain
## validates them against Core rules.
func append_intent(type: String, extra: Dictionary = {}) -> String:
	_intent_counter += 1
	var id := "%d-%d-%d" % [Time.get_unix_time_from_system(),
		Time.get_ticks_usec() % 1000000, _intent_counter]
	var payload := {
		"schemaVersion": 1,
		"id": id,
		"type": type,
		"timestamp": Time.get_datetime_string_from_system(true),
	}
	for key in extra:
		payload[key] = extra[key]
	var line := JSON.stringify(payload)
	var dir := intents_path().get_base_dir()
	if dir != "" and not DirAccess.dir_exists_absolute(dir):
		DirAccess.make_dir_recursive_absolute(dir)
	var file := FileAccess.open(intents_path(), FileAccess.READ_WRITE)
	if file == null:
		file = FileAccess.open(intents_path(), FileAccess.WRITE)
	if file == null:
		return ""
	file.seek_end()
	file.store_line(line)
	file.close()
	return id


## The brain's last intent outcome from state.json, or {} if none yet.
func last_intent_result() -> Dictionary:
	var result: Variant = data.get("LastIntentResult", {})
	return result if typeof(result) == TYPE_DICTIONARY else {}
