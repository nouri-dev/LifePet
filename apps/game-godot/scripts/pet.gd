class_name Pet
extends Node2D

## Character renderer for the game world. Lux uses painted sprite art
## on a Skeleton2D/Bone2D rig (v0.0.8): root -> spine -> head -> hat,
## arms and lanterns hang off the spine, robe hem off the root; the
## robe/body is a Polygon2D mesh skinned to spine+hem bones so bending
## is soft, not a rigid rotation. Procedural eased animation:
## breathing, walk bob/lean + arm counter-swing, lantern pendulum
## springs, hat lag spring, robe sway, blink, jump squash-stretch,
## sleep breathing, work typing bob, mischief sneak lean, lock sit.
## Pose sprites cover work/sleep/happy/hungry/sick/critical/dead/
## mischief/lock/whistle-run, and the painted back view shows when
## leaving through the door. Pixel/Bolt/Ember use the same painted
## sprite technology (v0.3.0): 12 pose frames plus a layered idle
## rig (tail/body/feet/arms/head/accessory) cut from their idle
## frame, pivots in each pack's rig.json. Vector drawing remains
## only as a missing-asset fallback.
## Local space matches the WPF art: 180x200, center x=90, ground
## y=188; the house scales this node up. See docs/characters-fa.md.

var character_id := "pixel"
var mood := "happy" # happy | hungry | sick | critical | dead | sleepy
var blink := 0.0
var blink_amount := 0.0 # 0 open .. 1 fully closed (eased curve)
var facing := 1.0
var walking := false
var back_view := false
var working := false
var mischief := false
var locked := false
var ambient_pose := "" # home activity pose (presentation only)
# Lux ability levels from Core (v0.3.2): rendered, never computed here.
var lux_lantern := 0.65
var lux_pulse := false
var lux_sparkle_until := 0.0 # unix seconds
var lux_sparkle_intensity := 0.0
var lux_hat := "calm" # calm | focused | joyful | droop
var lux_sovereign := false
var lux_star_brightness := 0.25
var lux_star_level := 0

var _blink_timer := 0.0
var _time := 0.0
var _base_scale := Vector2.ONE
var _jump_t := -1.0
var _lid_scale := 0.02
# Spring state for pendulum parts (angle, angular velocity).
var _spring := {"hat": [0.0, 0.0], "lantern-left": [0.0, 0.0],
	"lantern-right": [0.0, 0.0], "hem": [0.0, 0.0],
	"spr-tail": [0.0, 0.0], "spr-head": [0.0, 0.0],
	"spr-accessory": [0.0, 0.0]}

# Lux painted sprite rig (512 canvas scaled into 180x200 local space).
const SPRITE_SCALE := 0.37
# Bone name -> [parent bone, position in rig canvas coords, layer, z]
const BONES := {
	"root": ["", Vector2(256, 492), "", 0],
	"spine": ["root", Vector2(256, 300), "", 0],
	"hem": ["root", Vector2(256, 468), "feet-hem", 2],
	"head": ["spine", Vector2(256, 228), "head", 4],
	"hat": ["head", Vector2(256, 142), "hat", 5],
	"arm-left": ["spine", Vector2(208, 272), "arm-left", 3],
	"arm-right": ["spine", Vector2(318, 272), "arm-right", 3],
	"lantern-left": ["spine", Vector2(142, 148), "lantern-left", 0],
	"lantern-right": ["spine", Vector2(366, 182), "lantern-right", 0],
	"sparkles": ["root", Vector2(256, 256), "sparkles", 6],
}
const POSE_FOR_MOOD := {
	"dead": "dead", "critical": "critical", "sick": "sick",
	"hungry": "hungry", "sleepy": "sleep",
}
var _rig: Node2D
var _skeleton: Skeleton2D
var _bones: Dictionary = {}
var _pose_sprite: Sprite2D
var _pose_base := Vector2.ZERO
var _eyelids: Array[Polygon2D] = []
var _pose_textures: Dictionary = {}
var _sprite_rig: Node2D
var _sprite_layers: Dictionary = {}
var _sprite_pivots: Dictionary = {}
var _eyelid_node: Node2D
var _sprite_character := ""
var _sprite_ok := false
var _last_pose := "__none__"
var _pose_fade := 1.0
var _land_t := -1.0
var _lantern_glows: Array[Polygon2D] = []
var _star_glow: Polygon2D
var _pose_star_glow: Polygon2D
var _sparkle_particles: CPUParticles2D
# Texture cache shared by every Pet instance (path -> Texture2D or null).
static var _texture_cache: Dictionary = {}
static var _warned_missing: Dictionary = {}


## Load a Lux PNG straight from disk, bypassing the editor import
## pipeline: a fresh clone has no .godot/imported cache, and running
## the game directly (no editor import step) made every load() of a
## rig/pose texture fail with "Failed loading resource", leaving Lux
## invisible. Image.load_from_file needs no import. Missing files
## warn once and return null so callers degrade safely instead of
## error-spamming.
static func lux_texture(relative: String) -> Texture2D:
	return character_texture("lux", relative)


static func character_texture(character: String, relative: String) -> Texture2D:
	var key := character + "/" + relative
	if _texture_cache.has(key):
		return _texture_cache[key]
	var path := ProjectSettings.globalize_path(
		"res://assets/characters/%s/%s" % [character, relative])
	var texture: Texture2D = null
	if FileAccess.file_exists(path):
		var image := Image.load_from_file(path)
		if image != null and not image.is_empty():
			image.generate_mipmaps()
			texture = ImageTexture.create_from_image(image)
	if texture == null and not _warned_missing.has(key):
		_warned_missing[key] = true
		push_warning("LifePet: character texture missing: " + path)
	_texture_cache[key] = texture
	return texture


func _ready() -> void:
	_base_scale = scale
	_build_lux_sprite()


func _bone(parent_name: String, bone_name: String, pos: Vector2) -> Bone2D:
	var bone := Bone2D.new()
	bone.name = bone_name
	bone.set_autocalculate_length_and_angle(false)
	bone.length = 48.0
	bone.bone_angle = 0.0
	if parent_name == "":
		bone.position = pos
		_skeleton.add_child(bone)
	else:
		var parent: Bone2D = _bones[parent_name]
		bone.position = pos - (BONES[parent_name][1] as Vector2)
		parent.add_child(bone)
	bone.rest = Transform2D(0.0, bone.position)
	_bones[bone_name] = bone
	return bone


func _build_lux_sprite() -> void:
	_rig = Node2D.new()
	_rig.scale = Vector2(SPRITE_SCALE, SPRITE_SCALE)
	_rig.position = Vector2(90 - 256 * SPRITE_SCALE, 188 - 492 * SPRITE_SCALE)
	add_child(_rig)
	_skeleton = Skeleton2D.new()
	_rig.add_child(_skeleton)
	for bone_name in BONES:
		var spec: Array = BONES[bone_name]
		var bone := _bone(spec[0], bone_name, spec[1])
		if spec[2] != "":
			var sprite := Sprite2D.new()
			sprite.centered = false
			sprite.position = -(spec[1] as Vector2)
			sprite.texture = lux_texture("rig/%s.png" % spec[2])
			sprite.texture_filter = CanvasItem.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS
			sprite.z_index = spec[3]
			bone.add_child(sprite)
	_build_robe_mesh()
	# Blink eyelids over the amber eyes (head-bone local).
	for eye_x in [218.0, 294.0]:
		var lid := Polygon2D.new()
		var points := PackedVector2Array()
		for i in range(20):
			var a := TAU * float(i) / 20.0
			points.append(Vector2(cos(a) * 27, sin(a) * 30))
		lid.polygon = points
		lid.color = Color(0.96, 0.93, 0.88)
		lid.position = Vector2(eye_x, 168) - Vector2(256, 228)
		lid.scale = Vector2(1, 0.02)
		lid.z_index = 5
		(_bones["head"] as Bone2D).add_child(lid)
		_eyelids.append(lid)
	# Lantern glow halos + star-core clasp glow (Core levels drive
	# alpha/scale in _animate_lux_rig; additive so they read as light).
	for glow_pos in [Vector2(142, 190), Vector2(366, 224)]:
		var glow := _glow_polygon(42.0, Color(0.35, 0.95, 0.92, 0.16))
		glow.position = glow_pos
		glow.z_index = 0
		_rig.add_child(glow)
		_lantern_glows.append(glow)
	_star_glow = _glow_polygon(30.0, Color(1.0, 0.80, 0.30, 0.55))
	_star_glow.position = Vector2(256, 308)
	_star_glow.z_index = 6
	_rig.add_child(_star_glow)
	# Magic-sparkle star particles (emitted only during a Core burst).
	_sparkle_particles = CPUParticles2D.new()
	_sparkle_particles.position = Vector2(90, 96)
	_sparkle_particles.amount = 26
	_sparkle_particles.lifetime = 0.9
	_sparkle_particles.emission_shape = CPUParticles2D.EMISSION_SHAPE_SPHERE
	_sparkle_particles.emission_sphere_radius = 62.0
	_sparkle_particles.direction = Vector2(0, -1)
	_sparkle_particles.spread = 180.0
	_sparkle_particles.initial_velocity_min = 8.0
	_sparkle_particles.initial_velocity_max = 30.0
	_sparkle_particles.gravity = Vector2(0, -14)
	_sparkle_particles.scale_amount_min = 0.5
	_sparkle_particles.scale_amount_max = 1.1
	_sparkle_particles.texture = _star_texture()
	_sparkle_particles.emitting = false
	_sparkle_particles.z_index = 8
	add_child(_sparkle_particles)
	_pose_sprite = Sprite2D.new()
	_pose_sprite.scale = Vector2(SPRITE_SCALE, SPRITE_SCALE)
	_pose_base = Vector2(90, 188 - 256 * SPRITE_SCALE)
	_pose_sprite.position = _pose_base
	_pose_sprite.texture_filter = CanvasItem.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS
	add_child(_pose_sprite)
	_pose_star_glow = _glow_polygon(17.0, Color(1.0, 0.80, 0.30, 0.55))
	_pose_star_glow.position = Vector2(90, 112)
	_pose_star_glow.z_index = 6
	_pose_star_glow.visible = false
	add_child(_pose_star_glow)
	_update_lux_sprite()


