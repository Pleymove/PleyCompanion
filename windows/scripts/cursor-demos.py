#!/usr/bin/env python3
"""Turns the cursor probe's recordings into demonstration videos (0.13.0-beta.2).

`--pley-smoke-cursor <folder>` records, for each scenario, the overlay's real WPF frames at 192 DPI
(demos/<scenario>/NNNN.bgra.z: zlib-compressed premultiplied BGRA) with their time, the viewport's
place and the mouse's (frames.csv), and describes a mock desktop in demos/scene.json. This script
draws that desktop, lays each frame where the viewport was, adds the system mouse arrow, and writes:

  <out>/<run>/<scenario>.mp4        H.264, 30 images/s, at the recording's scale (2x)
  <out>/<run>/<scenario>.gif        half size, 20 images/s
  <out>/<run>/<scenario>-strip.png  six moments of the scenario, for a quick look

Only the desktop behind is simulated; the pointer, its bubbles and its traces are the app's own frames.

Usage: python cursor-demos.py --run after=<probe>/after/demos "--label after=Après · 0.13.0-beta.2"
       [--run before=... --label before=...] --out <folder>
Needs Pillow and ffmpeg (from PATH, or the imageio-ffmpeg package).
"""

from __future__ import annotations

import argparse
import csv
import json
import shutil
import subprocess
import sys
import zlib
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter, ImageFont

FPS = 30
GIF_FPS = 20

TITLES = {
    "suivi": "Suivi de la souris, puis repos",
    "voix": "Écoute, réflexion, réponse",
    "pointage-element": "Élément localisé : contour tracé",
    "pointage-zone": "Position estimée : zone, pas de contour",
    "pointage-point": "Point seul",
    "clic": "Démonstration d’un clic",
    "introuvable": "Cible introuvable",
    "mouvement-reduit": "Animations réduites",
}


def ffmpeg() -> str:
    found = shutil.which("ffmpeg")
    if found:
        return found
    try:
        import imageio_ffmpeg  # type: ignore

        return imageio_ffmpeg.get_ffmpeg_exe()
    except ImportError:
        sys.exit("ffmpeg not found: install it or `pip install imageio-ffmpeg`.")


def font(size: float, bold: bool = False) -> ImageFont.FreeTypeFont:
    names = (
        ["C:/Windows/Fonts/segoeuib.ttf", "C:/Windows/Fonts/seguisb.ttf"] if bold else ["C:/Windows/Fonts/segoeui.ttf"]
    ) + [
        "/usr/share/fonts/opentype/inter/Inter-SemiBold.otf" if bold else "/usr/share/fonts/opentype/inter/Inter-Regular.otf",
        "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf" if bold else "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
    ]
    for name in names:
        if Path(name).exists():
            return ImageFont.truetype(name, round(size))
    return ImageFont.load_default()


