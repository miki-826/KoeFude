"""アイコンを描いて Assets/KoeFude.ico を作る。 python tools-dev/make_icon.py"""
import math, sys
from pathlib import Path
from PIL import Image, ImageDraw

def lerp(a, b, t): return tuple(round(x + (y - x) * t) for x, y in zip(a, b))

def draw(size, small):
    n = 1024; im = Image.new("RGBA", (n, n)); d = ImageDraw.Draw(im)
    grad = Image.new("RGB", (n, n)); g = grad.load()
    for y in range(n):
        for x in range(n): g[x, y] = lerp((0x2F, 0x8C, 0xE8), (0x16, 0x2C, 0x6E), min(1, (x * .35 + y) / (n * 1.35)))
    mask = Image.new("L", (n, n)); ImageDraw.Draw(mask).rounded_rectangle((40, 40, 984, 984), 220, fill=255)
    im.paste(grad, (0, 0), mask)
    w = 150 if not small else 175                       # マイク本体の半幅
    top, bottom = (170, 590) if not small else (130, 580)
    d.rounded_rectangle((512 - w, top, 512 + w, bottom), w, fill="white")
    # 受けの弧から軸まで、一筆で描いた線。入りが太く、抜けが細い
    def dab(x, y, r): d.ellipse((x - r, y - r, x + r, y + r), fill="white")
    k = 1.45 if small else 1; cy, R = (470, 268) if not small else (455, 310)
    for i in range(1201):
        t = i / 1200; a = math.pi * (1 - t)              # 左から右へ
        dab(512 + R * math.cos(a), cy + R * math.sin(a), (40 - 20 * t ** 1.5) * k)
    foot = 872 if not small else 900
    for i in range(301): t = i / 300; dab(512, cy + R + (foot - cy - R) * t, (26 if not small else 30) * k)
    if not small: 
        for i in range(601): t = i / 600; dab(372 + 270 * t, foot + 6 * math.sin(math.pi * t), 30 - 16 * t)
    r = 62 if not small else 95                          # 朱の点＝録音中の印
    cx, cy2 = (800, 224) if not small else (830, 200)
    d.ellipse((cx - r, cy2 - r, cx + r, cy2 + r), fill=(0xF2, 0x5C, 0x3A))
    return im.resize((size, size), Image.LANCZOS)

out = Path(__file__).parent.parent / "src/KoeFude.App/Assets"; out.mkdir(exist_ok=True)
big, tiny = draw(1024, False), draw(1024, True)
ims = [(tiny if s <= 32 else big).resize((s, s), Image.LANCZOS) for s in (16, 20, 24, 32, 40, 48, 64, 128, 256)]
ims[-1].save(out / "KoeFude.ico", sizes=[i.size for i in ims], append_images=ims[:-1])
ims[-1].save(out / "KoeFude.png")
if len(sys.argv) > 1:
    sheet = Image.new("RGB", (900, 560), (243, 243, 243)); ImageDraw.Draw(sheet).rectangle((0, 280, 900, 560), fill=(32, 32, 32))
    for row in (0, 280):
        x = 10
        for i in reversed(ims): sheet.paste(i, (x, row + 12), i); x += i.width + 14
        z = ims[0].resize((96, 96), Image.NEAREST); sheet.paste(z, (440, row + 160), z)
        z = ims[3].resize((96, 96), Image.NEAREST); sheet.paste(z, (560, row + 160), z)
    sheet.save(sys.argv[1])
