# FPS Cover Shooter

A Unity 6 cover-based FPS where you hide behind a crate, peek to shoot, and survive waves of robots, kamikaze units, flying drones, and bosses across two zones.

This README is for beginners who want to open the project, play a round, tweak balance, or add new content.

---

## Requirements

- **Unity 6000.6.7f1** (Unity 6) — see `ProjectSettings/ProjectVersion.txt`
- Open the project folder: `FPSGame`

---

## Quick start (play the game)

1. Open the project in Unity.
2. Open **`Assets/Game/Scenes/MainMenu.unity`**.
3. Press **Play**.
4. Choose a **Zone** and a **Round** from the menu.

Round combat scenes live under `Assets/Game/Scenes/`:

| Zone | Scenes |
|------|--------|
| Zone 1 (factory) | `Round 1-1` … `Round 1-5` |
| Zone 2 (industrial) | `Round 2-1` … `Round 2-6` |

All of these (plus Main Menu) must stay in **File → Build Settings** so the menu can load them.

---

## How the game plays

- **Idle** — you are hidden behind cover. You cannot shoot and usually cannot take damage.
- **Shoot / peek** — leave cover to aim and fire. You can be hit.
- **Win**
  - **Boss round** — survive until the boss appears, then kill the boss.
  - **No-boss round** — kill the fixed enemy quota.
- **Lose** — player health reaches zero.

Cover, camera, and player are locked to a scene object named **`User-Position`**.

---

## Project layout (what to edit)

```
Assets/
  Game/
    Scripts/          ← all gameplay C# (start here)
      Core/           ← GameManager, Health, UserPositionRig, NavMesh helpers
      Player/         ← PlayerController, CombatCamera, weapons / shots
      Enemy/          ← EnemyAI, EnemySpawner, spawn points, projectiles
      Config/         ← GameConfig (loads StreamingAssets/config.json)
      Rounds/         ← RoundCatalog (menu rounds list)
      UI/             ← Main menu + HUD
      Effects/        ← combat VFX helpers
    Editor/           ← FPSGame menu tools (Round Tools, scene setup)
    Scenes/           ← MainMenu + Round scenes
    Prefabs/          ← Player, enemies, bosses, drones
    Resources/        ← RoundCatalog.asset + runtime enemy prefabs
  StreamingAssets/
    config.json       ← balance / spawn tuning (edit freely, restart Play Mode)
```

Art packs and environment kits also live under `Assets/` — you usually do not need them until you change visuals or maps.

---

## Important systems (beginner map)

| Piece | File | What it does |
|-------|------|----------------|
| Game flow | `Scripts/Core/GameManager.cs` | Briefing → combat → win/lose → next round |
| Player | `Scripts/Player/PlayerController.cs` | Cover idle / peek shoot, input |
| Camera | `Scripts/Player/CombatCamera.cs` | Fixed battlefield camera (not mouse-look FPS) |
| Cover link | `Scripts/Core/UserPositionRig.cs` | Keeps player, cover, and camera on `User-Position` |
| Enemies | `Scripts/Enemy/EnemyAI.cs` | Search → move → shoot (or flying self-destruct) |
| Spawning | `Scripts/Enemy/EnemySpawner.cs` | Time-based director + boss / drones / quotas |
| Rounds list | `Scripts/Rounds/RoundCatalog.cs` + `Resources/RoundCatalog.asset` | What the main menu shows |
| Tuning | `StreamingAssets/config.json` | Speeds, HP, spawn rates, enemy types |

Enemy stats are chosen by matching the prefab’s **`enemyTypeId`** to an entry in `config.json` → `enemyTypes[]`.

---

## Tuning without code (`config.json`)

Path: **`Assets/StreamingAssets/config.json`**

Useful sections:

- **`graphics`** — `qualityMode`: `"high"` (strong PCs) or `"low"` (Core i5 6th-gen / integrated GPU). Also render scale, shadows, VFX scale, frame rate.
- **`player`** — health, bullet speed, etc.
- **`camera`** — combat camera framing
- **`enemySpawn`** — how fast / how many enemies appear; self-destruct budgets
- **`enemyTypes`** — per-type HP, damage, move/fly speed, spawn weights (`Handgun01`–`04`, `Boss`, `SelfDestruct`, `SelfDestructDrone`, …)
- **`boss` / `bossHitCounts`** — boss timing and hit rules

**Low mode** uses the Mobile URP asset at ~85% render scale, hard shadows (no soft), and slightly reduced VFX — lighter than high, but still close visually. **High mode** uses the PC URP asset with MSAA and full effects.

After editing JSON, **stop and start Play Mode** so `GameConfig` reloads it.

You can also edit many of the same values from the editor window **`FPSGame → Round Tools`**.

---

## Rounds and zones

Each menu round is a **`RoundEntry`** in `RoundCatalog.asset`:

| Field | Meaning |
|-------|---------|
| `zoneId` | `"Zone 1"` or `"Zone 2"` |
| `displayName` | Button label |
| `sceneName` / `scenePath` | Which Unity scene to load |
| `hasBoss` | Boss win vs quota win |
| `timeLimitSeconds` | With boss: seconds until boss appears (`0` = use config defaults) |
| `enemySpawnCount` | No-boss only: how many enemies to spawn |
| `spawnDrones` / `droneSpawnCount` | Flying kamikaze drones |

### Design drafts (20 rounds each)

These text files describe a simple 20-round progression. They are **design notes** — not all rounds exist as scenes yet.

- `Assets/Game/Zone1_Scenario_20Rounds.txt` — factory / ConcreteBlock cover
- `Assets/Game/Zone2_Scenario_20Rounds.txt` — industrial / road-block cover

---

## Editor tools (`FPSGame` menu)

| Menu item | Use it when… |
|-----------|----------------|
| **Round Tools** | Edit round settings, spawn weights, add/remove rounds from the menu, open Main Menu |
| **Setup Active Scene Gameplay** | Wire GameManager, spawner, HUD, cover, spawn points in the open scene |
| **Rebake Enemy NavMesh** | After you move floors / obstacles |
| **Snap All To Ground** | Drop player / cover / spawns onto the floor |
| **Add Enemy Spawn Point** | Place another grunt spawn marker |
| **Select Enemy Spawn Points** / **Select Boss Spawn Point** | Find markers in the Hierarchy |
| **Randomize Enemy Spawn Points…** | Scatter spawn markers |
| **Generate Random Zone…** | Procedural zone helper |

### Scene naming you must keep

| Object name | Role |
|-------------|------|
| `User-Position` | Root anchor for player + camera + cover |
| `CoverObject (player hides here)` | Cover prop (Zone 1: ConcreteBlock, Zone 2: road block) |
| `=== ENEMY SPAWN POINTS ===` | Parent of grunt spawn markers |
| `=== BOSS SPAWN POINT ===` | Boss spawn |
| `=== GAME SYSTEMS ===` | GameManager, EnemySpawner, HUD, etc. |

---

## Add a new round (checklist)

1. Duplicate an existing round scene (e.g. `Round 1-1` → `Round 1-6`).
2. Put an object named **`User-Position`** in the scene (or keep the one from the duplicate).
3. Open the scene and run **`FPSGame → Setup Active Scene Gameplay`**.
4. Place / adjust enemy spawn points and the boss spawn point.
5. Run **`FPSGame → Rebake Enemy NavMesh`** if the floor layout changed.
6. Open **`FPSGame → Round Tools`**, set zone / boss / drones / counts, then **Add this round to Main Menu**.
7. Confirm the scene appears in **Build Settings**.
8. Test from **MainMenu** → your new round button.

---

## Enemy prefabs (common ones)

Under `Assets/Game/Prefabs/Enemies/`:

| Prefab | Role |
|--------|------|
| `hand01` … `hand04` / `Handgun01` … `04` | Standard shooters |
| `Boss_Obliterator_*` (Teal / Crimson / Violet / Lime) | Obliterator bosses |
| `SelfDestruct_Ironclad` | Ground kamikaze |
| `SelfDestruct_Drone` | Flying kamikaze (lands on cover top) |

Runtime copies also exist under `Assets/Game/Resources/Enemies/` for spawning by name.

---

## Suggested learning path

1. Play **Zone 1 → Round 1** and notice Idle vs Shoot.
2. Open `Round 1-1`, select **`User-Position`**, move it — cover and camera should follow.
3. Change `player.bulletSpeed` or an `enemyTypes` HP value in `config.json` and Play again.
4. Open **`FPSGame → Round Tools`** and change drone count for the active round.
5. Read `GameManager.cs` and `EnemySpawner.cs` to see win conditions and spawn timing.
6. Use the Zone 1 / Zone 2 scenario `.txt` files when planning more rounds.

---

## Tips / pitfalls

- Prefer editing **`config.json`** or **Round Tools** before rewriting AI.
- Restart Play Mode after JSON changes.
- Do not rename `User-Position` or `CoverObject (player hides here)` unless you update the scripts that look them up.
- Boss rounds ignore `enemySpawnCount` for the win condition; no-boss rounds use it as the kill quota.
- Flying drones aim for the **top of the cover prop**, not a random point in the air.
- Keep NavMesh baked after major level edits or enemies may fail to path.

---

## License / assets

This project uses third-party art and VFX packs under `Assets/` (each pack may have its own license / readme). Check those before shipping or redistributing.


## For my team members

-------------------------------------------------------------------------------------------------------------------------------

*** SPECIAL ***

If you moved enemy spawn points, click [FPSGame/Snap All To Ground] to fit all spwan points on the ground.

-------------------------------------------------------------------------------------------------------------------------------
