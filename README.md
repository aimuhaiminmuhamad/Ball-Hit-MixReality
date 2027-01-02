# Ball Hit MR

A mixed reality game for Meta Quest 3: **throw a real ball at virtual monsters in your room.**

The headset cameras find your ball with a custom YOLO model, and the room scan decides where the monsters appear.

[![Ball Hit MR gameplay: a real ball hits virtual monsters on the floor](./Media/BallHitMR.gif)](./Media/BallHitMR.mp4)

**[Watch the full demo video](./Media/BallHitMR.mp4)** (0:50): recording the ball dataset, locking the ball, and playing on Quest 3.

> [!NOTE]
> This project is built on a copy of Meta's [Unity-PassthroughCameraApiSamples](https://github.com/oculus-samples/Unity-PassthroughCameraApiSamples). The original sample scenes are still included, and Meta's README is kept in [README_META.md](./README_META.md). This project is not affiliated with or endorsed by Meta.

## Features

- **Real ball tracking** with the Passthrough Camera API and a YOLOX-Nano model running on the headset
- **Choose your ball:** lock the ball you want to play with before the round starts
- **Monsters on your floor**, placed with the room scan (MRUK)
- **60-second rounds** with score and high score
- **No boundary:** play without the Guardian grid
- **Dataset recorder** to collect photos and train the model on your own ball

## How to play

1. Clear the play area.
2. Start the game and allow camera and spatial data access.
3. Hold the ball in front of you and press **A** to lock it.
4. Press **A** to play, then hit the monsters with the ball.

| Control | Action |
|---|---|
| Trigger or hand pinch | Press a button |
| A | Lock ball / play / scan the room if none is found |
| B | Change ball |
| X / Y | Take one photo / start or stop automatic photos (dataset recorder) |

| Monster | Points |
|---|---|
| Slime | 10 |
| Turtle | 20 |

> [!WARNING]
> The Guardian boundary is off, so **nothing warns you before you reach a wall or furniture**. Clear the area and keep people and pets away.

## Requirements

- Meta Quest 3 or 3S, with developer mode on and a scanned room (Space Setup). Tested on Quest 3 only.
- Unity **6000.0.66f2** with Android Build Support

The Meta XR and Unity Inference Engine packages install automatically when the project opens.

> [!IMPORTANT]
> The camera does not work in the Unity Editor or XR Simulator. Test on a headset.

## Setup

1. Clone this repository.
2. Open the project in Unity.
3. Import the third-party assets below, which cannot be redistributed here. Keep their default folders.
4. Open `Assets/[Project]/Scenes/BallHitGame.unity`.
5. Build for Android and install on the headset.