class Scene:
    """The mock desktop, drawn once per run at the recording's scale (k pixels per DIP)."""

    def __init__(self, scene: dict):
        self.scene = scene
        self.k = scene["dpi"] / 96.0
        crop = scene["crop"]
        self.left, self.top = crop["x"], crop["y"]
        self.size = (even(crop["width"] * self.k), even(crop["height"] * self.k))
        self.background = self.draw()

    def at(self, x: float, y: float) -> tuple[float, float]:
        return ((x - self.left) * self.k, (y - self.top) * self.k)

    def box(self, rect: dict, grow: float = 0) -> tuple[float, float, float, float]:
        x0, y0 = self.at(rect["x"] - grow, rect["y"] - grow)
        return (x0, y0, x0 + (rect["width"] + 2 * grow) * self.k, y0 + (rect["height"] + 2 * grow) * self.k)

    def draw(self) -> Image.Image:
        k = self.k
        width, height = self.size
        image = Image.new("RGBA", self.size)
        # A quiet desktop: a slate gradient.
        gradient = Image.linear_gradient("L").resize(self.size)
        image = Image.composite(Image.new("RGBA", self.size, "#1D2330"), Image.new("RGBA", self.size, "#3B4A62"), gradient)

        window = self.scene["window"]
        x0, y0, x1, y1 = self.box(window)
        shadow = Image.new("RGBA", self.size, (0, 0, 0, 0))
        ImageDraw.Draw(shadow).rounded_rectangle((x0, y0 + 8 * k, x1, y1 + 8 * k), radius=10 * k, fill=(0, 0, 0, 120))
        image = Image.alpha_composite(image, shadow.filter(ImageFilter.GaussianBlur(14 * k)))
        draw = ImageDraw.Draw(image)
        draw.rounded_rectangle((x0, y0, x1, y1), radius=8 * k, fill="#FFFFFF", outline="#C9C9D2", width=max(1, round(k)))
        # Title bar.
        draw.rounded_rectangle((x0, y0, x1, y0 + 34 * k), radius=8 * k, fill="#F3F3F6")
        draw.rectangle((x0, y0 + 26 * k, x1, y0 + 34 * k), fill="#F3F3F6")
        draw.text((x0 + 14 * k, y0 + 17 * k), "Messagerie", font=font(12 * k), fill="#22222A", anchor="lm")
        for index, glyph in enumerate(("×", "□", "–")):
            draw.text((x1 - (22 + 44 * index) * k, y0 + 17 * k), glyph, font=font(12 * k), fill="#55555F", anchor="mm")
        draw.line((x0, y0 + 34 * k, x1, y0 + 34 * k), fill="#E2E2E8", width=max(1, round(k)))

        # Toolbar: bold, paperclip (the plain point's target), picture.
        clip = self.scene["paperclip"]
        for offset in (-34, 0, 34):
            cx, cy = self.at(clip["x"] + offset, clip["y"])
            draw.rounded_rectangle((cx - 13 * k, cy - 13 * k, cx + 13 * k, cy + 13 * k), radius=5 * k, fill="#F1F1F4")
        cx, cy = self.at(clip["x"] - 34, clip["y"])
        draw.text((cx, cy), "G", font=font(13 * k, bold=True), fill="#30303A", anchor="mm")
        cx, cy = self.at(clip["x"], clip["y"])
        line = max(1, round(1.4 * k))
        draw.rounded_rectangle((cx - 4 * k, cy - 8 * k, cx + 4 * k, cy + 8 * k), radius=4 * k, outline="#30303A", width=line)
        draw.rounded_rectangle((cx - 1.6 * k, cy - 4 * k, cx + 1.6 * k, cy + 6 * k), radius=1.6 * k, outline="#30303A", width=line)
        cx, cy = self.at(clip["x"] + 34, clip["y"])
        draw.rounded_rectangle((cx - 8 * k, cy - 6 * k, cx + 8 * k, cy + 6 * k), radius=2 * k, outline="#30303A", width=line)
        draw.polygon([(cx - 6 * k, cy + 4 * k), (cx - 1 * k, cy - 1 * k), (cx + 2 * k, cy + 2 * k), (cx + 4 * k, cy), (cx + 6 * k, cy + 4 * k)], fill="#30303A")
        _, ty = self.at(0, clip["y"] + 18)
        draw.line((x0, ty, x1, ty), fill="#E8E8EE", width=max(1, round(k)))

        # Fields and body.
        def text_at(dx: float, dy: float, value: str, color: str = "#22222A", size: float = 12, bold: bool = False):
            px, py = self.at(window["x"] + dx, window["y"] + dy)
            draw.text((px, py), value, font=font(size * k, bold), fill=color, anchor="lm")

        def rule(dy: float):
            _, py = self.at(0, window["y"] + dy)
            draw.line((x0 + 16 * k, py, x1 - 16 * k, py), fill="#ECECF1", width=max(1, round(k)))

        text_at(18, 90, "À", "#7A7A86")
        text_at(70, 90, "equipe@exemple.fr")
        rule(107)
        text_at(18, 124, "Objet", "#7A7A86")
        text_at(70, 124, "Compte rendu de novembre")
        rule(141)
        for index, value in enumerate((
            "Bonjour à tous,",
            "",
            "Vous trouverez ci-joint le rapport du mois, avec les chiffres",
            "de la semaine dernière. Dites-moi si quelque chose manque.",
        )):
            text_at(18, 166 + 22 * index, value, "#2C2C34")

        attachment = self.scene["attachment"]
        ax0, ay0, ax1, ay1 = self.box(attachment)
        draw.rounded_rectangle((ax0, ay0, ax1, ay1), radius=6 * k, fill="#F4F3F8", outline="#DCDAE4", width=max(1, round(k)))
        draw.rounded_rectangle((ax0 + 10 * k, ay0 + 8 * k, ax0 + 26 * k, ay1 - 8 * k), radius=2 * k, fill="#E5484D")
        draw.text((ax0 + 34 * k, (ay0 + ay1) / 2), "rapport-novembre.pdf", font=font(11 * k), fill="#2C2C34", anchor="lm")

        button = self.scene["button"]
        bx0, by0, bx1, by1 = self.box(button)
        draw.rounded_rectangle((bx0, by0, bx1, by1), radius=6 * k, fill="#2F6FDE")
        draw.text(((bx0 + bx1) / 2, (by0 + by1) / 2), "Envoyer", font=font(13 * k, bold=True), fill="#FFFFFF", anchor="mm")
        return image

    def mouse(self, image: Image.Image, x: float, y: float) -> None:
        """A plain system arrow (white, black outline) with its hot spot at the mouse."""
        k = self.k
        px, py = self.at(x, y)
        shape = [(0, 0), (0, 17), (4.2, 13.2), (7, 19.5), (9.6, 18.4), (6.9, 12.2), (12.2, 12.2)]
        points = [(px + sx * k, py + sy * k) for sx, sy in shape]
        draw = ImageDraw.Draw(image)
        draw.polygon(points, fill="#FFFFFF", outline="#000000", width=max(1, round(k)))


