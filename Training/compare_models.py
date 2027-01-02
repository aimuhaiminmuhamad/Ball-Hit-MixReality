"""Compares ONNX ball detectors the way Unity runs them (frame stretched to a square, RGB 0..1, NMS 0.5).
Usage: python compare_models.py preview_folder model.onnx [model.onnx ...]
  val  = held-out frames with reviewed labels
  old  = session 20261210_111112, never trained on, labels unreliable: look at the preview
  web  = Open Images test photos of soccer balls and basketballs, if crop_openimages.py was run (far = whole photo, near = close ball)
  none = val and old frames with the ball painted over, to find false detections
"""
import os, pickle, sys, time
from pathlib import Path
import cv2, numpy as np, onnxruntime as ort

ROOT = Path(__file__).resolve().parent


def detect(session, im, low=0.05):
    H, W = im.shape[:2]
    x = cv2.resize(im, (320, 320))[:, :, ::-1].transpose(2, 0, 1)[None].astype("f4") / 255
    o = session.run(None, {session.get_inputs()[0].name: x})[0][0]
    o = o[:, o[4] >= low]
    b = np.stack([(o[0] - o[2] / 2) * W, (o[1] - o[3] / 2) * H, o[2] * W, o[3] * H], 1) / 320
    keep = np.array(cv2.dnn.NMSBoxes(b.tolist(), o[4].tolist(), low, .5)).flatten().astype(int) if len(b) else []
    return [(b[i], float(o[4, i])) for i in keep]


def iou(a, b):
    w, h = min(a[0] + a[2], b[0] + b[2]) - max(a[0], b[0]), min(a[1] + a[3], b[1] + b[3]) - max(a[1], b[1])
    i = max(w, 0) * max(h, 0)
    return i / (a[2] * a[3] + b[2] * b[3] - i)


val = []
for f in sorted((ROOT / "dataset/images/val").iterdir()):
    im = cv2.imread(str(f)); H, W = im.shape[:2]
    t = [float(v) for v in (ROOT / "dataset/labels/val" / f"{f.stem}.txt").read_text().split()]
    val.append((im, np.array([(t[1] - t[3] / 2) * W, (t[2] - t[4] / 2) * H, t[3] * W, t[4] * H]) if t else None))
old = [cv2.imread(str(f)) for f in sorted((ROOT.parent / "BallDataset/20261210_111112/images").iterdir())]

views = Path(os.environ.get("YOLOX_DIR", Path.home() / "yolox-ball")) / "openimages/views_test.pkl"
web = [(cv2.imdecode(np.frombuffer(v["jpg"], "u1"), 1), v) for v in pickle.load(open(views, "rb"))] if views.exists() else []


def test_web(session, at):
    groups = {}
    for im, v in web:
        g = [np.array([b[0], b[1], b[2] - b[0], b[3] - b[1]]) * im.shape[0] for b in v["boxes"]]
        r = [d[0] for d in detect(session, im, at)]
        found = sum(any(iou(d, t) >= .5 for d in r) for t in g)
        false = sum(all(iou(d, t) < .3 for t in g) for d in r)
        n = groups.setdefault((v["kind"], v["view"]), [0, 0, 0, 0])
        for k, x in enumerate((found, len(g), false, 1)): n[k] += x
    return ", ".join(f"{k} {w} {n[0] / n[1] * 100:.0f}% found, {n[2] / n[3]:.2f} false/photo" for (k, w), n in sorted(groups.items()))


for path in sys.argv[2:]:
    opt = ort.SessionOptions(); opt.intra_op_num_threads = 1
    s = ort.InferenceSession(path, opt, providers=["CPUExecutionProvider"])
    x = np.zeros((1, 3, 320, 320), "f4"); times = []
    for _ in range(60):
        t = time.perf_counter(); s.run(None, {s.get_inputs()[0].name: x}); times.append(time.perf_counter() - t)
    good, bad, ious, center = [], [], [], []
    for im, g in val:
        r = detect(s, im)
        hit = max(r, key=lambda d: iou(d[0], g), default=None) if g is not None else None
        ok = hit is not None and iou(hit[0], g) >= .5
        if g is not None:
            good.append(hit[1] if ok else 0.0); ious.append(iou(hit[0], g) if hit else 0.0)
            if ok: center.append(abs(hit[0][2] / g[2] - 1))
        bad += [d[1] for d in r if not (ok and d is hit)]
    blank = []
    for im, g in val:
        if g is None: continue
        mask = np.zeros(im.shape[:2], "u1"); x0, y0, w, h = g
        cv2.ellipse(mask, (int(x0 + w / 2), int(y0 + h / 2)), (int(w * .56), int(h * .56)), 0, 0, 360, 255, -1)
        small = cv2.inpaint(cv2.resize(im, (320, 240)), cv2.resize(mask, (320, 240)), 3, cv2.INPAINT_TELEA)
        blank.append(max([d[1] for d in detect(s, small)], default=0))
    res, tiles = [], []
    for im in old:
        r = [d for d in detect(s, im) if d[1] >= .25]; res.append(r); im = im.copy()
        for (bx, by, w, h), c in r:
            cv2.rectangle(im, (int(bx), int(by)), (int(bx + w), int(by + h)), (0, 255, 0), 5); cv2.putText(im, f"{c:.2f}", (int(bx), max(40, int(by) - 8)), 0, 1.7, (0, 0, 255), 5)
        tiles.append(cv2.resize(im, (320, 240)))
    while len(tiles) % 8: tiles.append(np.zeros_like(tiles[0]))
    name = Path(path).stem
    cv2.imwrite(f"{sys.argv[1]}/{name}.jpg", np.vstack([np.hstack(tiles[i:i + 8]) for i in range(0, len(tiles), 8)]))
    top = [max([d[1] for d in r], default=0) for r in res]
    print(f"{name}: {np.median(times) * 1e3:.1f} ms/frame (1 PC core), {Path(path).stat().st_size / 1e6:.1f} MB\n"
          f"  val: found {sum(g > 0 for g in good)}/{len(good)}, at 0.55 {sum(g >= .55 for g in good)}, lowest true {min(good):.2f}, highest false {max(bad, default=0):.2f}, "
          f"IoU mean {np.mean(ious):.3f} min {min(ious):.2f}, width error {np.mean(center) * 100:.1f}%\n"
          f"  ball painted over: highest {max(blank):.2f}, frames >=0.55: {sum(b >= .55 for b in blank)}/{len(blank)}\n"
          f"  old: frames with a detection >=0.55: {sum(t >= .55 for t in top)}/{len(top)}, >=0.25: {sum(t >= .25 for t in top)}, several boxes: {sum(len(r) > 1 for r in res)}", flush=True)
    for at in (.55, .4, .3) if web else ():
        print(f"  web at {at}: {test_web(s, at)}", flush=True)
