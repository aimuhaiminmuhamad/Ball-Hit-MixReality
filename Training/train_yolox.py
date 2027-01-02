"""Fine-tunes YOLOX (Apache-2.0, no Ultralytics code) on the ball dataset and exports an ONNX for the Unity converter.
Usage: python train_yolox.py nano|tiny [epochs] [mix]   (0 epochs = only export the last result)
  mix = add the Open Images soccer balls and basketballs (fetch_openimages.py, crop_openimages.py). Exports ball_yolox_<size>_mix_320.onnx
Needs the official repo and weights (github.com/Megvii-BaseDetection/YOLOX) in YOLOX_DIR: src/, yolox_nano.pth, yolox_tiny.pth.
"""
import math, os, pickle, random, sys, time
from concurrent.futures import ThreadPoolExecutor
from copy import deepcopy
from pathlib import Path

import cv2, numpy as np, torch, torch.nn as nn

ROOT = Path(__file__).resolve().parent
YOLOX = Path(os.environ.get("YOLOX_DIR", Path.home() / "yolox-ball"))
sys.path[:0] = [str(YOLOX / "src"), str(YOLOX / "deps")]
from yolox.models import YOLOPAFPN, YOLOXHead, YOLOX as Net  # noqa: E402
from yolox.models.network_blocks import SiLU  # noqa: E402
from yolox.utils import replace_module  # noqa: E402

SIZE, BATCH, COCO_SPORTS_BALL = 320, 16, 32
WIDTH = {"nano": 0.25, "tiny": 0.375}


def build(kind):
    ch = [256, 512, 1024]
    model = Net(YOLOPAFPN(0.33, WIDTH[kind], in_channels=ch, depthwise=kind == "nano"),
                YOLOXHead(1, WIDTH[kind], in_channels=ch, depthwise=kind == "nano"))
    for m in model.modules():
        if isinstance(m, nn.BatchNorm2d):
            m.eps, m.momentum = 1e-3, 0.03
    weights = torch.load(YOLOX / f"yolox_{kind}.pth", map_location="cpu", weights_only=False)["model"]
    for k in weights:  # keep only COCO's "sports ball" output
        if "cls_preds" in k:
            weights[k] = weights[k][COCO_SPORTS_BALL:COCO_SPORTS_BALL + 1]
    model.load_state_dict(weights)
    return model


def load(split):
    """Photos stretched to a square, like Unity does. Boxes as x1 y1 x2 y2 pixels."""
    items = []
    for line in (ROOT / "dataset" / f"{split}.txt").read_text(encoding="utf-8").split("\n"):
        if not line.strip():
            continue
        p = Path(line.strip())
        im = cv2.resize(cv2.imread(str(p)), (SIZE * 2, SIZE * 2), interpolation=cv2.INTER_AREA)
        rows = (ROOT / "dataset" / "labels" / split / f"{p.stem}.txt").read_text().split("\n")
        b = np.array([[float(v) for v in r.split()[1:5]] for r in rows if r.strip()], "f4").reshape(-1, 4) * SIZE * 2
        items.append((im, np.concatenate([b[:, :2] - b[:, 2:] / 2, b[:, :2] + b[:, 2:] / 2], 1)))
    return items


def load_views():
    data = pickle.load(open(YOLOX / "openimages" / "views_train.pkl", "rb"))
    return [(v["jpg"], v["boxes"]) for v in data]


def warp(im, boxes, rng, scale, shift):
    """Random scale, aspect, tilt and position into a SIZE square."""
    if isinstance(im, bytes):  # Open Images view: still compressed, boxes 0..1
        im = cv2.imdecode(np.frombuffer(im, "u1"), 1)
        boxes = boxes * im.shape[0]
    h, w = im.shape[:2]
    a, s, r = math.radians(rng.uniform(-15, 15)), rng.uniform(*scale) * SIZE / w, rng.uniform(0.85, 1.18)
    A = np.array([[s * r * math.cos(a), -s * math.sin(a)], [s * math.sin(a) * r, s * math.cos(a)]])
    t = np.array([SIZE / 2 + rng.uniform(-shift, shift) * SIZE, SIZE / 2 + rng.uniform(-shift, shift) * SIZE]) - A @ [w / 2, h / 2]
    out = cv2.warpAffine(im, np.hstack([A, t[:, None]]), (SIZE, SIZE), flags=cv2.INTER_AREA, borderValue=(114, 114, 114))
    keep = []
    for x1, y1, x2, y2 in boxes:
        # A tilted ball stays round: move the center, keep the size.
        cx, cy = A @ [(x1 + x2) / 2, (y1 + y2) / 2] + t
        bw, bh = (x2 - x1) * s * r, (y2 - y1) * s
        c = np.clip([cx - bw / 2, cy - bh / 2, cx + bw / 2, cy + bh / 2], 0, SIZE)
        if (c[2] - c[0]) * (c[3] - c[1]) > 0.3 * bw * bh and min(c[2] - c[0], c[3] - c[1]) > 3:
            keep.append(c)
    return out, np.array(keep, "f4").reshape(-1, 4)


