# CLAUDE.md — Ball Hit MR (VRTrackingBall)

@AGENTS.md

> **Handoff note:** This project was started in Claude Desktop (Unity MCP + device bridge) and continues in Claude Code (CLI).
> `AGENTS.md` above describes the original Meta sample. **This file describes OUR game built on top of it** and takes priority for anything under `Assets/[Project]/`.

> **Build, device testing, known bugs, ball model:** use the `quest-mr-dev` skill (`.claude/skills/quest-mr-dev/`). Development history (Indonesian): `docs/PENGALAMAN_DEVELOPMENT.md`.
> **Resuming work? Read `docs/PROGRESS.md` first** (current state and next step; local file, not in git).

---

## 1. Goal

Mixed-reality game for **Meta Quest 3 / 3S**:

1. Track a **real ball** with the Passthrough Camera API + YOLO (Unity Inference Engine).
2. At game start the player must **initialize and lock** which ball to use.
3. **Multi-spawn enemies** (monsters) on the **floor** of the scanned room (MRUK), never outside it. No Guardian boundary (boundaryless app).
4. Hitting an enemy with the real ball → **score +points**.
5. Round lasts **60 seconds**. UI shows **timer and score**.
6. Player must press **PLAY** to start.
7. UI uses the **Dark UI** asset; enemies use **RPG Monster DUO PBR Polyart**.

## 2. Rules for this project

- **All new scenes, scripts, prefabs, materials, models go in `Assets/[Project]/`.** Do not edit the Meta sample folders (`Assets/PassthroughCameraApiSamples/`) unless necessary.
- Namespace for game code: `BallHit` (editor code: `BallHit.EditorTools`).
- User language: **Bahasa Indonesia** in chat; in-game UI text is **English**.
- The Passthrough Camera API **only works on device** (Android). In the Editor the game stays on the Boot panel — that is expected. Verify on the headset via `hzdb`.

## 3. Environment (verified 2026-12-10)

| Item | Value |
|---|---|
| Unity | **6000.0.66f2** |
| Render pipeline | **Built-in** (not URP) |
| Build target | Android |
| Meta XR SDK Core / MRUK | 85.0.0 / 85.0.0 |
| Unity Inference Engine | 2.2.1 (`com.unity.ai.inference`) |
| Unity AI Assistant / MCP | `com.unity.ai.assistant` (provides Unity MCP) |
| Package id | `com.ai.VRBall` |
| Project path | the folder containing this file. It may contain `[brackets]`, which globbing tools misread |
| Main scene | `Assets/[Project]/Scenes/BallHitGame.unity` (build index 0) |
| YOLO model (current) | `Assets/[Project]/Models/ball_yolox_nano_mix_320.sentis` — YOLOX-Nano (Apache-2.0), custom (own photos + Open Images soccer balls and basketballs), 1 class `ball`, input 320×320, **not quantized** (8-bit breaks it), score threshold 0.55, backend CPU |

TMP Essential Resources were imported (LiberationSans SDF). The Dark UI asset's original font is missing → all text uses LiberationSans.

## 4. Status

### Done
- [x] Original spec: `BallHit_MR_Spec.md` (repo root; written before the build, CLAUDE.md is more current)
- [x] Scene `BallHitGame` built from MultiObjectDetection (sample detection/UI objects removed, MRUK added)
- [x] Ball detection (YOLO, classes 32 sports ball / 47 apple / 49 orange) + color sampling
- [x] Ball **lock** flow (focus ball nearest view center → measure diameter via depth raycast + record color)
- [x] Ball 3D tracking (size-based distance, color matching, velocity prediction) + physics proxy (kinematic trigger sphere)
- [x] Enemy prefabs (Slime 10 pts, Turtle 20 pts) + pooled spawner on FLOOR (no spawns without a room scan)
- [x] Game flow + 60 s timer + score + high score (PlayerPrefs)
- [x] Dark UI panels: Boot, Initialize Ball, Ready, Countdown, Time's Up, HUD (timer/score/tracking)
- [x] VR UI pointer (controller trigger or hand pinch) + A/B shortcuts
- [x] **DatasetRecorder** (X = photo, Y = auto 0.5 s) → JPG + draft YOLO labels on headset
- [x] **BallDetector inspector converter** (ONNX → Sentis with box decoding; auto single-class config; "Use original COCO model" + active-model status)
- [x] All scripts compile, no null references in scene

