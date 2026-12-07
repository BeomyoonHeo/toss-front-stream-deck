#!/usr/bin/env python3
"""TF Deck 앱 아이콘(스티커 팝)을 그려 덱 앱·Mac·Windows 용 파일을 만든다.

    python3 icon/make.py      # Mac 에서. Chrome 과 Pillow 가 필요하다

이 파일의 SVG 가 원본이다. Chrome 으로 PNG 를 그리고, Mac 은 iconutil, Windows 는 Pillow 로 묶는다.
덱 앱은 키 스티커 넷이고, PC 프로그램은 같은 그림에서 화살표가 검은 키를 누른다.
32px 이하는 네 칸만 남긴 그림을 쓴다. 색은 덱 앱 팝 테마(themes.json `pop`)에서 가져왔다.
"""
import math
import os
import subprocess
import tempfile
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
CHROME = os.environ.get("CHROME", "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome")

PLATE = "#FFFBF0"
PINK, YELLOW, MINT, BLUE = "#FF90E8", "#FFC900", "#8CF0C4", "#90A8ED"
PRESSED = "#111111"
SMALL = 32


def rect(x, y, w, h, r, attrs=""):
    return f'<rect x="{x:g}" y="{y:g}" width="{w:g}" height="{h:g}" rx="{r:g}" {attrs}/>'


def sparkle(cx, cy, s, attrs):
    k = s * .14
    return (f'<path d="M{cx} {cy - s} Q{cx + k:g} {cy - k:g} {cx + s} {cy} Q{cx + k:g} {cy + k:g} {cx} {cy + s} '
            f'Q{cx - k:g} {cy + k:g} {cx - s} {cy} Q{cx - k:g} {cy - k:g} {cx} {cy - s}Z" {attrs}/>')


def sticker(cx, cy, turn, fill, pressed=False):
    """흰 테두리 스티커에 붙은 키. 눌린 키는 그림자 자리로 내려앉는다."""
    s, h, d = 236, 118, 16
    o = d if pressed else 0
    return (f'<g transform="rotate({turn} {cx} {cy})">'
            + rect(cx - h - 16 + d, cy - h - 16 + d, s + 32, s + 32, 52, 'fill="#000" fill-opacity=".9"')
            + rect(cx - h - 16 + o, cy - h - 16 + o, s + 32, s + 32, 52, 'fill="#fff" stroke="#000" stroke-width="8"')
            + rect(cx - h + o, cy - h + o, s, s, 38, f'fill="{fill}" stroke="#000" stroke-width="11"')
            + '</g>')


ARROW = "M0 0 L0 300 L72 232 L122 340 L178 314 L128 208 L226 208 Z"
DEFS = ('<filter id="wobble" x="-10%" y="-10%" width="120%" height="120%">'
        '<feTurbulence type="fractalNoise" baseFrequency=".018" numOctaves="2" seed="4" result="n"/>'
        '<feDisplacementMap in="SourceGraphic" in2="n" scale="12"/></filter>'
        '<filter id="lift" x="-40%" y="-40%" width="180%" height="180%">'
        '<feDropShadow dx="0" dy="8" stdDeviation="6" flood-color="#000" flood-opacity=".3"/></filter>'
        '<filter id="drop" x="-20%" y="-20%" width="140%" height="140%">'
        '<feDropShadow dx="0" dy="12" stdDeviation="12" flood-color="#000" flood-opacity=".3"/></filter>'
        '<pattern id="dots" width="30" height="30" patternUnits="userSpaceOnUse" patternTransform="rotate(20)">'
        '<circle cx="15" cy="15" r="5.5" fill="#000" fill-opacity=".08"/></pattern>')
PAPER = f'<rect width="1024" height="1024" fill="{PLATE}"/><rect width="1024" height="1024" fill="url(#dots)"/>'


def stickers(pc):
    """1024 칸 가운데 그림. pc 면 화살표가 검은 키를 누른다."""
    body = ('<g filter="url(#wobble)">'
            + sticker(384, 376, -13, PINK) + sticker(650, 352, 9, MINT) + sticker(392, 650, 7, BLUE)
            + sticker(640, 640, -6, PRESSED, pressed=True)
            + sparkle(782, 528, 62, f'fill="{YELLOW}" stroke="#000" stroke-width="9"')
            + sparkle(250, 226, 34, f'fill="{YELLOW}" stroke="#000" stroke-width="7"')
            + '</g>')
    if pc:
        body += (f'<g transform="translate(640 610) rotate(-8) scale(.7)" filter="url(#lift)">'
                 f'<path d="{ARROW}" fill="#fff" stroke="#000" stroke-width="24" stroke-linejoin="round"/></g>')
    return body


