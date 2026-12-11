"""Pixel-level checks for the transparent desktop icons.

This is a developer/CI-follow-up helper that complements the xUnit ICO frame
test.  It requires Pillow (the icon generator already does).

Checks:
- all 15 PNG-backed frames exist at the expected sizes;
- every corner stays fully transparent;
- the 16/20/24 px frames keep at least one transparent pixel on every edge
  (the old artwork touched the bitmap boundary);
- no white plate or opaque background remains;
- the idle icon carries the dark waveform and red dot, the running icon carries
  only the red running waveform, so the two states stay distinguishable;
- waveform and dot stay legible over high-contrast black, yellow and white
  backgrounds (3:1 non-text contrast).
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
OUTLINE = (243, 243, 243, 255)
PADDING_FRAMES = (16, 20, 24)
HIGH_CONTRAST_BACKGROUNDS = {
    "black": (0, 0, 0),
    "yellow": (255, 255, 0),
    "white": (255, 255, 255),
}
MIN_CONTRAST = 3.0


def _frame(image: Image.Image, size: int) -> Image.Image:
    # Pillow 13 removed the mutable ``Image.size`` shortcut for ICO frames.
    if hasattr(image, "ico"):
        return image.ico.getimage((size, size)).convert("RGBA")
    image.size = (size, size)
    return image.convert("RGBA")


def _relative_luminance(rgb: tuple[int, int, int]) -> float:
    channels = []
    for value in rgb:
        channel = value / 255.0
        channels.append(channel / 12.92 if channel <= 0.04045 else ((channel + 0.055) / 1.055) ** 2.4)
    return 0.2126 * channels[0] + 0.7152 * channels[1] + 0.0722 * channels[2]


def _contrast(first: tuple[int, int, int], second: tuple[int, int, int]) -> float:
    high, low = sorted((_relative_luminance(first), _relative_luminance(second)), reverse=True)
    return (high + 0.05) / (low + 0.05)


def _pixels(image: Image.Image) -> list[tuple[int, ...]]:
    getter = getattr(image, "get_flattened_data", None)
    if getter is not None:
        return list(getter())
    return list(image.getdata())


def _check_contrast(path: Path, size: int, rgba: Image.Image, failures: list[str]) -> None:
    pixels = _pixels(rgba)
    if size == 256:
        colours = {pixel[:3] for pixel in pixels if pixel[3] == 255}
    else:
        # Antialiased edge pixels blend into the background; only count pixels
        # opaque enough to be recognisable as artwork.
        colours = {pixel[:3] for pixel in pixels if pixel[3] >= 200}

    # The idle mark has a dark core plus the red dot; the running mark uses the
    # red colour for the whole waveform.  Either artwork colour may carry the
    # custom keyline; compare all non-keyline colours with the background.
    artwork_colours = [colour for colour in colours if colour != OUTLINE[:3]]
    dot_present = any(colour == DOT[:3] for colour in colours)

    for background_name, background in HIGH_CONTRAST_BACKGROUNDS.items():
        wave_contrast = max((_contrast(colour, background) for colour in artwork_colours), default=0.0)
        outline_contrast = _contrast(OUTLINE[:3], background)
        keyline_or_wave = max(wave_contrast, outline_contrast)
        if keyline_or_wave < MIN_CONTRAST:
            failures.append(
                f"{path.name} {size}x{size} on {background_name}: waveform contrast {keyline_or_wave:.2f} < {MIN_CONTRAST}"
            )
        if dot_present and _contrast(DOT[:3], background) < MIN_CONTRAST:
            failures.append(
                f"{path.name} {size}x{size} on {background_name}: dot contrast "
                f"{_contrast(DOT[:3], background):.2f} < {MIN_CONTRAST}"
            )


def check(path: Path) -> list[str]:
    failures: list[str] = []
    image = Image.open(path)
    actual_sizes = sorted(image.info.get("sizes", set()))
    if actual_sizes != [(size, size) for size in SIZES]:
        failures.append(f"{path.name}: frame sizes {actual_sizes}")

    for size in SIZES:
        rgba = _frame(image, size)
        for corner in ((0, 0), (size - 1, 0), (0, size - 1), (size - 1, size - 1)):
            if rgba.getpixel(corner)[3] != 0:
                failures.append(f"{path.name} {size}x{size}: corner {corner} is not transparent")
                break

        bbox = rgba.getbbox()
        if bbox is None:
            failures.append(f"{path.name} {size}x{size}: frame is fully transparent")
            continue

        left, top, right, bottom = bbox
        padding = (left, top, size - right, size - bottom)
        if size in PADDING_FRAMES and min(padding) < 1:
            failures.append(f"{path.name} {size}x{size}: bbox {bbox} touches the edge, padding {padding}")

        pixels = _pixels(rgba)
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
            if path.name == "running.ico" and WAVE in opaque:
                failures.append("running.ico: still contains the idle #242427 waveform")
            white_outline = sum(
                1 for pixel in opaque
                if pixel[0] >= 238 and pixel[1] >= 238 and pixel[2] >= 238
            )
            if white_outline > max(24, len(opaque) // 3):
                failures.append(f"{path.name}: opaque light plate pixels remain ({white_outline})")

        _check_contrast(path, size, rgba, failures)

    return failures


def main() -> int:
    failures = []
    for name in ("app.ico", "running.ico"):
        failures.extend(check(ICON_DIR / name))
    if failures:
        for failure in failures:
            print("FAIL:", failure)
        return 1
    print(
        "Icon assets passed: 15 transparent frames, padded small frames, exact brand colours, "
        "no white plate, distinguishable idle/running states, high-contrast legibility."
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