### Not yet done / next steps
- [x] On-device test: ball lock, tracking and a full 60 s round work on Quest 3
- [x] Custom ball model trained and installed
- [x] Boundaryless mode; room scan required before playing
- [ ] **Confirm on device that enemies stay inside the scanned room** (stricter `EnemySpawner` installed, not yet tested)
- [ ] Pause the round when the headset is taken off (the timer keeps running)
- [ ] Tune `BallTracker` (`Max Color Distance`, `Max Jump`) and `BallProxy` (`Predict Time`, `Radius Multiplier`) from real logs
- [ ] Record more sessions (other rooms, light, balls): the model was trained in one room only
- [ ] Add hit/spawn audio clips to enemy prefabs (fields exist, empty)
- [ ] Optional: HSV color tracker as alternative to YOLO (~30 Hz)
- [ ] Release prep: disable `DatasetRecorder.Enable Recorder`, disable `BallProxy.Show Debug Visual`, disable unused sample scenes in Build Settings

## 5. Architecture

### Scene hierarchy (`BallHitGame.unity`)
```
[BuildingBlock] Camera Rig           OVRCameraRig/OVRManager, hand tracking building blocks
  └ LeftControllerAnchor/RecorderStatus   small world canvas for DatasetRecorder
EnvironmentRaycastPrefab             EnvironmentRaycastManager (depth raycast)
PassthroughCameraAccessPrefab        PassthroughCameraAccess (MRUK)
MRUK                                 room scan (walls/floor)
BallSystem                           BallDetector, BallTracker, DatasetRecorder
BallProxy                            Rigidbody(kinematic) + SphereCollider(trigger) + BallProxy (+ DebugVisual)
BallLockVisualizer                   yellow focus marker + label during locking
ScorePopup                           floating "+10" text
EnemySpawner                         pools Enemy_Slime (w2, pool 6), Enemy_Turtle (w1, pool 4)
GameManager                          state machine
UI
  ├ MainCanvas (LazyFollow)          BootPanel, LockPanel, ReadyPanel, CountdownPanel, GameOverPanel
  ├ HudCanvas  (LazyFollow)          Timer, Score, Tracking
  ├ GameUI
  └ UIPointer                        VRUIPointer + LineRenderer + Cursor
```
`RequestPermissionsOnce` (sample, runtime) adds `OVRPassthroughLayer` automatically. `GameManager` also requests Scene + PassthroughCameraAccess permissions.

### Scripts (`Assets/[Project]/Scripts/`)
| Script | Role |
|---|---|
| `BallDetector` | Runs YOLO on camera texture, NMS, filters ball class ids, samples mean color; exposes `OnDetections`, `LatestDetections` |
| `BallTracker` | Before lock: focus ball + diameter/color samples. `Lock()` / `Unlock()`. After lock: matches by color, estimates distance from known diameter, emits `OnBallObserved(pos, time)` |
| `BallProxy` | Smoothed/predicted kinematic trigger sphere following the ball |
| `BallLockVisualizer` | Focus marker + label |
| `GameManager` | `Boot → LockBall → Ready → Countdown → Playing(60s) → GameOver`; score, high score, events |
| `EnemySpawner` | MRUK `GenerateRandomPositionOnSurface` (VERTICAL/WALL_FACE, FACING_UP/FLOOR), spacing, distance-from-player, difficulty ramp, pooling |
| `Enemy` | Trigger hit by `BallProxy` → AddScore, GetHit/Die animation, ScorePopup, lifetime |
| `ScorePopup` | Floating text pool |
| `GameUI` | Panel switching, timer/score text, button wiring, A/B shortcuts |
| `LazyFollow` | Keeps canvases in front of the head |
| `VRUIPointer` + `UIButtonCollider` | Laser pointer for world-space buttons (UI layer only) |
| `DatasetRecorder` | X/Y capture → `persistentDataPath/BallDataset/<session>/images|labels` |
| `Editor/BallDetectorEditor` | ONNX → Sentis converter + model status |

### Debug log tags (use these to filter logcat)
`[GameManager]` state changes · `[BallTracker]` lock result (class, diameter, color) · `[DatasetRecorder]` save folder / errors · `[BallDetector]` model conversion (editor).

## 6. Tooling setup in Claude Code

### 6.1 Meta VR CLI (`hzdb` / `metavr`) — device access
Already configured in this repo:
- `.mcp.json` → MCP server `hzdb` (`npx -y @meta-quest/hzdb mcp server`)
- `.claude/settings.json` → plugin `meta-vr@meta-quest` (marketplace `meta-quest/agentic-tools`)

Steps (once, from this folder in cmd):
```bat
cd "<project folder>"
claude
```
Then inside Claude Code: approve the project MCP server `hzdb` and the plugin when asked, run `/mcp` and confirm it is connected. If the plugin is not installed:
```
/plugin marketplace add meta-quest/agentic-tools
/plugin install meta-vr@meta-quest
```
Quest must be in developer mode, connected by USB (or wireless ADB), and the USB debugging prompt accepted in the headset.

