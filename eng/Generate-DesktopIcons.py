"""Rasterize the transparent E-Detection icons into multi-frame .ico files.

The repository does not ship an SVG rasterizer, so this script draws the same
normalized geometry with Pillow at 4x supersampling and writes PNG-backed ICO
frames.  Run it from the repository root:

    python eng/Generate-DesktopIcons.py

A 1 px light keyline around the dark waveform keeps the transparent icon
readable on a dark Windows taskbar.  The waveform core stays #242427 and the
dot #D13438; there is no white plate.
"""

from __future__ import annotations

import struct
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[1]
ICON_DIR = ROOT / "desktop" / "EDetection.Desktop" / "Assets" / "Icons"
SIZES = (16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 128, 256)
WAVE = ((28, 150), (70, 150), (98, 74), (132, 198), (160, 106), (176, 150), (228, 150))
DOT = (218, 88)
WAVE_COLOR = (36, 36, 39, 255)  # #242427
DOT_COLOR = (209, 52, 56, 255)  # #D13438
OUTLINE_COLOR = (243, 243, 243, 255)  # #F3F3F3, blends into light surfaces


def _scale(value: float, size: int) -> float:
    return value * size / 256.0


def _stroke_width(size: int) -> float:
    # 16/20/24 are optically corrected: a pure 18/256 scale would disappear at
    # 16 px.  The other sizes keep the geometry's proportional weight.
    return {
        16: 1.7,
        20: 1.9,
        24: 2.2,
    }.get(size, max(2.1, _scale(18, size)))


def _dot_radius(size: int) -> float:
    return {
        16: 1.55,
        20: 1.7,
        24: 1.9,
    }.get(size, max(2.0, _scale(13, size)))


def _render(size: int, wave_color: tuple[int, int, int, int], dot_color: tuple[int, int, int, int]) -> Image.Image:
    scale = 4
    canvas = size * scale
    image = Image.new("RGBA", (canvas, canvas), (0, 0, 0, 0))
    draw = ImageDraw.Draw(image)
    points = [(round(_scale(x, canvas)), round(_scale(y, canvas))) for x, y in WAVE]
    width = max(1, round(_stroke_width(size) * scale))
    outline_width = width + max(4, scale)

    def draw_wave(points: list[tuple[int, int]], color: tuple[int, int, int, int], line_width: int) -> None:
        draw.line(points, fill=color, width=line_width, joint="curve")
        radius = line_width / 2.0
        for x, y in (points[0], points[-1]):
            draw.ellipse((x - radius, y - radius, x + radius, y + radius), fill=color)

    draw_wave(points, OUTLINE_COLOR, outline_width)
    draw_wave(points, wave_color, width)

    center_x = _scale(DOT[0], canvas)
    center_y = _scale(DOT[1], canvas)
    dot_radius = max(1.0, _dot_radius(size) * scale)
    draw.ellipse(
        (center_x - dot_radius, center_y - dot_radius, center_x + dot_radius, center_y + dot_radius),
        fill=dot_color,
    )
    return image.resize((size, size), Image.Resampling.LANCZOS)


def _write_ico(path: Path, frames: list[Image.Image]) -> None:
    png_frames = []
    for frame in frames:
        from io import BytesIO

        buffer = BytesIO()
        frame.save(buffer, format="PNG", optimize=True)
        png_frames.append(buffer.getvalue())

    header = struct.pack("<HHH", 0, 1, len(png_frames))
    offset = 6 + 16 * len(png_frames)
    entries = []
    for frame, data in zip(frames, png_frames):
        width = 0 if frame.width >= 256 else frame.width
        height = 0 if frame.height >= 256 else frame.height
        entries.append(
            struct.pack(
                "<BBBBHHII",
                width,
                height,
                0,
                0,
                1,
                32,
                len(data),
                offset,
            )
        )
        offset += len(data)

    path.write_bytes(header + b"".join(entries) + b"".join(png_frames))


def main() -> None:
    ICON_DIR.mkdir(parents=True, exist_ok=True)
    idle = [_render(size, WAVE_COLOR, DOT_COLOR) for size in SIZES]
    running = [_render(size, DOT_COLOR, DOT_COLOR) for size in SIZES]
    _write_ico(ICON_DIR / "app.ico", idle)
    _write_ico(ICON_DIR / "running.ico", running)
    print(f"Wrote {len(SIZES)} frames to app.ico and running.ico")


if __name__ == "__main__":
    main()
