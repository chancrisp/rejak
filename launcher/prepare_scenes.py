"""Crop three 16:9 in-game captures into the launcher pictures and the README cover."""
from pathlib import Path
from sys import argv
from PIL import Image, ImageDraw, ImageOps

if len(argv) != 4:
    raise SystemExit('Usage: python launcher/prepare_scenes.py FAITHFUL.png REIMAGINED.png MENU.png')
root = Path(__file__).resolve().parents[1]
art = root / 'launcher/Art'
faithful, reimagined, menu = (Image.open(path).convert('RGB') for path in argv[1:])

# Reimagined stays gray until the mode is ready.
reimagined = ImageOps.autocontrast(ImageOps.grayscale(reimagined), cutoff=(1, .2)).point(
    lambda value: round(255 * (value / 255) ** 1.25)).convert('RGB')


def crop(image, x, y, width, size):
    """Cut out a region given as fractions of the capture's width and height."""
    left, top, width = x * image.width, y * image.height, width * image.width
    height = width * size[1] / size[0]
    assert left + width <= image.width + 1 and top + height <= image.height + 1, 'The crop leaves the capture.'
    return image.resize(size, Image.Resampling.LANCZOS, (left, top, min(left + width, image.width), min(top + height, image.height)))


# The launcher shows each mode in a 720 x 675 half. These are twice that size.
crop(faithful, .248, .113, .532, (1440, 1350)).save(art / 'Faithful.jpg', quality=90)
crop(reimagined, .338, 0, .6, (1440, 1350)).save(art / 'Reimagined.jpg', quality=90)
menu.resize((1920, 1080), Image.Resampling.LANCZOS).save(art / 'Menu.jpg', quality=90)

# The cover repeats the launcher's split, with the lettering from the extracted game.
WIDTH, HEIGHT, TOP, BOTTOM = 1800, 600, 958, 842
cover = crop(faithful, .235, .16, .76, (1066, HEIGHT))
cover = ImageOps.expand(cover, (0, 0, WIDTH - cover.width, 0))
half = Image.new('L', cover.size)
ImageDraw.Draw(half).polygon([(TOP, 0), (WIDTH, 0), (WIDTH, HEIGHT), (BOTTOM, HEIGHT)], fill=255)
right = Image.new('RGB', cover.size)
shade = Image.new('L', (1, HEIGHT))
shade.putdata([round(205 * max(0, (y / HEIGHT - .52) / .48) ** .8) for y in range(HEIGHT)])
cover.paste((6, 22, 30), mask=shade.resize(cover.size))
right.paste(crop(reimagined, .095, .02, .86, (1066, HEIGHT)), (WIDTH - 1066, 0))
right.paste((12, 12, 12), mask=shade.resize(cover.size))
cover.paste(right, mask=half)
draw = ImageDraw.Draw(cover)
for width, color in (14, '#471E0C'), (7, '#DA8B40'), (3, '#FEE59D'):
    draw.line([(TOP, -9), (BOTTOM, HEIGHT + 9)], fill=color, width=width)

atlas = Image.open(root / 'out/launcher/scenes/Lettering.png')
unit = atlas.width // 280
advances = [19, 19, 19, 21, 19, 18, 20, 20, 11, 16, 21, 17, 23, 18, 21, 19, 22, 20, 20, 20, 22, 23, 23, 23, 23, 20]


def write(text, center, middle, height, lit=False):
    scale = height / 36
    x = center - sum(12 if c == ' ' else advances[ord(c) - 65] for c in text) * scale * 1.22 / 2
    for c in text:
        if c == ' ':
            x += 12 * scale * 1.22
            continue
        index = ord(c) - 16
        left, top = index % 10 * 28 * unit, (index // 10 + 8 * lit) * 36 * unit
        glyph = atlas.crop((left, top, left + 28 * unit, top + 36 * unit)).resize(
            (round(28 * scale * 1.22), round(height)), Image.Resampling.LANCZOS)
        cover.paste(glyph, (round(x), round(middle - height / 2)), glyph)
        x += advances[ord(c) - 65] * scale * 1.22


write('FAITHFUL', 410, 520, 78, lit=True)
write('REIMAGINED', 1375, 492, 78)
write('COMING SOON', 1375, 556, 42)
logo = Image.open(art / 'ReJak.png')
logo = logo.resize((760, round(760 * logo.height / logo.width)), Image.Resampling.LANCZOS)
cover.paste(logo, ((WIDTH - logo.width) // 2, 34), logo)
cover.save(root / 'docs/img/rejak/cover.png', optimize=True)
