extends Node2D

## LifePet game world — house + shop + playground (v0.1.0).
## Shop/playground rules (prices, effects, cooldowns, coin earning)
## live in LifePet.Core Economy; this shell only displays the catalog
## mirror below and sends buy_item / use_item / play intents.
## Warm detailed interior drawn entirely with Godot nodes/polygons:
## perspective walls/floor, window light, lamp glow, soft shadows,
## detailed furniture, dust motes in the light. The house is the pet's
## main home; the desktop (WPF shell) is "outside". Location and the
## selected character live in the shared state.json; buttons only
## append intents (whistle_home / send_outside / select_character) and
## LifePet.Core decides by its rules. This shell renders the result.

const PetScene := preload("res://scripts/pet.gd")
const StateStoreScript := preload("res://scripts/state_store.gd")

const W := 1280.0
const H := 720.0
const FLOOR_Y := 505.0 ## back-wall / floor junction
const DOOR_X := 1015.0
const PET_HOME := Vector2(588, 424)
const CHARACTER_IDS := ["pixel", "lux", "bolt", "ember"]

## Display mirror of the Core catalog (Economy.Catalog). Prices shown
## here are presentation only; Core re-validates every purchase.
const SHOP_ITEMS := [
	["apple", 10, "food"], ["cake", 25, "food"],
	["star-candy", 15, "food"], ["sprout-snack", 15, "food"],
	["toy-ball", 30, "toy"], ["moon-lamp", 50, "decoration"],
	["star-rug", 40, "decoration"], ["plant-pot", 35, "decoration"],
]
const PLAY_IDS := ["swing", "slide", "ball"]
const SHOP_ORIGIN := Vector2(196, 168)
const CARD := Vector2(212, 196)

var store: RefCounted
var pet: Node2D
var lang := "fa"
var strings: Dictionary = {}

var title_label: Label
var status_label: Label
var note_label: Label
var whistle_button: Button
var outside_button: Button
var language_button: Button
var picker_label: Label
var picker_panel: Panel
var picker_buttons: Dictionary = {}
var stat_bars: Dictionary = {}
var stat_values: Dictionary = {}
var level_label: Label
var view := "house"
var nav_buttons: Dictionary = {}
var coin_label: Label
var hint_label: Label
var shop_cards: Dictionary = {}
var play_buttons: Dictionary = {}
var _ball_pos := Vector2(920, 612)
var _swing_angle := 0.0

var _animating := false
var _poll_timer := 0.0
var _pending_intent_id := ""
var _seen_result_id := "__init__"
var _time := 0.0


func _ready() -> void:
	store = StateStoreScript.new()
	lang = store.language() if store.loaded else "fa"
	if lang not in ["fa", "en"]:
		lang = "fa"
	_load_strings()
	_build_ui()
	pet = PetScene.new()
	pet.scale = Vector2(1.18, 1.18)
	pet.position = PET_HOME
	add_child(pet)
	_seen_result_id = str(store.last_intent_result().get("IntentId", ""))
	for arg in OS.get_cmdline_user_args():
		if arg.begins_with("--lifepet-view="):
			view = arg.trim_prefix("--lifepet-view=")
	if view == "shop":
		pet.position = Vector2(1118, 438)
		pet.scale = Vector2(0.60, 0.60)
	elif view == "playground":
		pet.position = Vector2(640, 500)
	_refresh()
	if "--lifepet-screenshot" in OS.get_cmdline_user_args():
		await get_tree().create_timer(1.4).timeout
		var out := OS.get_environment("LIFEPET_SCREENSHOT")
		if out == "":
			out = OS.get_user_data_dir().path_join("lifepet-house.png")
		var image := get_viewport().get_texture().get_image()
		image.save_png(out)
		print("LIFEPET_SCREENSHOT_SAVED ", out)
		get_tree().quit()


func _process(delta: float) -> void:
	_time += delta
	queue_redraw() # dust motes + lamp glow breathing
	if view == "playground" and _swing_angle != 0.0:
		pet.position = Vector2(330 + sin(_swing_angle) * 150.0,
			452 - (1.0 - cos(_swing_angle)) * 60.0)
	_poll_timer += delta
	if _poll_timer >= 0.5 and not _animating:
		_poll_timer = 0.0
		store.reload()
		_check_intent_result()
		_refresh()


# ---------------------------------------------------------------- i18n

func _load_strings() -> void:
	var path := "res://i18n/%s.json" % lang
	var parsed: Variant = JSON.parse_string(FileAccess.get_file_as_string(path))
	strings = parsed if typeof(parsed) == TYPE_DICTIONARY else {}


func t(key: String) -> String:
	return str(strings.get(key, key))


func _toggle_language() -> void:
	lang = "en" if lang == "fa" else "fa"
	_load_strings()
	if store.loaded:
		store.reload()
		store.set_language(lang)
	_apply_texts()
	_refresh()


func _character_name(id: String) -> String:
	return t("character.%s.name" % id)


# ------------------------------------------------------------------ UI

func _panel(parent: Node, rect: Rect2, color: Color, radius := 14) -> Panel:
	var panel := Panel.new()
	panel.position = rect.position
	panel.size = rect.size
	var style := StyleBoxFlat.new()
	style.bg_color = color
	style.corner_radius_top_left = radius
	style.corner_radius_top_right = radius
	style.corner_radius_bottom_left = radius
	style.corner_radius_bottom_right = radius
	style.shadow_color = Color(0, 0, 0, 0.35)
	style.shadow_size = 6
	style.shadow_offset = Vector2(0, 3)
	panel.add_theme_stylebox_override("panel", style)
	parent.add_child(panel)
	return panel


func _build_ui() -> void:
	var layer := CanvasLayer.new()
	add_child(layer)

	# Top bar: rounded dark panel with title + actions.
	_panel(layer, Rect2(14, 12, W - 28, 58), Color(0.07, 0.10, 0.19, 0.94), 16)
	title_label = _label(layer, Vector2(34, 24), 28, Color.WHITE)
	whistle_button = _button(layer, Vector2(560, 21), Vector2(240, 40), _on_whistle)
	outside_button = _button(layer, Vector2(812, 21), Vector2(240, 40), _on_go_outside)
	language_button = _button(layer, Vector2(1064, 21), Vector2(182, 40), _toggle_language)

	# Status pill under the top bar.
	_panel(layer, Rect2(14, 80, 520, 40), Color(0.10, 0.14, 0.10, 0.78), 20)
	status_label = _label(layer, Vector2(34, 88), 19, Color(1, 0.95, 0.75))

	# Note on the door when the house is empty.
	note_label = _label(layer, Vector2(DOOR_X - 92, 330), 18, Color(0.25, 0.18, 0.10))
	note_label.size = Vector2(184, 64)
	note_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	note_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER

	_build_stats_panel(layer)
	_build_picker(layer)
	# Navigation: house / shop / playground + coin balance.
	var nav_x := 700.0
	for v in ["house", "shop", "playground"]:
		nav_buttons[v] = _button(layer, Vector2(nav_x, 80), Vector2(150, 40),
			func() -> void: _set_view(v))
		nav_x += 160.0
	coin_label = _label(layer, Vector2(540, 88), 20, Color(1, 0.88, 0.45))
	coin_label.size = Vector2(150, 30)
	coin_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
	hint_label = _label(layer, Vector2(196, 128), 17, Color(0.30, 0.22, 0.12))
	_build_shop_cards(layer)
	var play_x := 404.0
	for id in PLAY_IDS:
		play_buttons[id] = _button(layer, Vector2(play_x, 648),
			Vector2(150, 44), func() -> void: _on_play(id))
		play_x += 162.0
	_apply_texts()


