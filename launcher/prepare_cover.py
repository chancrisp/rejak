"""Layer captures from the three games into the picture GitHub shows in link previews.

The folder holds a 16:9 capture for each game, jak1.png to jak3.png, and the same captures with everything
but the character transparent, jak1-front.png to jak3-front.png. Those reach out over the next panel.
"""
from pathlib import Path
from sys import argv
from PIL import Image, ImageDraw

if len(argv) != 2:
    raise SystemExit('Usage: python launcher/prepare_cover.py CAPTURES_FOLDER')
root, captures = Path(__file__).resolve().parents[1], Path(argv[1])

# GitHub asks for 1280 x 640 and under 1 MB. This works at twice that size to smooth the edges.
WIDTH, HEIGHT, SCALE, LEAN = 1280, 640, 2, 124
first, second = 470, 884  # Where the dividers meet the top edge.
# Each panel's left and right edges, then the middle, top and height of its crop as fractions of the capture.
panels = (0, first, .549, .012, .985), (first - LEAN, second, .468, 0, .99), (second - LEAN, WIDTH, .511, 0, 1)


def fit(name, left, right, middle, top, height):
    """Scale a capture so that its crop fills the panel, keeping what falls outside it."""
    image = Image.open(captures / name)
    zoom = HEIGHT * SCALE / (height * image.height)
    x, y = (left + right) / 2 * SCALE / zoom - middle * image.width, -top * image.height
    return image.transform((WIDTH * SCALE, HEIGHT * SCALE), Image.Transform.AFFINE, (1 / zoom, 0, -x, 0, 1 / zoom, -y), Image.Resampling.BICUBIC)


cover = Image.new('RGB', (WIDTH * SCALE, HEIGHT * SCALE))
for number, (left, right, *crop) in enumerate(panels, 1):
    corners = (left + LEAN * (left > 0), 0), (right, 0), (right - LEAN * (right < WIDTH), HEIGHT), (left, HEIGHT)
    mask = Image.new('L', cover.size)
    ImageDraw.Draw(mask).polygon([(x * SCALE, y * SCALE) for x, y in corners], fill=255)
    cover.paste(fit(f'jak{number}.png', left, right, *crop), (0, 0), mask)

draw = ImageDraw.Draw(cover)
over = 9 * LEAN / HEIGHT  # Run the dividers past both edges to hide their ends.
for x in first, second:
    for width, color in (12, '#471E0C'), (6, '#DA8B40'), (2, '#FEE59D'):
        draw.line([((x + over) * SCALE, -9 * SCALE), ((x - LEAN - over) * SCALE, (HEIGHT + 9) * SCALE)], fill=color, width=width * SCALE)

for number in 3, 1, 2:  # Dark Jak goes in front of the other two.
    left, right, *crop = panels[number - 1]
    front = fit(f'jak{number}-front.png', left, right, *crop)
    cover.paste(front, (0, 0), front)

logo = Image.open(root / 'launcher/Art/ReJak.png')
logo = logo.resize((560 * SCALE, round(560 * SCALE * logo.height / logo.width)), Image.Resampling.LANCZOS)
cover.paste(logo, ((cover.width - logo.width) // 2, cover.height - logo.height - 12 * SCALE), logo)
cover.resize((WIDTH, HEIGHT), Image.Resampling.LANCZOS).save(root / 'docs/img/rejak/cover.png', optimize=True)