## Soft radial glow disc (concentric alpha falloff baked into vertex
## colors via a triangle fan) with additive blending.
func _glow_polygon(radius: float, color: Color) -> Polygon2D:
	var points := PackedVector2Array()
	var colors := PackedColorArray()
	points.append(Vector2.ZERO)
	colors.append(color)
	for i in range(25):
		var a := TAU * float(i) / 24.0
		points.append(Vector2(cos(a), sin(a)) * radius)
		colors.append(Color(color.r, color.g, color.b, 0.0))
	var tris: Array = []
	for i in range(24):
		tris.append(PackedInt32Array([0, i + 1, i + 2]))
	var poly := Polygon2D.new()
	poly.polygon = points
	poly.vertex_colors = colors
	poly.polygons = tris
	var mat := CanvasItemMaterial.new()
	mat.blend_mode = CanvasItemMaterial.BLEND_MODE_ADD
	poly.material = mat
	return poly


## Small gold four-point star texture for the sparkle particles,
## generated in code (no asset file, no import cache).
func _star_texture() -> Texture2D:
	var size := 32
	var image := Image.create(size, size, false, Image.FORMAT_RGBA8)
	for y in range(size):
		for x in range(size):
			var dx := absf(float(x) - 15.5) / 15.5
			var dy := absf(float(y) - 15.5) / 15.5
			var d := minf(dx, dy) + maxf(dx, dy) * 0.28
			var a := clampf(1.0 - d * 1.9, 0.0, 1.0)
			image.set_pixel(x, y, Color(1.0, 0.84, 0.35, a))
	return ImageTexture.create_from_image(image)


## Robe/body as a skinned Polygon2D grid mesh: upper vertices follow
## the spine bone, lower vertices the hem bone, blended in between,
## so the robe bends softly instead of rotating as one rigid card.
func _build_robe_mesh() -> void:
	var cols := 8
	var rows := 12
	var x0 := 104.0
	var x1 := 408.0
	var y0 := 12.0
	var y1 := 494.0
	var points := PackedVector2Array()
	var spine_w := PackedFloat32Array()
	var hem_w := PackedFloat32Array()
	for r in range(rows):
		for c in range(cols):
			var x := lerpf(x0, x1, float(c) / float(cols - 1))
			var y := lerpf(y0, y1, float(r) / float(rows - 1))
			points.append(Vector2(x, y))
			var w := clampf((470.0 - y) / 250.0, 0.0, 1.0)
			w = w * w * (3.0 - 2.0 * w) # smoothstep blend
			spine_w.append(w)
			hem_w.append(1.0 - w)
	var tris: Array = []
	for r in range(rows - 1):
		for c in range(cols - 1):
			var a := r * cols + c
			tris.append(PackedInt32Array([a, a + 1, a + cols]))
			tris.append(PackedInt32Array([a + 1, a + cols + 1, a + cols]))
	var mesh := Polygon2D.new()
	mesh.texture = lux_texture("rig/body.png")
	mesh.texture_filter = CanvasItem.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS
	mesh.polygon = points
	mesh.uv = points
	mesh.polygons = tris
	mesh.skeleton = NodePath("../Skeleton2D")
	mesh.bones = [
		[NodePath("root/spine"), spine_w],
		[NodePath("root/hem"), hem_w],
	]
	mesh.z_index = 1
	_rig.add_child(mesh)


func _lux_pose() -> String:
	if ambient_pose != "" and not walking:
		return ambient_pose
	if back_view:
		return "back" # painted back view while leaving through the door
	if walking:
		return "" # rig-animated walk, never a sliding static image
	if locked:
		return "lock"
	if mischief:
		return "mischief"
	if mood in POSE_FOR_MOOD:
		return POSE_FOR_MOOD[mood]
	if working:
		return "work"
	return ""


func _update_lux_sprite() -> void:
	if _rig == null:
		return
	var is_lux := character_id == "lux"
	var pose := _lux_pose() if is_lux else ""
	_rig.visible = is_lux and pose == ""
	_pose_sprite.visible = is_lux and pose != ""
	if pose != "":
		if not _pose_textures.has(pose):
			_pose_textures[pose] = lux_texture("%s.png" % pose)
		_pose_sprite.texture = _pose_textures[pose]
		if _pose_sprite.texture == null:
			# Pose art missing: show the rig instead of an empty pet.
			_pose_sprite.visible = false
			_rig.visible = is_lux


## Build the layered painted rig for Pixel/Bolt/Ember from the
## pack's rig.json (layer files + pivots). Rebuilt only when the
## character changes; textures are cached statically.
func _build_sprite_rig(character: String) -> void:
	_sprite_character = character
	_sprite_ok = false
	_sprite_layers.clear()
	_sprite_pivots.clear()
	_eyelid_node = null
	if _sprite_rig != null:
		_sprite_rig.queue_free()
	_sprite_rig = Node2D.new()
	_sprite_rig.scale = Vector2(SPRITE_SCALE, SPRITE_SCALE)
	_sprite_rig.position = Vector2(90 - 256 * SPRITE_SCALE,
		188 - 492 * SPRITE_SCALE)
	add_child(_sprite_rig)
	var rig_path := ProjectSettings.globalize_path(
		"res://assets/characters/%s/rig.json" % character)
	if not FileAccess.file_exists(rig_path):
		return
	var parsed: Variant = JSON.parse_string(
		FileAccess.get_file_as_string(rig_path))
	if typeof(parsed) != TYPE_DICTIONARY:
		return
	var z := 0
	for layer in parsed.get("layers", []):
		var pivot_arr: Array = layer.get("pivot", [256, 256])
		var pivot := Vector2(float(pivot_arr[0]), float(pivot_arr[1]))
		var node := Node2D.new()
		node.position = pivot
		var sprite := Sprite2D.new()
		sprite.centered = false
		sprite.position = -pivot
		sprite.texture = character_texture(character, str(layer.get("file", "")))
		sprite.texture_filter = CanvasItem.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS
		sprite.z_index = z
		z += 1
		if sprite.texture == null:
			return
		node.add_child(sprite)
		var layer_name := str(layer.get("name", ""))
		_sprite_pivots[layer_name] = pivot
		if layer_name == "eyelids" and _sprite_layers.has("head"):
			# Painted lids ride the head node itself, so tilt, jump
			# and walk bob can never detach them from the eyes.
			# Pivot is the eye-top line; scale.y reveals the lid.
			node.position = pivot - (_sprite_pivots["head"] as Vector2)
			# z is relative to the head *node* (z=0), not the head
			# sprite (z=5): lids must sit above head, below accessory.
			sprite.z_index = 6
			(_sprite_layers["head"] as Node2D).add_child(node)
			node.scale = Vector2(1.0, 0.001)
			node.visible = false
			_eyelid_node = node
		elif character == "ember" and layer_name == "accessory" \
				and _sprite_layers.has("body"):
			# The enlarged leaf scarf is a collar hiding the neck
			# junction (v0.3.2): it rides the body node itself, so
			# it can never lag away from the seam it covers.
			# z relative to the body node: above head (z=5).
			node.position = pivot - (_sprite_pivots["body"] as Vector2)
			sprite.z_index = 7
			(_sprite_layers["body"] as Node2D).add_child(node)
		else:
			_sprite_rig.add_child(node)
		_sprite_layers[layer_name] = node
	_sprite_ok = _sprite_layers.size() >= 5


func _sprite_pose() -> String:
	if ambient_pose != "" and not walking:
		return ambient_pose
	if back_view:
		return "back"
	if walking:
		return ""
	if locked:
		return "lock"
	if mischief:
		return "mischief"
	if mood in POSE_FOR_MOOD:
		return POSE_FOR_MOOD[mood]
	if working:
		return "work"
	return ""


func _update_sprite() -> void:
	if character_id == "lux":
		if _sprite_rig != null:
			_sprite_rig.visible = false
		_update_lux_sprite()
		return
	if _rig != null:
		_rig.visible = false
	if _sprite_character != character_id:
		_build_sprite_rig(character_id)
	var pose := _sprite_pose()
	if _sprite_rig != null:
		_sprite_rig.visible = _sprite_ok and pose == ""
	_pose_sprite.visible = pose != ""
	if pose != "":
		var key := character_id + ":" + pose
		if not _pose_textures.has(key):
			_pose_textures[key] = character_texture(
				character_id, pose + ".png")
		_pose_sprite.texture = _pose_textures[key]
		if _pose_sprite.texture == null:
			_pose_sprite.visible = false
			if _sprite_rig != null:
				_sprite_rig.visible = _sprite_ok