func _build_stats_panel(layer: Node) -> void:
	_panel(layer, Rect2(14, 548, 330, 158), Color(0.07, 0.11, 0.09, 0.88), 16)
	level_label = _label(layer, Vector2(34, 558), 20, Color(1, 0.90, 0.55))
	var rows := [
		["Health", "game.statsHealth", Color(0.35, 0.85, 0.45)],
		["Hunger", "game.statsHunger", Color(0.98, 0.65, 0.30)],
		["Happiness", "game.statsHappiness", Color(0.98, 0.55, 0.70)],
		["Energy", "game.statsEnergy", Color(0.40, 0.75, 0.98)],
	]
	var y := 592.0
	for row in rows:
		var name_label := _label(layer, Vector2(34, y - 4), 16, Color(0.88, 0.94, 0.88))
		name_label.name = "stat_name_" + row[0]
		name_label.set_meta("key", row[1])
		name_label.add_to_group("stat_names")
		var bar := ProgressBar.new()
		bar.position = Vector2(132, y)
		bar.size = Vector2(150, 13)
		bar.min_value = 0
		bar.max_value = 100
		bar.show_percentage = false
		var bg := StyleBoxFlat.new()
		bg.bg_color = Color(1, 1, 1, 0.14)
		bg.corner_radius_top_left = 7
		bg.corner_radius_top_right = 7
		bg.corner_radius_bottom_left = 7
		bg.corner_radius_bottom_right = 7
		bar.add_theme_stylebox_override("background", bg)
		var fill := StyleBoxFlat.new()
		fill.bg_color = row[2]
		fill.corner_radius_top_left = 7
		fill.corner_radius_top_right = 7
		fill.corner_radius_bottom_left = 7
		fill.corner_radius_bottom_right = 7
		bar.add_theme_stylebox_override("fill", fill)
		layer.add_child(bar)
		stat_bars[row[0]] = bar
		stat_values[row[0]] = _label(layer, Vector2(292, y - 4), 15, Color.WHITE)
		y += 27.0


func _build_picker(layer: Node) -> void:
	picker_panel = _panel(layer, Rect2(806, 620, 460, 86), Color(0.07, 0.10, 0.19, 0.88), 16)
	picker_label = _label(layer, Vector2(826, 628), 16, Color(0.85, 0.90, 1.0))
	var x := 820.0
	for id in CHARACTER_IDS:
		var button := _button(layer, Vector2(x, 654), Vector2(104, 38),
			func() -> void: _on_select_character(id))
		picker_buttons[id] = button
		x += 112.0


func _label(parent: Node, pos: Vector2, size: int, color: Color) -> Label:
	var label := Label.new()
	label.position = pos
	label.add_theme_font_size_override("font_size", size)
	label.add_theme_color_override("font_color", color)
	label.add_theme_color_override("font_shadow_color", Color(0, 0, 0, 0.45))
	label.add_theme_constant_override("shadow_offset_x", 1)
	label.add_theme_constant_override("shadow_offset_y", 1)
	label.layout_direction = Control.LAYOUT_DIRECTION_LTR
	parent.add_child(label)
	return label


func _button(parent: Node, pos: Vector2, size: Vector2, on_press: Callable) -> Button:
	var button := Button.new()
	button.position = pos
	button.size = size
	button.add_theme_font_size_override("font_size", 15)
	button.add_theme_color_override("font_color", Color.WHITE)
	button.add_theme_color_override("font_hover_color", Color.WHITE)
	button.add_theme_color_override("font_disabled_color", Color(1, 1, 1, 0.45))
	for state_name in ["normal", "hover", "pressed", "disabled"]:
		var style := StyleBoxFlat.new()
		style.bg_color = {
			"normal": Color(0.16, 0.42, 0.24),
			"hover": Color(0.22, 0.55, 0.30),
			"pressed": Color(0.12, 0.34, 0.19),
			"disabled": Color(0.16, 0.42, 0.24, 0.45),
		}[state_name]
		style.corner_radius_top_left = 11
		style.corner_radius_top_right = 11
		style.corner_radius_bottom_left = 11
		style.corner_radius_bottom_right = 11
		style.border_color = Color(1, 1, 1, 0.18)
		style.border_width_bottom = 2
		button.add_theme_stylebox_override(state_name, style)
	button.pressed.connect(on_press)
	parent.add_child(button)
	return button


func _build_shop_cards(layer: Node) -> void:
	for i in range(SHOP_ITEMS.size()):
		var item: Array = SHOP_ITEMS[i]
		var id := str(item[0])
		var pos := SHOP_ORIGIN + Vector2((i % 4) * (CARD.x + 14),
			(i / 4) * (CARD.y + 14))
		var panel := _panel(layer, Rect2(pos, CARD),
			Color(1, 0.98, 0.92, 0.0), 14)
		var name_label := _label(layer, pos + Vector2(12, 90), 18,
			Color(0.24, 0.18, 0.10))
		name_label.size = Vector2(CARD.x - 24, 26)
		name_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
		var desc_label := _label(layer, pos + Vector2(10, 114), 11,
			Color(0.42, 0.34, 0.22))
		desc_label.size = Vector2(CARD.x - 20, 34)
		desc_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
		desc_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
		var buy := _button(layer, pos + Vector2(12, 158),
			Vector2(88, 32), func() -> void: _on_buy(id))
		var use := _button(layer, pos + Vector2(108, 158),
			Vector2(92, 32), func() -> void: _on_use(id))
		shop_cards[id] = {"panel": panel, "name": name_label,
			"desc": desc_label, "buy": buy, "use": use, "pos": pos,
			"price": int(item[1]), "category": str(item[2])}


func _set_view(v: String) -> void:
	view = v
	if not _animating and store.loaded and store.location() == "Home":
		pet.position = PET_HOME if v == "house" else \
			Vector2(1118, 438) if v == "shop" else Vector2(640, 500)
		pet.scale = Vector2(0.60, 0.60) if v == "shop" else Vector2(1.18, 1.18)
	_refresh()
	queue_redraw()


func _apply_texts() -> void:
	whistle_button.text = "♪ " + t("game.whistle")
	outside_button.text = t("game.goOutside")
	language_button.text = t("game.language")
	picker_label.text = "🎭 " + t("game.characterPicker")
	for id in CHARACTER_IDS:
		picker_buttons[id].text = _character_name(id)
		picker_buttons[id].tooltip_text = t("character.%s.description" % id)
	# Stat row names live on the canvas layer; find them by meta key.
	for node in get_tree().get_nodes_in_group("stat_names"):
		node.text = t(str(node.get_meta("key")))
	nav_buttons["house"].text = "🏠 " + t("game.navHome")
	nav_buttons["shop"].text = "🛍 " + t("game.navShop")
	nav_buttons["playground"].text = "🎠 " + t("game.navPlayground")
	for id in shop_cards:
		var card: Dictionary = shop_cards[id]
		card["name"].text = t("shop.item.%s.name" % id)
		card["desc"].text = t("shop.item.%s.description" % id)
	for id in PLAY_IDS:
		play_buttons[id].text = t("playground.%s.name" % id)


# --------------------------------------------------------------- state

func _refresh() -> void:
	if not store.loaded:
		status_label.text = t("game.noState")
		pet.visible = false
		note_label.text = ""
		title_label.text = "🏠 " + t("game.title").replace("{name}", "LifePet")
		return
	var s: Dictionary = store.state()
	pet.set_mood_from_state(s)
	var loc: String = store.location()
	if not _animating:
		pet.visible = loc == "Home"
		pet.back_view = false
		if pet.visible and view == "house" and pet.position.x > DOOR_X - 80:
			pet.position = PET_HOME
	note_label.text = "" if loc == "Home" or view != "house" \
		else t("game.emptyNote")
	coin_label.text = "🪙 " + t("game.coins").replace(
		"{coins}", str(int(s.get("Coins", 0))))
	hint_label.visible = view != "house"
	hint_label.text = t("game.shopHint") if view == "shop" \
		else t("game.playHint")
	for v in nav_buttons:
		nav_buttons[v].modulate = Color(1.3, 1.3, 1.05) if v == view \
			else Color(0.85, 0.85, 0.85)
	_refresh_shop(s)
	for id in PLAY_IDS:
		play_buttons[id].visible = view == "playground"
		play_buttons[id].disabled = _pending_intent_id != "" or loc != "Home"
	title_label.text = ("🛍 " + t("game.shopTitle")) if view == "shop" else \
		("🎠 " + t("game.playgroundTitle")) if view == "playground" else \
		"🏠 " + t("game.title").replace(
			"{name}", _character_name(store.character_id()))
	if status_label.text == "" or status_label.text == t("game.noState"):
		status_label.text = t("game.atHome") if loc == "Home" else \
			t("game.sleepingOnApp") if loc == "SleepingOnApp" else t("game.outside")
	level_label.text = "⭐ " + t("game.level").replace(
		"{level}", str(int(s.get("Level", 1))))
	for key in stat_bars:
		var value := clampf(float(s.get(key, 0)), 0.0, 100.0)
		stat_bars[key].value = value
		stat_values[key].text = str(int(value))
	whistle_button.disabled = loc == "Home" or _pending_intent_id != ""
	outside_button.disabled = loc != "Home" or _pending_intent_id != ""
	picker_panel.visible = view == "house"
	picker_label.visible = view == "house"
	for id in CHARACTER_IDS:
		var button: Button = picker_buttons[id]
		button.visible = view == "house"
		button.disabled = _pending_intent_id != ""
		button.modulate = Color(1.25, 1.25, 1.05) if id == store.character_id() \
			else Color(0.82, 0.82, 0.82)


