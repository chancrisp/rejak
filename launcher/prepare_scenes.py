"""Crop local 16:9 Sandover captures for the private launcher background."""
from pathlib import Path
from sys import argv
from PIL import Image, ImageEnhance, ImageOps

if len(argv) != 3:
    raise SystemExit('Usage: python launcher/prepare_scenes.py DAY.png SUNSET.png')
out = Path(__file__).resolve().parents[1] / 'out/launcher/scenes'
out.mkdir(exist_ok=True, parents=True)
for name, src, start, center, saturation in [('Day', argv[1], 0, .88, 1.17),
                                             ('Sunset', argv[2], .146, .445, 1.5)]:
    image = Image.open(src).convert('RGB')
    image = image.crop((0, round(image.height * start), image.width, image.height))
    if name == 'Sunset':
        image.save(out / 'Village.jpg', quality=95)
    image = ImageOps.fit(image, (1160, 1080), centering=(center, .5))
    image = ImageEnhance.Color(image).enhance(saturation)
    if name == 'Sunset':
        image = ImageEnhance.Brightness(image).enhance(1.28)
    image.save(out / (name + '.jpg'), quality=96, subsampling=0)
