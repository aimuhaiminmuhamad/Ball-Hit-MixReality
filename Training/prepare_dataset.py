"""Builds dataset/ (train/val split) from the recorded Quest sessions.

Frames are consecutive, so a random split would put near-identical photos in both train and val.
Whole blocks of frames are held out instead.
The project path contains [brackets], which Ultralytics' folder globbing reads as wildcards,
so the images are listed explicitly in train.txt / val.txt.
"""
import shutil
from pathlib import Path

ROOT = Path(__file__).resolve().parent
SOURCE = ROOT.parent / "BallDataset"  # not in git: photos of a private home
# session -> frame ranges (inclusive) used for validation
SESSIONS = {"20261210_142402": [(64, 76), (94, 105), (180, 192), (243, 250), (275, 282)]}


def main():
    out = ROOT / "dataset"
    if out.exists():
        shutil.rmtree(out)
    lists = {"train": [], "val": []}
    for session, blocks in SESSIONS.items():
        for image in sorted((SOURCE / session / "images").iterdir()):
            label = SOURCE / session / "labels" / (image.stem + ".txt")
            if image.suffix != ".jpg" or not label.exists():
                raise SystemExit(f"Image without label: {image}")
            frame = int(image.stem.split("_")[1])
            split = "val" if any(a <= frame <= b for a, b in blocks) else "train"
            for src, kind in ((image, "images"), (label, "labels")):
                dst = out / kind / split / f"{session}_{src.name}"
                dst.parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(src, dst)
            lists[split].append((out / "images" / split / f"{session}_{image.name}").as_posix())
    for split, files in lists.items():
        (out / f"{split}.txt").write_text("\n".join(files) + "\n", encoding="utf-8")
        print(split, len(files))
    (out / "data.yaml").write_text(
        f'path: "{out.as_posix()}"\ntrain: train.txt\nval: val.txt\nnames:\n  0: ball\n', encoding="utf-8")


if __name__ == "__main__":
    main()