func _on_whistle() -> void:
	_send_intent("whistle_home")


func _on_go_outside() -> void:
	_send_intent("send_outside")


func _on_select_character(id: String) -> void:
	if id == store.character_id():
		return
	_send_intent("select_character", {"characterId": id})


func _refresh_shop(s: Dictionary) -> void:
	var inventory: Dictionary = s.get("Inventory", {}) \
		if typeof(s.get("Inventory", {})) == TYPE_DICTIONARY else {}
	var decorations: Array = s.get("OwnedDecorations", []) \
		if typeof(s.get("OwnedDecorations", [])) == TYPE_ARRAY else []
	var coins := int(s.get("Coins", 0))
	for id in shop_cards:
		var card: Dictionary = shop_cards[id]
		var show := view == "shop"
		card["panel"].visible = false # bg drawn in _draw_shop
		card["name"].visible = show
		card["desc"].visible = show
		card["buy"].visible = show
		var count := int(inventory.get(id, 0))
		var owned: bool = count > 0 or id in decorations
		var permanent: bool = card["category"] != "food"
		card["buy"].text = t("game.owned") if owned and permanent else \
			t("game.price").replace("{price}", str(card["price"]))
		card["buy"].disabled = _pending_intent_id != "" or \
			(owned and permanent) or coins < int(card["price"])
		card["use"].visible = show and card["category"] != "decoration"
		card["use"].text = t("game.use") + ((" (%d)" % count) if count > 1 else "")
		card["use"].disabled = _pending_intent_id != "" or count <= 0


func _on_buy(id: String) -> void:
	_send_intent("buy_item", {"itemId": id})


func _on_use(id: String) -> void:
	_send_intent("use_item", {"itemId": id})


func _on_play(id: String) -> void:
	_send_intent("play", {"activityId": id})


## Buttons send intents only; the brain decides. While waiting, the
## status line says so (the desktop app must be running to answer).
func _send_intent(type: String, extra: Dictionary = {}) -> void:
	if _animating or not store.loaded or _pending_intent_id != "":
		return
	var id: String = store.append_intent(type, extra)
	if id == "":
		status_label.text = t("game.noState")
		return
	_pending_intent_id = id
	status_label.text = t("game.intentWaiting") if type == "whistle_home" \
		else t("game.intentWaitingGeneric")
	_refresh()


## When the brain's result for our intent lands in state.json, show its
## reason and animate accordingly (door walk / character swap).
func _check_intent_result() -> void:
	var result: Dictionary = store.last_intent_result()
	var result_id := str(result.get("IntentId", ""))
	if result_id == "" or result_id == _seen_result_id:
		return
	_seen_result_id = result_id
	if result_id != _pending_intent_id:
		return
	_pending_intent_id = ""
	var type := str(result.get("Type", ""))
	status_label.text = t(str(result.get("ReasonKey", "")))
	if type == "select_character" and bool(result.get("Accepted", false)):
		status_label.text = t("game.character.selected") + " " + \
			_character_name(store.character_id())
		_animate_swap()
		return
	if not bool(result.get("Accepted", false)):
		_refresh()
		return
	if type == "play":
		_animate_play(str(result.get("ActivityId", "")))
		return
	if type in ["buy_item", "use_item"]:
		pet.play_jump()
		_refresh()
		return
	if type == "whistle_home" and store.location() == "Home":
		_animate_enter()
	elif type == "send_outside" and store.location() == "OutsideDesktop":
		_animate_leave()
	else:
		_refresh()


func _animate_play(activity: String) -> void:
	_animating = true
	pet.visible = true
	var home := Vector2(640, 500)
	var tween := create_tween()
	if activity == "swing":
		tween.tween_property(pet, "position", Vector2(330, 452), 0.45)
		for i in range(3):
			tween.tween_property(self, "_swing_angle", 0.5, 0.42) \
				.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
			tween.tween_property(self, "_swing_angle", -0.5, 0.42) \
				.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
		tween.tween_property(self, "_swing_angle", 0.0, 0.3)
	elif activity == "slide":
		tween.tween_property(pet, "position", Vector2(806, 330), 0.5)
		tween.tween_property(pet, "position", Vector2(1010, 512), 0.65) \
			.set_trans(Tween.TRANS_QUAD).set_ease(Tween.EASE_IN)
	else: # ball: chase and hop
		pet.walking = true
		tween.tween_property(pet, "position", Vector2(880, 512), 0.7)
		tween.tween_property(self, "_ball_pos", Vector2(1080, 430), 0.4)
		tween.tween_property(pet, "position:y", 452.0, 0.25)
		tween.tween_property(pet, "position:y", 512.0, 0.3) \
			.set_trans(Tween.TRANS_BOUNCE).set_ease(Tween.EASE_OUT)
		tween.tween_property(self, "_ball_pos", Vector2(920, 612), 0.4)
	tween.tween_property(pet, "position", home, 0.6)
	await tween.finished
	pet.walking = false
	_animating = false
	_refresh()


func _animate_swap() -> void:
	# Little hop so the new character introduces itself.
	_animating = true
	pet.visible = store.location() == "Home"
	var base_y := pet.position.y
	var tween := create_tween()
	tween.tween_property(pet, "position:y", base_y - 46.0, 0.28) \
		.set_trans(Tween.TRANS_QUAD).set_ease(Tween.EASE_OUT)
	tween.tween_property(pet, "position:y", base_y, 0.34) \
		.set_trans(Tween.TRANS_BOUNCE).set_ease(Tween.EASE_OUT)
	await tween.finished
	_animating = false
	_refresh()


func _animate_enter() -> void:
	_animating = true
	pet.visible = true
	pet.walking = true
	pet.back_view = false
	pet.facing = -1.0
	pet.position = Vector2(DOOR_X + 60, PET_HOME.y)
	var tween := create_tween()
	tween.tween_property(pet, "position:x", PET_HOME.x, 1.7) \
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	await tween.finished
	pet.walking = false
	pet.facing = 1.0
	_animating = false
	_refresh()


func _animate_leave() -> void:
	_animating = true
	pet.visible = true
	pet.walking = true
	pet.facing = 1.0
	# Walking away through the door: show the back view (Lux cape/hat
	# from the turnaround; other characters have simple back views).
	pet.back_view = true
	var tween := create_tween()
	tween.tween_property(pet, "position:x", DOOR_X + 70.0, 1.5) \
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	await tween.finished
	pet.walking = false
	pet.back_view = false
	pet.visible = false
	_animating = false
	_refresh()

# ------------------------------------------------------------ house art
# Perspective room: back wall, angled side walls, plank floor
# converging to a vanishing point, window light + lamp glow, soft
# furniture shadows, detailed furniture. All vector, no binary assets.

const BACK_LEFT := 180.0
const BACK_RIGHT := 1100.0
const BACK_TOP := 96.0


func _draw() -> void:
	if view == "shop":
		_draw_shop()
		return
	if view == "playground":
		_draw_playground()
		return
	_draw_room_shell()
	_draw_window_light()
	_draw_window(Vector2(252, 142), Vector2(268, 238))
	_draw_picture(Vector2(566, 150), 0)
	_draw_picture(Vector2(566, 292), 1)
	_draw_bookshelf(Vector2(706, 196))
	_draw_door()
	_draw_bed(Vector2(104, 448))
	_draw_rug()
	_draw_bowl(Vector2(428, 636))
	_draw_plant(Vector2(896, 514))
	_draw_lamp(Vector2(640, 70))
	_draw_side_decor()
	_draw_owned_decorations()
	_draw_dust()


func _poly(points: Array, color: Color) -> void:
	var packed := PackedVector2Array()
	for p in points:
		packed.append(p)
	draw_colored_polygon(packed, color)


func _ellipse(center: Vector2, radii: Vector2, color: Color) -> void:
	var points := PackedVector2Array()
	for i in range(48):
		var a := TAU * float(i) / 48.0
		points.append(center + Vector2(cos(a) * radii.x, sin(a) * radii.y))
	draw_colored_polygon(points, color)


func _shadow(center: Vector2, radii: Vector2) -> void:
	_ellipse(center, radii, Color(0.16, 0.08, 0.03, 0.20))
	_ellipse(center, radii * 0.72, Color(0.16, 0.08, 0.03, 0.16))


