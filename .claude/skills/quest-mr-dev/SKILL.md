---
name: quest-mr-dev
description: Build, deploy, debug and tune Ball Hit MR, a Unity mixed-reality game for Quest 3 (Passthrough Camera + YOLO + MRUK). Use when building or installing the APK, reading headset logs, or diagnosing this game on the headset - ball not detected or misplaced, enemies outside the room, black screen, dead UI buttons, boundary or room-scan problems - and when labeling, training or replacing the ball model. Also useful for other Quest apps using Passthrough Camera Access or MRUK.
---

# Quest MR development (Ball Hit MR)

Chat in Bahasa Indonesia; in-game text in English. Game code lives in `Assets/[Project]/`.

## Work loop

1. **Edit** the code, then let Unity recompile. Unity MCP answers "Unity not detected" for about 30 s during a domain reload: wait and retry.
2. **Build** by running [references/build.cs](references/build.cs) with `Unity_RunCommand`. It returns at once and writes the result to `Builds/build_status.txt`. Wait for a line starting with `DONE`.
3. **Install and launch**: `bash .claude/skills/quest-mr-dev/scripts/quest.sh deploy`
4. **Ask the user to play a round.** The camera API does nothing in the Editor, so a successful build proves nothing about gameplay.
5. **Read the log**: `quest.sh log`. Do it before the headset reboots: logs are lost on reboot.
6. Report what the log shows. Say plainly what was not tested.

Run `quest.sh` without arguments for all commands.

## Diagnose from evidence

Reproduce or find the log line before changing code. Several symptoms in this project pointed at the wrong cause:

| Symptom | Check first |
|---|---|
| Black screen | `quest.sh worn`: the proximity sensor may report the headset as removed. Not a game crash. |
| Game does not appear after launch | `quest.sh status`: a system dialog (Guardian, Scene Recovery) may be on top |
| Ball tracked before a room scan, lost after | Camera pose not transformed by TrackingSpace |
| UI button ignores clicks | NullReferenceException in the log; no EventSystem in the scene |
| Locked ball color always grey | GPU readback used after its data expired |
| Enemies outside the room | `[EnemySpawner]` lines: edge distance, world lock, rejected spots |
| "No room scan found" | Headset was off, or in another room, when the app started |
| Enemies nearly black | No light in the scene |

Read [references/troubleshooting.md](references/troubleshooting.md) for cause, fix and evidence of each.

## Rules that prevent repeat bugs

- `PassthroughCameraAccess.GetCameraPose()` is in **tracking space**. Convert with `OVRCameraRig.trackingSpace` before using it as a world pose.
- Copy `AsyncGPUReadback` data **inside the callback**.
- Do not use `EventSystem.current.currentInputModule` without a null check: `BallHitGame` has no EventSystem.
- A serialized scene value overrides the default in the script. Changing only the script default has no effect on an existing component.
- Disabling the boundary does not replace the room scan: enemies need MRUK floor data.

## Ball model

Read [references/ball-model.md](references/ball-model.md) before labeling, training or converting.

## Environment traps

- The project path contains `[brackets]`, which globbing tools (Ultralytics, CMake) read as wildcards. Use explicit file lists, or keep the tool outside the path.
- In Git Bash, `export MSYS_NO_PATHCONV=1` before any `adb shell` command with a device path.
- Keep virtual environments and caches outside OneDrive.
- Dataset photos are taken in someone's home and may show people. Review them before uploading or committing.
