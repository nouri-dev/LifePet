# LifePet 🐾

**A desktop pet that sleeps on your distracting apps and wakes only through real activity.**

A little pet lives on your Windows desktop: it moves, blinks, makes sounds, and comes when you whistle. But clicks don't feed it — real work does. Commit code, get a green build, let your coding agent apply a patch, or finish a focus session, and it eats and grows. Neglect it and it gets hungry and sick, loses XP, and in optional Hardcore mode it really dies. It keeps a diary file of its life story, too.

> Status: **v0.3.3 — Pixel/Ember movement audit + Lux's five abilities as real Core rules.** The extended rig harness (16 deterministic moments per character from the real Godot output) found and fixed a direction-flip teleport (facing mirrored around the node origin, not the body centre — the pet jumped a full body width on every turn), Ember's halo disc trapping pose sprites in a bubble (now soft and rig-only), pose/rig transition popping (crossfade) and a hard jump landing (landing squash); Pixel's sprout and Ember's tail/scarf stay attached at both arm-swing extremes, jump apex/landing, work/sleep/mischief/lock/back and on the playground swing. Lux's five card abilities now really happen: Core (`LuxAbilities`) computes lantern-glow level/pulse, sparkle bursts (whistle/commit/build/mischief/focus only, Core-timed), hat mood (droop/focused/joyful/calm), the sovereign lock seal (Lux-only distraction lock, whistle cannot open it, real activity lifts it) and star-core level/brightness from real progress, persists them in state.json, and both shells (WPF desktop + Godot house) only render those levels. Tests: 144/144. Previous: **v0.3.1 — movement artifact fixes.** Root fix for the reported extra hands on all four characters: rig layers were re-cut from the idle frames (`tools/asset_pipeline/fix_rig_layers.py`) so every moving part exists on exactly one layer — the body no longer keeps the arm/leg/tail/hover-ring silhouette or texture, revealed body texture is inpainted cloth/fur/metal, and Bolt's hover ring lives only on its tail layer. Lux's chest no longer tears: robe-mesh weights blend over a wider band on a denser grid, spine scale breathing was removed, head/collar overlap is safe, and swing amplitudes/phases were retuned softer in Godot and WPF (including a feet-position drift bug). The playground swing is now a real animated Godot layer (chains + seat move with the pet; the painted swing was cleaned from the background), and the moon lamp, Lux spell book, star rug and rug icon were rebuilt in Blender with more detail. Lux uses painted poses for home activities (reading, throne nap, skull play). Before/after frame strips from the real Godot output prove the worst arm-swing moments. Tests: 135/135. Previous: **v0.3.0 — professional graphics rebuild.** All four characters now use painted sprite art at the same level: Pixel, Bolt and Ember each have 12 pose frames (idle/walk/work/sleep/happy/hungry/sick/critical/memorial/mischief/lock/back) plus a layered idle rig animated in both Godot and WPF, matching Lux. The shop and playground have painted backgrounds at home quality with Blender-rendered item icons; every home has Blender/virtual-pen foreground props with per-home lighting and contact shadows (Lux skull/cauldron/spell book/candles, Pixel watering can and sprout pot, Bolt charging dock and mini robot, Ember basket/log/lantern), and bought decorations (moon lamp, star rug, plant pot, toy ball) are Blender renders tinted to each home instead of raw vector shapes. Godot adds a consistent vignette/color grade, ambient particles and foreground depth over every painted scene; all textures still load straight from disk with no editor import cache. Tests: 135/135. Previous: **v0.2.0 — character-specific homes.** Every character now has a painted home that tells their story: Lux in the violet/teal star-mage cave (crescent throne, spell library with ladder, potion table and smoking cauldron, skulls, candles, cobwebs, glowing pool), Pixel in a sunny sprout garden, Bolt in a blue tech station with charging dock and monitor, Ember in a wooden forest cabin. Backgrounds are painted art with living Godot light/particles/fog layered over them; Lux's skull and cauldron are Blender renders built with our own virtual pen (programmed Grease Pencil, sculpt and texture-paint strokes; see `tools/virtual_pen` and `docs/virtual-pen-fa.md`). The pet lives ambiently at home: it walks between themed spots and does fitting activities (Lux reads, naps by the throne, plays with the skull, watches the potion) with Fa/En speech bubbles — presentation only, no rules computed in Godot, cancelled by whistle/exit/sleep/sickness. UI fixes: bubble is a personality reaction not a duplicate toast, one stats source everywhere, per-character evolution stage names, hunger labelled "higher means hungrier", fixed safe stats box, disabled-button contrast, shared contact shadow and Ember separation from the wood, two-Lux-on-exit bug fixed, soft character/home transitions. Tests: 135/135. Previous: **v0.1.0 — shop and playground.** Coins come only from real activity (commit, focus, agent patch, green build; daily cap and anti-spam, small starting balance to test a purchase) and every economy rule lives in the C# Core. In the Godot world you move between house, shop and playground: buy food, character favorite treats, a toy and house decorations (decorations appear in the house), use items from the bag, and play on the swing, slide and ball with cooldowns and an energy cost; buying, using and playing are intents only and Core decides. Tests: 134/134. Previous: **v0.0.10 — two real-user bug fixes.** The Godot house no longer error-spams on a fresh clone: Lux textures (rig layers, pose sprites, back view) are loaded straight from disk with a cache, bypassing the editor import cache, so running the game directly works without an import step; a missing file warns once and degrades safely. On the desktop, whistling no longer makes Lux invisible: sprite images are decoded once (synchronous OnLoad) and cached across art rebuilds, layers are all-or-nothing with full opacity, and Core guarantees the body is visible after every whistle. Tests: 115/115. Previous: **v0.0.9 — real desktop roaming + robust Godot finding.** The pet no longer slides back and forth along the bottom edge: Core plans curved trips to varied destinations across the whole work area (top/middle/bottom), with variable speed, occasional small hops, direction flips and look-around pauses; roaming stops while dragging, locked/sleeping on an app, sleepy or sick. Opening the house now searches for Godot in the saved path, next to the app, and in `apps/game-godot` relative to both the working directory and the app folder (several levels up); if it is not found, the exact expected folder is shown and you can pick the Godot file by hand (the path is saved), and launch failures show the real error and are recorded in the diary/history. Previous: **v0.0.8 — Skeleton2D Lux rig.** Lux is rendered from real painted sprite art cut from the approved concept sheet: a Skeleton2D/Bone2D rig in the Godot house (root/spine/head/hat/arms/lanterns/hem, robe as a skinned Polygon2D mesh, spring pendulum lanterns and hat lag) and eased pendulum rig animation on the WPF desktop, plus pose sprites for work/sleep/happy/hungry/sick/critical/dead and a painted back view when leaving through the door. First run opens character cards: Pixel the sprout cat, Lux, Bolt the hover robot and Ember the fox — each with its own abilities, behavior, ethics and penalty flavor; switching preserves stats and memories. One central brain, versioned intent contract and SQLite history unchanged. Next stage: battlefield, nature exploration, hide-and-search.

