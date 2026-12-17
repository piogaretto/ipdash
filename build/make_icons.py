"""Generates the app icon (.ico) and the MSIX logo PNGs. Run: python build/make_icons.py"""
import math, os
from PIL import Image, ImageDraw

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
S = 1024

def icon(size_px=S, pad=0.0):
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    # Diagonal gradient, blue -> cyan
    grad = Image.new("RGBA", (S, S))
    gp = grad.load()
    a, b = (37, 99, 235), (6, 182, 212)
    for y in range(S):
        for x in range(S):
            t = (x + y) / (2 * S)
            gp[x, y] = tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(3)) + (255,)
    m = int(S * pad)
    mask = Image.new("L", (S, S), 0)
    ImageDraw.Draw(mask).rounded_rectangle([m, m, S - m, S - m], radius=int((S - 2 * m) * 0.22), fill=255)
    img.paste(grad, (0, 0), mask)

    d = ImageDraw.Draw(img)
    c = S / 2
    r = (S - 2 * m) * 0.30
    nodes = [(c + r * math.cos(math.radians(ang)), c + r * math.sin(math.radians(ang))) for ang in (-90, 30, 150)]
    w = int((S - 2 * m) * 0.045)
    for nx, ny in nodes:
        d.line([(c, c), (nx, ny)], fill="white", width=w)
    def dot(x, y, rad):
        d.ellipse([x - rad, y - rad, x + rad, y + rad], fill="white")
    dot(c, c, (S - 2 * m) * 0.12)
    for nx, ny in nodes:
        dot(nx, ny, (S - 2 * m) * 0.075)
    # "hole" in the centre node to suggest a server/hub
    hole = (S - 2 * m) * 0.05
    d.ellipse([c - hole, c - hole, c + hole, c + hole], fill=(37, 120, 230, 255))
    return img.resize((size_px, size_px), Image.LANCZOS) if size_px != S else img

base = icon()
app_assets = os.path.join(ROOT, "src", "IpDash.App", "Assets")
os.makedirs(app_assets, exist_ok=True)
base.save(os.path.join(app_assets, "IpDash.ico"), sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
base.resize((256, 256), Image.LANCZOS).save(os.path.join(app_assets, "IpDash.png"))

msix = os.path.join(ROOT, "build", "msix", "Images")
os.makedirs(msix, exist_ok=True)
padded = icon(pad=0.08)
for name, px in [("Square44x44Logo.png", 44), ("Square150x150Logo.png", 150), ("StoreLogo.png", 50),
                 ("Square44x44Logo.targetsize-256.png", 256), ("Square310x310Logo.png", 310)]:
    padded.resize((px, px), Image.LANCZOS).save(os.path.join(msix, name))
wide = Image.new("RGBA", (310, 150), (0, 0, 0, 0))
wide.paste(padded.resize((130, 130), Image.LANCZOS), (90, 10))
wide.save(os.path.join(msix, "Wide310x150Logo.png"))
print("ok")