## Procedural life for the layered rigs: breathing body, counter-
## swinging arms, tail/hover sway, head tilt, accessory lag. Bolt's
## "tail" layer is its hover ring, Pixel's accessory is the sprout,
## Ember's is the leaf scarf.
func _animate_sprite_rig(delta: float) -> void:
	if _sprite_rig == null or not _sprite_rig.visible:
		return
	var t := _time
	var walk := 1.0 if walking else 0.0
	var phase := t * (9.0 if walking else 2.6)
	# Eased swing: linger a touch at the extremes, pass quicker
	# through centre, like a real paw/tail pendulum.
	var raw := sin(phase)
	var swing := signf(raw) * pow(absf(raw), 0.78)
	var breath := sin(t * 2.6)
	# Walk bob (two steps per cycle) + weight shift side to side.
	_sprite_rig.position.y = 188 - 492 * SPRITE_SCALE - _jump_offset() \
		- absf(sin(phase)) * 3.2 * walk - breath * 0.7
	_sprite_rig.position.x = 90 - 256 * SPRITE_SCALE \
		+ (-180.0 if facing < 0.0 else 0.0) + sin(phase) * 2.0 * walk
	var body: Node2D = _sprite_layers.get("body")
	if body != null:
		body.rotation = swing * 0.016 * walk + breath * 0.005
		# Breathing chest + walk squash, kept gentle (v0.3.1 seams).
		body.scale = Vector2(1.0 - breath * 0.003,
			1.0 + breath * 0.006 - absf(sin(phase)) * 0.008 * walk)
	var tail: Node2D = _sprite_layers.get("tail")
	if tail != null:
		# Secondary motion: the tail lags the body through a spring.
		# Ember's big tail swings less and biased outward, so its
		# tip never dips under the hind paw (v0.3.2 fix).
		var tail_target := sin(phase - 0.7) * (0.055 if walking else 0.028)
		if character_id == "ember":
			tail_target = 0.022 + sin(phase - 0.7) \
				* (0.034 if walking else 0.018)
		tail.rotation = _spring_to("spr-tail", tail_target, 42.0, 6.5, delta)
	var feet: Node2D = _sprite_layers.get("feet")
	if feet != null:
		# Feet stay planted: rotating/translating the paw layer
		# over the body read as a second pair of feet (v0.3.1).
		feet.rotation = 0.0
	var arm_l: Node2D = _sprite_layers.get("arm-left")
	if arm_l != null:
		arm_l.rotation = swing * (0.07 if walking else 0.02)
	var arm_r: Node2D = _sprite_layers.get("arm-right")
	if arm_r != null:
		arm_r.rotation = -swing * (0.07 if walking else 0.02)
	var head: Node2D = _sprite_layers.get("head")
	if head != null:
		# Head (and ears) lag the walk through a soft spring and
		# counter-bob against the breathing body. Ember tilts far
		# less: its neck junction hides under the scarf collar and
		# a wide tilt would open the seam (v0.3.2).
		var gentle := 0.45 if character_id == "ember" else 1.0
		var head_target := (swing * 0.024 * walk
			+ sin(t * 1.9) * 0.014) * gentle
		head.rotation = _spring_to("spr-head", head_target, 52.0, 7.5, delta)
		var head_pivot: Vector2 = _sprite_pivots.get("head", Vector2(256, 300))
		head.position = head_pivot + Vector2(
			sin(phase) * 1.6 * walk * gentle,
			(-absf(sin(phase)) * 2.2 * walk - breath * 1.1) * gentle)
		if character_id == "bolt":
			# Screen face: a gentle squash is its blink.
			head.scale = Vector2(1.0, 1.0 - 0.038 * blink_amount)
		else:
			head.scale = Vector2.ONE
	if _eyelid_node != null:
		# Real painted lids (Pixel/Ember): reveal downward from
		# the eye-top pivot on the eased blink curve.
		_eyelid_node.visible = blink_amount > 0.02
		_eyelid_node.scale = Vector2(1.0, maxf(blink_amount, 0.001))
	var accessory: Node2D = _sprite_layers.get("accessory")
	if accessory != null:
		# Sprout / antenna: springy secondary lag. Ember's scarf
		# collar is parented to the body and must not lag (above).
		if character_id == "ember":
			accessory.rotation = 0.0
		else:
			var acc_target := sin(phase - 0.9) * (0.06 if walking else 0.03)
			accessory.rotation = _spring_to(
				"spr-accessory", acc_target, 58.0, 5.5, delta)
		var glow := 0.95 + 0.12 * (0.5 + 0.5 * sin(t * 3.6))
		accessory.modulate = Color(glow, glow, glow) if working \
			else Color.WHITE


## Damped spring toward a moving target: gives lanterns/hat/hem their
## pendulum lag instead of snapping to a sine.
func _spring_to(key: String, target: float, stiffness: float,
		damping: float, delta: float) -> float:
	var state: Array = _spring[key]
	var accel: float = (target - float(state[0])) * stiffness - float(state[1]) * damping
	state[1] = float(state[1]) + accel * delta
	state[0] = float(state[0]) + float(state[1]) * delta
	_spring[key] = state
	return float(state[0])


## Core-timed sparkle burst still alive? (unix seconds from state)
func _sparkles_active() -> bool:
	return character_id == "lux" and lux_sparkle_intensity > 0.0 \
		and Time.get_unix_time_from_system() < lux_sparkle_until


func play_jump() -> void:
	_jump_t = 0.0


func _jump_offset() -> float:
	if _jump_t < 0.0:
		return 0.0
	var t := clampf(_jump_t / 0.62, 0.0, 1.0)
	return sin(t * PI) * 44.0


func _animate_lux_rig(delta: float) -> void:
	if _rig == null or not _rig.visible:
		return
	var t := _time
	var walk := 1.0 if walking else 0.0
	var phase := t * (9.0 if walking else 2.6)
	var swing := sin(phase)
	# Root bob + spine lean/breathing (soft robe bend via mesh skin).
	(_bones["root"] as Bone2D).position = Vector2(256,
		492 - absf(sin(phase)) * 6.0 * walk - sin(t * 2.6) * 1.0)
	(_bones["spine"] as Bone2D).rotation = \
		sin(phase) * 0.016 * walk + sin(t * 2.6) * 0.007 \
		+ facing * 0.026 * walk
	# No spine scale breathing: stretching the skinned robe against
	# the separate head layer tore the chest open (v0.3.1).
	# Hem sway lags the walk through a spring; mesh lower verts follow.
	(_bones["hem"] as Bone2D).rotation = _spring_to("hem",
		sin(phase - 0.6) * (0.030 if walking else 0.010), 46.0, 7.5, delta)
	# Arm counter-swing (IK-ish: lanterns counter the same-side arm).
	(_bones["arm-left"] as Bone2D).rotation = swing * (0.09 if walking else 0.025)
	(_bones["arm-right"] as Bone2D).rotation = -swing * (0.09 if walking else 0.025)
	(_bones["head"] as Bone2D).rotation = \
		sin(phase) * 0.024 * walk + sin(t * 1.9) * 0.016
	# Hat magic (Core mood): droop = tilted + sunk, focused = still
	# and serious, joyful = bigger bounce, calm = gentle lag.
	var hat_target := sin(phase - 0.8) * (0.045 if walking else 0.022)
	var hat_lift := 0.0
	match lux_hat:
		"droop":
			hat_target = -0.17 + sin(t * 1.7) * 0.012
			hat_lift = 7.0
		"focused":
			hat_target = sin(phase - 0.8) * 0.010
		"joyful":
			hat_target = sin(t * 6.0) * 0.075
			hat_lift = -absf(sin(t * 6.0)) * 6.0
	var hat_bone := _bones["hat"] as Bone2D
	hat_bone.rotation = _spring_to("hat", hat_target, 34.0, 5.5, delta)
	hat_bone.position = (BONES["hat"][1] as Vector2) \
		- (BONES["head"][1] as Vector2) + Vector2(0, hat_lift)
	for i in range(2):
		var key := "lantern-left" if i == 0 else "lantern-right"
		var bone: Bone2D = _bones[key]
		var base: Vector2 = BONES[key][1]
		var parent_pos: Vector2 = BONES["spine"][1]
		bone.position = base - parent_pos + Vector2(
			sin(t * 2.1 + i * 1.7) * 3.0,
			sin(t * 2.6 + i * 2.2) * (5.0 if walking else 3.5))
		bone.rotation = _spring_to(key,
			sin(phase + i * 1.9) * (0.12 if walking else 0.07), 40.0, 6.0, delta)
		# Lantern glow: Core level sets brightness; pulse only while
		# real work runs (agent/focus), gentle breathing otherwise.
		var pulse := 0.5 + 0.5 * sin(t * (5.2 if lux_pulse else 2.2) + i * 2.0)
		var glow := 0.72 + 0.38 * lux_lantern \
			+ (0.16 * pulse if lux_pulse else 0.05 * pulse)
		bone.modulate = Color(glow, glow, glow)
		if i < _lantern_glows.size():
			var halo := _lantern_glows[i]
			halo.position = base + Vector2(0, 42) + Vector2(
				sin(t * 2.1 + i * 1.7) * 3.0,
				sin(t * 2.6 + i * 2.2) * (5.0 if walking else 3.5))
			var halo_a := clampf(lux_lantern, 0.0, 1.0) \
				* (0.35 + 0.30 * pulse if lux_pulse else 0.5)
			halo.modulate.a = halo_a
			var halo_s := 0.55 + 0.35 * lux_lantern
			halo.scale = Vector2(halo_s, halo_s)
	# Star core: clasp glow steps with Core brightness/level.
	if _star_glow != null:
		var star_pulse := 0.85 + 0.15 * sin(t * 3.0)
		_star_glow.modulate.a = clampf(lux_star_brightness, 0.0, 1.0) * star_pulse
		var star_s := 0.55 + 0.75 * lux_star_brightness
		_star_glow.scale = Vector2(star_s, star_s)
	var sparkles: Bone2D = _bones["sparkles"]
	sparkles.visible = _sparkles_active()
	sparkles.modulate.a = (0.55 + 0.45 * sin(t * 4.2)) \
		* clampf(lux_sparkle_intensity, 0.0, 1.0)
	sparkles.rotation = sin(t * 1.4) * 0.04
	_lid_scale = lerpf(_lid_scale, 1.0 if blink > 0.5 else 0.02,
		clampf(delta * 26.0, 0.0, 1.0))
	for lid in _eyelids:
		lid.scale.y = _lid_scale


