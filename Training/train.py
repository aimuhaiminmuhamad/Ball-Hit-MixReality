"""Fine-tunes YOLO11n on the ball dataset and exports an ONNX for the Unity converter."""
import shutil
from pathlib import Path

from ultralytics import YOLO, settings

ROOT = Path(__file__).resolve().parent
IMGSZ = 320


def main():
    settings.update({"sync": False})  # no usage data sent to Ultralytics
    model = YOLO(ROOT / "yolo11n.pt")
    model.train(
        data=str(ROOT / "dataset" / "data.yaml"), imgsz=IMGSZ, epochs=120, patience=30, batch=16,
        device=0, workers=4, seed=0, project=str(ROOT / "runs"), name="ball", exist_ok=True,
        # The recordings are dark, static and mostly close-up: vary brightness, scale and tilt.
        hsv_h=0.015, hsv_s=0.5, hsv_v=0.6, degrees=15, scale=0.7, translate=0.2, fliplr=0.5, mosaic=1.0)

    best = YOLO(ROOT / "runs" / "ball" / "weights" / "best.pt")
    metrics = best.val(data=str(ROOT / "dataset" / "data.yaml"), imgsz=IMGSZ, device=0,
                       project=str(ROOT / "runs"), name="val", exist_ok=True)
    print(f"VAL P={metrics.box.mp:.3f} R={metrics.box.mr:.3f} mAP50={metrics.box.map50:.3f} mAP50-95={metrics.box.map:.3f}")

    # Unity's BallDetector converter needs output (1, 4 + classes, N): no NMS, opset 15.
    onnx = best.export(format="onnx", imgsz=IMGSZ, nms=False, opset=15, device="cpu")
    (ROOT / "export").mkdir(exist_ok=True)
    shutil.copy2(onnx, ROOT / "export" / "ball_yolo11n_320.onnx")
    print("Exported", ROOT / "export" / "ball_yolo11n_320.onnx")


if __name__ == "__main__":
    main()
