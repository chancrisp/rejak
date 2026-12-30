"""Crop three 16:9 captures into launcher backgrounds."""
from pathlib import Path
from sys import argv
from PIL import Image

if len(argv) != 4:
    raise SystemExit('Usage: python launcher/prepare_scenes.py FAITHFUL.png REIMAGINED.png MENU.png')
root = Path(__file__).resolve().parents[1]
art = root / 'launcher/Art'
faithful, reimagined, menu = (Image.open(path).convert('RGB') for path in argv[1:])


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
