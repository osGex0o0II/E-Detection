"""Pixel-level checks for the transparent desktop icons.

This is a developer/CI-follow-up helper that complements the xUnit ICO frame
test.  It requires Pillow (the icon generator already does).
"""

from __future__ import annotations

import sys
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
ICON_DIR = ROOT / "desktop" / "EDetection.Desktop" / "Assets" / "Icons"
SIZES = (16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 128, 256)
WAVE = (36, 36, 39, 255)
DOT = (209, 52, 56, 255)


def check(path: Path) -> list[str]:
    failures: list[str] = []
    image = Image.open(path)
    actual_sizes = sorted(image.info.get("sizes", set()))
    if actual_sizes != [ (size, size) for size in SIZES ]:
        failures.append(f"{path.name}: frame sizes {actual_sizes}")

    for size in SIZES:
        image.size = (size, size)
        rgba = image.convert("RGBA")
        for corner in ((0, 0), (size - 1, 0), (0, size - 1), (size - 1, size - 1)):
            if rgba.getpixel(corner)[3] != 0:
                failures.append(f"{path.name} {size}x{size}: corner {corner} is not transparent")
                break

        pixels = list(rgba.getdata())
        opaque = [pixel for pixel in pixels if pixel[3] == 255]
        if size in (16, 20, 24) and len(opaque) < 12:
            failures.append(f"{path.name} {size}x{size}: optically corrected stroke is too sparse ({len(opaque)} opaque pixels)")
        if size >= 48 and len(opaque) < 20:
            failures.append(f"{path.name} {size}x{size}: too few opaque pixels ({len(opaque)})")

        if size == 256:
            expected_wave = WAVE if path.name == "app.ico" else DOT
            if expected_wave not in opaque:
                failures.append(f"{path.name}: missing waveform core {expected_wave}")
            if path.name == "app.ico" and DOT not in opaque:
                failures.append("app.ico: missing #D13438 dot core")
            white_outline = sum(
                1 for pixel in opaque
                if pixel[0] >= 238 and pixel[1] >= 238 and pixel[2] >= 238
            )
            if white_outline > max(24, len(opaque) // 3):
                failures.append(f"{path.name}: opaque light plate pixels remain ({white_outline})")

    return failures


def main() -> int:
    failures = []
    for name in ("app.ico", "running.ico"):
        failures.extend(check(ICON_DIR / name))
    if failures:
        for failure in failures:
            print("FAIL:", failure)
        return 1
    print("Icon assets passed: 15 transparent frames, exact brand colours, no white plate.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