func _animate_pose() -> void:
	if _pose_sprite == null or not _pose_sprite.visible:
		return
	var t := _time
	var pose := _lux_pose() if character_id == "lux" else _sprite_pose()
	var offset := Vector2.ZERO
	var rot := 0.0
	var squash := 1.0
	match pose:
		"sleep": # slow breathing
			squash = 1.0 + sin(t * 1.7) * 0.018
		"work": # typing bob
			offset.y = -absf(sin(t * 11.0)) * 2.2
			rot = sin(t * 11.0) * 0.008
		"mischief": # sneak lean
			rot = -0.055 + sin(t * 3.2) * 0.02
			offset.x = sin(t * 3.2) * 3.0
		"lock": # seated, still, slight settle
			squash = 0.975 + sin(t * 1.7) * 0.006
		"back": # walking away bob
			offset.y = -absf(sin(t * 9.0)) * 4.0
			rot = sin(t * 9.0) * 0.02
		"happy":
			offset.y = -absf(sin(t * 6.0)) * 5.0
	_pose_sprite.position = _pose_base + offset \
		+ Vector2(0, -_jump_offset())
	_pose_sprite.rotation = rot
	_pose_sprite.scale = Vector2(SPRITE_SCALE * (2.0 - squash),
		SPRITE_SCALE * squash)


func _process(delta: float) -> void:
	_time += delta
	_blink_timer += delta
	if _blink_timer > 3.4:
		_blink_timer = 0.0
	# Natural blink: fast close (70ms), short hold, slower open
	# (110ms), eased both ways. blink stays binary for Lux/vector.
	var bt := _blink_timer
	if bt < 0.07:
		var k := bt / 0.07
		blink_amount = k * k * (3.0 - 2.0 * k)
	elif bt < 0.13:
		blink_amount = 1.0
	elif bt < 0.24:
		var k := 1.0 - (bt - 0.13) / 0.11
		blink_amount = k * k * (3.0 - 2.0 * k)
	else:
		blink_amount = 0.0
	blink = 1.0 if blink_amount > 0.5 else 0.0
	if _jump_t >= 0.0:
		_jump_t += delta
		if _jump_t > 0.62:
			_jump_t = -1.0
			_land_t = 0.0 # landing squash, not a hard stop
	if _land_t >= 0.0:
		_land_t += delta
		if _land_t > 0.22:
			_land_t = -1.0
	# Squash-and-stretch breathing / walk bounce / jump stretch.
	var speed := 9.0 if walking else 2.6
	var amp := 0.030 if walking else 0.016
	var squash := sin(_time * speed) * amp
	if _jump_t >= 0.0:
		squash += sin(clampf(_jump_t / 0.62, 0.0, 1.0) * PI) * 0.055
	if _land_t >= 0.0:
		squash -= sin(clampf(_land_t / 0.22, 0.0, 1.0) * PI) * 0.045
	scale = Vector2(_base_scale.x * facing * (1.0 - squash * 0.7),
		_base_scale.y * (1.0 + squash))
	# Facing flip must mirror around the body centre (x=90), not the
	# node origin: without this shift the pet teleported a full body
	# width sideways on every direction change (v0.3.2 audit).
	var flip_shift := -180.0 if facing < 0.0 else 0.0
	if _rig != null:
		_rig.position = Vector2(90 - 256 * SPRITE_SCALE + flip_shift,
			188 - 492 * SPRITE_SCALE - _jump_offset())
	if _sprite_rig != null:
		_sprite_rig.position.x = 90 - 256 * SPRITE_SCALE + flip_shift
	_pose_base.x = 90.0 + flip_shift
	if _sparkle_particles != null:
		_sparkle_particles.position.x = 90.0 + flip_shift
		_sparkle_particles.emitting = _sparkles_active()
		_sparkle_particles.amount = maxi(4, int(26.0 * clampf(lux_sparkle_intensity, 0.15, 1.0)))
	if _pose_star_glow != null:
		_pose_star_glow.position.x = 90.0 + flip_shift
		_pose_star_glow.visible = character_id == "lux" \
			and _pose_sprite != null and _pose_sprite.visible
		_pose_star_glow.modulate.a = clampf(lux_star_brightness, 0.0, 1.0) \
			* (0.85 + 0.15 * sin(_time * 3.0))
	_update_sprite()
	# Pose<->rig transitions crossfade instead of popping.
	var pose_now := _lux_pose() if character_id == "lux" else _sprite_pose()
	if pose_now != _last_pose:
		_last_pose = pose_now
		_pose_fade = 0.0
	_pose_fade = minf(1.0, _pose_fade + delta / 0.18)
	if _pose_sprite != null and _pose_sprite.visible:
		_pose_sprite.modulate.a = _pose_fade
	_animate_lux_rig(delta)
	_animate_sprite_rig(delta)
	_animate_pose()
	queue_redraw()


func set_character(id: String) -> void:
	if id != character_id:
		character_id = id
		_update_sprite()
		queue_redraw()


func set_mood_from_state(state: Dictionary) -> void:
	character_id = str(state.get("CharacterId", "pixel"))
	if bool(state.get("IsDead", false)):
		mood = "dead"
	elif float(state.get("Health", 80)) < 35.0:
		mood = "critical"
	elif float(state.get("Hunger", 30)) >= 85.0:
		mood = "sick"
	elif float(state.get("Hunger", 30)) >= 70.0:
		mood = "hungry"
	elif float(state.get("Energy", 80)) < 25.0:
		mood = "sleepy"
	else:
		mood = "happy"
	# Lux ability levels from Core (rendered only).
	lux_lantern = clampf(float(state.get("LuxLanternLevel", 0.65)), 0.0, 1.0)
	lux_pulse = bool(state.get("LuxLanternPulse", false))
	lux_sparkle_until = float(state.get("LuxSparkleUntilUnix", 0.0))
	lux_sparkle_intensity = clampf(
		float(state.get("LuxSparkleIntensity", 0.0)), 0.0, 1.0)
	lux_hat = str(state.get("LuxHatMood", "calm"))
	lux_sovereign = bool(state.get("LuxSovereignLock", false))
	lux_star_brightness = clampf(
		float(state.get("LuxStarCoreBrightness", 0.25)), 0.0, 1.0)
	lux_star_level = int(state.get("LuxStarCoreLevel", 0))
	locked = lux_sovereign
	working = mood == "happy" and (lux_pulse
		or float(state.get("Happiness", 70)) >= 85.0)
	_update_sprite()
	queue_redraw()


func _gray() -> float:
	match mood:
		"dead": return 0.85
		"sick", "critical": return 0.45
		"hungry": return 0.15
		_: return 0.0


func _c(hex: String) -> Color:
	var col := Color.html(hex)
	var g := _gray()
	if g > 0.0:
		var lum := col.r * 0.35 + col.g * 0.5 + col.b * 0.15
		col = col.lerp(Color(lum, lum, lum, col.a), g)
	return col


func _bob() -> float:
	return sin(_time * (9.0 if walking else 2.6)) * (3.0 if walking else 1.6)


func _draw() -> void:
	# Mirror drawn bits around the body centre on facing flip, same
	# compensation as the child rigs in _process.
	if facing < 0.0:
		draw_set_transform(Vector2(-180, 0), 0.0, Vector2.ONE)
	# Contact shadow: same soft layered ellipse under every
	# character (sprite rig and vector packs alike).
	# Contact shadow shrinks and fades as the jump lifts the pet.
	var jump_h := clampf(_jump_offset() / 44.0, 0.0, 1.0)
	var sh_s := 1.0 - 0.34 * jump_h
	var sh_a := 1.0 - 0.45 * jump_h
	_ellipse(Vector2(90, 193), Vector2(62, 11) * sh_s,
		Color(0, 0, 0, 0.12 * sh_a))
	_ellipse(Vector2(90, 192), Vector2(48, 9) * sh_s,
		Color(0, 0, 0, 0.18 * sh_a))
	_ellipse(Vector2(90, 191), Vector2(34, 7) * sh_s,
		Color(0, 0, 0, 0.20 * sh_a))
	if character_id == "ember" and _sprite_rig != null and _sprite_rig.visible:
		# Light halo separates Ember's orange fur from the wooden
		# cabin background. Rig only + soft: over pose sprites the
		# disc read as a bubble the fox was trapped in (v0.3.2).
		_ellipse(Vector2(90, 108), Vector2(80, 88),
			Color(1.0, 0.94, 0.82, 0.10))
		_ellipse(Vector2(90, 108), Vector2(68, 76),
			Color(1.0, 0.94, 0.82, 0.07))
	if character_id == "lux" and lux_sovereign:
		_draw_sovereign_seal()
	# Painted sprite rigs/poses are child nodes; vector drawing is
	# only the missing-asset fallback.
	if character_id != "lux" and not _sprite_ok \
			and not _pose_sprite.visible:
		match character_id:
			"bolt": _draw_bolt()
			"ember": _draw_ember()
			_: _draw_pixel()
	if mood == "sleepy":
		_draw_zzz()
	elif mood in ["sick", "critical"]:
		_draw_cross(Vector2(150, 26), Color(0.75, 0.22, 0.17))


