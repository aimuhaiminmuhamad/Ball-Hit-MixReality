# Troubleshooting

Each entry: symptom, cause, fix, and how sure we are.

## Black screen during play
- **Cause (confirmed in log):** `VrPowerManagerService` logged `HEADSET_MOUNTED to HEADSET_UNMOUNTED` 4 times in one round; the longest lasted 13 s and put the display in standby.
- **Fix:** tighten the strap, clean the sensor between the lenses. It is not a game crash: there were no Unity errors.
- **Known gap:** the round timer keeps running while the headset counts as removed.

## Ball lost once a room scan loads
- **Cause (confirmed):** MRUK World Lock moves TrackingSpace when a room loads (by meters, up to about 5 m seen). `GetCameraPose()` stays in tracking space, so the ball landed in the wrong place.
- **Fix:** `BallDetector.GetWorldCameraPose()` applies `OVRCameraRig.trackingSpace`.

## PLAY button ignores clicks
- **Cause (confirmed):** thousands of NullReferenceExceptions in `VRUIPointer`; the scene has no EventSystem.
- **Fix:** `new PointerEventData(EventSystem.current)`, without touching `currentInputModule`.

## Locked ball color always grey
- **Cause (confirmed):** `AsyncGPUReadback` data was read after inference, a few frames too late.
- **Fix:** copy to a buffer inside the callback. With `Max Color Distance` 0.18, 0 of 286 photos were rejected.

## COCO model does not see the ball
- **Cause (confirmed):** the stock YOLO model found the ball in 1 of 205 photos.
- **Fix:** custom one-class model. See ball-model.md.

## Enemies too dark
- **Cause (confirmed):** no light in the scene.
- **Fix:** directional light 1.2 without shadows, flat grey ambient 0.75.

## Guardian boundary interrupts play
- **Fix:** `<uses-feature android:name="com.oculus.feature.BOUNDARYLESS_APP" android:required="true" />` in the manifest. The user confirmed it works.
- It is mutually exclusive with the Boundary API (`shouldBoundaryVisibilityBeSuppressed`), and has no effect over Link.
- There is no collision warning any more: the play area must be cleared first.

## Room not found
- **Cause:** the app started while the headset was off or not localized.
- **Fix:** `GameManager.WaitForRoom()` retries every 8 s; **A** opens Space Setup. MRUK's "Failed to place spatial anchor" at startup is harmless in this case.

## Enemies outside the scanned room
- **Status: fix installed, NOT yet confirmed on the headset.** The root cause is unknown: the log of the failing round was lost in a reboot. Suspected: the scan no longer lines up with the room (Quest showed Scene Recovery), or the scan outline is larger than the room.
- **Mitigation in `EnemySpawner`:** stay 0.4 m inside the floor outline, reject spots the depth sensor sees behind something real, do not spawn when the headset is off, untracked or outside the room, remove enemies that end up outside.
- **Read the log:** `[EnemySpawner] Spawned ... m inside floor edge`.
  - Positive distance, but visibly outside: the scan is wrong or misaligned. Redo Space Setup.
  - `Rejected spots: [headset off, N]`, `[player outside room, N]` or `[behind real object, N]` growing with no spawns: that check is too strict.

## Game does not come to the front
- **Cause (confirmed):** `GuardianDialogActivity` (Scene Recovery) was on top, and the game stayed paused with no `[GameManager]` log.
- **Fix:** the user finishes the dialog in the headset, then reopens the game.

## Looks odd but is fine
- Tracking-space jumps in the log after the headset is put back on: relocalization.
- `[BallDetector] ball seen in 1/41 frames` while the headset was off.
