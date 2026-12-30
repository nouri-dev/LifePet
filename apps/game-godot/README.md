# LifePet game world (Godot 4)

The game-software half of LifePet: the pet's house now; shop, playground,
battlefield and nature exploration in later stages. The desktop character,
app locking, tray and global hotkey live in the WPF shell
(`src/LifePet.App`); both halves share one state file
(`%APPDATA%/LifePet/state.json`, override with `LIFEPET_STATE`).

## Run it (development)

Install [Godot 4.8](https://godotengine.org/download/) (standard build,
no .NET needed — the game is GDScript), then either:

- open this folder (`apps/game-godot`) in the Godot editor and press Play, or
- from a terminal: `Godot --path apps/game-godot`

Or use the desktop app's right-click menu **Open the game world (house)** —
it finds an exported `LifePetGame.exe` next to the app or in this folder,
or a `Godot*.exe` dropped into this folder. A ready exported Windows build
will ship with the installer stage; until then the editor route above is
the honest way to run it.

## Location contract

`State.Location` in the shared JSON is `"Home"`, `"OutsideDesktop"` or
`"SleepingOnApp"`. The house is the pet's main home; the desktop is
outside. If the pet is outside, the house is empty with a note on the
door. The in-game whistle calls it home unless happiness/hunger/energy
make it refuse (deterministic rule mirrored from `LifePet.Core`
`LocationRules`). Whistling on the desktop calls it back outside.
