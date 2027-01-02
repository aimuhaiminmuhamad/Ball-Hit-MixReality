# Ball model

Current: YOLOX-Nano (Apache-2.0), one class (`ball`), 320x320, full-precision Sentis model in `Assets/[Project]/Models/`.
**Do not quantize it to 8-bit**: scores drop to 0.00 (checked in Unity, 2027-01-02).
The training code is in `Training/`. Photos (`BallDataset/`) and training results are not in git.

## Steps
1. **Record** on the Quest: X = one photo, Y = automatic every 0.5 s. Vary distance, light and angle, with the ball held and thrown. Include photos without the ball.
2. **Pull**: `quest.sh dataset <folder>`
3. **Label and review.** The recorder's draft labels come from the current model: unreliable if that model is bad. Look at every label. A negative photo has an empty `.txt`.
4. **Split by blocks of frames, not at random.** Neighboring frames are nearly identical, so a random split leaks validation photos into training.
5. **Train**: `prepare_dataset.py`, then `train_yolox.py nano`.
6. **Test like Unity**: `compare_models.py`. It stretches the frame to a square as Unity does. Then check the Sentis version with `BallModelInstaller.Check` (batch mode).
7. **Convert** in Unity: BallSystem, BallDetector inspector, pick the ONNX, "Convert and assign". Without the Editor: `BallModelInstaller.Install`.
8. **Set the threshold** between the highest false score and the lowest true score.

The ONNX takes RGB 0..1 at 320x320, with output `(1, 4 + classes, N)`.

## Other balls: trained with Open Images (2027-01-02)
`ball_yolox_nano_mix_320`: 233 Quest photos plus 4092 soccer and basketball photos. Test photos were never trained on. Threshold 0.55.

| Found | One-ball model | Mixed model (in the game) |
|---|---|---|
| Own ball, Quest photos | 54 of 54 | 54 of 54 (lowest score 0.87) |
| Basketball near / far | 6% / 1% | 93% / 76% |
| Soccer ball near / far | 37% / 17% | 97% / 89% |
| False detections per photo | 0.04-0.18 | 0.01-0.02 |

Near = one ball fills 15-55% of the width. Web photos differ from the Quest camera: confirm with real balls.

## YOLOX against YOLO11n (2027-01-02)
Same photos and split as below, run like Unity on one PC core.

| | YOLO11n | YOLOX-Nano | YOLOX-Tiny |
|---|---|---|---|
| Found at 0.55 | 54 of 54 | 54 of 54 | 54 of 54 |
| Lowest true / highest false score | 0.81 / 0.49 | 0.90 / 0.00 | 0.90 / 0.69 |
| Mean box width error | 10.1% | 2.2% | 1.8% |
| Time per frame | 22 ms | 7 ms | 31 ms |
| In Unity on the PC | 9.4 ms | 6.8 ms | not tested |

The best YOLOX epoch was picked on the same 54 validation photos, so its box numbers are slightly optimistic. A plain blue ball in the old session is not detected: the model knows one ball only.

## YOLO11n results (2026-12-10)
287 photos, one room, one ball: 233 train, 54 validation.

| Check | Result |
|---|---|
| Validation mAP50 / mAP50-95 | 1.000 / 0.891 |
| Found by the Sentis model in Unity | 54 of 54 at threshold 0.55 |
| Lowest true / highest false score | 0.80 / 0.45 |
| On Quest 3 | about 14 inferences/s at 72 FPS |

These numbers come from **one room and one ball**. Expect worse elsewhere; record more sessions before claiming it generalizes.