def even(value: float) -> int:
    return int(round(value / 2.0)) * 2


def read_frames(folder: Path) -> list[dict]:
    with open(folder / "frames.csv", newline="", encoding="utf-8") as handle:
        rows = list(csv.DictReader(handle))
    for row in rows:
        for key in ("t", "originX", "originY", "mouseX", "mouseY"):
            row[key] = float(row[key])
        row["width"], row["height"] = int(row["width"]), int(row["height"])
    return rows


def layer(folder: Path, row: dict) -> Image.Image:
    data = zlib.decompress((folder / row["file"]).read_bytes())
    # Premultiplied BGRA (WPF's Pbgra32) to straight RGBA.
    return Image.frombuffer("RGBA", (row["width"], row["height"]), data, "raw", "BGRa", 0, 1)


def compose(scene: Scene, folder: Path, row: dict, cache: dict) -> Image.Image:
    image = scene.background.copy()
    if cache.get("file") != row["file"]:
        cache["file"], cache["layer"] = row["file"], layer(folder, row)
    overlay = cache["layer"]
    x, y = scene.at(row["originX"], row["originY"])
    x, y = round(x), round(y)
    # Clip the layer to the picture (alpha_composite needs a destination inside it).
    sx, sy = max(0, -x), max(0, -y)
    dx, dy = max(0, x), max(0, y)
    w = min(overlay.width - sx, image.width - dx)
    h = min(overlay.height - sy, image.height - dy)
    if w > 0 and h > 0:
        image.alpha_composite(overlay, (dx, dy), (sx, sy, sx + w, sy + h))
    scene.mouse(image, row["mouseX"], row["mouseY"])
    return image


def caption(image: Image.Image, scene: Scene, text: str) -> None:
    k = scene.k
    draw = ImageDraw.Draw(image)
    face = font(11 * k)
    left, top, right, bottom = draw.textbbox((0, 0), text, font=face)
    pad = 6 * k
    x, y = 12 * k, image.height - 12 * k - (bottom - top) - 2 * pad
    draw.rounded_rectangle((x, y, x + right - left + 2 * pad, y + bottom - top + 2 * pad), radius=6 * k, fill=(14, 14, 20, 170))
    draw.text((x + pad - left, y + pad - top), text, font=face, fill=(235, 232, 245, 255))


