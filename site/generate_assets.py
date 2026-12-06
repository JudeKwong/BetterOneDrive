from PIL import Image, ImageDraw, ImageFont, ImageFilter
from pathlib import Path
import math

ROOT = Path(__file__).parent
ASSETS = ROOT / "assets"
W, H = 1200, 630

def font(size, bold=False):
    choices = [
        r"C:\Windows\Fonts\msyhbd.ttc" if bold else r"C:\Windows\Fonts\msyh.ttc",
        r"C:\Windows\Fonts\seguisb.ttf" if bold else r"C:\Windows\Fonts\segoeui.ttf",
    ]
    for path in choices:
        if Path(path).exists():
            return ImageFont.truetype(path, size)
    return ImageFont.load_default()

def rounded(draw, box, radius, fill, outline=None, width=1):
    draw.rounded_rectangle(box, radius=radius, fill=fill, outline=outline, width=width)

def gradient(size, top, bottom):
    img = Image.new("RGB", size, top)
    px = img.load()
    for y in range(size[1]):
        t = y / max(1, size[1] - 1)
        color = tuple(int(top[i] * (1-t) + bottom[i] * t) for i in range(3))
        for x in range(size[0]):
            px[x, y] = color
    return img

base = gradient((W, H), (7, 16, 28), (9, 23, 40)).convert("RGBA")
glow = Image.new("RGBA", (W, H), (0, 0, 0, 0))
gd = ImageDraw.Draw(glow)
for r in range(420, 20, -20):
    alpha = max(0, int(2.2 * (420-r) / 420 * 2))
    gd.ellipse((760-r, -260-r, 760+r, -260+r), fill=(46, 125, 235, alpha))
glow = glow.filter(ImageFilter.GaussianBlur(28))
base.alpha_composite(glow)

d = ImageDraw.Draw(base)
rounded(d, (64, 58, 1136, 572), 34, (15, 30, 50, 242), (96, 155, 225, 80), 1)
# Logo tile
rounded(d, (96, 92, 166, 162), 20, (21, 44, 75, 255), (126, 186, 255, 80), 1)
d.line((116, 140, 116, 112), fill=(108, 185, 255, 255), width=5)
d.line((116, 140, 137, 140), fill=(108, 185, 255, 255), width=5)
d.polygon([(105, 135), (116, 148), (127, 135)], fill=(108, 185, 255, 255))
# Header text
d.text((184, 88), "BetterOneDrive", font=font(31, True), fill=(244, 248, 255, 255))
d.text((184, 127), "原生 OneDrive Windows 文件管理器", font=font(16), fill=(142, 167, 197, 255))
# Main title
d.text((96, 218), "更顺手的 OneDrive", font=font(57, True), fill=(245, 249, 255, 255))
d.text((96, 286), "文件管理体验。", font=font(57, True), fill=(143, 191, 255, 255))
d.text((98, 365), "浏览器登录 · 原生文件管理 · 快速预览 · 批量传输", font=font(19), fill=(159, 178, 202, 255))
# Badges
rounded(d, (96, 422, 290, 478), 15, (57, 139, 255, 255))
d.text((126, 438), "Windows x64", font=font(18, True), fill=(6, 19, 38, 255))
rounded(d, (302, 422, 520, 478), 15, (255, 255, 255, 12), (154, 198, 255, 50), 1)
d.text((332, 438), "正式版 1.0.1", font=font(18), fill=(220, 232, 247, 255))
# Mock window
rounded(d, (704, 190, 1064, 482), 22, (10, 23, 39, 255), (164, 203, 255, 65), 1)
rounded(d, (704, 190, 1064, 232), 22, (18, 34, 56, 255))
d.rectangle((704, 215, 1064, 232), fill=(18, 34, 56, 255))
for x, c in [(727, (255,106,97)), (744, (255,194,77)), (761, (78,212,122))]:
    d.ellipse((x-5, 224-5, x+5, 224+5), fill=(*c, 255))
rounded(d, (726, 254, 832, 296), 9, (16, 59, 107, 255))
rounded(d, (726, 318, 832, 338), 5, (20, 49, 83, 255))
rounded(d, (726, 350, 814, 370), 5, (20, 49, 83, 255))
rounded(d, (854, 254, 1030, 264), 5, (68, 105, 141, 255))
rounded(d, (854, 281, 994, 289), 4, (37, 61, 88, 255))
for y in (317, 382):
    rounded(d, (854, y, 1030, y+48), 10, (18, 36, 58, 255))
    rounded(d, (870, y+16, 974 if y == 317 else 994, y+24), 4, (100, 133, 166, 255))
rounded(d, (854, 449, 1030, 457), 4, (25, 52, 79, 255))
rounded(d, (854, 449, 972, 457), 4, (99, 183, 255, 255))
# Footer domain
d.text((96, 530), "betteronedrive.JudeKwong.com", font=font(13), fill=(101, 123, 150, 255))

base.convert("RGB").save(ASSETS / "og-image.png", quality=94)
base.convert("RGB").save(ASSETS / "github-social.png", quality=94)
print(ASSETS / "og-image.png")
print(ASSETS / "github-social.png")