# ---------------------------------------------------------------- Pixel

func _draw_pixel() -> void:
	var b := _bob()
	var fur := _c("#58C94C")
	var fur_dark := _c("#2F7D3B")
	var cream := _c("#EAF7D2")
	var outline := _c("#1E3A24")
	# Striped tail, swaying.
	var sway := sin(_time * 2.2) * 6.0
	_poly([Vector2(132, 170 + b), Vector2(168 + sway, 150 + b),
		Vector2(166 + sway, 106 + b), Vector2(148 + sway, 84 + b),
		Vector2(138 + sway, 98 + b), Vector2(144 + sway, 122 + b),
		Vector2(124, 154 + b)], fur, outline)
	_line([Vector2(144 + sway, 98 + b), Vector2(158 + sway, 94 + b),
		Vector2(165 + sway, 102 + b)], fur_dark, 5)
	_line([Vector2(146 + sway, 122 + b), Vector2(158 + sway, 118 + b),
		Vector2(165 + sway, 126 + b)], fur_dark, 5)
	_ellipse(Vector2(150 + sway, 90 + b), Vector2(10, 8), cream)
	if back_view:
		_draw_pixel_back(b, fur, fur_dark, outline)
		return
	# Ears + inner ears.
	for side: float in [-1.0, 1.0]:
		var cx := 90.0 + side * 40.0
		_poly([Vector2(cx - side * 20, 68 + b), Vector2(cx + side * 2, 20 + b),
			Vector2(cx + side * 24, 62 + b), Vector2(cx + side * 10, 54 + b),
			Vector2(cx + side * 16, 68 + b)], fur, outline)
		_poly([Vector2(cx - side * 6, 60 + b), Vector2(cx + side * 3, 34 + b),
			Vector2(cx + side * 13, 56 + b)], _c("#FFB3C1"))
	# Body with shading + belly.
	_ellipse(Vector2(90, 120 + b), Vector2(62, 66), fur, outline)
	_ellipse(Vector2(74, 96 + b), Vector2(38, 40), Color(1, 1, 1, 0.14))
	_ellipse(Vector2(90, 148 + b), Vector2(36, 34), cream)
	_ellipse(Vector2(90, 142 + b), Vector2(22, 20), _c("#D8F0B8"))
	for dx: float in [-16.0, 0.0, 16.0]:
		_line([Vector2(90 + dx, 54 + b), Vector2(93 + dx, 64 + b),
			Vector2(90 + dx, 72 + b)], fur_dark, 4)
	for side: float in [-1.0, 1.0]:
		_poly([Vector2(90 + side * 58, 106 + b), Vector2(90 + side * 74, 114 + b),
			Vector2(90 + side * 58, 122 + b), Vector2(90 + side * 70, 130 + b),
			Vector2(90 + side * 54, 134 + b)], fur, outline)
	# Leaf sprout.
	var sprout_bob := sin(_time * 2.6 + 1.0) * 2.0
	_line([Vector2(90, 56 + b), Vector2(96, 34 + b + sprout_bob)], fur_dark, 3.4)
	_poly([Vector2(96, 34 + b + sprout_bob), Vector2(116, 20 + b + sprout_bob),
		Vector2(124, 32 + b + sprout_bob), Vector2(112, 46 + b + sprout_bob)],
		_c("#4CC94C"), outline)
	_poly([Vector2(94, 36 + b + sprout_bob), Vector2(78, 20 + b + sprout_bob),
		Vector2(68, 30 + b + sprout_bob), Vector2(78, 46 + b + sprout_bob)],
		_c("#7ED957"), outline)
	# Face.
	_ellipse(Vector2(48, 114 + b), Vector2(11, 7), Color(1, 0.56, 0.64, 0.4))
	_ellipse(Vector2(132, 114 + b), Vector2(11, 7), Color(1, 0.56, 0.64, 0.4))
	_eyes(66, 114, 98 + b, Color.html("#14202A"))
	_poly([Vector2(84, 110 + b), Vector2(96, 110 + b), Vector2(90, 117 + b)],
		_c("#FF7D9C"), outline)
	_mouth(90, 120 + b, Color.html("#14202A"))
	for side: float in [-1.0, 1.0]:
		for i in range(3):
			_line([Vector2(90 + side * 30, 108 + i * 7 + b),
				Vector2(90 + side * 52, 104 + i * 8 + b),
				Vector2(90 + side * 66, 100 + i * 10 + b)], outline, 1.6)
	# Feet with paw pads; walk swing.
	var swing := sin(_time * 9.0) * 7.0 if walking else 0.0
	for side: float in [-1.0, 1.0]:
		var fx := 90.0 + side * 34.0 + (swing if side < 0 else -swing)
		_ellipse(Vector2(fx, 184), Vector2(20, 10), fur, outline)
		_ellipse(Vector2(fx, 186), Vector2(7, 4), _c("#FFB3C1"))
		for toe: float in [-9.0, 0.0, 9.0]:
			_ellipse(Vector2(fx + toe, 180), Vector2(3.2, 2.6), _c("#FFB3C1"))


func _draw_pixel_back(b: float, fur: Color, fur_dark: Color, outline: Color) -> void:
	for side: float in [-1.0, 1.0]:
		var cx := 90.0 + side * 40.0
		_poly([Vector2(cx - side * 20, 68 + b), Vector2(cx + side * 2, 20 + b),
			Vector2(cx + side * 24, 62 + b)], fur_dark, outline)
	_ellipse(Vector2(90, 120 + b), Vector2(62, 66), fur, outline)
	for i in range(3):
		_line([Vector2(58, 92 + i * 26 + b), Vector2(90, 100 + i * 26 + b),
			Vector2(122, 92 + i * 26 + b)], fur_dark, 5)
	_line([Vector2(90, 56 + b), Vector2(96, 36 + b)], fur_dark, 3.4)
	_ellipse(Vector2(108, 32 + b), Vector2(13, 7), _c("#4CC94C"), outline)
	for side: float in [-1.0, 1.0]:
		_ellipse(Vector2(90 + side * 34, 184), Vector2(20, 10), fur, outline)


# ------------------------------------------------------------------ Lux
# Original LifePet design: friendly white skull, thin gold forehead
# crack, amber glowing eyes, crescent-moon hairpin, bent deep-violet
# wizard hat with teal band + gold star charms, teal/violet robe with
# silver star-moon trim and crescent clasp, two floating cyan paper
# lanterns, skeletal hands. Back view carries a crescent emblem.

func _draw_lux() -> void:
	var b := _bob() * 0.6
	var robe := _c("#5B2EA6")
	var robe_light := _c("#6D3BC2")
	var robe_dark := _c("#341A6B")
	var teal := _c("#0E7C86")
	var silver := _c("#C9D4E8")
	var gold := _c("#E8B93C")
	var bone := _c("#F7F2E7")
	var outline := _c("#241243")
	# Floating paper lanterns (glow while working).
	for side: float in [-1.0, 1.0]:
		_lantern(Vector2(90 + side * 66, 92 + b +
			sin(_time * 2.4 + (1.2 if side > 0 else 0.0)) * 3.5))
	# Robe: violet outer, teal inner panel, silver star-moon trim.
	_poly([Vector2(50, 98 + b), Vector2(90, 82 + b), Vector2(130, 98 + b),
		Vector2(144, 184), Vector2(90, 196), Vector2(36, 184)], robe, outline)
	_poly([Vector2(72, 106 + b), Vector2(90, 98 + b), Vector2(108, 106 + b),
		Vector2(118, 186), Vector2(90, 192), Vector2(62, 186)], teal, outline)
	_line([Vector2(40, 178), Vector2(90, 190), Vector2(140, 178)], silver, 3.4)
	for spot in [Vector2(58, 152), Vector2(124, 144), Vector2(90, 170),
			Vector2(66, 124), Vector2(116, 122)]:
		_star(spot + Vector2(0, b if spot.y < 160 else 0), 6, silver)
	_crescent(Vector2(108, 164), 8, silver, teal)
	if back_view:
		_draw_lux_back(b, robe, robe_dark, teal, silver, gold, bone, outline)
		return
	# Crescent clasp (star core).
	if working:
		_ellipse(Vector2(90, 110 + b), Vector2(16, 16), Color(1, 0.77, 0.24, 0.35))
	_crescent(Vector2(90, 110 + b), 11, gold, robe_light)
	_star(Vector2(102, 102 + b), 5, gold)
	# Sleeves + skeletal hands.
	for side: float in [-1.0, 1.0]:
		var swing := sin(_time * 9.0) * 5.0 if walking else 0.0
		var hand := Vector2(90 + side * 52, 152 + b + (swing if side < 0 else -swing))
		_poly([Vector2(90 + side * 34, 100 + b), Vector2(90 + side * 64, 108 + b),
			Vector2(90 + side * 60, 144 + b), Vector2(90 + side * 44, 154 + b),
			Vector2(90 + side * 36, 142 + b)], robe_light, outline)
		draw_arc(Vector2(90 + side * 52, 144 + b), 11, 0, TAU, 28, silver, 3.6, true)
		_skeletal_hand(hand, side)
	# Friendly round skull.
	_poly([Vector2(54, 70 + b), Vector2(58, 40 + b), Vector2(90, 30 + b),
		Vector2(122, 40 + b), Vector2(126, 70 + b), Vector2(112, 100 + b),
		Vector2(106, 112 + b), Vector2(90, 119 + b), Vector2(74, 112 + b),
		Vector2(68, 100 + b)], bone, outline)
	_ellipse(Vector2(72, 48 + b), Vector2(18, 12), Color(1, 1, 1, 0.35))
	# Thin gold forehead crack (signature).
	_line([Vector2(76, 36 + b), Vector2(80, 46 + b), Vector2(75, 54 + b),
		Vector2(79, 62 + b)], _c("#D9A62E"), 2)
	# Crescent-moon hairpin.
	_crescent(Vector2(118, 58 + b), 9, gold, bone)
	_star(Vector2(124, 70 + b), 4.5, gold)
	# Big round eye sockets with amber glow.
	for side: float in [-1.0, 1.0]:
		var ex := 90.0 + side * 18.0
		_ellipse(Vector2(ex, 70 + b), Vector2(13, 15), Color.html("#1E1430"))
		if mood != "dead" and blink < 0.5:
			if working:
				_ellipse(Vector2(ex, 70 + b), Vector2(10, 11), Color(1, 0.69, 0.23, 0.35))
			_ellipse(Vector2(ex, 70 + b), Vector2(6.5, 7.5), _c("#F59E0B"))
			draw_circle(Vector2(ex - 2, 67 + b), 2, Color.WHITE)
		else:
			_line([Vector2(ex - 8, 72 + b), Vector2(ex, 77 + b),
				Vector2(ex + 8, 72 + b)], Color.html("#5A4A72"), 2.8)
	_poly([Vector2(90, 82 + b), Vector2(86, 91 + b), Vector2(94, 91 + b)],
		Color.html("#1E1430"))
	# Friendly toothy smile.
	var grin := 0.0 if mood in ["dead", "sick", "critical"] else 2.0 if mood == "hungry" else 5.0
	_poly([Vector2(74, 98 + b), Vector2(90, 104 + grin + b), Vector2(106, 98 + b),
		Vector2(104, 108 + b), Vector2(90, 113 + b), Vector2(76, 108 + b)],
		Color.html("#3A2A52"), outline)
	for i in range(5):
		var tx := 79.0 + i * 4.8
		draw_rect(Rect2(tx, 99 + sin(float(i) / 4.0 * PI) * grin * 0.4 + b, 4, 6),
			_c("#FFFFFF"))
	_ellipse(Vector2(60, 90 + b), Vector2(8, 5), Color(1, 0.7, 0.76, 0.35))
	_ellipse(Vector2(120, 90 + b), Vector2(8, 5), Color(1, 0.7, 0.76, 0.35))
	_draw_wizard_hat(b, teal, silver, gold, outline)
	for side: float in [-1.0, 1.0]:
		var fx := 90.0 + side * 26.0
		_ellipse(Vector2(fx, 190), Vector2(13, 5), bone, outline)
		for toe: float in [-7.0, 0.0, 7.0]:
			_line([Vector2(fx + toe, 188), Vector2(fx + toe, 193)], _c("#9A927E"), 1.8)