| Asset | Used for | Folder |
|---|---|---|
| [RPG Monster DUO PBR Polyart](https://assetstore.unity.com/packages/3d/characters/creatures/rpg-monster-duo-pbr-polyart-157762) | Monsters | `Assets/RPG Monster DUO PBR Polyart` |
| [Dark Theme UI](https://assetstore.unity.com/packages/2d/gui/dark-theme-ui-199010) | Menus | `Assets/Dark UI` |

Without them, the monsters and parts of the menus are missing.

## How it works

```
Headset camera → YOLO (finds the ball) → 3D position → ball collider → hits a monster → score
                                                                           ↑
                                             Room scan (MRUK) → monsters on the floor
```

| Folder | Contents |
|---|---|
| `Assets/[Project]/` | The game: scene, scripts, prefabs, ball model |
| `Training/` | [Code to train the ball model](./Training/README.md) |
| `docs/` | [Development notes](./docs/PENGALAMAN_DEVELOPMENT.md) (in Indonesian) |
| `.claude/skills/quest-mr-dev/` | Skill for developing this game with Claude Code |
| `Assets/PassthroughCameraApiSamples/` | Meta's original samples |

## Known limitations

- The model was trained on one ball in one room, so it may miss other balls or lighting. See [Training](./Training/README.md).
- The timer keeps running while the headset is off.
- Monsters may still appear outside the room if the scan does not match it. Redo Space Setup if this happens.

## Passthrough Camera API

From Meta's original README:

> The **Unity-PassthroughCameraAPISamples** project helps Unity developers access Quest camera data using the **PassthroughCameraAccess** component from the Mixed Reality Utility Kit (MRUK). This component provides direct access to headset cameras with enhanced functionality including:
> - **Precise timestamps** for better camera-world alignment
> - **Simultaneous access to both cameras** (left and right)
> - **Complete camera metadata** including intrinsics, extrinsics, and pose information

### Sample scenes

| CameraToWorld | BrightnessEstimation | MultiObjectDetection | ShaderSample |
|:-------------:|:--------------------:|:---------------------:|:------------:|
| ![CameraToWorld sample](./Media/CameraToWorld.gif) | ![BrightnessEstimation sample](./Media/BrightnessEstimation.gif) | ![MultiObjectDetection sample](./Media/ObjectDetectionSentis.gif) | ![ShaderSample sample](./Media/ShaderSample.gif) |

* **[`CameraViewer`](./Assets/PassthroughCameraApiSamples/CameraViewer)** - Displays a 2D canvas with camera feed
* **[`CameraToWorld`](./Assets/PassthroughCameraApiSamples/CameraToWorld)** - Aligns RGB camera pose with Passthrough and transforms 2D coordinates to 3D world space rays
* **[`BrightnessEstimation`](./Assets/PassthroughCameraApiSamples/BrightnessEstimation)** - Adapts the experience based on environment brightness
* **[`MultiObjectDetection`](./Assets/PassthroughCameraApiSamples/MultiObjectDetection)** - Uses Unity Inference Engine for real-world object recognition (the starting point for this game)
* **[`ShaderSample`](./Assets/PassthroughCameraApiSamples/ShaderSample)** - Applies custom GPU effects to camera texture

### Documentation

- **[Passthrough Camera API Overview](https://developers.meta.com/horizon/documentation/unity/unity-pca-overview)** - Introduction and key concepts
- **[Getting Started Guide](https://developers.meta.com/horizon/documentation/unity/unity-pca-documentation)** - Setup, configuration, and usage instructions
- **[Unity Inference Engine Integration](https://developers.meta.com/horizon/documentation/unity/unity-pca-sentis)** - Using ML/CV models with PCA
- **[Migration Guide](https://developers.meta.com/horizon/documentation/unity/unity-pca-migration-from-webcamtexture)** - Migrating from WebCamTexture

## Contributors

- [@aimuhaiminmuhamad](https://github.com/aimuhaiminmuhamad)
- [Claude](https://github.com/claude), using [Claude Code](https://claude.com/claude-code)

## License and credits

- **Meta SDK and samples:** the [Oculus License](./LICENSE.txt) applies to the SDK and supporting material. The [MIT License](./Assets/PassthroughCameraApiSamples/LICENSE.txt) applies to only certain, clearly marked documents. If an individual file from Meta does not indicate its license, the Oculus License applies.
- **Meta's sample YOLO model:** files in [`SentisInference/Model`](./Assets/PassthroughCameraApiSamples/MultiObjectDetection/SentisInference/Model) are under [MIT](https://github.com/MultimediaTechLab/YOLO/blob/main/LICENSE).
- **Ball model** (`Assets/[Project]/Models/`): the game uses `ball_yolox_nano_mix_320`, fine-tuned from [YOLOX](https://github.com/Megvii-BaseDetection/YOLOX) (Copyright Megvii Inc.), [Apache-2.0](./Training/LICENSE-YOLOX.txt). Training photos include [Open Images](https://storage.googleapis.com/openimages/web/index.html) (annotations CC BY 4.0, photos listed as CC BY 2.0; authors in [OPENIMAGES_ATTRIBUTION.csv](./Training/OPENIMAGES_ATTRIBUTION.csv)). The older `ball_yolo11n_320` is not used by the game; it was trained with [Ultralytics YOLO11](https://github.com/ultralytics/ultralytics), AGPL-3.0.
- **Third-party assets:** not included. Their own licenses apply.
