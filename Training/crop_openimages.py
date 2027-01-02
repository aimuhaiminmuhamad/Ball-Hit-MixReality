"""Turns the Open Images photos into views that look like a Quest frame: 4:3, stretched to a 480 px square.
  far  = the whole photo          near = cropped so one ball fills 15-55% of the width (held or close ball)
  none = part of the photo without a ball (training only)
Writes openimages/views_train.pkl and views_test.pkl: dicts with jpg bytes, boxes (x1 y1 x2 y2, 0..1), kind, view, id.
Usage: python crop_openimages.py preview_folder
"""
import json, pickle, random, sys
from concurrent.futures import ThreadPoolExecutor
import cv2, numpy as np
from fetch_openimages import DIR

OUT = 480


def view(im, boxes, x0, y0, w):
    """Cuts a 4:3 window of width w (pixels, may leave the photo) and stretches it to a square."""
    h = w * 0.75
    M = np.array([[OUT / w, 0, -x0 * OUT / w], [0, OUT / h, -y0 * OUT / h]], "f8")
    out = cv2.warpAffine(im, M, (OUT, OUT), flags=cv2.INTER_AREA if w > OUT else cv2.INTER_LINEAR, borderValue=(114, 114, 114))
    b = (boxes - [x0, y0, x0, y0]) / [w, h, w, h]
    c = np.clip(b, 0, 1)
    size, full = (c[:, 2:] - c[:, :2]).clip(0).prod(1), (b[:, 2:] - b[:, :2]).prod(1)
    return out, c, size / np.maximum(full, 1e-9)


def views(item):
    im = cv2.imread(str(DIR / "img" / item["split"] / f"{item['id']}.jpg"))
    if im is None:
        return []
    rng, train = random.Random(item["id"]), item["split"] == "train"
    H, W = im.shape[:2]
    px = np.array(item["boxes"], "f8") * [W, H, W, H]
    bw = (px[:, 2] - px[:, 0]).max()
    res = []

    def add(name, out, c, visible):
        c = c[visible > 0.3]
        big = (c[:, 2:] - c[:, :2]).min(1) >= 0.02 if len(c) else np.zeros(0, bool)  # under 6 px at 320: hopeless
        if name != "none" and (not len(c) or not big.all()):
            return
        res.append({"jpg": cv2.imencode(".jpg", out, [1, 92])[1].tobytes(), "boxes": c.astype("f4"), "kind": item["kind"], "view": name, "id": item["id"]})

    w = max(W, H / 0.75)
    add("far", *view(im, px, (W - w) / 2, (H - w * 0.75) / 2, w))
    big = px[np.argmax((px[:, 2] - px[:, 0]))]
    if bw >= 40:  # enough pixels to enlarge
        for _ in range(2 if train else 1):
            w = bw / rng.uniform(0.15, 0.55)
            cx, cy = (big[0] + big[2]) / 2, (big[1] + big[3]) / 2
            add("near", *view(im, px, cx - w * rng.uniform(0.25, 0.75), cy - w * 0.75 * rng.uniform(0.3, 0.7), w))
    if train and rng.random() < 0.35:
        for _ in range(10):
            w = W * rng.uniform(0.3, 0.7)
            if w * 0.75 > H:
                continue
            out, c, visible = view(im, px, rng.uniform(0, W - w), rng.uniform(0, H - w * 0.75), w)
            if visible.max() == 0:
                add("none", out, c, visible)
                break
    return res


def main():
    items = json.loads((DIR / "selected.json").read_text())
    with ThreadPoolExecutor(8) as pool:
        for name, part in (("train", [x for x in items if x["split"] == "train"]), ("test", [x for x in items if x["split"] != "train"])):
            data = [v for r in pool.map(views, part) for v in r]
            pickle.dump(data, open(DIR / f"views_{name}.pkl", "wb"))
            count = {}
            for v in data:
                count[v["kind"], v["view"]] = count.get((v["kind"], v["view"]), 0) + 1
            print(name, len(data), count)
            tiles = []
            for v in random.Random(1).sample(data, 40):
                t = cv2.resize(cv2.imdecode(np.frombuffer(v["jpg"], "u1"), 1), (240, 240))
                for b in (v["boxes"] * 240).astype(int):
                    cv2.rectangle(t, tuple(int(q) for q in b[:2]), tuple(int(q) for q in b[2:]), (0, 255, 0), 2)
                cv2.putText(t, f"{v['kind']} {v['view']}", (4, 16), 0, .5, (0, 0, 255), 2)
                tiles.append(t)
            cv2.imwrite(f"{sys.argv[1]}/views_{name}.jpg", np.vstack([np.hstack(tiles[i:i + 10]) for i in range(0, 40, 10)]))


if __name__ == "__main__":
    main()
