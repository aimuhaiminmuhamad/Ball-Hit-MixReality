"""Runs the exported ONNX the way Unity does (frame stretched to a square, score >= 0.25).
Usage: python test_like_unity.py <preview.jpg>
  val        = held-out frames, compared with their labels
  old        = session 20261210_111112, never trained on; its labels are unreliable, so only detections are counted
"""
import sys
from pathlib import Path
import cv2, numpy as np, onnxruntime as ort

ROOT = Path(__file__).resolve().parent
s = ort.InferenceSession(str(ROOT / "export" / "ball_yolo11n_320.onnx"), providers=["CPUExecutionProvider"])


def detect(im):
    x = cv2.resize(im, (320, 320), interpolation=cv2.INTER_LINEAR)[:, :, ::-1].transpose(2, 0, 1)[None].astype("f4") / 255
    o = s.run(None, {s.get_inputs()[0].name: x})[0][0]
    H, W = im.shape[:2]
    k = np.where(o[4] >= .25)[0]
    b = [[float((o[0, i] - o[2, i] / 2) * W / 320), float((o[1, i] - o[3, i] / 2) * H / 320), float(o[2, i] * W / 320), float(o[3, i] * H / 320)] for i in k]
    keep = np.array(cv2.dnn.NMSBoxes(b, [float(o[4, i]) for i in k], .25, .5)).flatten().astype(int) if len(k) else []
    return [(b[j], float(o[4, k[j]])) for j in keep]


def iou(a, b):
    w = min(a[0] + a[2], b[0] + b[2]) - max(a[0], b[0]); h = min(a[1] + a[3], b[1] + b[3]) - max(a[1], b[1])
    i = max(w, 0) * max(h, 0)
    return i / (a[2] * a[3] + b[2] * b[3] - i)


tiles = []
for name, files in (("val", sorted((ROOT / "dataset/images/val").iterdir())),
                    ("old", sorted((ROOT.parent / "BallDataset/20261210_111112/images").iterdir()))):
    counts, ious, scores = {}, [], []
    for f in files:
        im = cv2.imread(str(f)); r = detect(im); counts[len(r)] = counts.get(len(r), 0) + 1
        scores += [x[1] for x in r]
        if name == "val":
            t = (ROOT / "dataset/labels/val" / (f.stem + ".txt")).read_text().split()
            g = [(float(t[1]) - float(t[3]) / 2) * 1280, (float(t[2]) - float(t[4]) / 2) * 960, float(t[3]) * 1280, float(t[4]) * 960]
            ious.append(max([iou(g, x[0]) for x in r], default=0))
        else:
            for (x, y, w, h), c in r:
                cv2.rectangle(im, (int(x), int(y)), (int(x + w), int(y + h)), (0, 255, 0), 4); cv2.putText(im, f"{c:.2f}", (int(x), int(y) - 8), 0, 1.6, (0, 0, 255), 4)
            tiles.append(cv2.resize(im, (400, 300)))
    print(name, "photos", len(files), "boxes/photo", counts, "score min/median", np.round([min(scores), np.median(scores)], 2) if scores else "-", "IoU min/mean" if ious else "", np.round([min(ious), np.mean(ious)], 2) if ious else "")
while len(tiles) % 6: tiles.append(np.zeros_like(tiles[0]))
cv2.imwrite(sys.argv[1], np.vstack([np.hstack(tiles[i:i + 6]) for i in range(0, len(tiles), 6)]))
