extends Node2D

## LifePet game world — themed character homes + shop + playground
## (v0.3.0 professional graphics rebuild). Each character's home tells its own story (Lux: star-mage
## cave hideout, Pixel: sprout garden, Bolt: tech station, Ember:
## forest cabin); the theme mapping lives in LifePet.Core character
## definitions, this shell only draws it. Ambient home activity
## (reading, napping, charging...) is presentation only and never
## computes needs/economy rules.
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
## Ambient home spots per character: [position, bubble key]. Display
## only; spots avoid the stats panel (bottom-left) and picker.
const AMBIENT_SPOTS := {
	"lux": [[Vector2(720, 452), "ambient.lux.reading"],
		[Vector2(392, 446), "ambient.lux.throne"],
		[Vector2(470, 500), "ambient.lux.skull"],
		[Vector2(900, 460), "ambient.lux.potion"]],
	"pixel": [[Vector2(430, 460), "ambient.pixel.sun"],
		[Vector2(440, 500), "ambient.pixel.basket"],
		[Vector2(760, 490), "ambient.pixel.flowers"]],
	"bolt": [[Vector2(420, 470), "ambient.bolt.charge"],
		[Vector2(620, 460), "ambient.bolt.screen"],
		[Vector2(780, 500), "ambient.bolt.robot"]],
	"ember": [[Vector2(440, 500), "ambient.ember.bed"],
		[Vector2(770, 490), "ambient.ember.food"],
		[Vector2(650, 460), "ambient.ember.window"]],
}
const STAGE_IDS := ["egg", "baby", "teen", "adult", "legend"]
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

var bubble_panel: Panel
var bubble_label: Label
var stage_label: Label
var stat_name_labels: Dictionary = {}
var fade_rect: ColorRect
var _status_override_until := 0.0
var _ambient_timer := 3.0
var _ambient_generation := 0
var _ambient_tween: Tween
var _ambient_index := -1
var _last_character := ""
var _home_textures: Dictionary = {}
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
	pet.scale = Vector2(0.98, 0.98)
	pet.position = PET_HOME
	add_child(pet)
	_seen_result_id = str(store.last_intent_result().get("IntentId", ""))
	for arg in OS.get_cmdline_user_args():
		if arg.begins_with("--lifepet-view="):
			view = arg.trim_prefix("--lifepet-view=")
		if arg.begins_with("--lifepet-swing="):
			_swing_angle = float(arg.trim_prefix("--lifepet-swing="))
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
		# Pet feet stay on the animated seat: seat centre travels
		# on the chain arc (pivot y=240, length 242, centre x=257).
		pet.position = Vector2(151 + sin(_swing_angle) * 242.0,
			260 - (1.0 - cos(_swing_angle)) * 242.0)
	_ambient_tick(delta)
	if bubble_panel.visible and is_instance_valid(pet):
		bubble_panel.position = Vector2(clampf(pet.position.x - 110, 16, W - 256), clampf(pet.position.y - 318, 132, H - 90))
		bubble_label.position = bubble_panel.position + Vector2(14, 8)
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
	title_label.size = Vector2(500, 40)
	title_label.clip_text = true
	whistle_button = _button(layer, Vector2(560, 21), Vector2(240, 40), _on_whistle)
	outside_button = _button(layer, Vector2(812, 21), Vector2(240, 40), _on_go_outside)
	language_button = _button(layer, Vector2(1064, 21), Vector2(182, 40), _toggle_language)

	# Status pill under the top bar.
	_panel(layer, Rect2(14, 80, 520, 40), Color(0.10, 0.14, 0.10, 0.78), 20)
	status_label = _label(layer, Vector2(34, 88), 19, Color(1, 0.95, 0.75))
	status_label.size = Vector2(480, 32)
	status_label.clip_text = true
	status_label.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS

	# Note on the door when the house is empty.
	note_label = _label(layer, Vector2(DOOR_X - 92, 330), 18, Color(0.25, 0.18, 0.10))
	note_label.size = Vector2(184, 64)
	note_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	note_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER

	# Character speech bubble (personality reaction) — separate from
	# the status pill (system notification) so they never duplicate.
	bubble_panel = _panel(layer, Rect2(478, 106, 220, 52),
		Color(1, 1, 1, 0.95), 16)
	bubble_label = _label(layer, Vector2(492, 114), 16, Color(0.12, 0.16, 0.12))
	bubble_label.size = Vector2(192, 40)
	bubble_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	bubble_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	bubble_panel.visible = false
	bubble_label.visible = false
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
	# Soft fade overlay for character/home transitions.
	fade_rect = ColorRect.new()
	fade_rect.color = Color(0.05, 0.05, 0.10, 0.0)
	fade_rect.size = Vector2(W, H)
	fade_rect.mouse_filter = Control.MOUSE_FILTER_IGNORE
	layer.add_child(fade_rect)
	_apply_texts()