func _draw_lux_back(b: float, robe: Color, robe_dark: Color, teal: Color,
		silver: Color, gold: Color, bone: Color, outline: Color) -> void:
	# Back view: robe back with big crescent emblem and star trim,
	# lanterns at the sides, wizard hat from behind.
	_poly([Vector2(50, 96 + b), Vector2(90, 76 + b), Vector2(130, 96 + b),
		Vector2(142, 184), Vector2(90, 196), Vector2(38, 184)], robe, outline)
	_line([Vector2(48, 108 + b), Vector2(90, 124 + b), Vector2(132, 108 + b)],
		silver, 4)
	_crescent(Vector2(90, 148 + b), 20, gold, robe)
	_star(Vector2(112, 134 + b), 7, gold)
	for spot in [Vector2(60, 140), Vector2(122, 162), Vector2(64, 168)]:
		_star(spot + Vector2(0, b), 6, silver)
	_line([Vector2(58, 130 + b), Vector2(54, 182)], robe_dark, 3.4)
	_line([Vector2(122, 130 + b), Vector2(126, 182)], robe_dark, 3.4)
	_line([Vector2(40, 180), Vector2(90, 192), Vector2(140, 180)], silver, 3.4)
	for side: float in [-1.0, 1.0]:
		_skeletal_hand(Vector2(90 + side * 56, 156 + b), side)
	# Hood/back of skull under the hat.
	_poly([Vector2(56, 78 + b), Vector2(62, 44 + b), Vector2(90, 34 + b),
		Vector2(118, 44 + b), Vector2(124, 78 + b), Vector2(112, 100 + b),
		Vector2(68, 100 + b)], robe_dark, outline)
	_crescent(Vector2(90, 72 + b), 10, silver, robe_dark)
	_draw_wizard_hat(b, teal, silver, gold, outline)
	for side: float in [-1.0, 1.0]:
		_ellipse(Vector2(90 + side * 26, 190), Vector2(13, 5), bone, outline)


func _draw_wizard_hat(b: float, teal: Color, silver: Color, gold: Color,
		outline: Color) -> void:
	# Bent violet wizard hat: drooping tip, teal band, star charms.
	var tilt := -0.19 if mood == "sleepy" else sin(_time * 1.8) * 0.02
	var pivot := Vector2(90, 50 + b)
	var cone: Array[Vector2] = []
	for p in [Vector2(52, 46), Vector2(58, 12), Vector2(92, 4),
			Vector2(128, 0), Vector2(146, 22), Vector2(154, 34),
			Vector2(142, 36), Vector2(130, 26), Vector2(118, 30),
			Vector2(126, 46), Vector2(90, 56)]:
		cone.append(pivot + (p + Vector2(0, b) - pivot).rotated(tilt))
	_poly(cone, _c("#5B2EA6"), outline)
	var band: Array[Vector2] = []
	for p in [Vector2(56, 38), Vector2(90, 50), Vector2(124, 40),
			Vector2(125, 48), Vector2(90, 58), Vector2(55, 47)]:
		band.append(pivot + (p + Vector2(0, b) - pivot).rotated(tilt))
	_poly(band, teal)
	var star_pos := pivot + (Vector2(104, 42 + b) - pivot).rotated(tilt)
	_star(star_pos, 7, gold)
	_ellipse(pivot, Vector2(56, 10), _c("#45207F"), outline)
	draw_arc(pivot + Vector2(0, 2), 54, 0.15 * PI, 0.85 * PI, 32, silver, 2.4, true)
	# Star charm dangling from the drooping tip.
	var tip := pivot + (Vector2(144, 36 + b) - pivot).rotated(tilt)
	_line([tip, tip + Vector2(2, 14)], outline, 2)
	draw_circle(tip + Vector2(1, 8), 3, _c("#17BEBB"))
	_star(tip + Vector2(2, 22), 7, gold)


func _lantern(center: Vector2) -> void:
	# Floating cyan paper lantern with warm core and star tassel.
	if working:
		_ellipse(center, Vector2(26, 30), Color(0.09, 0.75, 0.73, 0.28))
	_poly([center + Vector2(-11, -16), center + Vector2(0, -22),
		center + Vector2(11, -16), center + Vector2(13, 12),
		center + Vector2(0, 18), center + Vector2(-13, 12)],
		_c("#CFF6FA"), _c("#241243"))
	_line([center + Vector2(-12, -8), center + Vector2(0, -4),
		center + Vector2(12, -8)], _c("#17BEBB"), 2)
	_line([center + Vector2(-12, 4), center + Vector2(0, 8),
		center + Vector2(12, 4)], _c("#17BEBB"), 2)
	_ellipse(center + Vector2(0, -2), Vector2(5, 8), _c("#FFF3C4"))
	_line([center + Vector2(0, -20), center + Vector2(0, -28)], _c("#241243"), 2)
	_line([center + Vector2(0, 16), center + Vector2(0, 24)], _c("#241243"), 2)
	_star(center + Vector2(0, 30), 6, _c("#E8B93C"))


func _star(center: Vector2, r: float, color: Color) -> void:
	_poly([center + Vector2(0, -r), center + Vector2(r * 0.2, -r * 0.2),
		center + Vector2(r, 0), center + Vector2(r * 0.2, r * 0.2),
		center + Vector2(0, r), center + Vector2(-r * 0.2, r * 0.2),
		center + Vector2(-r, 0), center + Vector2(-r * 0.2, -r * 0.2)], color)


func _crescent(center: Vector2, r: float, color: Color, cut: Color) -> void:
	_ellipse(center, Vector2(r, r), color)
	_ellipse(center + Vector2(r * 0.45, -r * 0.25),
		Vector2(r * 0.82, r * 0.82), cut)


func _skeletal_hand(center: Vector2, side: float) -> void:
	var bone := _c("#F2EDE3")
	_ellipse(center, Vector2(8, 7), bone, _c("#14101F"))
	for i in range(4):
		var fx := center.x + side * (2.0 + i * 3.4) - 5.0
		_line([Vector2(fx, center.y + 5),
			Vector2(fx + side * 2, center.y + 13),
			Vector2(fx + side * 4, center.y + 17)], bone, 2.6)
		draw_circle(Vector2(fx + side * 4, center.y + 17), 2, bone)


# ----------------------------------------------------------------- Bolt