def four():
    """작은 크기용: 기울기·질감 없이 네 칸만. 1024 칸 가운데."""
    s, gap, d = 300, 40, 40
    x0 = 512 - s - gap / 2 - d / 2
    body = ""
    for i, fill in enumerate([PINK, MINT, BLUE, PRESSED]):
        x, y = x0 + (i % 2) * (s + gap), x0 + (i // 2) * (s + gap)
        if i == 3:
            body += rect(x + d, y + d, s, s, 64, f'fill="{fill}" stroke="#000" stroke-width="44"')
        else:
            body += rect(x + d, y + d, s, s, 64, 'fill="#000"') + rect(x, y, s, s, 64, f'fill="{fill}" stroke="#000" stroke-width="44"')
    return body


def scaled(k, inner):
    return f'<g transform="translate(512 512) scale({k}) translate(-512 -512)">{inner}</g>'


def superellipse(half, n=5):
    pts = []
    for i in range(160):
        t = i / 160 * 2 * math.pi
        c, s = math.cos(t), math.sin(t)
        pts.append(f"{512 + half * math.copysign(abs(c) ** (2 / n), c):.1f},{512 + half * math.copysign(abs(s) ** (2 / n), s):.1f}")
    return "M" + "L".join(pts) + "Z"


def android_background(px):
    return PAPER


def android_foreground(px):
    # 108dp 가운데 지름 66dp 원 안에 둔다
    return scaled(.68, stickers(pc=False))


def mac(px):
    # 1024 칸에 824 몸체(macOS 아이콘 격자). 작으면 몸체를 키워 네 칸만 그린다
    if px <= SMALL:
        body = superellipse(470)
        inner = f'<rect width="1024" height="1024" fill="{PLATE}"/>' + scaled(.86, four())
        edge = 'stroke="#000" stroke-opacity=".55" stroke-width="28"'
    else:
        body = superellipse(412)
        inner = PAPER + scaled(.9, stickers(pc=True))
        edge = 'stroke="#000" stroke-opacity=".12" stroke-width="4"'
    return (f'<clipPath id="body"><path d="{body}"/></clipPath>'
            f'<path d="{body}" fill="#000" filter="url(#drop)"/>'
            f'<g clip-path="url(#body)">{inner}</g><path d="{body}" fill="none" {edge}/>')


def windows(px):
    # Windows 는 모양을 씌우지 않는다. 둥근 판에 그린다
    if px <= SMALL:
        plate, inner, edge = rect(16, 16, 992, 992, 200), f'<rect width="1024" height="1024" fill="{PLATE}"/>' + scaled(.9, four()), 48
    else:
        plate, inner, edge = rect(40, 40, 944, 944, 180), PAPER + scaled(1.1, stickers(pc=True)), 12
    return (f'<clipPath id="plate">{plate}</clipPath><g clip-path="url(#plate)">{inner}</g>'
            + plate.replace("/>", f' fill="none" stroke="#000" stroke-opacity=".85" stroke-width="{edge}"/>'))


def render(draw, px, out):
    """draw(px) 의 SVG 를 px×px PNG 로 그린다.

    Chrome 은 흔들린 테두리(feDisplacementMap)를 계단지게 그려서, 크게 그린 뒤 줄인다.
    """
    big = px * (4 if px <= 512 else 2)
    svg = (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1024 1024" width="{big}" height="{big}">'
           f'<defs>{DEFS}</defs>{draw(px)}</svg>')
    with tempfile.TemporaryDirectory() as tmp:
        page, shot = Path(tmp, "icon.html"), Path(tmp, "shot.png")
        page.write_text(f"<!doctype html><style>html,body{{margin:0;background:transparent}}svg{{display:block}}</style>{svg}",
                        encoding="utf-8")
        side = max(big, 256)  # 창이 너무 작으면 Chrome 이 키운다
        subprocess.run([CHROME, "--headless=new", "--disable-gpu", "--hide-scrollbars", "--force-device-scale-factor=1",
                        "--default-background-color=00000000", f"--window-size={side},{side}", f"--screenshot={shot}",
                        page.as_uri()], check=True, capture_output=True)
        Image.open(shot).crop((0, 0, big, big)).resize((px, px), Image.LANCZOS).save(out)


def main():
    res = ROOT / "kiosk/app/src/main/res"
    for name, k in {"mdpi": 1, "hdpi": 1.5, "xhdpi": 2, "xxhdpi": 3, "xxxhdpi": 4}.items():
        folder = res / f"mipmap-{name}"
        folder.mkdir(exist_ok=True)
        render(android_background, int(108 * k), folder / "ic_launcher_background.png")
        render(android_foreground, int(108 * k), folder / "ic_launcher_foreground.png")

    with tempfile.TemporaryDirectory() as tmp:
        iconset = Path(tmp, "AppIcon.iconset")
        iconset.mkdir()
        for name, px in {"16x16": 16, "16x16@2x": 32, "32x32": 32, "32x32@2x": 64, "128x128": 128, "128x128@2x": 256,
                         "256x256": 256, "256x256@2x": 512, "512x512": 512, "512x512@2x": 1024}.items():
            render(mac, px, iconset / f"icon_{name}.png")
        subprocess.run(["iconutil", "-c", "icns", str(iconset), "-o", str(ROOT / "macos/Bundle/AppIcon.icns")], check=True)

        sizes = [16, 20, 24, 32, 40, 48, 64, 256]
        for px in sizes:
            render(windows, px, Path(tmp, f"win{px}.png"))
        images = [Image.open(Path(tmp, f"win{px}.png")) for px in sizes]
        # 알림 영역 아이콘은 LoadImage 로 이 파일의 작은 그림을 꺼내 쓴다. 그 경로가 확실하게 BMP 로 묶는다
        images[-1].save(ROOT / "windows/TFDeck.ico", format="ICO", sizes=[(px, px) for px in sizes],
                        append_images=images[:-1], bitmap_format="bmp")
    print("만들었습니다: 덱 앱 mipmap, macos/Bundle/AppIcon.icns, windows/TFDeck.ico")


if __name__ == "__main__":
    main()