### 6.2 Unity MCP — editor access
Unity Editor must be **open with this project**. The Unity MCP bridge comes from `com.unity.ai.assistant`.
- In Unity open the Unity MCP / AI settings (Project Settings → AI) and use its integration option to register **Claude Code**, or copy the server command it shows and add it with `claude mcp add`.
- Verify with `claude mcp list` and `/mcp`. Accept the connection prompt in Unity if it appears.
- Tools used so far: `Unity_RunCommand`, `Unity_GetConsoleLogs`.

**Unity_RunCommand quirks learned:**
- Class must be `internal class CommandScript : IRunCommand`.
- `System.Reflection` is blocked.
- `Image` collides with namespace `Unity.AI.Image` → use `using UImage = UnityEngine.UI.Image;`.
- Oculus/Meta types (OVRManager, OVRHand…) are not referenced → use `GetComponent("OVRHand")`.
- Game types: `System.Type.GetType("BallHit.X, Assembly-CSharp")` + `SerializedObject` to set private fields.
- `Unity.InferenceEngine` **is** usable.
- After writing `.cs` files, Unity recompiles/domain-reloads; MCP may answer "Unity not detected" for ~30 s — wait and retry.

## 7. On-device test loop (to do next)

1. **Build APK** — Unity: File → Build Profiles (Android) → Build → e.g. `Builds/BallHitMR.apk` (or Build And Run).
2. **Install & launch** via hzdb (MCP tools `hzdb_device`, `hzdb_app`, or CLI):
   ```bat
   npx -y @meta-quest/hzdb device list
   npx -y @meta-quest/hzdb app install Builds\BallHitMR.apk
   npx -y @meta-quest/hzdb app launch com.ai.VRBall
   ```
   Check exact sub-command flags with `npx -y @meta-quest/hzdb <cmd> --help`.
3. **Read logs** while playing: `npx -y @meta-quest/hzdb log` (filter for `Unity`, `[GameManager]`, `[BallTracker]`, exceptions). Fallback: `adb logcat -s Unity`.
4. **Screenshot** for visual checks: `hzdb capture` (see `--help`).
5. **Pull dataset** recorded with `DatasetRecorder`:
   ```bat
   adb pull /sdcard/Android/data/com.ai.VRBall/files/BallDataset
   ```

### What to check on first run
- Permission dialogs appear (camera + spatial data) and Boot panel moves to **INITIALIZE BALL**.
- Yellow marker appears on the ball when held at view center; diameter estimate is plausible (log `[BallTracker] Locked ball`).
- After PLAY: enemies appear on walls/floor (needs Space Setup), green debug sphere follows the ball, hits add score, timer ends at 0 → Time's Up panel.
- FPS / inference rate acceptable (`BallDetector.InferenceHz`).

## 8. Tuning reference

| Component | Field | Default | Notes |
|---|---|---|---|
| BallDetector | Score Threshold | 0.55 | raise if false detections |
| BallDetector | Ball Class Ids | 0 | 32, 47, 49 for the original COCO model |
| BallTracker | Max Color Distance | 0.18 | raise if ball is often lost, lower if other objects get tracked |
| BallTracker | Max Jump | 2.0 m | reject detections far from prediction |
| BallTracker | Default Diameter | 0.20 m | used if lock can't measure size |
| BallProxy | Predict Time | 0.08 s | latency compensation |
| BallProxy | Radius Multiplier | 1.3 | bigger = more forgiving hits |
| EnemySpawner | Spawn Interval start/end | 1.6 / 0.8 s | difficulty ramp |
| EnemySpawner | Max Active start/end | 4 / 7 | |
| EnemySpawner | Wall Chance | 0 | 0 = floor only |
| EnemySpawner | Floor Margin | 0.4 m | distance kept from the floor outline |
| EnemySpawner | Occlusion Tolerance | 0.35 m | raise if good spots are rejected as "behind real object" |
| GameManager | Game Duration | 60 s | |

## 9. Custom ball model (done; repeat to retrain)

1. Record frames on Quest with DatasetRecorder (100–200 frames, held + thrown + far/near, several rooms).
2. Review/fix draft labels (Roboflow/CVAT); merge with a Roboflow "ball" dataset (YOLOv8 format).
3. Train and export: `Training/train_yolox.py nano 50 mix`. Do not use Ultralytics models (YOLOv8/11): AGPL-3.0.
4. Compare with the current model: `Training/compare_models.py`. Output must be `(1, 4+nc, N)`.
5. In Unity: select BallSystem → BallDetector inspector → pick ONNX → **Convert and assign**. Output goes to `Assets/[Project]/Models/`.