func _draw_room_shell() -> void:
	# Ceiling.
	_poly([Vector2(0, 0), Vector2(W, 0), Vector2(BACK_RIGHT, BACK_TOP),
		Vector2(BACK_LEFT, BACK_TOP)], Color(0.96, 0.90, 0.80))
	for i in range(5):
		var x := lerpf(120.0, W - 120.0, float(i) / 4.0)
		var bx := lerpf(BACK_LEFT + 90.0, BACK_RIGHT - 90.0, float(i) / 4.0)
		draw_line(Vector2(x, 0), Vector2(bx, BACK_TOP),
			Color(0.80, 0.68, 0.52, 0.55), 7.0)
	# Side walls (darker, angled for depth).
	_poly([Vector2(0, 0), Vector2(BACK_LEFT, BACK_TOP),
		Vector2(BACK_LEFT, FLOOR_Y), Vector2(0, H)], Color(0.88, 0.76, 0.60))
	_poly([Vector2(W, 0), Vector2(BACK_RIGHT, BACK_TOP),
		Vector2(BACK_RIGHT, FLOOR_Y), Vector2(W, H)], Color(0.84, 0.71, 0.55))
	# Back wall: warm gradient + subtle wallpaper stripes and dots.
	for i in range(28):
		var t := float(i) / 28.0
		draw_rect(Rect2(BACK_LEFT, BACK_TOP + t * (FLOOR_Y - BACK_TOP),
			BACK_RIGHT - BACK_LEFT, (FLOOR_Y - BACK_TOP) / 28.0 + 1),
			Color(0.99, 0.94, 0.84).lerp(Color(0.94, 0.84, 0.68), t))
	for i in range(23):
		var x := BACK_LEFT + 20.0 + i * 40.0
		draw_line(Vector2(x, BACK_TOP), Vector2(x, FLOOR_Y),
			Color(0.90, 0.78, 0.60, 0.35), 9.0)
	for row in range(9):
		for col in range(22):
			var pos := Vector2(BACK_LEFT + 32.0 + col * 42.0 + (21.0 if row % 2 else 0.0),
				BACK_TOP + 30.0 + row * 44.0)
			if pos.x < BACK_RIGHT - 14:
				draw_circle(pos, 2.2, Color(0.85, 0.70, 0.50, 0.30))
	# Wainscot + chair rail + baseboards.
	draw_rect(Rect2(BACK_LEFT, FLOOR_Y - 92, BACK_RIGHT - BACK_LEFT, 92),
		Color(0.74, 0.57, 0.40))
	for i in range(11):
		var x := BACK_LEFT + 26.0 + i * 84.0
		draw_rect(Rect2(x, FLOOR_Y - 78, 62, 58), Color(0.70, 0.53, 0.37), false, 4.0)
	draw_rect(Rect2(BACK_LEFT, FLOOR_Y - 100, BACK_RIGHT - BACK_LEFT, 10),
		Color(0.58, 0.42, 0.28))
	draw_rect(Rect2(BACK_LEFT, FLOOR_Y - 14, BACK_RIGHT - BACK_LEFT, 14),
		Color(0.50, 0.36, 0.24))
	_poly([Vector2(0, H - 26), Vector2(BACK_LEFT, FLOOR_Y - 14),
		Vector2(BACK_LEFT, FLOOR_Y), Vector2(0, H)], Color(0.48, 0.35, 0.23))
	_poly([Vector2(W, H - 26), Vector2(BACK_RIGHT, FLOOR_Y - 14),
		Vector2(BACK_RIGHT, FLOOR_Y), Vector2(W, H)], Color(0.46, 0.33, 0.22))
	# Floor: trapezoid planks converging toward the back wall.
	_poly([Vector2(BACK_LEFT, FLOOR_Y), Vector2(BACK_RIGHT, FLOOR_Y),
		Vector2(W, H), Vector2(0, H)], Color(0.64, 0.45, 0.28))
	var vanish := Vector2(640, FLOOR_Y - 130)
	for i in range(17):
		var bx := lerpf(BACK_LEFT, BACK_RIGHT, float(i) / 16.0)
		var fx := lerpf(-160.0, W + 160.0, float(i) / 16.0)
		draw_line(Vector2(bx, FLOOR_Y), Vector2(fx, H),
			Color(0.52, 0.36, 0.22, 0.75), 2.4)
		# Plank grain streaks.
		var mid := Vector2(bx, FLOOR_Y).lerp(Vector2(fx, H), 0.55)
		draw_line(mid + Vector2(6, 0), mid + Vector2(26, 34),
			Color(0.72, 0.52, 0.34, 0.5), 2.0)
	for i in range(6):
		var t := pow(float(i) / 6.0, 1.6)
		var y := lerpf(FLOOR_Y, H, t)
		var lx := lerpf(BACK_LEFT, 0.0, t)
		var rx := lerpf(BACK_RIGHT, W, t)
		draw_line(Vector2(lx, y), Vector2(rx, y), Color(0.50, 0.35, 0.21, 0.8), 2.6)
	# Warm floor sheen under the lamp.
	_ellipse(Vector2(640, 628), Vector2(330, 62), Color(1.0, 0.85, 0.55, 0.10))


func _draw_window_light() -> void:
	# Sun shaft from the window across the floor.
	_poly([Vector2(262, 380), Vector2(510, 380), Vector2(760, 660),
		Vector2(430, 690)], Color(1.0, 0.90, 0.58, 0.24))
	_poly([Vector2(300, 380), Vector2(470, 380), Vector2(660, 640),
		Vector2(480, 660)], Color(1.0, 0.93, 0.66, 0.20))


func _draw_dust() -> void:
	# Dust motes drifting in the window light.
	for i in range(26):
		var seed := float(i * 37 % 100) / 100.0
		var x := 300.0 + seed * 380.0 + sin(_time * 0.35 + float(i)) * 14.0
		var y := 400.0 + fmod(seed * 260.0 + _time * 7.0, 250.0)
		var alpha := 0.18 + 0.24 * (0.5 + 0.5 * sin(_time * 1.7 + float(i) * 2.3))
		draw_circle(Vector2(x, y), 1.8, Color(1.0, 0.95, 0.80, alpha))


func _draw_window(pos: Vector2, size: Vector2) -> void:
	_shadow(pos + Vector2(size.x / 2, size.y + 26), Vector2(size.x * 0.55, 14))
	# Sky gradient, sun with glow, clouds, layered hills, tree.
	for i in range(16):
		var t := float(i) / 16.0
		draw_rect(Rect2(pos.x, pos.y + t * size.y, size.x, size.y / 16.0 + 1),
			Color(0.55, 0.80, 0.97).lerp(Color(0.85, 0.94, 0.99), t))
	draw_circle(pos + Vector2(208, 54), 44, Color(1.0, 0.92, 0.55, 0.35))
	draw_circle(pos + Vector2(208, 54), 29, Color(1.0, 0.88, 0.40))
	draw_circle(pos + Vector2(208, 54), 23, Color(1.0, 0.93, 0.58))
	for cloud in [Vector2(62, 50), Vector2(132, 34), Vector2(96, 76)]:
		var drift := sin(_time * 0.12 + cloud.x) * 5.0
		_ellipse(pos + cloud + Vector2(drift, 0), Vector2(42, 15), Color(1, 1, 1, 0.94))
		_ellipse(pos + cloud + Vector2(26 + drift, 6), Vector2(30, 12), Color(1, 1, 1, 0.94))
		_ellipse(pos + cloud + Vector2(-24 + drift, 7), Vector2(26, 11), Color(1, 1, 1, 0.9))
	_poly([pos + Vector2(0, size.y), pos + Vector2(0, 176), pos + Vector2(80, 132),
		pos + Vector2(160, 178), pos + Vector2(222, 142), pos + Vector2(size.x, 182),
		pos + Vector2(size.x, size.y)], Color(0.55, 0.80, 0.48))
	_poly([pos + Vector2(0, size.y), pos + Vector2(0, 204), pos + Vector2(96, 168),
		pos + Vector2(190, 206), pos + Vector2(size.x, 180),
		pos + Vector2(size.x, size.y)], Color(0.42, 0.72, 0.40))
	# Little tree + flowers on the hill.
	var tree := pos + Vector2(52, 196)
	draw_line(tree, tree + Vector2(0, -34), Color(0.45, 0.32, 0.20), 7.0)
	for offset in [Vector2(0, -52), Vector2(-20, -38), Vector2(20, -38)]:
		draw_circle(tree + offset, 21, Color(0.34, 0.66, 0.34))
	for i in range(9):
		draw_circle(pos + Vector2(24 + i * 28, size.y - 14 - (i % 3) * 9), 3.2,
			[Color(0.95, 0.45, 0.55), Color(1.0, 0.85, 0.40), Color.WHITE][i % 3])
	# Glass reflection.
	_poly([pos + Vector2(18, size.y), pos + Vector2(96, 0), pos + Vector2(150, 0),
		pos + Vector2(72, size.y)], Color(1, 1, 1, 0.10))
	# Frame, muntins, sill with a tiny plant.
	var frame := Color(0.45, 0.32, 0.20)
	draw_rect(Rect2(pos - Vector2(12, 12), size + Vector2(24, 24)), frame, false, 13.0)
	draw_line(pos + Vector2(size.x / 2, 0), pos + Vector2(size.x / 2, size.y), frame, 8.0)
	draw_line(pos + Vector2(0, size.y / 2), pos + Vector2(size.x, size.y / 2), frame, 8.0)
	draw_rect(Rect2(pos + Vector2(-22, size.y + 10), Vector2(size.x + 44, 15)), frame)
	draw_rect(Rect2(pos + Vector2(-22, size.y + 10), Vector2(size.x + 44, 5)),
		Color(0.58, 0.42, 0.28))
	# Curtains with fold shading + rod with finials.
	for side: float in [0.0, 1.0]:
		var x: float = pos.x + side * size.x
		var dir: float = 1.0 if side == 0.0 else -1.0
		_poly([Vector2(x - dir * 6, pos.y - 20), Vector2(x + dir * 58, pos.y - 20),
			Vector2(x + dir * 38, pos.y + 140), Vector2(x + dir * 52, pos.y + size.y + 4),
			Vector2(x - dir * 6, pos.y + size.y + 4)], Color(0.84, 0.40, 0.44))
		for fold in range(3):
			var fx := x + dir * (12.0 + fold * 15.0)
			draw_line(Vector2(fx, pos.y - 14),
				Vector2(fx - dir * 6, pos.y + size.y), Color(0.68, 0.30, 0.34, 0.7), 4.0)
		draw_circle(Vector2(x + dir * 34, pos.y + 168), 8, Color(0.92, 0.76, 0.36))
	draw_line(pos + Vector2(-34, -26), pos + Vector2(size.x + 34, -26),
		Color(0.35, 0.25, 0.16), 6.0)
	draw_circle(pos + Vector2(-38, -26), 8, Color(0.92, 0.76, 0.36))
	draw_circle(pos + Vector2(size.x + 38, -26), 8, Color(0.92, 0.76, 0.36))