func _draw_bolt() -> void:
	var b := _bob() * 1.4 # hovering bob
	var shell := _c("#5B9BD5")
	var shell_light := _c("#9CC8E8")
	var shell_dark := _c("#2C5A85")
	var outline := _c("#16324A")
	var accent := _c("#FFC53D")
	_ellipse(Vector2(90, 186), Vector2(40, 10),
		Color(1, 0.77, 0.24, 0.35) if working else Color(0.24, 0.49, 0.69, 0.20))
	draw_arc(Vector2(90, 178), 34, 0, TAU, 40, accent, 4, true)
	if back_view:
		_draw_bolt_back(b, shell, shell_dark, outline, accent)
		return
	for side: float in [-1.0, 1.0]:
		var hand_y := 140 + b + (sin(_time * 9.0) * 5.0 if walking else 0.0)
		_line([Vector2(90 + side * 44, 114 + b), Vector2(90 + side * 66, 120 + b),
			Vector2(90 + side * 62, hand_y - 8)], shell_dark, 10)
		_ellipse(Vector2(90 + side * 62, hand_y), Vector2(10, 10), shell, outline)
		for claw: float in [-1.0, 1.0]:
			_line([Vector2(90 + side * 62 + claw * 4, hand_y + 8),
				Vector2(90 + side * 62 + claw * 9, hand_y + 16),
				Vector2(90 + side * 62 + claw * 3, hand_y + 19)], outline, 3)
	_poly([Vector2(48, 106 + b), Vector2(52, 90 + b), Vector2(128, 90 + b),
		Vector2(132, 106 + b), Vector2(128, 160 + b), Vector2(90, 172 + b),
		Vector2(52, 160 + b)], shell, outline)
	_poly([Vector2(52, 96 + b), Vector2(76, 90 + b), Vector2(72, 166 + b),
		Vector2(52, 160 + b)], Color(1, 1, 1, 0.12))
	_ellipse(Vector2(90, 136 + b), Vector2(30, 24), _c("#E8F1F8"), outline)
	var chest := "#6B7280" if mood == "dead" else "#E5383B" if mood in ["sick", "critical"] \
		else "#FFC53D" if working else "#37D67A"
	if working:
		_ellipse(Vector2(90, 130 + b), Vector2(17, 17), Color(1, 0.77, 0.24, 0.35))
	_ellipse(Vector2(90, 130 + b), Vector2(11, 11), _c(chest), outline)
	_ellipse(Vector2(86, 126 + b), Vector2(3.4, 3.4), Color(1, 1, 1, 0.9))
	for i in range(3):
		_line([Vector2(72, 148 + i * 6 + b), Vector2(108, 148 + i * 6 + b)],
			shell_light, 3)
	for side: float in [-1.0, 1.0]:
		draw_circle(Vector2(90 + side * 38, 100 + b), 3, accent)
		draw_circle(Vector2(90 + side * 38, 154 + b), 3, accent)
	draw_rect(Rect2(80, 78 + b, 20, 12), shell_dark)
	for side: float in [-1.0, 1.0]:
		_ellipse(Vector2(90 + side * 52, 54 + b), Vector2(11, 15), shell_dark, outline)
		_ellipse(Vector2(90 + side * 52, 54 + b), Vector2(5, 8), accent)
	_poly([Vector2(42, 60 + b), Vector2(46, 26 + b), Vector2(90, 16 + b),
		Vector2(134, 26 + b), Vector2(138, 60 + b), Vector2(130, 84 + b),
		Vector2(50, 84 + b)], shell, outline)
	_line([Vector2(54, 32 + b), Vector2(90, 22 + b), Vector2(126, 32 + b)],
		_c("#E8F1F8"), 5)
	_poly([Vector2(56, 60 + b), Vector2(58, 34 + b), Vector2(90, 30 + b),
		Vector2(122, 34 + b), Vector2(124, 60 + b), Vector2(116, 78 + b),
		Vector2(64, 78 + b)], Color.html("#12202F"), outline)
	_pixel_face(b)
	var tip := Vector2(97, 4 + b + sin(_time * 3.2) * 2.0)
	_line([Vector2(90, 18 + b), Vector2(90, 8 + b), tip], shell_dark, 4)
	if working:
		_ellipse(tip, Vector2(12, 12), Color(1, 0.77, 0.24, 0.35))
	_ellipse(tip, Vector2(7, 7), _c("#6B7280" if mood == "dead" else "#FFC53D"), outline)


func _draw_bolt_back(b: float, shell: Color, shell_dark: Color,
		outline: Color, accent: Color) -> void:
	_poly([Vector2(48, 106 + b), Vector2(52, 90 + b), Vector2(128, 90 + b),
		Vector2(132, 106 + b), Vector2(128, 160 + b), Vector2(90, 172 + b),
		Vector2(52, 160 + b)], shell, outline)
	draw_rect(Rect2(64, 104 + b, 52, 44), shell_dark)
	for i in range(4):
		_line([Vector2(70, 112 + i * 9 + b), Vector2(110, 112 + i * 9 + b)],
			_c("#9CC8E8"), 3.4)
	_poly([Vector2(42, 60 + b), Vector2(46, 26 + b), Vector2(90, 16 + b),
		Vector2(134, 26 + b), Vector2(138, 60 + b), Vector2(130, 84 + b),
		Vector2(50, 84 + b)], shell, outline)
	draw_circle(Vector2(90, 52 + b), 9, accent)
	draw_circle(Vector2(90, 52 + b), 4.5, shell_dark)
	_line([Vector2(90, 18 + b), Vector2(96, 6 + b)], shell_dark, 4)
	_ellipse(Vector2(97, 5 + b), Vector2(7, 7), accent, outline)


func _pixel_face(b: float) -> void:
	var col := Color.html("#6B7280" if mood == "dead" else
		"#FF8A5C" if mood in ["sick", "critical"] else "#5CF2C8")
	if mood == "dead":
		for ex: float in [66.0, 102.0]:
			_line([Vector2(ex, 46 + b), Vector2(ex + 12, 58 + b)], col, 4)
			_line([Vector2(ex + 12, 46 + b), Vector2(ex, 58 + b)], col, 4)
		draw_rect(Rect2(84, 70 + b, 12, 4), col)
		return
	if mood == "sleepy" or blink > 0.5:
		draw_rect(Rect2(66, 52 + b, 14, 4), col)
		draw_rect(Rect2(100, 52 + b, 14, 4), col)
		draw_rect(Rect2(86, 68 + b, 8, 4), col)
		return
	var eye_h := 7.0 if mood in ["sick", "critical", "hungry"] else 13.0
	draw_rect(Rect2(68, 44 + b, 10, eye_h), col)
	draw_rect(Rect2(102, 44 + b, 10, eye_h), col)
	draw_rect(Rect2(70, 46 + b, 3.4, 3.4), Color.WHITE)
	draw_rect(Rect2(104, 46 + b, 3.4, 3.4), Color.WHITE)
	if working:
		draw_rect(Rect2(64, 38 + b, 16, 4), col)
		draw_rect(Rect2(100, 38 + b, 16, 4), col)
	if mood in ["sick", "critical", "hungry"]:
		draw_rect(Rect2(78, 70 + b, 6, 4), col)
		draw_rect(Rect2(84, 67 + b, 12, 4), col)
		draw_rect(Rect2(96, 70 + b, 6, 4), col)
	else:
		draw_rect(Rect2(76, 65 + b, 6, 4), col)
		draw_rect(Rect2(82, 69 + b, 16, 4), col)
		draw_rect(Rect2(98, 65 + b, 6, 4), col)
	draw_rect(Rect2(60, 62 + b, 7, 5), Color(1, 0.56, 0.64, 0.35))
	draw_rect(Rect2(113, 62 + b, 7, 5), Color(1, 0.56, 0.64, 0.35))


# ---------------------------------------------------------------- Ember

func _draw_ember() -> void:
	var b := _bob()
	var fur := _c("#E8732A")
	var fur_light := _c("#F59A4C")
	var cream := _c("#FFF3E4")
	var dark := _c("#7A3B14")
	var outline := _c("#3D2110")
	var sway := sin(_time * 2.6) * 7.0
	_poly([Vector2(126, 174 + b), Vector2(172 + sway, 162 + b),
		Vector2(170 + sway, 106 + b), Vector2(144 + sway, 68 + b),
		Vector2(126 + sway, 94 + b), Vector2(134 + sway, 126 + b),
		Vector2(114, 162 + b)], fur, outline)
	_poly([Vector2(144 + sway, 68 + b), Vector2(170 + sway, 106 + b),
		Vector2(156 + sway, 98 + b), Vector2(144 + sway, 106 + b),
		Vector2(132 + sway, 88 + b)], cream)
	_line([Vector2(146 + sway, 126 + b), Vector2(158 + sway, 120 + b),
		Vector2(168 + sway, 128 + b)], _c("#B44A10"), 4)
	if back_view:
		_draw_ember_back(b, fur, dark, outline)
		return
	for side: float in [-1.0, 1.0]:
		var cx := 90.0 + side * 38.0
		_poly([Vector2(cx - side * 22, 70 + b), Vector2(cx + side * 4, 10 + b),
			Vector2(cx + side * 26, 64 + b)], fur, outline)
		_poly([Vector2(cx - side * 2, 36 + b), Vector2(cx + side * 4, 10 + b),
			Vector2(cx + side * 14, 40 + b)], dark)
		_poly([Vector2(cx - side * 8, 62 + b), Vector2(cx + side * 3, 32 + b),
			Vector2(cx + side * 14, 58 + b)], _c("#FFD9B3"))
		_line([Vector2(cx + side * 4, 12 + b), Vector2(cx + side * 14, 4 + b),
			Vector2(cx + side * 20, 8 + b)], dark, 3)
	_ellipse(Vector2(90, 122 + b), Vector2(58, 62), fur, outline)
	_ellipse(Vector2(72, 98 + b), Vector2(34, 38), Color(1, 1, 1, 0.13))
	_poly([Vector2(90, 98 + b), Vector2(116, 120 + b), Vector2(108, 154 + b),
		Vector2(90, 174 + b), Vector2(72, 154 + b), Vector2(64, 120 + b)], cream)
	for side: float in [-1.0, 1.0]:
		_poly([Vector2(90 + side * 52, 94 + b), Vector2(90 + side * 76, 106 + b),
			Vector2(90 + side * 56, 114 + b), Vector2(90 + side * 72, 128 + b),
			Vector2(90 + side * 50, 130 + b)], fur_light, outline)
	_ellipse(Vector2(90, 110 + b), Vector2(30, 22), cream)
	_ellipse(Vector2(48, 106 + b), Vector2(10, 6), Color(1, 0.56, 0.64, 0.35))
	_ellipse(Vector2(132, 106 + b), Vector2(10, 6), Color(1, 0.56, 0.64, 0.35))
	_eyes(64, 116, 90 + b, Color.html("#2A1608"), true)
	_ellipse(Vector2(90, 104 + b), Vector2(8, 6), _c("#2A1608"))
	_ellipse(Vector2(87, 102 + b), Vector2(2.6, 2), Color(1, 1, 1, 0.9))
	_mouth(90, 112 + b, Color.html("#2A1608"))
	_poly([Vector2(78, 58 + b), Vector2(86, 42 + b), Vector2(92, 56 + b),
		Vector2(100, 42 + b), Vector2(104, 60 + b), Vector2(90, 66 + b)], fur, outline)
	var swing := sin(_time * 9.0) * 7.0 if walking else 0.0
	for side: float in [-1.0, 1.0]:
		var fx := 90.0 + side * 32.0 + (swing if side < 0 else -swing)
		_ellipse(Vector2(fx, 184), Vector2(19, 10), dark, outline)
		for toe: float in [-8.0, 0.0, 8.0]:
			_line([Vector2(fx + toe, 180), Vector2(fx + toe, 188)], outline, 1.8)


