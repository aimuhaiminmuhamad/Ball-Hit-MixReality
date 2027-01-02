"""Downloads soccer and basketball photos from Open Images and writes labels and an attribution list.
Reads the filtered CSVs in YOLOX_DIR/openimages (box_*, lab_*, meta_*). Only photos listed as CC BY are used.
Output there: img/<split>/<id>.jpg, selected.json, ATTRIBUTION.csv
"""
import collections, csv, glob, http.client, json, os, urllib.request
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

DIR = Path(os.environ.get("YOLOX_DIR", Path.home() / "yolox-ball")) / "openimages"
BALL, FOOTBALL = "/m/018xm", "/m/01226z"
BASKET = {"/m/0frqg3", "/m/018w8", "/m/03gtxz", "/m/046j38", "/m/02h664x", "/m/0329yh", "/m/0ch1v_m"}
SOCCER = {"/m/0dpm1v", "/m/02vx4", "/m/0pcq81q"}
OVAL = {"/m/0jm_", "/m/06bm2", "/m/0wdt60w", "/m/0z74", "/m/01__t"}  # American football, rugby, ...


def select():
    labels = collections.defaultdict(set)
    for f in glob.glob(str(DIR / "lab_*.csv")):
        for r in csv.reader(open(f)):
            if float(r[3]) > 0:
                labels[r[0]].add(r[2])
    meta = {}
    for f in glob.glob(str(DIR / "meta_*.csv")):
        for r in csv.reader(open(f, encoding="utf-8")):
            if len(r) > 7 and r[0] != "ImageID":
                meta[r[0]] = r  # ImageID,Subset,OriginalURL,OriginalLandingURL,License,AuthorProfileURL,Author,Title,...
    out, dropped = [], collections.Counter()
    for split in ("train", "validation", "test"):
        boxes = collections.defaultdict(list)
        for r in csv.reader(open(DIR / f"box_{split}.csv")):
            boxes[r[0]].append(r)
        for i, rows in boxes.items():
            kind = "basket" if labels[i] & BASKET else "soccer" if labels[i] & SOCCER else None
            if kind is None or labels[i] & OVAL or any(r[2] not in (BALL, FOOTBALL) for r in rows):
                continue
            if any(r[10] == "1" or r[11] == "1" for r in rows):  # group of balls, drawing
                dropped["group or drawing"] += 1
                continue
            if i not in meta or "creativecommons.org/licenses/by/" not in meta[i][4]:
                dropped["license not CC BY or unknown"] += 1
                continue
            b = [[float(r[4]), float(r[6]), float(r[5]), float(r[7])] for r in rows]  # x1 y1 x2 y2, 0..1
            out.append({"id": i, "split": split, "kind": kind, "boxes": b})
    return out, meta, dropped


def fetch(item):
    path = DIR / "img" / item["split"] / f"{item['id']}.jpg"
    if path.exists():
        return True
    for _ in range(5):
        try:
            data = urllib.request.urlopen(f"https://open-images-dataset.s3.amazonaws.com/{item['split']}/{item['id']}.jpg", timeout=30).read()
            path.write_bytes(data)
            return True
        except (OSError, http.client.HTTPException):  # dropped connection: try again
            pass
    return False


def main():
    items, meta, dropped = select()
    print("selected", dict(collections.Counter((x["split"], x["kind"]) for x in items)), "dropped", dict(dropped), flush=True)
    for s in ("train", "validation", "test"):
        (DIR / "img" / s).mkdir(parents=True, exist_ok=True)
    with ThreadPoolExecutor(24) as pool:
        ok = list(pool.map(fetch, items))
    items = [x for x, good in zip(items, ok) if good]
    print("downloaded", len(items), "failed", ok.count(False), flush=True)
    (DIR / "selected.json").write_text(json.dumps(items))
    with open(DIR / "ATTRIBUTION.csv", "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["ImageID", "Author", "Title", "Page", "License"])
        w.writerows([x["id"], meta[x["id"]][6], meta[x["id"]][7], meta[x["id"]][3], meta[x["id"]][4]] for x in items)


if __name__ == "__main__":
    main()
