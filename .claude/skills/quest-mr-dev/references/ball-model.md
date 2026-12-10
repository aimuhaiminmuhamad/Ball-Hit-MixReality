# Ball model

Current: YOLO11n, one class (`ball`), 320x320, uint8 Sentis model in `Assets/[Project]/Models/`.
The training code is in `Training/`. Photos (`BallDataset/`) and training results are not in git.

## Steps
1. **Record** on the Quest: X = one photo, Y = automatic every 0.5 s. Vary distance, light and angle, with the ball held and thrown. Include photos without the ball.
2. **Pull**: `quest.sh dataset <folder>`
3. **Label and review.** The recorder's draft labels come from the current model: unreliable if that model is bad. Look at every label. A negative photo has an empty `.txt`.
4. **Split by blocks of frames, not at random.** Neighboring frames are nearly identical, so a random split leaks validation photos into training.
5. **Train**: `prepare_dataset.py`, then `train.py`.
6. **Test like Unity**: `test_like_unity.py`. It stretches the frame to a square as Unity does.
7. **Convert** in Unity: BallSystem, BallDetector inspector, pick the ONNX, "Convert and assign".
8. **Set the threshold** between the highest false score and the lowest true score.

Export must be `imgsz=320, nms=False, opset=15`, with output `(1, 4 + classes, N)`.

## Results (2026-12-10)
287 photos, one room, one ball: 233 train, 54 validation.

| Check | Result |
|---|---|
| Validation mAP50 / mAP50-95 | 1.000 / 0.891 |
| Found by the Sentis model in Unity | 54 of 54 at threshold 0.55 |
| Lowest true / highest false score | 0.80 / 0.45 |
| On Quest 3 | about 14 inferences/s at 72 FPS |

These numbers come from **one room and one ball**. Expect worse elsewhere; record more sessions before claiming it generalizes.