func _draw_picture(pos: Vector2, variant: int) -> void:
	_shadow(pos + Vector2(66, 104), Vector2(70, 9))
	draw_rect(Rect2(pos, Vector2(132, 98)), Color(0.45, 0.32, 0.20))
	draw_rect(Rect2(pos + Vector2(5, 5), Vector2(122, 88)), Color(0.92, 0.76, 0.36))
	draw_rect(Rect2(pos + Vector2(11, 11), Vector2(110, 76)), Color(0.78, 0.89, 0.95))
	if variant == 0:
		draw_circle(pos + Vector2(92, 34), 14, Color(1.0, 0.88, 0.40))
		_poly([pos + Vector2(11, 87), pos + Vector2(46, 48), pos + Vector2(80, 72),
			pos + Vector2(104, 54), pos + Vector2(121, 87)], Color(0.45, 0.75, 0.42))
	else:
		# Paw portrait.
		_ellipse(pos + Vector2(66, 58), Vector2(20, 16), Color(0.55, 0.86, 0.35))
		for toe in [Vector2(-26, -14), Vector2(-9, -22), Vector2(9, -22), Vector2(26, -14)]:
			_ellipse(pos + Vector2(66, 52) + toe, Vector2(8, 10), Color(0.55, 0.86, 0.35))


func _draw_bookshelf(pos: Vector2) -> void:
	_shadow(pos + Vector2(82, 318), Vector2(96, 15))
	# Side depth + back panel + frame.
	_poly([pos + Vector2(164, 8), pos + Vector2(182, -6), pos + Vector2(182, 296),
		pos + Vector2(164, 310)], Color(0.42, 0.30, 0.19))
	draw_rect(Rect2(pos, Vector2(164, 310)), Color(0.50, 0.36, 0.22))
	draw_rect(Rect2(pos + Vector2(8, 8), Vector2(148, 294)), Color(0.44, 0.31, 0.20))
	var colors := [Color(0.85, 0.35, 0.35), Color(0.30, 0.55, 0.85),
		Color(0.40, 0.75, 0.40), Color(0.95, 0.75, 0.30), Color(0.65, 0.45, 0.85),
		Color(0.92, 0.55, 0.30), Color(0.35, 0.75, 0.75)]
	for shelf in range(4):
		var y := pos.y + 16 + shelf * 74
		var x := pos.x + 16.0
		for i in range(7):
			var w := 15.0 + float((i * 5 + shelf * 3) % 7)
			var h := 42.0 + float((i * 7 + shelf * 4) % 14)
			if shelf == 2 and i == 5:
				# Leaning book + small clock instead of a full row.
				_poly([Vector2(x, y + 54), Vector2(x + 14, y + 54 - h),
					Vector2(x + 28, y + 58 - h), Vector2(x + 16, y + 56)],
					colors[(i + shelf) % colors.size()])
				x += 34.0
				continue
			draw_rect(Rect2(x, y + 54 - h, w, h), colors[(i + shelf) % colors.size()])
			draw_rect(Rect2(x + 2, y + 58 - h, w - 4, 4), Color(1, 1, 1, 0.35))
			draw_rect(Rect2(x + 2, y + 44, w - 4, 3), Color(0, 0, 0, 0.22))
			x += w + 3.0
		draw_rect(Rect2(pos.x + 10, y + 54, 144, 9), Color(0.40, 0.28, 0.17))
		draw_rect(Rect2(pos.x + 10, y + 54, 144, 3), Color(0.58, 0.42, 0.28))
	# Clock on the third shelf.
	var clock := pos + Vector2(34, 196)
	draw_circle(clock, 17, Color(0.96, 0.93, 0.86))
	draw_arc(clock, 17, 0, TAU, 36, Color(0.40, 0.28, 0.17), 4.0, true)
	draw_line(clock, clock + Vector2(0, -11), Color(0.25, 0.20, 0.15), 3.0)
	draw_line(clock, clock + Vector2(8, 4), Color(0.25, 0.20, 0.15), 3.0)
	# Plant + stacked books on top.
	_ellipse(pos + Vector2(40, -4), Vector2(17, 8), Color(0.78, 0.42, 0.30))
	for i in range(5):
		var angle := -PI / 2 + (float(i) - 2.0) * 0.42
		var tip := pos + Vector2(40, -8) + Vector2(cos(angle) * 30, sin(angle) * 34)
		draw_line(pos + Vector2(40, -8), tip, Color(0.28, 0.58, 0.30), 4.0, true)
		_ellipse(tip, Vector2(10, 6), Color(0.38, 0.72, 0.38))
	draw_rect(Rect2(pos + Vector2(96, -16), Vector2(52, 12)), colors[1])
	draw_rect(Rect2(pos + Vector2(102, -27), Vector2(42, 11)), colors[3])


func _draw_bed(pos: Vector2) -> void:
	_shadow(pos + Vector2(150, 96), Vector2(168, 20))
	# Headboard with posts + finials, footboard.
	draw_rect(Rect2(pos + Vector2(0, -96), Vector2(30, 168)), Color(0.50, 0.36, 0.22))
	draw_rect(Rect2(pos + Vector2(7, -84), Vector2(16, 120)), Color(0.44, 0.31, 0.19))
	draw_circle(pos + Vector2(15, -102), 11, Color(0.58, 0.42, 0.28))
	draw_rect(Rect2(pos + Vector2(272, -36), Vector2(24, 108)), Color(0.50, 0.36, 0.22))
	draw_circle(pos + Vector2(284, -42), 10, Color(0.58, 0.42, 0.28))
	# Mattress + sheet shading.
	draw_rect(Rect2(pos + Vector2(12, 8), Vector2(284, 46)), Color(0.97, 0.95, 0.90))
	draw_rect(Rect2(pos + Vector2(12, 40), Vector2(284, 14)), Color(0.88, 0.85, 0.78))
	# Blanket with folds, stripe pattern and folded top edge.
	draw_rect(Rect2(pos + Vector2(104, 0), Vector2(192, 58)), Color(0.32, 0.58, 0.82))
	draw_rect(Rect2(pos + Vector2(104, 0), Vector2(192, 16)), Color(0.52, 0.76, 0.94))
	for i in range(6):
		var x := pos.x + 122.0 + i * 30.0
		draw_line(Vector2(x, pos.y + 18), Vector2(x - 6, pos.y + 56),
			Color(0.24, 0.46, 0.70, 0.8), 5.0)
	for i in range(7):
		draw_circle(pos + Vector2(122 + i * 26, 38), 4, Color(1, 1, 1, 0.35))
	# Pillow with seam + soft shading.
	draw_rect(Rect2(pos + Vector2(18, -4), Vector2(88, 34)), Color.WHITE)
	draw_rect(Rect2(pos + Vector2(18, -4), Vector2(88, 34)),
		Color(0.80, 0.80, 0.76), false, 2.6)
	_ellipse(pos + Vector2(62, 20), Vector2(36, 8), Color(0.93, 0.92, 0.88))
	# Legs + slippers under the bed.
	draw_rect(Rect2(pos + Vector2(18, 54), Vector2(16, 26)), Color(0.42, 0.30, 0.19))
	draw_rect(Rect2(pos + Vector2(262, 54), Vector2(16, 26)), Color(0.42, 0.30, 0.19))
	for dx: float in [120.0, 152.0]:
		_ellipse(pos + Vector2(dx, 88), Vector2(17, 7), Color(0.92, 0.55, 0.62))
		_ellipse(pos + Vector2(dx - 8, 85), Vector2(9, 6), Color(0.96, 0.68, 0.74))