## Run on Windows

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download). Nothing else to install; packages restore automatically.

```powershell
cd LifePet
dotnet run --project src\LifePet.App
```

Core tests:

```powershell
dotnet test LifePet.sln
```

The pet appears at the bottom-right of your screen with a speech bubble and its stats. Drag it, right-click it, or whistle with **Ctrl+Alt+P**. It also lives in the system tray.

## Getting started

1. Right-click the pet → **Add project folder…** and add your project folders (e.g. AmirPortfolio, ChatAgentBridge).
2. New commits, green/red builds, and applied agent patches (via the ChatAgentBridge event file) become food automatically. Projects untouched for 3+ days get a reminder.
3. No need to wait a week to see penalties: the menu has **Simulate one day of neglect** and **Simulate a commit**.
4. **Categorize your apps:** right-click the pet → **Lock & app category settings…**. Mark browsers/games/social as **Distraction**, Visual Studio and friends as **Work**, and anything untouchable as **Essential** (system apps are always essential). You can pick from running apps or type a process name.
5. **How the lock works:** if a distraction app stays in front past the threshold (default 10 minutes) *and* a project is stale, a focus session is running, or the pet is hungry/sick, the pet falls asleep on it and locks it. Whistling only makes it stir — finish a short focus session (default 10 minutes) or make a new commit to unlock. Emergency unlock always works but costs XP. On work apps it only takes a short nap while you're idle, and a whistle wakes it instantly; it never locks while you're coding or building. After any unlock there's a cooldown before it can lock again.
6. **Try it in 2 minutes:** in the lock settings set the distraction threshold to **1** minute and save, mark your browser as Distraction, make sure a tracked project is stale (or simulate a day of neglect from the menu), then stay on the browser for a minute — the pet locks it. Unlock with the short-focus button, a commit, or the emergency button.
7. **Test lock** (manual) is still in the menu: 3 seconds to switch to the target app; whistle wakes it.
8. Switch language in the menu: **English (LTR) / فارسی (RTL)** — your choice is saved.
9. **Stage 2 life:** with ChatAgentBridge writing `.chatbridge/events.jsonl` (session start, patch applied, build/test result), the pet turns Working (typing paw, ⌨) while the agent works, jumps on a green build or new commit, shakes on a failed build, and hops when project files change. Idle 10+ minutes and it looks Sleepy. It strolls along the bottom of the screen every so often and walks to you when you whistle. Every ~30 minutes at most, if you're idle, it's hungry, or a project has slept 3+ days, it may open that project folder or its diary, or fake a key press. **Movement** and **Mischief** toggles are in the right-click menu.
10. **Try stage 2 in 2 minutes:** run a ChatAgentBridge `pack`/`apply` on a tracked project (or just save a file in it) and watch the pet turn Working and hop; simulate a commit to see the jump; whistle (Ctrl+Alt+P) to call it over.

