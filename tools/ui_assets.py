"""Bakes Assets/ui.bin: the menu's letters (Selawik, OFL) and line icons (Lucide, ISC).

    python tools/ui_assets.py

Fetches both from their public homes into uitest/cache the first time. Needs Pillow, numpy and fontTools.

Letters are drawn 16 times too big and averaged down, so edges are true coverage; each letter comes in several sideways
shifts (quarters of a pixel) so words keep even gaps. Heights are stretched a hair so small letters end on a whole pixel.

The file: "MRUI", int32 unpacked length, raw deflate of
  byte sizes, then per size: byte bold, uint16 px, byte shifts, uint16 letters, per letter:
      uint16 code, int16 step in 1/64 px, uint16 w, uint16 h, int16 left, int16 top (above the baseline), shifts x w x h bytes
  2 x kerning (thin, bold): uint16 units per em, uint16 letters, their codes, int32 pairs, per pair: uint16 a, uint16 b (places in that list), int16 units
  uint16 icons, per icon: byte name length, name, byte filled, uint16 lines, per line: byte closed, uint16 points, int16 x, y in 1/100 of a 24 grid
"""
import io, os, re, struct, sys, tarfile, urllib.request, zipfile, zlib
import numpy as np
from PIL import Image, ImageDraw, ImageFont
from fontTools.ttLib import TTFont
from fontTools.pens.recordingPen import RecordingPen
from fontTools.svgLib.path import parse_path

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
CACHE = os.path.join(ROOT, "uitest", "cache")
SELAWIK = "https://github.com/microsoft/Selawik/releases/download/1.01/Selawik_Release.zip"
SELAWIK_LICENCE = "https://raw.githubusercontent.com/microsoft/Selawik/master/LICENSE.txt"
LUCIDE = "https://registry.npmjs.org/lucide-static/-/lucide-static-0.545.0.tgz"

ASCII = "".join(map(chr, range(0x20, 0x7F)))
LATIN = "".join(map(chr, range(0xA1, 0x180))) + "–—‘’“”„…•€™"
DIGITS = "0123456789.:"
# bold, pixels, sideways shifts, letters
SIZES = [
    (0, 15, 4, ASCII + LATIN), (0, 17, 4, ASCII + LATIN), (0, 20, 4, ASCII + LATIN),
    (1, 15, 4, ASCII + LATIN), (1, 17, 4, ASCII + LATIN), (1, 20, 4, ASCII + LATIN), (1, 27, 2, ASCII + LATIN),
    (1, 44, 2, ASCII), (1, 120, 1, DIGITS), (1, 330, 1, "0123456789"),
]
OVER = 16

ICONS = """settings x plus minus rotate-ccw check trash-2 pencil delete arrow-big-up chevron-right chevron-left chevron-down
repeat log-out person-standing music hand pointer footprints eye arrow-up arrow-down
move-vertical move-horizontal hand-fist""".split()
FILLED = {"play": "M7 4.6v14.8L19 12z", "stop": "M6.5 6.5h11v11h-11z", "pause": "M7 5.5h2.6v13H7zM14.4 5.5H17v13h-2.6z", "dot": "M12 6.5a5.5 5.5 0 1 0 0 11a5.5 5.5 0 1 0 0-11z"}
OWN = {
    # the emote wheel: a ring in eight parts
    "wheel": "M12 2.5a9.5 9.5 0 1 0 0 19a9.5 9.5 0 1 0 0-19zM12 8.8a3.2 3.2 0 1 0 0 6.4a3.2 3.2 0 1 0 0-6.4zM12 2.5v6.3M12 15.2v6.3M2.5 12h6.3M15.2 12h6.3M5.3 5.3l4.4 4.4M14.3 14.3l4.4 4.4M18.7 5.3l-4.4 4.4M9.7 14.3l-4.4 4.4",
    # someone lying on the ground
    "down": "M4.8 9.7a2.8 2.8 0 1 0 0 5.6a2.8 2.8 0 1 0 0-5.6zM12.2 10.2h6.6a2.6 2.6 0 0 1 0 5.2h-6.6a2.6 2.6 0 0 1 0-5.2zM2.5 19.6h19",
}