func _draw_rug() -> void:
	# Patterned rug: rings, diamond motifs, fringe.
	_ellipse(Vector2(622, 626), Vector2(322, 60), Color(0.72, 0.30, 0.34))
	_ellipse(Vector2(622, 626), Vector2(292, 52), Color(0.86, 0.48, 0.44))
	_ellipse(Vector2(622, 626), Vector2(248, 42), Color(0.94, 0.72, 0.54))
	_ellipse(Vector2(622, 626), Vector2(196, 32), Color(0.97, 0.84, 0.64))
	for i in range(9):
		var x := 622.0 + (float(i) - 4.0) * 52.0
		var y := 626.0 + (6.0 if i % 2 else -6.0)
		_poly([Vector2(x, y - 11), Vector2(x + 15, y), Vector2(x, y + 11),
			Vector2(x - 15, y)], Color(0.78, 0.36, 0.38, 0.75))
		draw_circle(Vector2(x, y), 3.2, Color(0.98, 0.90, 0.70))
	for i in range(17):
		var x := 622.0 + (float(i) - 8.0) * 36.0
		draw_line(Vector2(x, 680), Vector2(x - 4, 694), Color(0.94, 0.82, 0.62), 2.4)


func _draw_bowl(center: Vector2) -> void:
	_shadow(center + Vector2(0, 14), Vector2(52, 11))
	_poly([center + Vector2(-46, -10), center + Vector2(46, -10),
		center + Vector2(31, 17), center + Vector2(-31, 17)], Color(0.28, 0.52, 0.82))
	_poly([center + Vector2(-46, -10), center + Vector2(-8, -10),
		center + Vector2(-16, 17), center + Vector2(-31, 17)], Color(1, 1, 1, 0.14))
	_ellipse(center + Vector2(0, -10), Vector2(46, 11), Color(0.55, 0.78, 0.95))
	_ellipse(center + Vector2(0, -10), Vector2(38, 8), Color(0.70, 0.52, 0.34))
	for i in range(8):
		draw_circle(center + Vector2(-27 + i * 8, -13 - (i % 3) * 3), 5.2,
			Color(0.62, 0.44, 0.26))
		draw_circle(center + Vector2(-28 + i * 8, -15 - (i % 3) * 3), 1.8,
			Color(0.78, 0.60, 0.40))
	draw_arc(center + Vector2(0, 2), 34, 0.15 * PI, 0.85 * PI, 28,
		Color(0.92, 0.76, 0.36), 3.0, true)


func _draw_plant(base: Vector2) -> void:
	_shadow(base + Vector2(0, 8), Vector2(44, 10))
	_poly([base + Vector2(-32, -48), base + Vector2(32, -48),
		base + Vector2(23, 4), base + Vector2(-23, 4)], Color(0.78, 0.42, 0.30))
	_poly([base + Vector2(-32, -48), base + Vector2(-6, -48),
		base + Vector2(-10, 4), base + Vector2(-23, 4)], Color(1, 1, 1, 0.13))
	draw_rect(Rect2(base + Vector2(-36, -58), Vector2(72, 13)), Color(0.70, 0.37, 0.26))
	_ellipse(base + Vector2(0, -56), Vector2(30, 6), Color(0.36, 0.26, 0.18))
	# Layered leaves, back row darker.
	for layer in range(2):
		for i in range(7):
			var angle := -PI / 2 + (float(i) - 3.0) * 0.36 + layer * 0.16
			var len := 66.0 - layer * 16.0
			var tip := base + Vector2(cos(angle) * len, -56 + sin(angle) * (len + 12.0))
			var sway := sin(_time * 1.3 + float(i) + layer) * 2.4
			tip.x += sway
			draw_line(base + Vector2(0, -56), tip,
				Color(0.24, 0.50, 0.26) if layer == 0 else Color(0.30, 0.62, 0.32),
				5.0, true)
			_ellipse(tip, Vector2(16 - layer * 3, 8),
				Color(0.32, 0.66, 0.34) if layer == 0 else Color(0.42, 0.78, 0.42))


func _draw_door() -> void:
	var x := DOOR_X
	var top := 196.0
	_shadow(Vector2(x, FLOOR_Y + 16), Vector2(96, 14))
	# Frame with depth, door slab with wood grain, panels, knob, window.
	draw_rect(Rect2(x - 84, top - 16, 168, FLOOR_Y - top + 16), Color(0.40, 0.29, 0.18))
	draw_rect(Rect2(x - 72, top - 6, 144, FLOOR_Y - top + 6), Color(0.52, 0.38, 0.25))
	draw_rect(Rect2(x - 64, top, 128, FLOOR_Y - top), Color(0.64, 0.45, 0.28))
	for i in range(6):
		var gx := x - 48.0 + i * 19.0
		draw_line(Vector2(gx, top + 8), Vector2(gx + sin(float(i) * 2.1) * 4.0, FLOOR_Y - 8),
			Color(0.54, 0.37, 0.22, 0.65), 2.4)
	for panel_y in [top + 104, top + 224]:
		draw_rect(Rect2(x - 46, panel_y, 92, 96), Color(0.58, 0.40, 0.25))
		draw_rect(Rect2(x - 46, panel_y, 92, 96), Color(0.48, 0.33, 0.20), false, 4.0)
		draw_rect(Rect2(x - 38, panel_y + 8, 76, 80), Color(0.62, 0.44, 0.28), false, 2.4)
	# Round window with sky + cross muntin.
	draw_circle(Vector2(x, top + 54), 31, Color(0.75, 0.90, 0.97))
	draw_circle(Vector2(x + 12, top + 42), 9, Color(1.0, 0.90, 0.50))
	_ellipse(Vector2(x - 12, top + 66), Vector2(20, 8), Color(0.50, 0.78, 0.46))
	draw_arc(Vector2(x, top + 54), 31, 0, TAU, 40, Color(0.42, 0.30, 0.19), 7.0, true)
	draw_line(Vector2(x - 31, top + 54), Vector2(x + 31, top + 54),
		Color(0.42, 0.30, 0.19), 4.0)
	# Knob plate + knob with highlight, hinges.
	draw_rect(Rect2(x + 42, top + 168, 14, 34), Color(0.85, 0.68, 0.30))
	draw_circle(Vector2(x + 49, top + 185), 9, Color(0.95, 0.78, 0.30))
	draw_circle(Vector2(x + 46, top + 182), 3, Color(1, 1, 1, 0.85))
	for hinge_y in [top + 70, top + 250]:
		draw_rect(Rect2(x - 70, hinge_y, 12, 26), Color(0.35, 0.28, 0.20))
	# Welcome mat with paw print + paw trail across the floor.
	_ellipse(Vector2(x, FLOOR_Y + 34), Vector2(92, 21), Color(0.32, 0.58, 0.80))
	_ellipse(Vector2(x, FLOOR_Y + 34), Vector2(78, 16), Color(0.40, 0.68, 0.90))
	_ellipse(Vector2(x, FLOOR_Y + 38), Vector2(13, 9), Color(1, 1, 1, 0.55))
	for toe in [Vector2(-17, -8), Vector2(-6, -12), Vector2(6, -12), Vector2(17, -8)]:
		draw_circle(Vector2(x, FLOOR_Y + 34) + toe, 4.6, Color(1, 1, 1, 0.55))
	for i in range(4):
		var px := x - 150.0 - i * 58.0
		var py := FLOOR_Y + 56.0 + (15.0 if i % 2 == 0 else -4.0)
		_ellipse(Vector2(px, py), Vector2(11, 8), Color(0.20, 0.10, 0.04, 0.18))
		for toe in range(3):
			draw_circle(Vector2(px - 9 + toe * 9, py - 11), 3.4,
				Color(0.20, 0.10, 0.04, 0.18))