def sample(quest, views, rng, mosaic):
    def pick():  # a third from the Quest: few photos, but the real camera
        return rng.choice(quest if not views or rng.random() < 0.35 else views)

    if mosaic and rng.random() < 0.5:
        im, boxes, half = np.zeros((SIZE, SIZE, 3), "u1"), [], SIZE // 2
        for q in range(4):
            tile, b = warp(*pick(), rng, (0.6, 1.6), 0.15)
            ox, oy = (q % 2) * half, (q // 2) * half
            im[oy:oy + half, ox:ox + half] = cv2.resize(tile, (half, half), interpolation=cv2.INTER_AREA)
            boxes.append(b / 2 + [ox, oy, ox, oy])
        boxes = np.concatenate(boxes)
    else:
        im, boxes = warp(*pick(), rng, (0.35, 1.7), 0.2)
    if rng.random() < 0.5:
        im, boxes = im[:, ::-1], np.stack([SIZE - boxes[:, 2], boxes[:, 1], SIZE - boxes[:, 0], boxes[:, 3]], 1)
    hsv = cv2.cvtColor(np.ascontiguousarray(im), cv2.COLOR_BGR2HSV).astype("f4")
    hsv[..., 0] = (hsv[..., 0] + rng.uniform(-4, 4)) % 180
    hsv[..., 1] *= rng.uniform(0.5, 1.5)
    hsv[..., 2] *= rng.uniform(0.4, 1.6)
    im = cv2.cvtColor(np.clip(hsv, 0, [179, 255, 255]).astype("u1"), cv2.COLOR_HSV2BGR)
    if rng.random() < 0.2:
        im = cv2.GaussianBlur(im, (0, 0), rng.uniform(0.5, 1.5))  # thrown ball
    target = np.zeros((20, 5), "f4")  # class, cx, cy, w, h
    b = boxes[:20]
    target[:len(b), 1:] = np.concatenate([(b[:, :2] + b[:, 2:]) / 2, b[:, 2:] - b[:, :2]], 1)
    return im.transpose(2, 0, 1), target


class Export(nn.Module):
    """Same interface as the old model: RGB 0..1 in, (1, 4 + classes, N) out with score = objectness x class.
    Same results as the original YOLOX graph with fewer operations.
    """
    def __init__(self, net):
        super().__init__()
        self.net, self.head = net, net.head
        # Focus (pixel shuffle) + 3x3 conv equals one 6x6 conv with stride 2. It also takes over BGR order and the 0..255 range.
        old = net.backbone.backbone.stem.conv
        conv = nn.Conv2d(3, old.conv.out_channels, 6, 2, 2, bias=False)
        with torch.no_grad():
            for k, (dy, dx) in enumerate([(0, 0), (1, 0), (0, 1), (1, 1)]):
                for c in range(3):
                    conv.weight[:, 2 - c, dy::2, dx::2] = old.conv.weight[:, k * 3 + c] * 255.0
        net.backbone.backbone.stem = nn.Sequential(conv, old.bn, old.act)

    def forward(self, x):
        h, out = self.head, []
        xy = torch.tensor([1.0, 1.0, 0.0, 0.0]).view(1, 4, 1)
        for k, f in enumerate(self.net.backbone(x)):
            f = h.stems[k](f)
            r = h.reg_convs[k](f)
            n, stride = SIZE // h.strides[k], float(h.strides[k])
            gy, gx = torch.meshgrid(torch.arange(n), torch.arange(n), indexing="ij")
            grid = torch.stack([gx, gy, gx * 0, gx * 0]).float().view(1, 4, n * n)
            reg = h.reg_preds[k](r).view(1, 4, n * n)
            box = ((reg + grid) * xy + torch.exp(reg * (1 - xy)) * (1 - xy)) * stride
            score = h.obj_preds[k](r).sigmoid() * h.cls_preds[k](h.cls_convs[k](f)).sigmoid()
            out.append(torch.cat([box, score.view(1, 1, n * n)], 1))
        return torch.cat(out, 2)


@torch.no_grad()
def val_iou(model, data):
    """Mean IoU between the best-scoring box and the label, and the lowest best score."""
    model.eval()
    ious, scores = [], []
    for im, gt in data:
        if not len(gt):
            continue
        x = torch.from_numpy(cv2.resize(im, (SIZE, SIZE)).transpose(2, 0, 1)[None].copy()).cuda().float()
        o = model(x)[0].float().cpu().numpy()
        s = o[:, 4] * o[:, 5]
        b = o[s.argmax()]
        p, g = np.array([b[0] - b[2] / 2, b[1] - b[3] / 2, b[0] + b[2] / 2, b[1] + b[3] / 2]), gt[0] / 2
        wh = np.clip(np.minimum(p[2:], g[2:]) - np.maximum(p[:2], g[:2]), 0, None)
        i = wh.prod()
        ious.append(i / ((p[2:] - p[:2]).prod() + (g[2:] - g[:2]).prod() - i))
        scores.append(s.max())
    return float(np.mean(ious)), float(np.min(scores))


def export(kind, name):
    net = build(kind)
    net.load_state_dict(torch.load(ROOT / "runs" / f"yolox_{name}" / "best.pt", map_location="cpu"))
    net = replace_module(net, nn.SiLU, SiLU).eval()
    (ROOT / "export").mkdir(exist_ok=True)
    path = ROOT / "export" / f"ball_yolox_{name}_320.onnx"
    torch.onnx.export(Export(net).eval(), torch.zeros(1, 3, SIZE, SIZE), str(path), opset_version=15,
                      input_names=["images"], output_names=["output"], dynamo=False)
    import onnx, onnxslim
    onnx.save(onnxslim.slim(str(path)), str(path))
    print("Exported", path, [d.dim_value for d in onnx.load(str(path)).graph.output[0].type.tensor_type.shape.dim])


def main():
    kind, epochs = sys.argv[1], int(sys.argv[2]) if len(sys.argv) > 2 else 150
    mix = "mix" in sys.argv[3:]
    name = f"{kind}_mix" if mix else kind
    if epochs == 0:
        return export(kind, name)
    torch.manual_seed(0)
    train, val = load("train"), load("val")
    views = load_views() if mix else []
    model = build(kind).cuda()
    ema = deepcopy(model).eval()
    decay, plain = [], []
    for m in model.modules():
        for n, p in m.named_parameters(recurse=False):
            (decay if n == "weight" and not isinstance(m, nn.BatchNorm2d) else plain).append(p)
    lr = 0.01 * BATCH / 64
    opt = torch.optim.SGD([{"params": decay, "weight_decay": 5e-4}, {"params": plain}], lr=lr, momentum=0.9, nesterov=True)
    steps = (len(train) if not mix else 4000) // BATCH
    total, warmup, close = epochs * steps, 3 * steps, int(epochs * 0.85)
    scaler, best, it, t0 = torch.amp.GradScaler("cuda"), -1.0, 0, time.time()
    out = ROOT / "runs" / f"yolox_{name}"
    out.mkdir(parents=True, exist_ok=True)
    pool = ThreadPoolExecutor(6)
    cv2.setNumThreads(1)

    def batch(i, mosaic):
        items = [sample(train, views, random.Random(i * BATCH + k), mosaic) for k in range(BATCH)]
        return np.stack([x[0] for x in items]), np.stack([x[1] for x in items])

    for ep in range(epochs):
        model.train()
        model.head.use_l1 = ep >= close  # like YOLOX: exact boxes and no mosaic at the end
        losses = []
        for x, y in pool.map(lambda i: batch(i, ep < close), range(it, it + steps)):
            f = it / warmup if it < warmup else 0.05 + 0.475 * (1 + math.cos(math.pi * (it - warmup) / (total - warmup)))
            for g in opt.param_groups:
                g["lr"] = lr * f
            with torch.amp.autocast("cuda"):
                loss = model(torch.from_numpy(x).cuda().float(), torch.from_numpy(y).cuda())["total_loss"]
            opt.zero_grad()
            scaler.scale(loss).backward()
            scaler.step(opt)
            scaler.update()
            it += 1
            d = (0.9995 if mix else 0.998) * (1 - math.exp(-it / 300))
            with torch.no_grad():
                for a, b in zip(ema.state_dict().values(), model.state_dict().values()):
                    a.mul_(d).add_(b, alpha=1 - d) if a.dtype.is_floating_point else a.copy_(b)
            losses.append(loss.item())
        if ep % (2 if mix else 10) == (1 if mix else 9) or ep == epochs - 1:
            iou, low = val_iou(ema, val)
            print(f"{kind} epoch {ep + 1}/{epochs} loss {np.mean(losses):.2f} val IoU {iou:.3f} lowest score {low:.2f} ({time.time() - t0:.0f} s)", flush=True)
            if iou >= best or mix:  # mix: keep the last epoch, the Quest photos alone can't judge it
                best = iou
                torch.save(ema.state_dict(), out / "best.pt")

    export(kind, name)


if __name__ == "__main__":
    main()