def fetch(url, name):
    os.makedirs(CACHE, exist_ok=True)
    path = os.path.join(CACHE, name)
    if not os.path.exists(path):
        req = urllib.request.Request(url, headers={"User-Agent": "generic-client"})
        with urllib.request.urlopen(req, timeout=60) as r, open(path, "wb") as f:
            f.write(r.read())
    return path


def bake_size(out, ttf, tt, bold, px, shifts, letters):
    cmap, hmtx, upm = tt.getBestCmap(), tt["hmtx"], tt["head"].unitsPerEm
    glyphs = tt["glyf"]
    letters = [c for c in dict.fromkeys(letters) if ord(c) in cmap]
    over = OVER if px < 100 else 4
    font = ImageFont.truetype(ttf, px * over, layout_engine=ImageFont.Layout.BASIC)
    # The top of a small x on a whole pixel: crisper lines of text.
    x_height = glyphs[cmap[ord("x")]].yMax / upm * px
    tall = round(x_height) / x_height if px < 40 else 1.0
    out.write(struct.pack("<BHBH", bold, px, shifts, len(letters)))
    for c in letters:
        step = hmtx[cmap[ord(c)]][0] / upm * px
        box = font.getbbox(c, anchor="ls")
        if box[2] <= box[0] or box[3] <= box[1]:
            out.write(struct.pack("<HhHHhh", ord(c), round(step * 64), 0, 0, 0, 0))
            continue
        # a big picture with the letter's start at x = pad and its baseline at y = base
        up, down = max(0, -box[1]), max(0, box[3])
        pad = over * 2 + (max(0, -box[0]) // over + 1) * over
        im = Image.new("L", (pad + box[2] + over * 3, up + down + over * 4), 0)
        ImageDraw.Draw(im).text((pad, up + over * 2), c, font=font, fill=255, anchor="ls")
        big = np.asarray(im, np.float32) / 255
        base = up + over * 2
        # stretched in height about the baseline, then averaged down
        rows_up, rows_down = int(np.ceil(up * tall / over)) + 1, int(np.ceil(down * tall / over)) + 1
        sums = np.vstack([np.zeros((1, big.shape[1]), np.float32), np.cumsum(big, 0)])
        edges = np.clip(base + (np.arange(-rows_up, rows_down + 1) * over) / tall, 0, big.shape[0])
        low = np.floor(edges).astype(int); part = (edges - low)[:, None]
        at = sums[low] * (1 - part) + sums[np.minimum(low + 1, big.shape[0])] * part
        rows = (at[1:] - at[:-1]) * tall / over
        cells = []
        for s in range(shifts):
            move = round(s * over / shifts)
            wide = rows.shape[1] + over
            r = np.zeros((rows.shape[0], (wide // over + 1) * over), np.float32)
            r[:, move:move + rows.shape[1]] = rows
            cells.append(r.reshape(r.shape[0], -1, over).mean(2))
        full = np.clip(np.round(np.stack(cells) * 255), 0, 255).astype(np.uint8)
        ys, xs = np.nonzero(full.max(0) > 1)
        y0, y1, x0, x1 = ys.min(), ys.max() + 1, xs.min(), xs.max() + 1
        out.write(struct.pack("<HhHHhh", ord(c), round(step * 64), x1 - x0, y1 - y0, x0 - pad // over, rows_up - y0))
        out.write(full[:, y0:y1, x0:x1].tobytes())


def kerning(out, ttf, tt, letters):
    """Selawik has no kerning of its own: worked out here from the shapes. Letters that leave a hole (To, AV, y.) move together
    until the smallest gap between them is like the one in "nn", never more than a cap."""
    cmap, upm = tt.getBestCmap(), tt["head"].unitsPerEm
    letters = [c for c in dict.fromkeys(letters) if ord(c) in cmap]
    em = 200
    font = ImageFont.truetype(ttf, em, layout_engine=ImageFont.Layout.BASIC)
    far = 10.0 * em
    def sides(c):
        im = Image.new("L", (em * 2, em * 2), 0)
        ImageDraw.Draw(im).text((em // 2, int(em * 1.3)), c, font=font, fill=255, anchor="ls")
        ink = np.asarray(im) > 128
        some = ink.any(1)
        left = np.where(some, ink.argmax(1) - em // 2, far)
        right = np.where(some, tt["hmtx"][cmap[ord(c)]][0] / upm * em - (em * 2 - ink[:, ::-1].argmax(1) - em // 2), far)
        reach = int(em * 0.035)                                       # a corner close above or below counts too
        def widen(v):
            w = np.lib.stride_tricks.sliding_window_view(np.pad(v, reach, constant_values=far), 2 * reach + 1)
            return w.min(1)
        return widen(left), widen(right)
    plain = lambda c: __import__("unicodedata").normalize("NFD", c)[0]
    lefts, rights = "ATVWYLFPKRDOQrvwyfktge", "ATVWYJCGOQSacdegmnopqrstuvwxyz.,-"
    has = {c: sides(c) for c in letters if c.isalpha() or c in ".,-"}
    want = np.min(has["n"][1] + has["n"][0])
    pairs = {}
    for i, a in enumerate(letters):
        if a not in has or plain(a) not in lefts:
            continue
        for j, b in enumerate(letters):
            if b not in has or plain(b) not in rights:
                continue
            if plain(a) in "DOQKRgekt" and plain(b) not in "ATVWYvwy.,-":
                continue
            big = plain(a).isupper()
            cap = (0.095 if plain(a) in "TVYFPL" else 0.06) if big or b in ".," else 0.022
            gap = np.min(has[a][1] + has[b][0])
            aim = want * (0.72 if big else 0.8)
            k = max(-cap, min(0.0, (aim - gap) / em))
            if k < -0.006:
                pairs[(i, j)] = round(k * upm)
    out.write(struct.pack("<HH", upm, len(letters)))
    out.write(np.array([ord(c) for c in letters], "<u2").tobytes())
    out.write(struct.pack("<i", len(pairs)))
    for (a, b), v in sorted(pairs.items()):
        out.write(struct.pack("<HHh", a, b, v))
    named = {letters[a] + letters[b]: v for (a, b), v in pairs.items()}
    return len(pairs), {k: named.get(k, 0) for k in ("To", "AV", "Ta", "Yo", "y.", "LT", "Fa", "ro", "Pa", "wa", "Wa", "AT")}


def flat(d):
    """An SVG path as lines: [(closed, [(x, y), ...]), ...]"""
    pen = RecordingPen()
    parse_path(d, pen)
    lines, now = [], []
    def curve(p):
        n = max(2, int(np.ceil(np.sqrt(sum(np.hypot(p[i + 1][0] - p[i][0], p[i + 1][1] - p[i][1]) for i in range(len(p) - 1))) * 4)))
        for k in range(1, n + 1):
            t, q = k / n, [np.array(v, float) for v in p]
            while len(q) > 1:
                q = [q[i] * (1 - t) + q[i + 1] * t for i in range(len(q) - 1)]
            now.append(tuple(q[0]))
    for op, a in pen.value:
        if op == "moveTo":
            now = [a[0]]
        elif op == "lineTo":
            now.append(a[0])
        elif op in ("curveTo", "qCurveTo"):
            curve([now[-1], *a])
        elif op in ("closePath", "endPath"):
            if len(now) > 0:
                lines.append((op == "closePath", now))
            now = []
    return lines


def svg_lines(text):
    out = []
    for tag, attrs in re.findall(r"<(path|circle|rect|line|polyline|polygon|ellipse)\s([^>]*?)/?>", text):
        a = dict(re.findall(r'([\w-]+)="([^"]*)"', attrs))
        f = lambda k, d=0.0: float(a.get(k, d))
        if tag == "path":
            out += flat(a["d"])
        elif tag in ("circle", "ellipse"):
            rx, ry = (f("r"), f("r")) if tag == "circle" else (f("rx"), f("ry"))
            out += flat(f"M{f('cx')-rx} {f('cy')}a{rx} {ry} 0 1 0 {2*rx} 0a{rx} {ry} 0 1 0 {-2*rx} 0z")
        elif tag == "rect":
            x, y, w, h = f("x"), f("y"), f("width"), f("height"); r = f("rx", a.get("ry", 0))
            if r:
                out += flat(f"M{x+r} {y}h{w-2*r}a{r} {r} 0 0 1 {r} {r}v{h-2*r}a{r} {r} 0 0 1 {-r} {r}h{-(w-2*r)}a{r} {r} 0 0 1 {-r} {-r}v{-(h-2*r)}a{r} {r} 0 0 1 {r} {-r}z")
            else:
                out += flat(f"M{x} {y}h{w}v{h}h{-w}z")
        elif tag == "line":
            out.append((False, [(f("x1"), f("y1")), (f("x2"), f("y2"))]))
        else:
            n = [float(v) for v in re.findall(r"-?[\d.]+", a["points"])]
            out.append((tag == "polygon", list(zip(n[::2], n[1::2]))))
    return out


def main():
    z = zipfile.ZipFile(fetch(SELAWIK, "selawik.zip"))
    paths = []
    for n in ("selawk.ttf", "selawksb.ttf"):
        paths.append(os.path.join(CACHE, n))
        with open(paths[-1], "wb") as f:
            f.write(z.read(n))
    fonts = [TTFont(p) for p in paths]
    out = io.BytesIO()
    out.write(struct.pack("<B", len(SIZES)))
    for bold, px, shifts, letters in SIZES:
        at = out.tell()
        bake_size(out, paths[bold], fonts[bold], bold, px, shifts, letters)
        print(f"{'bold' if bold else 'thin'} {px:3d} px: {(out.tell() - at) / 1024:.0f} KB")
    for path, tt in zip(paths, fonts):
        print("kerning pairs", *kerning(out, path, tt, ASCII + LATIN))
    tar = tarfile.open(fetch(LUCIDE, "lucide-0.545.0.tgz"))
    icons = {n: (0, svg_lines(tar.extractfile(f"package/icons/{n}.svg").read().decode())) for n in ICONS}
    icons.update({n: (0, flat(d)) for n, d in OWN.items()})
    icons.update({n: (1, flat(d)) for n, d in FILLED.items()})
    out.write(struct.pack("<H", len(icons)))
    for n, (filled, lines) in icons.items():
        out.write(struct.pack("<B", len(n)) + n.encode() + struct.pack("<BH", filled, len(lines)))
        for closed, pts in lines:
            out.write(struct.pack("<BH", closed, len(pts)))
            out.write(np.round(np.array(pts) * 100).astype("<i2").tobytes())
    raw = out.getvalue()
    c = zlib.compressobj(9, zlib.DEFLATED, -15)
    packed = c.compress(raw) + c.flush()
    os.makedirs(os.path.join(ROOT, "Assets"), exist_ok=True)
    with open(os.path.join(ROOT, "Assets", "ui.bin"), "wb") as f:
        f.write(b"MRUI" + struct.pack("<i", len(raw)) + packed)
    with open(fetch(SELAWIK_LICENCE, "selawik-licence.txt"), encoding="utf-8-sig") as f:
        selawik = f.read()
    lucide = tar.extractfile("package/LICENSE").read().decode()
    with open(os.path.join(ROOT, "Assets", "ui-font-licence.txt"), "w", encoding="utf-8", newline="\n") as f:
        f.write("The menu's letters are baked from Selawik, its icons from Lucide.\n\n==== Selawik\n\n" + selawik.strip() + "\n\n==== Lucide\n\n" + lucide.strip() + "\n")
    print(f"ui.bin: {len(raw) / 1024:.0f} KB, packed {len(packed) / 1024:.0f} KB, {len(icons)} icons")


if __name__ == "__main__":
    main()