func _draw_lamp(pos: Vector2) -> void:
	# Hanging lamp: cord, shade, warm radial glow (layered, breathing).
	var glow := 0.16 + 0.025 * sin(_time * 1.6)
	for i in range(5):
		var r := 150.0 - i * 26.0
		draw_circle(pos + Vector2(0, 118), r, Color(1.0, 0.86, 0.52, glow * 0.32))
	draw_line(pos, pos + Vector2(0, 58), Color(0.30, 0.24, 0.18), 4.0)
	draw_circle(pos + Vector2(0, 4), 7, Color(0.42, 0.32, 0.22))
	_poly([pos + Vector2(-17, 58), pos + Vector2(17, 58),
		pos + Vector2(44, 108), pos + Vector2(-44, 108)], Color(1.0, 0.78, 0.40))
	_poly([pos + Vector2(-17, 58), pos + Vector2(-2, 58),
		pos + Vector2(-16, 108), pos + Vector2(-44, 108)], Color(1, 1, 1, 0.16))
	draw_line(pos + Vector2(-44, 108), pos + Vector2(44, 108),
		Color(0.88, 0.64, 0.28), 4.0)
	draw_circle(pos + Vector2(0, 114), 11, Color(1.0, 0.93, 0.62))
	draw_circle(pos + Vector2(-3, 110), 4, Color.WHITE)


func _draw_side_decor() -> void:
	# Left wall: hanging plant in a macrame pot.
	var hook := Vector2(88, 150)
	draw_line(Vector2(88, 84), hook, Color(0.55, 0.44, 0.32), 3.0)
	_poly([hook + Vector2(-26, 10), hook + Vector2(26, 10),
		hook + Vector2(17, 44), hook + Vector2(-17, 44)], Color(0.72, 0.46, 0.34))
	for i in range(7):
		var angle := -PI / 2 + (float(i) - 3.0) * 0.40
		var tip := hook + Vector2(cos(angle) * 44, 8 + sin(angle) * 48)
		draw_line(hook + Vector2(0, 10), tip, Color(0.30, 0.60, 0.32), 4.0, true)
		_ellipse(tip, Vector2(12, 7), Color(0.40, 0.74, 0.40))
	for i in range(4):
		var vine := hook + Vector2(-18 + i * 12, 44)
		draw_line(vine, vine + Vector2(sin(_time * 1.2 + i) * 3.0, 52 + i * 9),
			Color(0.34, 0.64, 0.36), 3.0, true)
	# Right wall: round wall clock (slight perspective squash).
	var clock := Vector2(1192, 212)
	_ellipse(clock, Vector2(40, 46), Color(0.45, 0.32, 0.20))
	_ellipse(clock, Vector2(34, 40), Color(0.97, 0.94, 0.87))
	for i in range(12):
		var a := TAU * float(i) / 12.0
		draw_circle(clock + Vector2(cos(a) * 27, sin(a) * 32), 2.4,
			Color(0.35, 0.28, 0.20))
	draw_line(clock, clock + Vector2(0, -26), Color(0.25, 0.20, 0.15), 4.0)
	draw_line(clock, clock + Vector2(16, 10), Color(0.25, 0.20, 0.15), 4.0)
	draw_circle(clock, 4, Color(0.85, 0.40, 0.35))
	# Side-wall wainscot lines following perspective.
	draw_line(Vector2(0, 560), Vector2(BACK_LEFT, FLOOR_Y - 92),
		Color(0.72, 0.58, 0.42, 0.8), 6.0)
	draw_line(Vector2(W, 560), Vector2(BACK_RIGHT, FLOOR_Y - 92),
		Color(0.70, 0.55, 0.40, 0.8), 6.0)


# ------------------------------------------------- shop / playground art

func _owned(id: String) -> bool:
	if not store.loaded:
		return false
	var s: Dictionary = store.state()
	var decorations: Array = s.get("OwnedDecorations", []) \
		if typeof(s.get("OwnedDecorations", [])) == TYPE_ARRAY else []
	var inventory: Dictionary = s.get("Inventory", {}) \
		if typeof(s.get("Inventory", {})) == TYPE_DICTIONARY else {}
	return id in decorations or int(inventory.get(id, 0)) > 0


func _draw_owned_decorations() -> void:
	# Bought decorations appear in the house (state owned by Core).
	if _owned("star-rug"):
		for i in range(7):
			var c := Vector2(622 + (float(i) - 3.0) * 62.0,
				612 + (14.0 if i % 2 else -10.0))
			_star(c, 11.0, Color(1.0, 0.88, 0.40, 0.9))
	if _owned("moon-lamp"):
		var base := Vector2(452, 512)
		_shadow(base + Vector2(0, 6), Vector2(30, 8))
		draw_line(base, base + Vector2(0, -64), Color(0.40, 0.30, 0.20), 6.0)
		draw_circle(base + Vector2(0, -86), 30, Color(1.0, 0.90, 0.55, 0.30))
		draw_circle(base + Vector2(0, -86), 21, Color(1.0, 0.90, 0.55))
		draw_circle(base + Vector2(10, -92), 17, Color(0.94, 0.85, 0.68))
	if _owned("plant-pot"):
		_draw_plant(Vector2(1120, 560))
	if _owned("toy-ball"):
		_ball(Vector2(756, 606), 21.0)


func _star(center: Vector2, radius: float, color: Color) -> void:
	var points := PackedVector2Array()
	for i in range(10):
		var a := -PI / 2 + TAU * float(i) / 10.0
		var r := radius if i % 2 == 0 else radius * 0.45
		points.append(center + Vector2(cos(a) * r, sin(a) * r))
	draw_colored_polygon(points, color)


func _ball(center: Vector2, radius: float) -> void:
	_shadow(center + Vector2(0, radius * 0.85), Vector2(radius, radius * 0.28))
	draw_circle(center, radius, Color(0.92, 0.42, 0.40))
	draw_arc(center, radius * 0.72, 0.2, PI - 0.2, 24, Color.WHITE, 5.0, true)
	draw_arc(center, radius * 0.72, PI + 0.2, TAU - 0.2, 24,
		Color(0.35, 0.62, 0.90), 5.0, true)
	draw_circle(center + Vector2(-radius * 0.35, -radius * 0.4),
		radius * 0.2, Color(1, 1, 1, 0.75))


func _draw_shop() -> void:
	# Cozy shop interior: striped awning, warm wall, plank floor,
	# shelf silhouettes behind the item cards, hanging sign lights.
	draw_rect(Rect2(0, 0, W, H), Color(0.96, 0.88, 0.74))
	for i in range(16):
		var x := float(i) * 80.0
		_poly([Vector2(x, 70), Vector2(x + 80, 70), Vector2(x + 64, 118),
			Vector2(x + 16, 118)],
			Color(0.82, 0.38, 0.36) if i % 2 == 0 else Color(0.98, 0.94, 0.86))
	draw_rect(Rect2(0, 596, W, H - 596), Color(0.62, 0.44, 0.28))
	for i in range(13):
		draw_line(Vector2(i * 106.0, 596), Vector2(i * 106.0 - 30, H),
			Color(0.50, 0.35, 0.21, 0.8), 3.0)
	_ellipse(Vector2(640, 652), Vector2(360, 44), Color(1.0, 0.86, 0.55, 0.12))
	for i in range(9):
		var x := 90.0 + i * 140.0
		draw_line(Vector2(x, 118), Vector2(x, 142), Color(0.40, 0.30, 0.20), 2.4)
		draw_circle(Vector2(x, 150), 17, Color(1.0, 0.88, 0.50, 0.30))
		draw_circle(Vector2(x, 150), 8, Color(1.0, 0.90, 0.55))
	# Card backgrounds + item icons (drawn here, under the UI labels).
	for i in range(SHOP_ITEMS.size()):
		var id := str(SHOP_ITEMS[i][0])
		var pos := SHOP_ORIGIN + Vector2((i % 4) * (CARD.x + 14),
			(i / 4) * (CARD.y + 14))
		var style := StyleBoxFlat.new()
		style.bg_color = Color(1, 0.98, 0.92, 0.97)
		style.corner_radius_top_left = 14
		style.corner_radius_top_right = 14
		style.corner_radius_bottom_left = 14
		style.corner_radius_bottom_right = 14
		style.shadow_color = Color(0, 0, 0, 0.30)
		style.shadow_size = 6
		style.shadow_offset = Vector2(0, 3)
		style.border_color = Color(0.85, 0.72, 0.50)
		style.border_width_bottom = 3
		draw_style_box(style, Rect2(pos, CARD))
		_draw_item_icon(id, pos + Vector2(CARD.x / 2, 48))