def render(scene: Scene, folder: Path, out: Path, label: str) -> None:
    rows = read_frames(folder)
    if not rows:
        return
    name = folder.name
    text = f"{label} · {TITLES.get(name, name)}"
    duration = rows[-1]["t"] / 1000.0 + 0.3
    count = int(duration * FPS)
    width, height = scene.size
    video = out / f"{name}.mp4"
    process = subprocess.Popen(
        [ffmpeg(), "-y", "-loglevel", "error", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{width}x{height}",
         "-r", str(FPS), "-i", "-", "-c:v", "libx264", "-preset", "slow", "-crf", "16", "-pix_fmt", "yuv420p",
         "-movflags", "+faststart", str(video)],
        stdin=subprocess.PIPE,
    )
    cache: dict = {}
    strip_times = [duration * (index + 0.5) / 6 for index in range(6)]
    strip: list[Image.Image] = []
    index = 0
    for frame in range(count):
        t = frame * 1000.0 / FPS
        while index + 1 < len(rows) and rows[index + 1]["t"] <= t:
            index += 1
        image = compose(scene, folder, rows[index], cache)
        caption(image, scene, text)
        rgb = image.convert("RGB")
        assert process.stdin is not None
        process.stdin.write(rgb.tobytes())
        if strip_times and t / 1000.0 >= strip_times[0]:
            strip_times.pop(0)
            strip.append(rgb.resize((width // 2, height // 2), Image.LANCZOS))
    assert process.stdin is not None
    process.stdin.close()
    if process.wait() != 0:
        raise RuntimeError(f"ffmpeg failed for {video}")

    gif = out / f"{name}.gif"
    subprocess.run(
        [ffmpeg(), "-y", "-loglevel", "error", "-i", str(video), "-vf",
         f"fps={GIF_FPS},scale={width // 2}:-1:flags=lanczos,split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=sierra2_4a",
         str(gif)],
        check=True,
    )
    if strip:
        sheet = Image.new("RGB", (strip[0].width * 3, strip[0].height * 2), "#000000")
        for position, picture in enumerate(strip):
            sheet.paste(picture, ((position % 3) * picture.width, (position // 3) * picture.height))
        sheet.save(out / f"{name}-strip.png", optimize=True)
    print(f"{out.name}/{name}: {len(rows)} recorded frames over {duration:.1f} s -> {video.name}, {gif.name}")


def log_strip(path: Path, title: str) -> None:
    """Prints a strip to the log as base64 JPEG between markers, so it can be reviewed from the job log alone."""
    import base64
    import io

    if not path.exists():
        return
    picture = Image.open(path).convert("RGB")
    buffer = io.BytesIO()
    picture.save(buffer, "JPEG", quality=82, optimize=True)
    encoded = base64.b64encode(buffer.getvalue()).decode("ascii")
    print(f"::group::strip {title}")
    print(f"PLEY-STRIP-BEGIN {title}")
    for start in range(0, len(encoded), 4000):
        print(encoded[start:start + 4000])
    print(f"PLEY-STRIP-END {title}")
    print("::endgroup::")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--run", action="append", required=True, help="name=folder of a probe's demos")
    parser.add_argument("--label", action="append", default=[], help="name=caption shown in the videos")
    parser.add_argument("--out", required=True)
    parser.add_argument("--log-strips", default="", help="name of a run whose strips are also printed to the log (JPEG, base64)")
    arguments = parser.parse_args()
    labels = dict(item.split("=", 1) for item in arguments.label)
    failures = 0
    for item in arguments.run:
        name, folder = item.split("=", 1)
        demos = Path(folder)
        if not (demos / "scene.json").exists():
            print(f"{name}: no demos in {demos}")
            continue
        scene = Scene(json.loads((demos / "scene.json").read_text(encoding="utf-8")))
        out = Path(arguments.out) / name
        out.mkdir(parents=True, exist_ok=True)
        scene.background.convert("RGB").save(out / "scene.png", optimize=True)
        for scenario in sorted(path for path in demos.iterdir() if (path / "frames.csv").exists()):
            try:
                render(scene, scenario, out, labels.get(name, name))
                if name == arguments.log_strips:
                    log_strip(out / f"{scenario.name}-strip.png", f"{name}/{scenario.name}")
            except Exception as error:  # one broken scenario must not hide the others
                failures += 1
                print(f"{name}/{scenario.name}: {error}", file=sys.stderr)
    sys.exit(1 if failures else 0)


if __name__ == "__main__":
    main()
