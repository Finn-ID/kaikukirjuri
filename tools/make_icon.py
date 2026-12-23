"""Draws Kaikukirjuri's launch icon and saves it as a multi-size .ico file.

Usage: python tools/make_icon.py
Result: src/Kaikukirjuri/Assets/kaikukirjuri.ico (16–256 px) and a preview .png,
        and the logos of the Microsoft Store MSIX package in the folder packaging/Images

Theme: an echo turns into text. A sound source and two echo arcs on the left continue
to the right as three text lines, the last one shorter as at the end of a paragraph.
The base is a Windows 11 rounded square with a deep blue gradient.
"""
from pathlib import Path

from PIL import Image, ImageDraw


def main():
    image = draw_icon(1024)
    output = Path(__file__).resolve().parent.parent / "src" / "Kaikukirjuri" / "Assets" / "kaikukirjuri.ico"
    output.parent.mkdir(parents=True, exist_ok=True)
    image.save(output, sizes=[(s, s) for s in ICON_SIZES])
    image.resize((256, 256), Image.LANCZOS).save(output.with_suffix(".png"))
    print(f"kirjoitettu {output}")
    save_store_logos(image, Path(__file__).resolve().parent.parent / "packaging" / "Images")


def save_store_logos(image, folder):
    """Saves the PNG logos that the MSIX package manifest refers to, in the sizes Windows and the Store expect."""
    folder.mkdir(parents=True, exist_ok=True)
    for name, size in STORE_LOGOS.items():
        image.resize((size, size), Image.LANCZOS).save(folder / name)
    print(f"kirjoitettu {folder}")


def draw_icon(size):
    image = draw_background(size)
    draw = ImageDraw.Draw(image)
    draw_echo_lines(draw, size)
    return image


def draw_background(size):
    """A rounded square whose colour blends from the top left corner to the bottom right corner."""
    gradient = Image.new("RGBA", (size, size))
    top_left, bottom_right = (24, 52, 120, 255), (37, 116, 196, 255)
    pixels = gradient.load()
    for y in range(size):
        for x in range(size):
            t = (x + y) / (2 * (size - 1))
            pixels[x, y] = tuple(round(top_left[i] + (bottom_right[i] - top_left[i]) * t) for i in range(4))
    mask = Image.new("L", (size, size), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, size - 1, size - 1], radius=round(size * 0.22), fill=255)
    background = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    background.paste(gradient, mask=mask)
    return background


def draw_echo_lines(draw, size):
    """On the left a sound source and two fading echo arcs, on the right three lines of text like a paragraph."""
    u = size / 1024
    origin_x, origin_y = 210 * u, 512 * u
    stroke = round(68 * u)
    white = (255, 255, 255, 255)
    draw.ellipse([origin_x - 48 * u, origin_y - 48 * u, origin_x + 48 * u, origin_y + 48 * u], fill=white)
    for radius, alpha in ((135, 230), (235, 150)):
        r = radius * u
        draw.arc([origin_x - r, origin_y - r, origin_x + r, origin_y + r], start=-52, end=52, fill=(255, 255, 255, alpha), width=stroke)
    for y, line_end in ((382, 840), (512, 840), (642, 690)):
        draw.rounded_rectangle([500 * u, (y * u) - stroke / 2, line_end * u, (y * u) + stroke / 2], radius=stroke / 2, fill=white)


ICON_SIZES = (16, 24, 32, 48, 64, 128, 256)
STORE_LOGOS = {
    "StoreLogo.png": 50,
    "Square44x44Logo.png": 44,
    "Square150x150Logo.png": 150,
    **{f"Square44x44Logo.targetsize-{s}_altform-unplated.png": s for s in (16, 24, 32, 48, 256)},
}


if __name__ == "__main__":
    main()