func _draw_item_icon(id: String, c: Vector2) -> void:
	match id:
		"apple":
			draw_circle(c + Vector2(-11, 6), 21, Color(0.86, 0.30, 0.30))
			draw_circle(c + Vector2(11, 6), 21, Color(0.90, 0.36, 0.34))
			draw_line(c, c + Vector2(3, -24), Color(0.45, 0.32, 0.20), 4.0)
			_ellipse(c + Vector2(16, -22), Vector2(13, 7), Color(0.38, 0.72, 0.38))
			draw_circle(c + Vector2(-13, -4), 6, Color(1, 1, 1, 0.7))
		"cake":
			draw_rect(Rect2(c + Vector2(-34, -2), Vector2(68, 30)),
				Color(0.96, 0.72, 0.80))
			draw_rect(Rect2(c + Vector2(-34, -16), Vector2(68, 16)),
				Color(1.0, 0.92, 0.96))
			for dx in [-20.0, 0.0, 20.0]:
				draw_circle(c + Vector2(dx, -24), 8, Color(0.86, 0.30, 0.38))
			draw_rect(Rect2(c + Vector2(-40, 28), Vector2(80, 6)),
				Color(0.75, 0.78, 0.85))
		"star-candy":
			_star(c, 34.0, Color(1.0, 0.85, 0.35))
			_star(c, 20.0, Color(1.0, 0.93, 0.60))
			draw_circle(c, 6, Color(0.92, 0.55, 0.30))
		"sprout-snack":
			draw_line(c + Vector2(0, 26), c + Vector2(0, -8),
				Color(0.30, 0.62, 0.32), 6.0)
			_ellipse(c + Vector2(-17, -16), Vector2(18, 10), Color(0.42, 0.78, 0.42))
			_ellipse(c + Vector2(17, -22), Vector2(18, 10), Color(0.50, 0.84, 0.48))
			_ellipse(c + Vector2(0, 30), Vector2(30, 9), Color(0.55, 0.40, 0.26))
		"toy-ball":
			_ball(c + Vector2(0, 4), 30.0)
		"moon-lamp":
			draw_circle(c, 30, Color(1.0, 0.90, 0.55))
			draw_circle(c + Vector2(13, -7), 24, Color(1, 0.98, 0.92))
			_star(c + Vector2(24, 18), 10.0, Color(1.0, 0.85, 0.35))
		"star-rug":
			_ellipse(c + Vector2(0, 8), Vector2(46, 22), Color(0.72, 0.30, 0.34))
			_ellipse(c + Vector2(0, 8), Vector2(36, 16), Color(0.94, 0.72, 0.54))
			_star(c + Vector2(0, 6), 13.0, Color(1.0, 0.88, 0.40))
		"plant-pot":
			_poly([c + Vector2(-22, 2), c + Vector2(22, 2),
				c + Vector2(16, 34), c + Vector2(-16, 34)],
				Color(0.78, 0.42, 0.30))
			for i in range(5):
				var angle := -PI / 2 + (float(i) - 2.0) * 0.42
				var tip := c + Vector2(cos(angle) * 34, sin(angle) * 40)
				draw_line(c + Vector2(0, 2), tip, Color(0.30, 0.62, 0.32), 4.0)
				_ellipse(tip, Vector2(12, 7), Color(0.42, 0.78, 0.42))


func _draw_playground() -> void:
	# Sunny park: sky, sun, clouds, hills, grass, trees, fence,
	# swing (animated), slide, ball, flowers.
	for i in range(18):
		var t := float(i) / 18.0
		draw_rect(Rect2(0, t * 470, W, 470 / 18.0 + 1),
			Color(0.52, 0.79, 0.97).lerp(Color(0.86, 0.94, 0.99), t))
	draw_circle(Vector2(1136, 150), 62, Color(1.0, 0.92, 0.55, 0.35))
	draw_circle(Vector2(1136, 150), 42, Color(1.0, 0.90, 0.48))
	for cloud in [Vector2(210, 150), Vector2(560, 116), Vector2(880, 168)]:
		var drift := sin(_time * 0.10 + cloud.x) * 9.0
		_ellipse(cloud + Vector2(drift, 0), Vector2(66, 22), Color(1, 1, 1, 0.95))
		_ellipse(cloud + Vector2(40 + drift, 8), Vector2(46, 17), Color(1, 1, 1, 0.95))
		_ellipse(cloud + Vector2(-42 + drift, 9), Vector2(40, 15), Color(1, 1, 1, 0.9))
	_poly([Vector2(0, 470), Vector2(0, 392), Vector2(300, 330),
		Vector2(620, 402), Vector2(940, 338), Vector2(W, 404),
		Vector2(W, 470)], Color(0.58, 0.82, 0.50))
	draw_rect(Rect2(0, 470, W, H - 470), Color(0.46, 0.76, 0.42))
	for i in range(40):
		var x := fmod(float(i * 173), W)
		var y := 492.0 + fmod(float(i * 97), 200.0)
		draw_line(Vector2(x, y), Vector2(x - 3, y - 11),
			Color(0.36, 0.68, 0.34), 2.4)
		if i % 5 == 0:
			draw_circle(Vector2(x + 8, y - 6), 4.2,
				[Color(0.95, 0.50, 0.60), Color(1.0, 0.86, 0.42),
					Color.WHITE][i % 3])
	# Fence + trees.
	for i in range(17):
		var x := 24.0 + i * 76.0
		draw_rect(Rect2(x, 438, 11, 52), Color(0.88, 0.80, 0.66))
	draw_rect(Rect2(0, 452, W, 8), Color(0.82, 0.73, 0.58))
	for tree_x in [96.0, 1188.0]:
		draw_line(Vector2(tree_x, 500), Vector2(tree_x, 392),
			Color(0.45, 0.32, 0.20), 17.0)
		for offset in [Vector2(0, -142), Vector2(-52, -104), Vector2(52, -104),
				Vector2(0, -88)]:
			draw_circle(Vector2(tree_x, 500) + offset, 52, Color(0.34, 0.68, 0.36))
			draw_circle(Vector2(tree_x, 500) + offset + Vector2(-14, -14),
				30, Color(0.42, 0.78, 0.42))
	# Swing frame + animated seat.
	var top := Vector2(330, 252)
	draw_line(Vector2(196, 620), top, Color(0.30, 0.52, 0.78), 11.0)
	draw_line(Vector2(464, 620), top + Vector2(0, 0), Color(0.30, 0.52, 0.78), 11.0)
	draw_line(Vector2(188, 252), Vector2(472, 252), Color(0.24, 0.44, 0.70), 11.0)
	var seat := Vector2(330 + sin(_swing_angle) * 150.0,
		452 - (1.0 - cos(_swing_angle)) * 60.0)
	draw_line(Vector2(292, 252), seat + Vector2(-38, 34), Color(0.35, 0.30, 0.26), 4.0)
	draw_line(Vector2(368, 252), seat + Vector2(38, 34), Color(0.35, 0.30, 0.26), 4.0)
	draw_rect(Rect2(seat + Vector2(-52, 34), Vector2(104, 13)),
		Color(0.86, 0.44, 0.36))
	# Slide: ladder, platform, chute.
	draw_rect(Rect2(772, 322, 96, 16), Color(0.30, 0.58, 0.86))
	for i in range(5):
		draw_line(Vector2(788, 352 + i * 52), Vector2(852, 352 + i * 52),
			Color(0.55, 0.58, 0.64), 7.0)
	draw_line(Vector2(788, 338), Vector2(788, 618), Color(0.42, 0.46, 0.52), 9.0)
	draw_line(Vector2(852, 338), Vector2(852, 618), Color(0.42, 0.46, 0.52), 9.0)
	_poly([Vector2(868, 330), Vector2(1046, 560), Vector2(1078, 600),
		Vector2(986, 600), Vector2(852, 386)], Color(0.94, 0.62, 0.30))
	_poly([Vector2(884, 344), Vector2(1032, 552), Vector2(1050, 580),
		Vector2(986, 580), Vector2(868, 392)], Color(0.98, 0.74, 0.42))
	_ball(_ball_pos, 27.0)