func _build_stats_panel(layer: Node) -> void:
	_panel(layer, Rect2(14, 508, 356, 198), Color(0.07, 0.11, 0.09, 0.88), 16)
	level_label = _label(layer, Vector2(34, 516), 20, Color(1, 0.90, 0.55))
	level_label.size = Vector2(316, 28)
	level_label.clip_text = true
	stage_label = _label(layer, Vector2(34, 546), 15, Color(0.85, 0.92, 0.85))
	stage_label.size = Vector2(316, 24)
	stage_label.clip_text = true
	var rows := [
		["Health", "game.statsHealth", Color(0.35, 0.85, 0.45)],
		["Hunger", "game.statsHunger", Color(0.98, 0.65, 0.30)],
		["Happiness", "game.statsHappiness", Color(0.98, 0.55, 0.70)],
		["Energy", "game.statsEnergy", Color(0.40, 0.75, 0.98)],
	]
	var y := 582.0
	for row in rows:
		var name_label := _label(layer, Vector2(34, y - 4), 16, Color(0.88, 0.94, 0.88))
		name_label.name = "stat_name_" + row[0]
		name_label.set_meta("key", row[1])
		name_label.add_to_group("stat_names")
		stat_name_labels[row[0]] = name_label
		var bar := ProgressBar.new()
		bar.position = Vector2(128, y)
		bar.size = Vector2(170, 13)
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
		stat_values[row[0]] = _label(layer, Vector2(308, y - 4), 15, Color.WHITE)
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
	button.add_theme_color_override("font_disabled_color", Color(1, 1, 1, 0.82))
	for state_name in ["normal", "hover", "pressed", "disabled"]:
		var style := StyleBoxFlat.new()
		style.bg_color = {
			"normal": Color(0.16, 0.42, 0.24),
			"hover": Color(0.22, 0.55, 0.30),
			"pressed": Color(0.12, 0.34, 0.19),
			"disabled": Color(0.09, 0.15, 0.11, 0.92),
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
	_cancel_ambient()
	view = v
	if not _animating and store.loaded and store.location() == "Home":
		pet.position = PET_HOME if v == "house" else \
			Vector2(1118, 438) if v == "shop" else Vector2(640, 500)
		pet.scale = Vector2(0.60, 0.60) if v == "shop" else Vector2(0.98, 0.98)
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
	# Hunger: higher number = hungrier; say so on the label itself.
	if stat_name_labels.has("Hunger"):
		stat_name_labels["Hunger"].text = t("game.statsHunger") + " ↑"
		stat_name_labels["Hunger"].tooltip_text = t("game.hungerHint")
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
	# Door note fully cleared/hidden once the pet is home again —
	# no stale faded label left on the door after the animation.
	if loc != "Home":
		bubble_panel.visible = false
		bubble_label.visible = false
	note_label.visible = note_label.text != ""
	note_label.modulate = Color(1, 1, 1, 1)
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
	# Status pill = system notification / presence. Intent results
	# override it briefly, then it returns to the clear presence
	# text (home / desktop / sleeping on an app).
	if _time >= _status_override_until:
		# Sovereign lock reads differently in the house too: the seal
		# holds until real activity, a whistle will not open it.
		status_label.text = t("ability.lux.sovereign") \
			if bool(s.get("LuxSovereignLock", false)) \
			else t("game.atHome") if loc == "Home" \
			else t("game.sleepingOnApp") if loc == "SleepingOnApp" \
			else t("game.outside")
	# Character/home transition: soft fade when the character (and
	# therefore the home theme) changes under us.
	var character_now: String = store.character_id()
	if _last_character != "" and character_now != _last_character \
			and view == "house" and not _animating:
		_fade_transition()
	_last_character = character_now
	# Evolution stage name comes from the character's own definition
	# (Lux: dormant star lantern, Bolt: dormant core...), never a
	# generic "egg" for everyone.
	var stage_index := clampi(int(s.get("EvolutionStage", 0)), 0, 4)
	stage_label.text = t("character.%s.stage.%s" % [
		character_now, STAGE_IDS[stage_index]])
	level_label.text = "⭐ " + t("game.level").replace(
		"{level}", str(int(s.get("Level", 1))))
	if character_now == "lux":
		level_label.text += " · " + t("ability.lux.starCore").replace(
			"{level}", str(int(s.get("LuxStarCoreLevel", 0))))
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
	_cancel_ambient()
	var id: String = store.append_intent(type, extra)
	if id == "":
		status_label.text = t("game.noState")
		return
	_pending_intent_id = id
	status_label.text = t("game.intentWaiting") if type == "whistle_home" \
		else t("game.intentWaitingGeneric")
	_status_override_until = _time + 30.0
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
	# Notification goes to the status pill only; the bubble is the
	# character's own reaction, never a copy of the notification.
	status_label.text = t(str(result.get("ReasonKey", "")))
	_status_override_until = _time + 4.0
	if type == "select_character" and bool(result.get("Accepted", false)):
		status_label.text = t("game.character.selected") + " " + \
			_character_name(store.character_id())
		_show_bubble(t("character.%s.greeting" % store.character_id()), 3.2)
		_animate_swap()
		return
	if not bool(result.get("Accepted", false)):
		_refresh()
		return
	if type == "play":
		_animate_play(str(result.get("ActivityId", "")))
		return
	if type in ["buy_item", "use_item"]:
		_show_bubble(t(str(result.get("ReasonKey", ""))), 2.6)
		status_label.text = t("game.atHome")
		_status_override_until = _time + 4.0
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
		tween.tween_property(pet, "position", Vector2(151, 260), 0.45)
		for i in range(3):
			tween.tween_property(self, "_swing_angle", 0.5, 0.42) \
				.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
			tween.tween_property(self, "_swing_angle", -0.5, 0.42) \
				.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
		tween.tween_property(self, "_swing_angle", 0.0, 0.3)
	elif activity == "slide":
		tween.tween_property(pet, "position", Vector2(925, 335), 0.5)
		tween.tween_property(pet, "position", Vector2(790, 512), 0.65) \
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


func _fade_transition() -> void:
	var tween := create_tween()
	tween.tween_property(fade_rect, "color:a", 0.55, 0.22)
	tween.tween_property(fade_rect, "color:a", 0.0, 0.38)


func _show_bubble(text: String, seconds: float) -> void:
	bubble_label.text = text
	bubble_panel.visible = true
	bubble_label.visible = true
	var generation := _ambient_generation
	await get_tree().create_timer(seconds).timeout
	if generation == _ambient_generation:
		bubble_panel.visible = false
		bubble_label.visible = false


func _animate_swap() -> void:
	# Soft fade + little hop so the new character introduces itself
	# in its own home.
	_fade_transition()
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
	bubble_panel.visible = false
	bubble_label.visible = false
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
	var character: String = store.character_id() if store.loaded else "pixel"
	# Painted home background (image-generated, hand-painted style
	# matching Lux's sprite) with animated light/particle overlays
	# and the character + decorations layered on top in Godot.
	# The vector themed homes remain as a fallback if the painted
	# file is missing, so a partial clone still renders a home.
	var background := _home_texture(character)
	if background != null:
		draw_texture_rect(background, Rect2(0, 0, W, H), false)
		_draw_home_overlays(character)
	else:
		match character:
			"lux":
				_draw_lux_home()
			"bolt":
				_draw_bolt_home()
			"ember":
				_draw_ember_home()
			_:
				_draw_pixel_home()
	if background != null:
		_draw_home_props(character)
	_draw_owned_decorations()
	_draw_vignette(character)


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
	# Bought decorations appear in every home as Blender-rendered
	# props (v0.3.0), tinted toward the home's palette with a soft
	# contact shadow so they sit on the painted floor instead of
	# floating over it. Ownership state is owned by Core.
	var character: String = store.character_id() if store.loaded else "pixel"
	var tint := Color.WHITE
	match character:
		"lux": tint = Color(0.86, 0.84, 1.0)
		"bolt": tint = Color(0.88, 0.95, 1.0)
		"ember": tint = Color(1.0, 0.92, 0.82)
		"pixel": tint = Color(0.96, 1.0, 0.90)
	if _owned("star-rug"):
		var rug := _prop_texture("star-rug")
		if rug != null:
			_shadow(Vector2(642, 656), Vector2(160, 20))
			draw_texture_rect(rug, Rect2(492, 584, 300, 86), false, Color(tint.r, tint.g, tint.b, 0.94))
	if _owned("moon-lamp"):
		var lamp := _prop_texture("moon-lamp")
		if lamp != null:
			_shadow(Vector2(438, 592), Vector2(38, 10))
			draw_circle(Vector2(438, 466), 52,
				Color(1.0, 0.88, 0.52, 0.16 + 0.04 * sin(_time * 2.2)))
			draw_texture_rect(lamp, Rect2(398, 424, 82, 168), false, tint)
	if _owned("plant-pot"):
		var plant := _prop_texture("plant-pot")
		if plant != null:
			_shadow(Vector2(1062, 604), Vector2(52, 12))
			draw_texture_rect(plant, Rect2(1002, 478, 120, 126), false, tint)
	if _owned("toy-ball"):
		var ball := _prop_texture("toy-ball")
		if ball != null:
			_shadow(Vector2(782, 638), Vector2(34, 9))
			draw_texture_rect(ball, Rect2(748, 574, 68, 68), false, tint)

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
	# Painted shop interior (v0.3.0) at the same level as the homes,
	# with item cards and Blender-rendered item icons layered over
	# the open central wall. Vector interior remains the fallback.
	var background := _environment_texture("shop")
	if background != null:
		draw_texture_rect(background, Rect2(0, 0, W, H), false)
		for i in range(5):
			var x := 210.0 + i * 215.0
			draw_circle(Vector2(x, 150), 52,
				Color(1.0, 0.86, 0.50, 0.10 + 0.03 * sin(_time * 2.0 + i)))
		_magic_particles(Rect2(120, 150, 1040, 430),
			Color(1.0, 0.90, 0.58), 16)
	else:
		draw_rect(Rect2(0, 0, W, H), Color(0.96, 0.88, 0.74))
		draw_rect(Rect2(0, 596, W, H - 596), Color(0.62, 0.44, 0.28))
	# Card backgrounds + item icons (drawn here, under UI labels).
	for i in range(SHOP_ITEMS.size()):
		var id := str(SHOP_ITEMS[i][0])
		var pos := SHOP_ORIGIN + Vector2((i % 4) * (CARD.x + 14),
			(i / 4) * (CARD.y + 14))
		var style := StyleBoxFlat.new()
		style.bg_color = Color(1, 0.98, 0.92, 0.94)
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
		var icon := _item_icon_texture(id)
		if icon != null:
			var tex_size := icon.get_size()
			var fit := minf(88.0 / tex_size.x, 84.0 / tex_size.y)
			var draw_size := tex_size * fit
			draw_texture_rect(icon,
				Rect2(pos + Vector2(CARD.x / 2, 48) - draw_size / 2,
					draw_size), false)
		else:
			_draw_item_icon(id, pos + Vector2(CARD.x / 2, 48))
	_draw_vignette("shop")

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
	# Painted playground (v0.3.0): swing frame and slide are part of
	# the painting; Godot layers the animated ball, drifting pollen,
	# soft shadows and the pet's swing/slide motion over it. The
	# vector park remains the missing-asset fallback.
	var background := _environment_texture("playground")
	if background == null:
		draw_rect(Rect2(0, 0, W, 470), Color(0.62, 0.84, 0.97))
		draw_rect(Rect2(0, 470, W, H - 470), Color(0.46, 0.76, 0.42))
	else:
		draw_texture_rect(background, Rect2(0, 0, W, H), false)
		# Sun glow + drifting pollen in the light.
		draw_circle(Vector2(1080, 120), 120, Color(1.0, 0.94, 0.62, 0.13))
		_magic_particles(Rect2(60, 140, 1160, 430),
			Color(1.0, 0.96, 0.70), 22)
		# Foreground grass silhouettes for depth.
		for i in range(26):
			var x := fmod(float(i * 197), W)
			var sway := sin(_time * 1.6 + i) * 4.0
			draw_line(Vector2(x, H), Vector2(x + sway, H - 34 - (i % 4) * 9),
				Color(0.16, 0.38, 0.18, 0.55), 5.0)
	_draw_swing()
	var ball := _prop_texture("toy-ball")
	_shadow(_ball_pos + Vector2(0, 26), Vector2(30, 8))
	if ball != null:
		draw_texture_rect(ball,
			Rect2(_ball_pos - Vector2(30, 30), Vector2(60, 60)), false)
	else:
		_ball(_ball_pos, 27.0)
	_draw_vignette("playground")

## Animated left swing (v0.3.1): the painted swing was removed
## from the background (tools/asset_pipeline/
## clean_playground_swing.py) and chains + seat are drawn here,
## rotating on the chain arc together with the pet. The right
## painted swing remains scenery.
func _draw_swing() -> void:
	var angle := _swing_angle
	var length := 242.0
	var bottoms: Array[Vector2] = []
	for pivot_x in [227.0, 287.0]:
		var pivot := Vector2(pivot_x, 240)
		var bottom := pivot + Vector2(sin(angle), cos(angle)) * length
		bottoms.append(bottom)
		draw_arc(pivot + Vector2(0, 2), 7, 0, TAU, 20,
			Color(0.16, 0.20, 0.26), 3.0, true)
		draw_line(pivot, bottom, Color(0.20, 0.22, 0.26), 3.4, true)
		for i in range(1, 16):
			var link := pivot.lerp(bottom, float(i) / 16.0)
			draw_arc(link, 3.6, 0, TAU, 12,
				Color(0.32, 0.34, 0.38), 1.8, true)
	var dir := Vector2(cos(angle), -sin(angle))
	var seat_l := bottoms[0] - dir * 24
	var seat_r := bottoms[1] + dir * 24
	var down := Vector2(sin(angle), cos(angle))
	_shadow(Vector2(257 + sin(angle) * length, 512),
		Vector2(58, 10))
	draw_colored_polygon(PackedVector2Array([
		seat_l, seat_r, seat_r + down * 13, seat_l + down * 13]),
		Color(0.16, 0.38, 0.62))
	draw_line(seat_l + down * 2, seat_r + down * 2,
		Color(0.45, 0.68, 0.92), 4.0, true)
	draw_line(seat_l + down * 13, seat_r + down * 13,
		Color(0.08, 0.20, 0.38), 3.0, true)


# ------------------------------------------------- themed homes (0.2.0)
# Each home tells its character's story. All vector, cartoon style
# matching the characters; original designs in each character's own
# palette. Bought decorations are drawn afterwards in every home.

func _ambient_allowed() -> bool:
	if view != "house" or _animating or _pending_intent_id != "":
		return false
	if not store.loaded or store.location() != "Home":
		return false
	# No ambient wandering while sick/critical/dead/sleepy.
	return pet.mood in ["happy", "hungry"]


func _cancel_ambient() -> void:
	_ambient_generation += 1
	if _ambient_tween != null and _ambient_tween.is_valid():
		_ambient_tween.kill()
	if is_instance_valid(pet):
		pet.walking = false
		pet.ambient_pose = ""
	bubble_panel.visible = false
	bubble_label.visible = false
	_ambient_timer = randf_range(6.0, 12.0)


## Ambient life: every few seconds the pet walks to a themed spot in
## its home and does a small activity with a short bubble line.
## Presentation only — no needs/economy rules are computed here.
func _ambient_tick(delta: float) -> void:
	if not _ambient_allowed():
		if bubble_panel.visible and _pending_intent_id == "":
			_cancel_ambient()
		return
	_ambient_timer -= delta
	if _ambient_timer > 0.0:
		return
	_ambient_timer = randf_range(9.0, 16.0)
	var spots: Array = AMBIENT_SPOTS.get(store.character_id(), [])
	if spots.is_empty():
		return
	_ambient_index = (_ambient_index + 1 + randi() % maxi(spots.size() - 1, 1)) \
		% spots.size()
	var spot: Array = spots[_ambient_index]
	var target: Vector2 = spot[0]
	var generation := _ambient_generation
	pet.ambient_pose = ""
	pet.walking = true
	pet.facing = 1.0 if target.x >= pet.position.x else -1.0
	_ambient_tween = create_tween()
	_ambient_tween.tween_property(pet, "position", target, 1.6) \
		.set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	await _ambient_tween.finished
	if generation != _ambient_generation or not _ambient_allowed():
		return
	pet.walking = false
	pet.facing = 1.0
	# Lux lives in his home with painted poses: reading at the
	# library, napping by the throne, playing with the skull.
	pet.ambient_pose = {
		"ambient.lux.reading": "work",
		"ambient.lux.throne": "sleep",
		"ambient.lux.skull": "mischief",
		"ambient.lux.potion": "happy",
	}.get(str(spot[1]), "")
	_show_bubble(t(str(spot[1])), 3.6)


func _candle(pos: Vector2, scale_factor := 1.0) -> void:
	var flicker := 0.85 + 0.15 * sin(_time * 11.0 + pos.x)
	draw_circle(pos + Vector2(0, -34) * scale_factor,
		26.0 * scale_factor, Color(1.0, 0.80, 0.45, 0.20 * flicker))
	draw_rect(Rect2(pos + Vector2(-7, -26) * scale_factor,
		Vector2(14, 26) * scale_factor), Color(0.96, 0.92, 0.82))
	draw_rect(Rect2(pos + Vector2(-7, -26) * scale_factor,
		Vector2(5, 26) * scale_factor), Color(1, 1, 1, 0.5))
	_ellipse(pos + Vector2(0, -36) * scale_factor,
		Vector2(6, 11) * scale_factor * flicker, Color(1.0, 0.72, 0.30))
	_ellipse(pos + Vector2(0, -34) * scale_factor,
		Vector2(3, 6) * scale_factor, Color(1.0, 0.94, 0.70))


func _torch(pos: Vector2) -> void:
	var flicker := 0.85 + 0.15 * sin(_time * 13.0 + pos.y)
	draw_circle(pos, 54.0, Color(1.0, 0.70, 0.35, 0.16 * flicker))
	draw_line(pos + Vector2(0, 16), pos + Vector2(0, 58),
		Color(0.35, 0.24, 0.16), 8.0)
	_poly([pos + Vector2(-13, 18), pos + Vector2(13, 18),
		pos + Vector2(7, 34), pos + Vector2(-7, 34)], Color(0.30, 0.22, 0.18))
	_ellipse(pos + Vector2(0, -6), Vector2(13, 24) * flicker,
		Color(0.98, 0.55, 0.22))
	_ellipse(pos + Vector2(0, -2), Vector2(8, 16) * flicker,
		Color(1.0, 0.80, 0.38))
	_ellipse(pos + Vector2(0, 2), Vector2(4, 9), Color(1.0, 0.95, 0.75))


func _skull(pos: Vector2, scale_factor := 1.0) -> void:
	var bone := Color(0.93, 0.90, 0.82)
	var shade := Color(0.78, 0.74, 0.65)
	_ellipse(pos, Vector2(26, 24) * scale_factor, bone)
	_ellipse(pos + Vector2(-8, -8) * scale_factor,
		Vector2(14, 11) * scale_factor, Color(1, 1, 1, 0.55))
	draw_rect(Rect2(pos + Vector2(-15, 14) * scale_factor,
		Vector2(30, 15) * scale_factor), shade)
	for dx in [-10.0, 0.0, 10.0]:
		draw_line(pos + Vector2(dx, 16) * scale_factor,
			pos + Vector2(dx, 28) * scale_factor, Color(0.45, 0.42, 0.36), 2.4)
	draw_circle(pos + Vector2(-11, 2) * scale_factor, 7.5 * scale_factor,
		Color(0.16, 0.10, 0.24))
	draw_circle(pos + Vector2(11, 2) * scale_factor, 7.5 * scale_factor,
		Color(0.16, 0.10, 0.24))
	# Faint star-magic glow in the eye sockets.
	var glow := 0.35 + 0.2 * sin(_time * 2.4 + pos.x)
	draw_circle(pos + Vector2(-11, 2) * scale_factor, 2.6 * scale_factor,
		Color(0.35, 0.95, 0.90, glow))
	draw_circle(pos + Vector2(11, 2) * scale_factor, 2.6 * scale_factor,
		Color(0.35, 0.95, 0.90, glow))
	_poly([pos + Vector2(0, 6) * scale_factor, pos + Vector2(-5, 15) * scale_factor,
		pos + Vector2(5, 15) * scale_factor], Color(0.30, 0.26, 0.30))


func _bone(pos: Vector2, angle: float) -> void:
	var dir := Vector2(cos(angle), sin(angle))
	var side := Vector2(-dir.y, dir.x)
	draw_line(pos - dir * 26, pos + dir * 26, Color(0.90, 0.87, 0.78), 9.0, true)
	for end_sign in [-1.0, 1.0]:
		var end: Vector2 = pos + dir * 28.0 * end_sign
		draw_circle(end + side * 6, 8, Color(0.93, 0.90, 0.82))
		draw_circle(end - side * 6, 8, Color(0.93, 0.90, 0.82))


func _cobweb(corner: Vector2, dir_x: float, dir_y: float) -> void:
	var col := Color(1, 1, 1, 0.35)
	for i in range(5):
		var a := float(i) / 4.0 * PI / 2.0
		draw_line(corner, corner + Vector2(cos(a) * dir_x, sin(a) * dir_y) * 92.0,
			col, 1.6)
	for ring in range(1, 4):
		var r := ring * 28.0
		var prev := corner + Vector2(dir_x * r, 0)
		for i in range(1, 6):
			var a := float(i) / 5.0 * PI / 2.0
			var point := corner + Vector2(cos(a) * dir_x, sin(a) * dir_y) * r \
				* (0.92 + 0.08 * sin(a * 3.0))
			draw_line(prev, point, col, 1.4)
			prev = point


func _magic_particles(area: Rect2, color: Color, count := 30) -> void:
	for i in range(count):
		var seed := float(i * 53 % 100) / 100.0
		var x := area.position.x + seed * area.size.x \
			+ sin(_time * 0.5 + float(i) * 1.7) * 16.0
		var y := area.position.y + fmod(seed * area.size.y * 1.7
			+ _time * (9.0 + seed * 10.0), area.size.y)
		var alpha := 0.25 + 0.45 * (0.5 + 0.5 * sin(_time * 2.0 + float(i) * 2.9))
		if i % 5 == 0:
			_star(Vector2(x, y), 5.0, Color(color, alpha))
		else:
			draw_circle(Vector2(x, y), 2.2, Color(color, alpha))


func _draw_lux_home() -> void:
	# Star-mage cave hideout: violet/teal stone, throne, spell
	# library, potion table, skulls, candles, glowing pool.
	draw_rect(Rect2(0, 0, W, H), Color(0.13, 0.09, 0.24))
	# Cave back wall: layered stone blocks.
	for row in range(9):
		for col in range(13):
			var x := col * 104.0 + (52.0 if row % 2 else 0.0) - 40.0
			var y := 84.0 + row * 52.0
			var shade := 0.85 + 0.3 * fmod(float(row * 7 + col * 3), 3.0) / 3.0
			draw_rect(Rect2(x, y, 98, 46),
				Color(0.24, 0.17, 0.40) * shade)
			draw_rect(Rect2(x, y, 98, 5), Color(1, 1, 1, 0.06))
	# Stalactites + hanging crystals.
	for i in range(11):
		var x := 40.0 + i * 118.0
		var len := 54.0 + fmod(float(i * 37), 70.0)
		_poly([Vector2(x - 30, 70), Vector2(x + 30, 70), Vector2(x, 70 + len)],
			Color(0.20, 0.14, 0.34))
		if i % 3 == 0:
			var glow := 0.5 + 0.3 * sin(_time * 1.8 + float(i))
			_poly([Vector2(x, 70 + len), Vector2(x - 9, 70 + len + 22),
				Vector2(x, 70 + len + 40), Vector2(x + 9, 70 + len + 22)],
				Color(0.20, 0.85, 0.80, glow))
	# Stone floor with cracks and a glowing pool.
	_poly([Vector2(0, FLOOR_Y), Vector2(W, FLOOR_Y), Vector2(W, H), Vector2(0, H)],
		Color(0.19, 0.14, 0.32))
	for i in range(9):
		draw_line(Vector2(i * 150.0, FLOOR_Y), Vector2(i * 150.0 - 70, H),
			Color(0.12, 0.09, 0.22, 0.9), 3.0)
	draw_line(Vector2(0, 590), Vector2(W, 578), Color(0.12, 0.09, 0.22, 0.7), 3.0)
	var pool := Vector2(1086, 648)
	_ellipse(pool, Vector2(120, 30), Color(0.10, 0.55, 0.55, 0.55))
	_ellipse(pool, Vector2(96, 22), Color(0.20, 0.85, 0.80, 0.45))
	_ellipse(pool + Vector2(sin(_time * 1.4) * 18, -4), Vector2(44, 9),
		Color(0.75, 1.0, 0.95, 0.35))
	# Broken column.
	_shadow(Vector2(150, 560), Vector2(58, 13))
	draw_rect(Rect2(118, 300, 64, 252), Color(0.30, 0.22, 0.46))
	for i in range(5):
		draw_line(Vector2(128 + i * 12, 306), Vector2(128 + i * 12, 546),
			Color(0.22, 0.16, 0.36), 4.0)
	_poly([Vector2(112, 300), Vector2(188, 300), Vector2(168, 268),
		Vector2(132, 282)], Color(0.34, 0.26, 0.52))
	draw_rect(Rect2(106, 540, 88, 22), Color(0.26, 0.19, 0.42))
	_poly([Vector2(196, 580), Vector2(248, 566), Vector2(258, 592),
		Vector2(208, 600)], Color(0.28, 0.21, 0.44))
	# Sovereign throne: stone seat, crescent + star crest, violet drape.
	var throne := Vector2(318, 512)
	_shadow(throne + Vector2(0, 34), Vector2(104, 16))
	_poly([throne + Vector2(-78, 30), throne + Vector2(-78, -190),
		throne + Vector2(-40, -232), throne + Vector2(40, -232),
		throne + Vector2(78, -190), throne + Vector2(78, 30)],
		Color(0.27, 0.19, 0.44))
	_poly([throne + Vector2(-58, 26), throne + Vector2(-58, -176),
		throne + Vector2(0, -204), throne + Vector2(58, -176),
		throne + Vector2(58, 26)], Color(0.38, 0.20, 0.62))
	for i in range(5):
		var x := throne.x - 44.0 + i * 22.0
		draw_line(Vector2(x, throne.y - 180), Vector2(x, throne.y + 20),
			Color(0.30, 0.15, 0.50, 0.8), 6.0)
	draw_circle(throne + Vector2(0, -238), 26, Color(0.95, 0.85, 0.45))
	draw_circle(throne + Vector2(11, -244), 21, Color(0.13, 0.09, 0.24))
	_star(throne + Vector2(30, -252), 11.0, Color(0.35, 0.95, 0.90))
	draw_rect(Rect2(throne + Vector2(-84, -34), Vector2(168, 40)),
		Color(0.32, 0.23, 0.50))
	draw_rect(Rect2(throne + Vector2(-84, -34), Vector2(168, 12)),
		Color(0.45, 0.30, 0.68))
	_skull(throne + Vector2(-92, -52), 0.8)
	_skull(throne + Vector2(92, -52), 0.8)
	_candle(throne + Vector2(-104, 30), 1.2)
	_candle(throne + Vector2(104, 30), 1.2)
	# Spell library with ladder.
	_draw_bookshelf(Vector2(588, 212))
	draw_line(Vector2(756, 520), Vector2(714, 250), Color(0.45, 0.33, 0.22), 8.0)
	draw_line(Vector2(792, 520), Vector2(750, 250), Color(0.45, 0.33, 0.22), 8.0)
	for i in range(6):
		var t := float(i) / 5.0
		draw_line(Vector2(756, 520).lerp(Vector2(714, 250), t),
			Vector2(792, 520).lerp(Vector2(750, 250), t),
			Color(0.55, 0.40, 0.26), 6.0)
	# Open spell book on a stand.
	var stand := Vector2(648, 540)
	draw_line(stand, stand + Vector2(0, -44), Color(0.35, 0.26, 0.40), 8.0)
	_poly([stand + Vector2(-44, -66), stand + Vector2(0, -54),
		stand + Vector2(0, -34), stand + Vector2(-44, -46)],
		Color(0.96, 0.92, 0.82))
	_poly([stand + Vector2(44, -66), stand + Vector2(0, -54),
		stand + Vector2(0, -34), stand + Vector2(44, -46)],
		Color(0.92, 0.87, 0.76))
	_star(stand + Vector2(-22, -52), 7.0, Color(0.45, 0.25, 0.75))
	for i in range(3):
		draw_line(stand + Vector2(8, -58 + i * 7),
			stand + Vector2(36, -62 + i * 7), Color(0.45, 0.38, 0.30), 2.0)
	# Potion table: cauldron with green smoke, colored bottles.
	var table := Vector2(862, 512)
	_shadow(table + Vector2(0, 36), Vector2(96, 15))
	draw_rect(Rect2(table + Vector2(-92, -18), Vector2(184, 16)),
		Color(0.30, 0.22, 0.46))
	draw_rect(Rect2(table + Vector2(-80, -2), Vector2(16, 40)),
		Color(0.24, 0.17, 0.38))
	draw_rect(Rect2(table + Vector2(64, -2), Vector2(16, 40)),
		Color(0.24, 0.17, 0.38))
	var cauldron := table + Vector2(-38, -44)
	for i in range(4):
		var rise := fmod(_time * 22.0 + i * 26.0, 92.0)
		_ellipse(cauldron + Vector2(sin(_time * 2.0 + i) * 10, -34 - rise),
			Vector2(13 + rise * 0.16, 9 + rise * 0.10),
			Color(0.45, 0.95, 0.55, 0.30 * (1.0 - rise / 92.0)))
	_ellipse(cauldron, Vector2(42, 34), Color(0.16, 0.13, 0.24))
	_ellipse(cauldron + Vector2(0, -26), Vector2(38, 12),
		Color(0.30, 0.85, 0.45))
	for i in range(5):
		var bx := cauldron.x - 26.0 + i * 13.0
		draw_circle(Vector2(bx, cauldron.y - 28 - sin(_time * 3.0 + i) * 3),
			4.5, Color(0.65, 1.0, 0.70, 0.8))
	draw_arc(cauldron + Vector2(0, -18), 40, PI, TAU, 28,
		Color(0.35, 0.30, 0.45), 5.0, true)
	var bottle_colors := [Color(0.25, 0.85, 0.80), Color(0.75, 0.40, 0.95),
		Color(0.95, 0.55, 0.35), Color(0.45, 0.95, 0.55)]
	for i in range(4):
		var bp := table + Vector2(28 + i * 20, -18)
		var bh := 30.0 + (i % 2) * 14.0
		draw_rect(Rect2(bp + Vector2(-7, -bh), Vector2(14, bh)),
			Color(bottle_colors[i], 0.85))
		draw_rect(Rect2(bp + Vector2(-3, -bh - 10), Vector2(6, 11)),
			Color(bottle_colors[i], 0.9))
		draw_circle(bp + Vector2(0, -bh - 13), 4, Color(0.75, 0.60, 0.40))
		draw_circle(bp + Vector2(-3, -bh + 8), 3, Color(1, 1, 1, 0.7))
	# Skulls and bones on the floor (the ambient skull spot).
	_skull(Vector2(512, 556), 1.15)
	_bone(Vector2(452, 588), 0.4)
	_bone(Vector2(566, 596), -0.3)
	_skull(Vector2(980, 574), 0.75)
	# Torches, cobwebs, fog, magic dust, door in a stone arch.
	_torch(Vector2(486, 238))
	_torch(Vector2(952, 238))
	_cobweb(Vector2(6, 84), 1.0, 1.0)
	_cobweb(Vector2(W - 6, 84), -1.0, 1.0)
	_draw_door()
	draw_arc(Vector2(DOOR_X, 330), 112, PI, TAU, 40,
		Color(0.34, 0.26, 0.52), 16.0, true)
	_star(Vector2(DOOR_X, 196), 13.0, Color(0.35, 0.95, 0.90))
	for i in range(5):
		var fog_x := fmod(float(i * 331) + _time * 14.0, W + 260.0) - 130.0
		_ellipse(Vector2(fog_x, 640 + (i % 3) * 24), Vector2(150, 20),
			Color(0.75, 0.80, 0.95, 0.07))
	_magic_particles(Rect2(60, 140, 1160, 430), Color(0.55, 0.95, 0.90), 34)
	_draw_bowl(Vector2(428, 652))


func _draw_pixel_home() -> void:
	# Sprout garden room: sunny window, grass floor, flowers, basket.
	_draw_room_shell()
	_draw_window_light()
	_draw_window(Vector2(252, 142), Vector2(268, 238))
	_draw_picture(Vector2(566, 150), 1)
	_draw_bookshelf(Vector2(706, 196))
	_draw_door()
	# Grass rug with flowers instead of the patterned rug.
	_ellipse(Vector2(622, 632), Vector2(330, 58), Color(0.45, 0.78, 0.42))
	_ellipse(Vector2(622, 628), Vector2(292, 48), Color(0.55, 0.85, 0.48))
	for i in range(26):
		var x := 360.0 + fmod(float(i * 97), 520.0)
		var y := 606.0 + fmod(float(i * 41), 52.0)
		draw_line(Vector2(x, y), Vector2(x - 3, y - 12),
			Color(0.32, 0.68, 0.34), 2.6)
		if i % 3 == 0:
			draw_circle(Vector2(x + 7, y - 8), 5,
				[Color(0.95, 0.50, 0.60), Color(1.0, 0.86, 0.42),
					Color.WHITE][i % 3])
			draw_circle(Vector2(x + 7, y - 8), 2, Color(0.95, 0.70, 0.30))
	# Basket bed with cushion and sprout blanket.
	var basket := Vector2(300, 540)
	_shadow(basket + Vector2(0, 34), Vector2(120, 17))
	_poly([basket + Vector2(-104, -6), basket + Vector2(104, -6),
		basket + Vector2(82, 38), basket + Vector2(-82, 38)],
		Color(0.78, 0.58, 0.36))
	for i in range(7):
		var x := basket.x - 84.0 + i * 28.0
		draw_line(Vector2(x, basket.y - 4), Vector2(x - 8, basket.y + 36),
			Color(0.64, 0.46, 0.28), 5.0)
	draw_line(basket + Vector2(-104, 14), basket + Vector2(104, 14),
		Color(0.64, 0.46, 0.28), 5.0)
	_ellipse(basket + Vector2(0, -8), Vector2(100, 24), Color(0.72, 0.90, 0.58))
	_ellipse(basket + Vector2(-30, -12), Vector2(52, 18), Color(0.85, 0.96, 0.70))
	# Big leaf canopy + potted sprouts + watering can.
	for i in range(6):
		var angle := -PI / 2 + (float(i) - 2.5) * 0.38
		var tip := Vector2(150, 470) + Vector2(cos(angle) * 130, sin(angle) * 150)
		draw_line(Vector2(150, 470), tip, Color(0.30, 0.62, 0.32), 7.0, true)
		_ellipse(tip, Vector2(44, 20), Color(0.42, 0.78, 0.42))
	_draw_plant(Vector2(896, 514))
	_draw_plant(Vector2(540, 560))
	var can := Vector2(806, 612)
	draw_rect(Rect2(can + Vector2(-26, -30), Vector2(52, 38)),
		Color(0.45, 0.72, 0.90))
	draw_line(can + Vector2(26, -18), can + Vector2(58, -38),
		Color(0.45, 0.72, 0.90), 9.0, true)
	draw_arc(can + Vector2(-30, -14), 18, PI * 0.5, PI * 1.5, 20,
		Color(0.36, 0.60, 0.78), 6.0, true)
	_draw_bowl(Vector2(428, 652))
	_draw_lamp(Vector2(640, 70))
	_draw_dust()


func _draw_bolt_home() -> void:
	# Tech station: blue/white panels, big screen, charging dock,
	# parts shelf, little robot, circuit lines, status lights.
	draw_rect(Rect2(0, 0, W, H), Color(0.88, 0.93, 0.98))
	for i in range(8):
		draw_rect(Rect2(i * 164.0, 84, 156, 420), Color(0.93, 0.96, 1.0))
		draw_rect(Rect2(i * 164.0, 84, 156, 420),
			Color(0.65, 0.78, 0.92, 0.6), false, 3.0)
	# Circuit traces with glowing nodes.
	for i in range(7):
		var y := 150.0 + i * 52.0
		var x0 := 40.0 + fmod(float(i * 211), 300.0)
		draw_line(Vector2(x0, y), Vector2(x0 + 150, y),
			Color(0.35, 0.62, 0.90, 0.55), 3.0)
		draw_line(Vector2(x0 + 150, y), Vector2(x0 + 150, y + 26),
			Color(0.35, 0.62, 0.90, 0.55), 3.0)
		var pulse := 0.5 + 0.5 * sin(_time * 3.0 + float(i) * 1.4)
		draw_circle(Vector2(x0 + 150, y + 26), 5,
			Color(0.30, 0.85, 0.95, 0.4 + 0.6 * pulse))
	# Metal floor with light strips.
	_poly([Vector2(0, FLOOR_Y), Vector2(W, FLOOR_Y), Vector2(W, H), Vector2(0, H)],
		Color(0.72, 0.80, 0.90))
	for i in range(9):
		draw_line(Vector2(i * 150.0, FLOOR_Y), Vector2(i * 150.0 - 60, H),
			Color(0.58, 0.68, 0.82), 3.0)
	draw_line(Vector2(0, 586), Vector2(W, 586), Color(0.35, 0.75, 0.95, 0.7), 4.0)
	draw_line(Vector2(0, 656), Vector2(W, 656), Color(0.35, 0.75, 0.95, 0.45), 4.0)
	# Big screen with animated graph + bars.
	var screen := Rect2(500, 140, 300, 196)
	_shadow(Vector2(650, 352), Vector2(170, 13))
	draw_rect(screen.grow(10), Color(0.16, 0.28, 0.42))
	draw_rect(screen, Color(0.08, 0.18, 0.30))
	for i in range(5):
		draw_line(Vector2(screen.position.x + 14, screen.position.y + 34 + i * 36),
			Vector2(screen.position.x + 286, screen.position.y + 34 + i * 36),
			Color(0.30, 0.55, 0.75, 0.5), 2.0)
	var prev := Vector2(screen.position.x + 18, screen.position.y + 130)
	for i in range(1, 13):
		var point := Vector2(screen.position.x + 18 + i * 22,
			screen.position.y + 104 + sin(_time * 2.2 + float(i) * 0.9) * 34.0)
		draw_line(prev, point, Color(0.40, 0.95, 0.85), 4.0, true)
		draw_circle(point, 4, Color(0.75, 1.0, 0.95))
		prev = point
	for i in range(6):
		var bh := 26.0 + 30.0 * (0.5 + 0.5 * sin(_time * 1.7 + float(i) * 1.1))
		draw_rect(Rect2(screen.position.x + 24 + i * 44,
			screen.position.y + 186 - bh, 26, bh),
			Color(0.35, 0.70, 0.95, 0.85))
	# Charging dock: arch, pad, cable, battery indicator.
	var dock := Vector2(318, 540)
	_shadow(dock + Vector2(0, 22), Vector2(112, 15))
	draw_arc(dock + Vector2(0, -6), 104, PI, TAU, 44,
		Color(0.30, 0.55, 0.85), 20.0, true)
	draw_arc(dock + Vector2(0, -6), 104, PI, TAU, 44,
		Color(0.45, 0.90, 0.98, 0.55 + 0.3 * sin(_time * 2.6)), 6.0, true)
	_ellipse(dock + Vector2(0, 8), Vector2(104, 24), Color(0.55, 0.68, 0.85))
	_ellipse(dock + Vector2(0, 4), Vector2(84, 18), Color(0.78, 0.88, 0.98))
	_ellipse(dock + Vector2(0, 2), Vector2(56, 12),
		Color(0.45, 0.90, 0.98, 0.45 + 0.25 * sin(_time * 3.2)))
	draw_rect(Rect2(dock + Vector2(-34, -196), Vector2(68, 30)),
		Color(0.16, 0.28, 0.42))
	for i in range(4):
		var lit := fmod(_time * 1.2, 4.0) > float(i)
		draw_rect(Rect2(dock + Vector2(-27 + i * 15, -189), Vector2(11, 16)),
			Color(0.45, 0.95, 0.60) if lit else Color(0.35, 0.45, 0.55))
	# Cable from dock to wall.
	var cable_prev := dock + Vector2(96, 6)
	for i in range(1, 9):
		var point := dock + Vector2(96 + i * 26, 6 + sin(float(i) * 1.2) * 14.0)
		draw_line(cable_prev, point, Color(0.25, 0.35, 0.50), 6.0, true)
		cable_prev = point
	# Parts shelf: boxes, gears, spare antenna.
	var shelf := Vector2(856, 500)
	_shadow(shelf + Vector2(0, 44), Vector2(96, 14))
	for level in range(3):
		var y := shelf.y - level * 86.0
		draw_rect(Rect2(shelf.x - 92, y, 184, 12), Color(0.45, 0.62, 0.85))
		for i in range(3):
			var bx := shelf.x - 78.0 + i * 58.0
			draw_rect(Rect2(bx, y - 44, 46, 44),
				[Color(0.95, 0.75, 0.35), Color(0.45, 0.75, 0.95),
					Color(0.60, 0.88, 0.60)][(i + level) % 3])
			draw_rect(Rect2(bx + 6, y - 36, 34, 10), Color(1, 1, 1, 0.55))
	for side in [-92.0, 80.0]:
		draw_rect(Rect2(shelf.x + side, shelf.y - 212, 12, 256),
			Color(0.35, 0.52, 0.75))
	# Little robot companion.
	var robot := Vector2(872, 596)
	_shadow(robot + Vector2(0, 26), Vector2(40, 9))
	draw_rect(Rect2(robot + Vector2(-30, -52), Vector2(60, 58)),
		Color(0.85, 0.90, 0.96))
	draw_rect(Rect2(robot + Vector2(-30, -52), Vector2(60, 58)),
		Color(0.35, 0.52, 0.75), false, 4.0)
	draw_rect(Rect2(robot + Vector2(-20, -42), Vector2(40, 30)),
		Color(0.10, 0.20, 0.34))
	var blink := 1.0 if fmod(_time, 3.6) < 3.4 else 0.15
	_ellipse(robot + Vector2(-9, -27), Vector2(5, 7 * blink),
		Color(0.45, 0.95, 0.98))
	_ellipse(robot + Vector2(9, -27), Vector2(5, 7 * blink),
		Color(0.45, 0.95, 0.98))
	draw_line(robot, robot + Vector2(0, -78), Color(0.35, 0.52, 0.75), 5.0)
	draw_circle(robot + Vector2(0, -84), 8,
		Color(1.0, 0.80, 0.30, 0.6 + 0.4 * sin(_time * 4.0)))
	draw_circle(robot + Vector2(-38, 16), 13, Color(0.35, 0.45, 0.60))
	draw_circle(robot + Vector2(38, 16), 13, Color(0.35, 0.45, 0.60))
	# Status light strip + door with metal frame.
	for i in range(10):
		var lit := fmod(_time * 2.0 + float(i), 10.0) < 5.0
		draw_circle(Vector2(120 + i * 42, 118), 7,
			Color(0.45, 0.95, 0.60) if lit else Color(0.70, 0.78, 0.88))
	_draw_door()
	draw_rect(Rect2(DOOR_X - 92, 172, 184, FLOOR_Y - 172),
		Color(0.45, 0.62, 0.85, 0.85), false, 10.0)
	_draw_bowl(Vector2(520, 652))


func _draw_ember_home() -> void:
	# Forest cabin: log walls, tree trunk through the room, window
	# to the forest, soft basket bed, food basket, plants.
	draw_rect(Rect2(0, 0, W, H), Color(0.55, 0.38, 0.24))
	for row in range(11):
		var y := 78.0 + row * 44.0
		var shade := 0.9 + 0.18 * fmod(float(row * 3), 3.0) / 3.0
		draw_rect(Rect2(0, y, W, 40), Color(0.62, 0.43, 0.27) * shade)
		draw_line(Vector2(0, y + 40), Vector2(W, y + 40),
			Color(0.42, 0.28, 0.17), 4.0)
		for i in range(6):
			var x := fmod(float(row * 197 + i * 263), W)
			_ellipse(Vector2(x, y + 20), Vector2(13, 7),
				Color(0.50, 0.34, 0.21, 0.7))
	# Wooden plank floor.
	_poly([Vector2(0, FLOOR_Y), Vector2(W, FLOOR_Y), Vector2(W, H), Vector2(0, H)],
		Color(0.52, 0.36, 0.22))
	for i in range(11):
		draw_line(Vector2(i * 128.0, FLOOR_Y), Vector2(i * 128.0 - 56, H),
			Color(0.40, 0.27, 0.16), 3.4)
	# Tree trunk growing through the cabin + branches and leaves.
	var trunk_x := 168.0
	_poly([Vector2(trunk_x - 52, H), Vector2(trunk_x - 34, 120),
		Vector2(trunk_x + 34, 120), Vector2(trunk_x + 56, H)],
		Color(0.45, 0.31, 0.20))
	for i in range(5):
		var x := trunk_x - 30.0 + i * 15.0
		draw_line(Vector2(x, 140), Vector2(x + 8, H - 30),
			Color(0.36, 0.24, 0.15, 0.8), 4.0)
	for branch in [Vector2(-150, -70), Vector2(150, -86), Vector2(40, -130)]:
		var start := Vector2(trunk_x, 210)
		draw_line(start, start + branch, Color(0.45, 0.31, 0.20), 17.0, true)
		for offset in [Vector2(0, 0), Vector2(-44, 18), Vector2(44, 14)]:
			draw_circle(start + branch + offset, 46, Color(0.34, 0.62, 0.32))
			draw_circle(start + branch + offset + Vector2(-13, -13), 27,
				Color(0.44, 0.74, 0.40))
	# Round window to the forest.
	var win := Vector2(600, 262)
	draw_circle(win, 104, Color(0.72, 0.88, 0.94))
	draw_circle(win + Vector2(46, -44), 24, Color(1.0, 0.90, 0.50))
	for i in range(5):
		var tx := win.x - 84.0 + i * 42.0
		_poly([Vector2(tx, win.y + 84), Vector2(tx + 22, win.y - 30 - (i % 3) * 22),
			Vector2(tx + 44, win.y + 84)], Color(0.30, 0.58, 0.34))
	_ellipse(win + Vector2(0, 82), Vector2(104, 30), Color(0.45, 0.74, 0.42))
	draw_arc(win, 104, 0, TAU, 56, Color(0.42, 0.29, 0.18), 15.0, true)
	draw_line(win + Vector2(-104, 0), win + Vector2(104, 0),
		Color(0.42, 0.29, 0.18), 8.0)
	draw_line(win + Vector2(0, -104), win + Vector2(0, 104),
		Color(0.42, 0.29, 0.18), 8.0)
	# Soft basket bed with blanket.
	var bed := Vector2(408, 548)
	_shadow(bed + Vector2(0, 36), Vector2(128, 18))
	_poly([bed + Vector2(-116, -8), bed + Vector2(116, -8),
		bed + Vector2(92, 42), bed + Vector2(-92, 42)],
		Color(0.72, 0.50, 0.30))
	for i in range(8):
		var x := bed.x - 96.0 + i * 27.0
		draw_line(Vector2(x, bed.y - 6), Vector2(x - 9, bed.y + 40),
			Color(0.58, 0.39, 0.23), 5.0)
	_ellipse(bed + Vector2(0, -12), Vector2(110, 28), Color(0.96, 0.80, 0.62))
	_ellipse(bed + Vector2(24, -16), Vector2(72, 22), Color(0.90, 0.55, 0.34))
	for i in range(5):
		draw_circle(bed + Vector2(-16 + i * 22, -20 + (i % 2) * 8), 5,
			Color(1.0, 0.90, 0.70, 0.8))
	# Food basket with apples and bread.
	var food := Vector2(812, 566)
	_shadow(food + Vector2(0, 34), Vector2(84, 14))
	_poly([food + Vector2(-76, -16), food + Vector2(76, -16),
		food + Vector2(58, 36), food + Vector2(-58, 36)],
		Color(0.78, 0.58, 0.36))
	for i in range(6):
		var x := food.x - 60.0 + i * 24.0
		draw_line(Vector2(x, food.y - 14), Vector2(x - 7, food.y + 34),
			Color(0.64, 0.46, 0.28), 5.0)
	draw_arc(food + Vector2(0, -16), 62, PI, TAU, 32,
		Color(0.64, 0.46, 0.28), 7.0, true)
	for offset in [Vector2(-38, -26), Vector2(-8, -34), Vector2(24, -28)]:
		draw_circle(food + offset, 17, Color(0.86, 0.32, 0.30))
		_ellipse(food + offset + Vector2(8, -16), Vector2(10, 6),
			Color(0.42, 0.74, 0.40))
	_ellipse(food + Vector2(52, -24), Vector2(26, 15), Color(0.88, 0.66, 0.40))
	# Plants, hanging herbs, warm lantern, rug of leaves.
	_draw_plant(Vector2(920, 520))
	_draw_plant(Vector2(262, 580))
	for i in range(4):
		var hx := 760.0 + i * 54.0
		draw_line(Vector2(hx, 96), Vector2(hx, 140), Color(0.45, 0.34, 0.22), 3.0)
		for j in range(5):
			var angle := PI / 2 + (float(j) - 2.0) * 0.4
			var tip := Vector2(hx, 142) + Vector2(cos(angle) * 30, sin(angle) * 44)
			draw_line(Vector2(hx, 142), tip, Color(0.36, 0.64, 0.34), 4.0, true)
			_ellipse(tip, Vector2(11, 7), Color(0.46, 0.76, 0.42))
	_ellipse(Vector2(622, 644), Vector2(250, 42), Color(0.66, 0.42, 0.26))
	_ellipse(Vector2(622, 642), Vector2(214, 34), Color(0.78, 0.54, 0.34))
	for i in range(11):
		var x := 452.0 + i * 34.0
		_ellipse(Vector2(x, 640 + (8.0 if i % 2 else -6.0)), Vector2(13, 7),
			Color(0.50, 0.72, 0.36, 0.85))
	_candle(Vector2(700, 560), 1.3)
	_draw_door()
	_draw_bowl(Vector2(560, 664))
	_magic_particles(Rect2(80, 150, 1120, 380), Color(1.0, 0.90, 0.60), 16)


## Painted home background loaded straight from disk (no editor
## import cache, same lesson as the Lux sprites). Cached per
## character; missing file returns null and the vector home draws.
func _home_texture(character: String) -> Texture2D:
	return _asset_texture("home:" + character,
		"res://assets/homes/%s-home.png" % character)


## Blender-rendered props (tools/virtual_pen) layered into the
## painted home; same direct-from-disk loading, no import cache.
func _prop_texture(prop: String) -> Texture2D:
	return _asset_texture("prop:" + prop,
		"res://assets/props/%s.png" % prop)


func _asset_texture(key: String, res_path: String) -> Texture2D:
	if _home_textures.has(key):
		return _home_textures[key]
	var path := ProjectSettings.globalize_path(res_path)
	var texture: Texture2D = null
	if FileAccess.file_exists(path):
		var image := Image.load_from_file(path)
		if image != null:
			image.generate_mipmaps()
			texture = ImageTexture.create_from_image(image)
	if texture == null:
		push_warning("LifePet: painted asset missing: " + path)
	_home_textures[key] = texture
	return texture


## Foreground Blender props per home (v0.3.0): perspective renders
## with per-home lighting, grounded by contact shadows and placed
## at the painted floor line. Presentation only.
func _draw_prop(prop: String, rect: Rect2, tint := Color.WHITE) -> void:
	var texture := _prop_texture(prop)
	if texture == null:
		return
	_shadow(Vector2(rect.get_center().x, rect.end.y - 4),
		Vector2(rect.size.x * 0.36, 10))
	draw_texture_rect(texture, rect, false, tint)


func _draw_home_props(character: String) -> void:
	match character:
		"lux":
			_draw_prop("lux-skull", Rect2(330, 500, 108, 98))
			_draw_prop("lux-book", Rect2(352, 592, 154, 86))
			_draw_prop("lux-candles", Rect2(752, 512, 82, 104))
			_draw_prop("lux-cauldron", Rect2(892, 474, 128, 128))
		"pixel":
			_draw_prop("pixel-watering-can", Rect2(318, 516, 142, 98))
			_draw_prop("pixel-sprout-pot", Rect2(928, 492, 104, 122))
		"bolt":
			_draw_prop("bolt-dock", Rect2(330, 498, 150, 116))
			_draw_prop("bolt-mini-robot", Rect2(928, 462, 116, 152))
		"ember":
			_draw_prop("ember-basket", Rect2(336, 548, 122, 116))
			_draw_prop("ember-lantern", Rect2(768, 512, 74, 104))
			_draw_prop("ember-log", Rect2(838, 566, 176, 92))


## Painted shop/playground backgrounds, direct from disk like homes.
func _environment_texture(name: String) -> Texture2D:
	return _asset_texture("env:" + name,
		"res://assets/environments/%s.png" % name)


## Blender-rendered shop item icons; decor/toy reuse their prop
## renders so the card matches what appears in the home.
func _item_icon_texture(id: String) -> Texture2D:
	match id:
		"apple", "cake", "star-candy", "sprout-snack":
			return _prop_texture("icon-" + id)
		_:
			return _prop_texture(id)


## Soft vignette + foreground corner silhouettes: one consistent
## color grade over every painted scene, deeper at the edges.
func _draw_vignette(scene: String) -> void:
	var edge := Color(0.04, 0.05, 0.12, 0.20)
	if scene in ["pixel", "playground", "shop"]:
		edge = Color(0.16, 0.12, 0.05, 0.16)
	for i in range(7):
		var a := edge.a * (1.0 - float(i) / 7.0)
		var c := Color(edge.r, edge.g, edge.b, a)
		draw_rect(Rect2(i * 9, 0, 9, H), c)
		draw_rect(Rect2(W - (i + 1) * 9, 0, 9, H), c)
		draw_rect(Rect2(0, H - (i + 1) * 7, W, 7), c)

## Living light over the painted homes: flickering glows, drifting
## particles and fog, so the painted room breathes instead of
## sitting as a static picture behind the character.
func _draw_home_overlays(character: String) -> void:
	match character:
		"lux":
			for glow_pos in [Vector2(268, 252), Vector2(1052, 292),
					Vector2(1150, 268), Vector2(1018, 386)]:
				var flicker := 0.8 + 0.2 * sin(_time * 11.0 + glow_pos.x)
				draw_circle(glow_pos, 46.0,
					Color(1.0, 0.78, 0.42, 0.13 * flicker))
			# Cauldron smoke + pool shimmer.
			for i in range(4):
				var rise := fmod(_time * 20.0 + i * 24.0, 84.0)
				_ellipse(Vector2(884 + sin(_time * 2.0 + i) * 9, 330 - rise),
					Vector2(12 + rise * 0.15, 8 + rise * 0.09),
					Color(0.45, 0.95, 0.55, 0.26 * (1.0 - rise / 84.0)))
			_ellipse(Vector2(1010 + sin(_time * 1.4) * 22, 612),
				Vector2(90, 16), Color(0.75, 1.0, 0.95, 0.16))
			for i in range(5):
				var fog_x := fmod(float(i * 331) + _time * 14.0, W + 260.0) - 130.0
				_ellipse(Vector2(fog_x, 636 + (i % 3) * 24), Vector2(150, 20),
					Color(0.75, 0.80, 0.95, 0.07))
			_magic_particles(Rect2(60, 130, 1160, 430),
				Color(0.55, 0.95, 0.90), 34)
		"pixel":
			_poly([Vector2(120, 380), Vector2(420, 380), Vector2(660, 660),
				Vector2(330, 690)], Color(1.0, 0.92, 0.60, 0.13))
			_draw_dust()
			_magic_particles(Rect2(80, 160, 1120, 400),
				Color(1.0, 0.92, 0.55), 14)
		"bolt":
			for i in range(8):
				var pulse := 0.5 + 0.5 * sin(_time * 3.0 + float(i) * 1.4)
				draw_circle(Vector2(90 + i * 138, 128), 16.0,
					Color(0.40, 0.90, 0.98, 0.10 + 0.14 * pulse))
			_ellipse(Vector2(180, 540), Vector2(110, 22),
				Color(0.45, 0.90, 0.98, 0.10 + 0.06 * sin(_time * 3.2)))
			_magic_particles(Rect2(80, 150, 1120, 380),
				Color(0.55, 0.90, 0.98), 12)
		"ember":
			for glow_pos in [Vector2(84, 548), Vector2(1024, 352),
					Vector2(1196, 316), Vector2(826, 470)]:
				var flicker := 0.8 + 0.2 * sin(_time * 10.0 + glow_pos.y)
				draw_circle(glow_pos, 42.0,
					Color(1.0, 0.76, 0.40, 0.12 * flicker))
			_magic_particles(Rect2(80, 150, 1120, 380),
				Color(1.0, 0.90, 0.60), 16)
