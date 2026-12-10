# Ball model training

Trains the one-class YOLO11n ball detector used by the game. Steps and past results: [ball-model.md](../.claude/skills/quest-mr-dev/references/ball-model.md).

Photos are read from `BallDataset/` in the project root. They are **not in git** (private photos): record your own with `DatasetRecorder`.

Create the virtual environment outside OneDrive or any synced folder, then:

```
pip install -r requirements.txt
python prepare_dataset.py            # edit SESSIONS for your own recordings
python train.py                      # needs an NVIDIA GPU; writes export/ball_yolo11n_320.onnx
python test_like_unity.py out.jpg
```