func _draw_ember_back(b: float, fur: Color, dark: Color, outline: Color) -> void:
	for side: float in [-1.0, 1.0]:
		var cx := 90.0 + side * 38.0
		_poly([Vector2(cx - side * 22, 70 + b), Vector2(cx + side * 4, 10 + b),
			Vector2(cx + side * 26, 64 + b)], dark, outline)
	_ellipse(Vector2(90, 122 + b), Vector2(58, 62), fur, outline)
	_line([Vector2(90, 66 + b), Vector2(90, 168 + b)], _c("#B44A10"), 5)
	for side: float in [-1.0, 1.0]:
		_ellipse(Vector2(90 + side * 32, 184), Vector2(19, 10), dark, outline)


# ------------------------------------------------------------- face bits

func _eyes(left_x: float, right_x: float, y: float, color: Color,
		amber := false) -> void:
	for ex: float in [left_x, right_x]:
		if mood == "dead":
			_line([Vector2(ex - 7, y - 7), Vector2(ex + 7, y + 7)], color, 3.4)
			_line([Vector2(ex + 7, y - 7), Vector2(ex - 7, y + 7)], color, 3.4)
			continue
		var h := 11.0 * (0.12 if blink > 0.5 else 1.0) * (0.45 if mood == "sleepy" else 1.0)
		if amber:
			_ellipse(Vector2(ex, y), Vector2(10, h + 2), _c("#FFB03A"), color)
		_ellipse(Vector2(ex, y), Vector2(5.5 if amber else 8, h), color)
		if blink < 0.5 and mood != "sleepy":
			draw_circle(Vector2(ex + 2.6, y - 3.6), 2.8, Color.WHITE)
			draw_circle(Vector2(ex - 2.4, y + 3), 1.6, Color(1, 1, 1, 0.7))
		if mood in ["hungry", "sick", "critical"]:
			_line([Vector2(ex - 10, y - 9), Vector2(ex, y - 4),
				Vector2(ex + 10, y - 9)], color, 3)
		if working and character_id == "lux":
			var dir := 1.0 if ex < 90 else -1.0
			_line([Vector2(ex - dir * 11, y - 13), Vector2(ex + dir * 10, y - 11)],
				color, 3.2)


func _mouth(cx: float, y: float, color: Color) -> void:
	if mood == "dead":
		_line([Vector2(cx - 9, y + 6), Vector2(cx + 9, y + 6)], color, 3)
		return
	if mood == "sleepy":
		_ellipse(Vector2(cx, y + 6), Vector2(5, 6), color)
		return
	var lift := -4.0 if mood in ["sick", "critical", "hungry"] else 5.0
	_line([Vector2(cx - 15, y + (6 if mood == "hungry" else 1)),
		Vector2(cx - 8, y + lift + 4), Vector2(cx, y)], color, 3)
	_line([Vector2(cx, y), Vector2(cx + 8, y + lift + 4),
		Vector2(cx + 15, y + (6 if mood == "hungry" else 1))], color, 3)
	if mood == "happy":
		_poly([Vector2(cx - 8, y + 5), Vector2(cx - 3, y + 5),
			Vector2(cx - 5.5, y + 11)], Color.WHITE, color)


func _draw_zzz() -> void:
	var font := ThemeDB.fallback_font
	for i in range(3):
		var pos := Vector2(140 + i * 13, 44 - i * 16 + sin(_time * 2.0 + i) * 2.0)
		draw_string(font, pos, "z", HORIZONTAL_ALIGNMENT_LEFT, -1,
			16 + i * 7, Color(0.36, 0.49, 0.69, 0.85))


func _draw_cross(center: Vector2, color: Color) -> void:
	draw_rect(Rect2(center + Vector2(-3, -10), Vector2(6, 20)), color)
	draw_rect(Rect2(center + Vector2(-10, -3), Vector2(20, 6)), color)


# --------------------------------------------------------------- helpers

func _ellipse(center: Vector2, radii: Vector2, color: Color,
		outline := Color(0, 0, 0, 0)) -> void:
	var points := PackedVector2Array()
	for i in range(44):
		var a := TAU * float(i) / 44.0
		points.append(center + Vector2(cos(a) * radii.x, sin(a) * radii.y))
	draw_colored_polygon(points, color)
	if outline.a > 0.0:
		var ring := points.duplicate()
		ring.append(points[0])
		draw_polyline(ring, outline, 2.4, true)


func _poly(points: Array, color: Color, outline := Color(0, 0, 0, 0)) -> void:
	var packed := PackedVector2Array()
	for p in points:
		packed.append(p)
	draw_colored_polygon(packed, color)
	if outline.a > 0.0:
		var ring := packed.duplicate()
		ring.append(packed[0])
		draw_polyline(ring, outline, 2.4, true)


func _line(points: Array, color: Color, width: float) -> void:
	var packed := PackedVector2Array()
	for p in points:
		packed.append(p)
	draw_polyline(packed, color, width, true)


## Sovereign-lock seal: a slowly turning crescent ring of gold/teal
## light around Lux while he holds a distraction lock. Display only;
## Core set lux_sovereign, LockPolicy owns the unlock rules.
func _draw_sovereign_seal() -> void:
	var center := Vector2(90, 104)
	var pulse := 0.75 + 0.25 * sin(_time * 2.4)
	for ring in [[86.0, Color(0.96, 0.77, 0.26, 0.55 * pulse)],
			[76.0, Color(0.09, 0.75, 0.73, 0.40 * pulse)]]:
		var r: float = ring[0]
		var points := PackedVector2Array()
		for i in range(49):
			var a := TAU * float(i) / 48.0
			points.append(center + Vector2(cos(a) * r, sin(a) * r * 1.08))
		draw_polyline(points, ring[1], 3.0, true)
	# Crescent + orbiting star charms on the ring.
	var crescent := PackedVector2Array()
	for i in range(25):
		var a := PI * 0.5 + PI * float(i) / 24.0
		crescent.append(center + Vector2(0, -96)
			+ Vector2(cos(a) * 13.0, sin(a) * 13.0))
	for i in range(25):
		var a := PI * 1.5 - PI * float(i) / 24.0
		crescent.append(center + Vector2(6, -99)
			+ Vector2(cos(a) * 10.5, sin(a) * 10.5))
	draw_colored_polygon(crescent, Color(0.96, 0.77, 0.26, 0.95))
	for i in range(4):
		var a := _time * 0.7 + float(i) * TAU / 4.0
		var pos := center + Vector2(cos(a) * 86.0, sin(a) * 93.0)
		_star(pos, 7.0 + 2.0 * sin(_time * 3.0 + float(i)), 
			Color(1.0, 0.84, 0.35, 0.9))


func _draw_sparkles() -> void:
	# Lux's magic sparkles: gold four-point stars + cyan light motes.
	var spots := [
		Vector2(24, 42), Vector2(156, 36), Vector2(14, 106),
		Vector2(166, 114), Vector2(42, 152), Vector2(142, 160),
		Vector2(90, 10), Vector2(60, 24), Vector2(124, 22),
	]
	for i in range(spots.size()):
		var center: Vector2 = spots[i] + Vector2(0, sin(_time * 2.6 + float(i) * 1.7) * 3.0)
		var r := 9.0 + 4.0 * (0.5 + 0.5 * sin(_time * 3.4 + float(i) * 2.1))
		_poly([center + Vector2(0, -r), center + Vector2(r * 0.2, -r * 0.2),
			center + Vector2(r, 0), center + Vector2(r * 0.2, r * 0.2),
			center + Vector2(0, r), center + Vector2(-r * 0.2, r * 0.2),
			center + Vector2(-r, 0), center + Vector2(-r * 0.2, -r * 0.2)],
			Color(0.96, 0.77, 0.26, 0.92))
		draw_circle(center, r * 0.22, Color(1.0, 0.95, 0.77))
	for mote in [Vector2(36, 78), Vector2(150, 72), Vector2(90, 172)]:
		_ellipse(mote, Vector2(16, 16), Color(0.09, 0.75, 0.73, 0.20))