## Penalties & Hardcore

- 1 day of neglect: hungry
- 3 days: sick + evolution locked
- 7+ days: XP loss every day
- 10 days: critical state; only 3 real activities can save it
- **Hardcore** (optional, off by default): 14 days of neglect = real death, restart from an egg. In normal mode it never dies.

Anti-spam is built in: back-to-back commits are not extra meals, and a green build is worth more than a raw commit. Returning to a slept-on project earns a bonus.

## Privacy

Fully offline: no API, no keys, no telemetry. Project folders are only **read** (`git log` / `git status`); nothing is ever written into your repositories. No keylogging. State and diary live in:

```text
%APPDATA%\LifePet\state.json
%APPDATA%\LifePet\LifePet-Diary.md
```

## Architecture & future

Hybrid by design — the one-person+agent vs 100-person-team experiment: C#/.NET 10 core (`LifePet.Core`, UI-free) + WPF desktop shell/lock/tray/hotkey, Godot 4 + GDScript game world (house now; shop, playground, battlefield, nature later), shared JSON state contract, Kotlin Android companion and other stacks later only with real responsibilities. Full multilingual (fa/en) from day one. See [docs/architecture-fa.md](docs/architecture-fa.md), the full [hybrid stack map](docs/hybrid-stack-fa.md) and [docs/roadmap-fa.md](docs/roadmap-fa.md) (Persian).

**Run the game world:** install [Godot 4.8](https://godotengine.org/download/) (standard build), open `apps/game-godot` in the editor and press Play — or right-click the desktop pet → **Open the game world (house)** and it will find an exported `LifePetGame.exe` or a `Godot*.exe` placed in `apps/game-godot`. A ready exported build ships with the installer stage; no release date is set.

## Docs (Persian)

- [How to run & test on Windows](docs/how-to-run-fa.md) — prerequisites, step-by-step run guide and a 5-minute test checklist
- [Master blueprint](docs/master-blueprint-fa.md) — product identity, long-term phases, current status and what is deliberately not built
- [Architecture](docs/architecture-fa.md) · [Hybrid stack map](docs/hybrid-stack-fa.md) · [API contracts](docs/api-contracts-fa.md) · [Roadmap](docs/roadmap-fa.md)

فارسی: [README-fa.md](README-fa.md) · License: [MIT](LICENSE)
