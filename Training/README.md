# Ball model training

Trains the one-class YOLOX-Nano ball detector used by the game. YOLOX is Apache-2.0: free for closed, paid apps if its license text ships with the app. Steps and past results: [ball-model.md](../.claude/skills/quest-mr-dev/references/ball-model.md).

Photos are read from `BallDataset/` in the project root. They are **not in git** (private photos): record your own with `DatasetRecorder`.

Create the virtual environment outside OneDrive or any synced folder, then:

```
pip install -r requirements.txt
python prepare_dataset.py            # edit SESSIONS for your own recordings
python train_yolox.py nano           # needs an NVIDIA GPU; writes export/ball_yolox_nano_320.onnx
python compare_models.py <preview folder> export/ball_yolox_nano_320.onnx
```

The model in the game also learned other soccer balls and basketballs from Open Images:

```
python fetch_openimages.py           # needs the filtered CSVs, see the docstring; downloads about 1.7 GB
python crop_openimages.py <preview folder>
python train_yolox.py nano 50 mix    # about 35 minutes on an RTX 5060 laptop; writes export/ball_yolox_nano_mix_320.onnx
```

`train_yolox.py` reads the official YOLOX repository and weights from `YOLOX_DIR` (default `~/yolox-ball`): `src/`, `yolox_nano.pth`, `yolox_tiny.pth`, and the extra packages `loguru tabulate psutil pycocotools thop` in `deps/`.

`train.py` and `test_like_unity.py` are for the old YOLO11n model (Ultralytics, AGPL-3.0).
