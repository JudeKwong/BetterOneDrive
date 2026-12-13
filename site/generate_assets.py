from PIL import Image, ImageDraw, ImageFont
from pathlib import Path

ROOT = Path(__file__).parent
ASSETS = ROOT / "assets"
W, H = 1200, 630

BG = (245, 245, 247, 255)
SURFACE = (255, 255, 255, 255)
SURFACE_2 = (240, 240, 243, 255)
BORDER = (210, 210, 215, 255)
TEXT = (29, 29, 31, 255)
MUTED = (110, 110, 115, 255)
ACCENT = (0, 113, 227, 255)
ACCENT_SOFT = (238, 245, 255, 255)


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


image = Image.new("RGBA", (W, H), BG)
d = ImageDraw.Draw(image)

# Main card
rounded(d, (48, 56, W - 48, H - 56), 26, SURFACE, BORDER, 1)

# Brand
logo = Image.open(ASSETS / "betteronedrive.png").convert("RGBA")
logo.thumbnail((56, 56), Image.LANCZOS)
image.alpha_composite(logo, (84, 92))
d.text((154, 88), "BetterOneDrive", font=font(30, True), fill=TEXT)
d.text((154, 127), "原生 OneDrive Windows 文件管理器", font=font(16), fill=MUTED)

# Headline
d.text((84, 206), "OneDrive，", font=font(52, True), fill=TEXT)
d.text((84, 272), "用 Windows 方式管理。", font=font(52, True), fill=MUTED)
d.text((86, 360), "浏览器登录 · 原生文件管理 · 快速预览 · 批量传输", font=font(19), fill=MUTED)

# Pills
rounded(d, (84, 434, 336, 488), 14, ACCENT)
d.text((112, 449), "Windows 10 / 11 · x64", font=font(17, True), fill=(255, 255, 255, 255))
rounded(d, (352, 434, 552, 488), 14, SURFACE, BORDER, 1)
d.text((380, 449), "正式版 1.0.6", font=font(17), fill=TEXT)

# Window mock (right)
wx, wy, ww, wh = 664, 190, 452, 352
rounded(d, (wx, wy, wx + ww, wy + wh), 18, SURFACE, BORDER, 1)
rounded(d, (wx, wy, wx + ww, wy + 40), 18, SURFACE_2, BORDER, 1)
d.rectangle((wx, wy + 20, wx + ww, wy + 40), fill=SURFACE_2)
d.text((wx + 16, wy + 12), "BetterOneDrive", font=font(10, True), fill=MUTED)
# Windows-style controls drawn as neutral glyphs
for i, kind in enumerate(("min", "max", "close")):
    cx = wx + ww - 78 + i * 24
    if kind == "min":
        d.line((cx, wy + 22, cx + 10, wy + 22), fill=MUTED, width=1)
    elif kind == "max":
        d.rectangle((cx, wy + 17, cx + 10, wy + 27), outline=MUTED, width=1)
    else:
        d.line((cx, wy + 17, cx + 10, wy + 27), fill=MUTED, width=1)
        d.line((cx + 10, wy + 17, cx, wy + 27), fill=MUTED, width=1)

# Sidebar
rounded(d, (wx, wy + 40, wx + 120, wy + wh), 0, SURFACE_2)
d.rectangle((wx + 119, wy + 40, wx + 120, wy + wh), fill=BORDER)
rounded(d, (wx + 12, wy + 56, wx + 108, wy + 84), 8, ACCENT_SOFT)
d.text((wx + 22, wy + 63), "我的文件", font=font(10, True), fill=ACCENT)
for i, label in enumerate(("回收站", "同步空间", "传输任务")):
    d.text((wx + 22, wy + 97 + i * 28), label, font=font(10), fill=MUTED)
rounded(d, (wx + 12, wy + 242, wx + 108, wy + 278), 8, SURFACE)
d.text((wx + 22, wy + 250), "存储空间", font=font(8), fill=MUTED)
d.text((wx + 22, wy + 262), "38.4 GB / 1 TB", font=font(9, True), fill=TEXT)
rounded(d, (wx + 22, wy + 286, wx + 98, wy + 290), 2, BORDER)

# Main pane
rx = wx + 136
d.text((rx, wy + 56), "我的文件", font=font(12, True), fill=TEXT)
rounded(d, (rx + 62, wy + 52, rx + 208, wy + 78), 7, SURFACE_2, BORDER, 1)
d.text((rx + 72, wy + 58), "搜索文件", font=font(9), fill=MUTED)
rounded(d, (rx + 220, wy + 52, rx + 280, wy + 78), 7, ACCENT)
d.text((rx + 229, wy + 58), "上传", font=font(9, True), fill=(255, 255, 255, 255))
d.text((rx, wy + 94), "我的文件 / 设计资料", font=font(9), fill=MUTED)

rows = (("项目资料", "今天 12:34", "—", "文件夹"),
        ("产品视觉稿.png", "今天 11:08", "8.4 MB", "图片"),
        ("演示视频.mp4", "昨天 20:16", "126 MB", "视频"),
        ("发布说明.docx", "12 月 10 日", "42 KB", "文档"))
y = wy + 122
for i, (name, modified, size, kind) in enumerate(rows):
    if i:
        d.line((rx, y - 6, rx + 292, y - 6), fill=BORDER, width=1)
    rounded(d, (rx, y, rx + 18, y + 18), 5, ACCENT_SOFT)
    d.rectangle((rx + 4, y + 6, rx + 14, y + 13), outline=ACCENT, width=1)
    d.text((rx + 26, y + 3), name, font=font(9, True), fill=TEXT)
    d.text((rx + 148, y + 3), modified, font=font(8), fill=MUTED)
    d.text((rx + 222, y + 3), size, font=font(8), fill=MUTED)
    d.text((rx + 268, y + 3), kind, font=font(8), fill=MUTED)
    y += 34

# Footer domain
d.text((84, 536), "betteronedrive.JudeKwong.com", font=font(13), fill=MUTED)

out = image.convert("RGB")
out.save(ASSETS / "og-image.png", quality=94)
out.save(ASSETS / "github-social.png", quality=94)
print(ASSETS / "og-image.png")
print(ASSETS / "github-social.png")
