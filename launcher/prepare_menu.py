"""Prepare private menu artwork from this checkout's extracted Jak 1 textures (Python 3.14)."""
from compression import zstd
from io import BytesIO
from pathlib import Path
from struct import unpack

from PIL import Image, ImageOps, ImageChops, ImageDraw, ImageFilter

root = Path(__file__).resolve().parents[1]
out = root / "out/launcher/scenes"
out.mkdir(exist_ok=True, parents=True)

# The start of the Level and Texture records in common/custom_data/TFrag3Data.cpp.
def textures():
    packed = (root / "out/jak1/fr3/GAME.fr3").read_bytes()
    stream = BytesIO(zstd.decompress(packed[8:]))
    def count():
        return unpack("<Q", stream.read(8))[0]
    def name():
        return stream.read(count()).decode()
    stream.read(2)
    name()
    needed = {"ascii.12lo", "ascii.24lo", "left"}
    for _ in range(count()):
        w, h, _ = unpack("<HHI", stream.read(8))
        pixels = stream.read(count() * 4)
        key = name()
        name()
        stream.read(1)
        if key in needed:
            image = Image.frombytes("RGBA", (w, h), pixels)
            image.putalpha(image.getchannel("A").point(lambda x: min(255, x*2)))
            yield key, image
            needed.remove(key)
            if not needed:
                return
    raise ValueError(f"Jak 1 textures missing: {needed}")

assets = dict(textures())
corner = assets["left"].crop((0, 0, 128, 448))
frame = Image.new("RGBA", (1024, 448))
frame.alpha_composite(corner)
frame.alpha_composite(ImageOps.mirror(corner), (896, 0))
frame.save(out / "Corners.png")

# The low page is a 10-column grid of 24x32 glyphs. Each sheet cell is 28x36 of
# those units, leaving room for the shadow, at SCALE pixels per unit.
SCALE = 4
FINE = 16  # Working resolution. Averaged down to SCALE for antialiased edges.
SMOOTH = .45  # Blur, in glyph units, that joins the pixel steps into one contour.
EDGE = .35  # Width of the remaining edge ramp, in glyph units.
font = assets["ascii.24lo"].getchannel("A")

def outline(alpha):
    """Trace the half-coverage contour of an antialiased glyph at SCALE."""
    cell = Image.new("L", (32,40))  # Keep the blur clear of the cell borders.
    cell.paste(alpha, (4,4))
    # Half range, centered on 128, leaves headroom for the corrections below.
    guess = cell.point(lambda v: 64 + v//2)
    for step in range(3):
        big = guess.resize((32*FINE, 40*FINE), Image.Resampling.BICUBIC)
        big = big.filter(ImageFilter.GaussianBlur(SMOOTH*FINE))
        big = big.point(lambda v: round(max(0, min(255, (v-127.5)*4/EDGE + 127.5))))
        if step < 2:
            # Feed back half of what the contour lost, to keep corners and thin gaps.
            error = ImageChops.subtract(cell, big.resize(cell.size, Image.Resampling.BOX), 4, 64)
            guess = ImageChops.add(guess, error, 1, -64)
    return big.crop((4*FINE, 4*FINE, 28*FINE, 36*FINE)).resize(
        (24*SCALE, 32*SCALE), Image.Resampling.BOX)

def percent():
    """% is not present on the low page."""
    alpha = Image.new("L", (24*FINE, 32*FINE))
    pen = ImageDraw.Draw(alpha)
    pen.line([v*FINE for v in (3.5,28.5,20.5,4.5)], fill=255, width=3*FINE)
    for a, b in [(1,4),(13,18)]:
        pen.ellipse([v*FINE for v in (a,b,a+10,b+11)], outline=255, width=3*FINE)
    return alpha.resize((24*SCALE, 32*SCALE), Image.Resampling.BOX)

sheet = Image.new("RGBA", (10*28*SCALE, 16*36*SCALE))
size = (24*SCALE, 32*SCALE)
shadow = Image.new("RGBA", size, (9,5,3,255))
inks = [ImageOps.colorize(Image.linear_gradient("L").resize(size), top, bottom).convert("RGBA")
        for top, bottom in [("#fffbe4","#75877a"),("#fff42a","#25892c")]]
large_glyphs = {}
for row in range(8):
    for col in range(10):
        x, y = col*24, row*32
        alpha = percent() if row*10+col == 21 else outline(font.crop((x, y, x+24, y+32)))
        large_glyphs[chr(16 + row*10 + col)] = alpha
        shadow.putalpha(alpha)
        for variant, ink in enumerate(inks):
            ink.putalpha(alpha)
            left, top = col*28*SCALE, (row+variant*8)*36*SCALE
            sheet.alpha_composite(shadow, (left+3*SCALE, top+3*SCALE))
            sheet.alpha_composite(ink, (left, top))
sheet.save(out / "Lettering.png")


def debug_lettering():
    """Retain the 12x16 debug glyph grid so the game can keep all its normal text commands."""
    small = assets["ascii.12lo"].getchannel("A")
    if small.size != (128, 256):
        raise ValueError("Unexpected Jak 1 debug font dimensions")
    # Use the original punctuation, accents and menu symbols. The 24-pixel
    # page has different symbols and kanji in the lowercase slots.
    mask = small.resize((1024, 2048), Image.Resampling.BICUBIC)
    mask = mask.filter(ImageFilter.GaussianBlur(2.2))
    mask = mask.point(lambda v: max(0, min(255, (v - 98) * 5)))
    # Advances from *font12-table* in engine/gfx/font.gc at 8x coverage.
    # Bitmap bounds alone let shapes such as H, W and two adjacent Ls touch.
    advances = [
        69, 60, 54, 63, 54, 57, 60, 54, 30, 60, 60, 63, 78, 60, 60, 54, 60, 63, 51, 54, 60, 60, 72, 69, 54, 54,
        57, 54, 48, 54, 51, 51, 69, 54, 36, 54, 57, 39, 74, 57, 48, 54, 60, 48, 42, 48, 51, 54, 72, 54, 66, 48,
        66, 45, 66, 66, 66, 66, 66, 72, 72, 60,
    ]
    for ch, advance in zip("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789", advances, strict=True):
        slot = ord(ch) - 16
        x, y = slot % 10 * 12, slot // 10 * 16
        ink = large_glyphs[ch.upper()]
        if not ink.getbbox():
            continue
        # Small capitals preserve the case distinction at the original advances.
        # Leave a half-texel at the edges for bilinear filtering and the shadow.
        width = advance - 10
        height = 81 if ch.islower() else 99
        letter = ink.crop(ink.getbbox()).resize((width, height), Image.Resampling.LANCZOS)
        mask.paste(0, (x*8, y*8, (x+12)*8, (y+16)*8))
        mask.paste(letter, (x*8 + 8, y*8 + 109 - height))
    return mask


debug_lettering().save(out / "DebugLettering.png")
