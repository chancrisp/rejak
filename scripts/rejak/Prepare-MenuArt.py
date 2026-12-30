"""Prepare launcher glyphs and HUD elements from the player's own extracted files.

No artwork is distributed with the source. Run once after extracting a game.
"""
import argparse
from compression import zstd
from io import BytesIO
from math import asin, pi, sqrt
from pathlib import Path
from struct import unpack
from PIL import Image,ImageChops,ImageDraw,ImageFilter,ImageOps

ROOT = Path(__file__).resolve().parents[2]
DEST = ROOT/'out/launcher/MenuArt'
SCALE = 3
GLYPH = (24*SCALE,32*SCALE)


def texture_page(path):
    stream = BytesIO(zstd.decompress(path.read_bytes()[8:]))
    def size():
        return unpack('<Q',stream.read(8))[0]
    def string():
        return stream.read(size()).decode()
    stream.read(2)
    string()
    for _ in range(size()):
        width,height,_ = unpack('<HHI',stream.read(8))
        pixels = stream.read(size()*4)
        name,page = string(),string()
        stream.read(1)
        if page not in ('gamefontnew','gamefont','common','Hud','effects',
                        'progress-minimap','level-default-shrub','level-default-minimap'):
            continue
        image = Image.frombytes('RGBA',(width,height),pixels)
        image.putalpha(image.getchannel('A').point(lambda x:min(255,x*2)))
        yield name,image


def glyphs(font,game):
    # Rows of ten cells. The sequels have one additional page row above ASCII.
    variants = [('#fffdea','#91a99e'),('#fff65b','#64aa38'),('#e8fcff','#4fbcf0'),('#fff37b','#df8524')]
    if game==2:
        variants = [('#fffdee','#d2d6c3'),('#feffba','#98df52'),('#deffff','#78d7d9'),('#fff893','#ec9c2d')]
    if game==3:
        variants = [('#fff9d0','#d9c38b'),('#fbffad','#a2c350'),('#fbf3af','#e1c665'),('#fff7a3','#e09725')]
    sheet = Image.new('RGBA',(280*SCALE,288*SCALE*len(variants)))
    shades = [ImageOps.colorize(Image.linear_gradient('L').resize(GLYPH),a,b).convert('RGBA') for a,b in variants]
    for code in range(32,91):
        column,row=(code-16)%10,(code-16)//10
        x,y=column*24,(row+(game!=1))*32
        alpha=font.crop((x,y,x+24,y+32)).getchannel('A')
        if code==32: continue
        if code==37 and game==1:
            alpha=Image.new('L',GLYPH)
            draw=ImageDraw.Draw(alpha)
            draw.line([(11,86),(61,12)],fill=255,width=9)
            draw.ellipse((3,11,34,47),outline=255,width=8)
            draw.ellipse((38,49,69,85),outline=255,width=8)
        elif code in (34,39):
            # The apostrophe cell holds a kana glyph. Take one stroke from the quote.
            alpha=font.crop((8*24,(1+(game!=1))*32,8*24+24,(2+(game!=1))*32)).getchannel('A')
            if code==39:
                alpha.paste(0,(5 if game==1 else 8,0,24,32))
            alpha=alpha.resize(GLYPH,Image.Resampling.LANCZOS)
        else:
            alpha=alpha.resize(GLYPH,Image.Resampling.BICUBIC).filter(ImageFilter.GaussianBlur(1.1))
            alpha=alpha.point(lambda v:max(0,min(255,round((v-103)*2.5+106))))
        # At small sizes the fine emboss and a hard drop shadow keep the text
        # legible against a bright landscape without putting it inside a box.
        out=Image.new('L',(28*SCALE,36*SCALE))
        out.paste(alpha,(SCALE,SCALE))
        shadow=Image.new('RGBA',out.size,(26,10,3,255))
        shadow.putalpha(out.filter(ImageFilter.MaxFilter(5)))
        shadow=ImageChops.offset(shadow,3,5)
        for i,ink in enumerate(shades):
            at=(column*28*SCALE,(row+i*8)*36*SCALE)
            sheet.alpha_composite(shadow,at)
            ink.putalpha(alpha)
            sheet.alpha_composite(ink,(at[0]+SCALE,at[1]+SCALE))
    return sheet


def render_orb(texture):
    # The HUD adds a glow behind a 3D pickup. Use its own wrapping texture
    # instead of enlarging the 16-pixel inventory icon on the pause screen.
    image=Image.new('RGBA',(128,128))
    tex=texture.convert('RGB')
    for j in range(128):
        y=(64-j-.5)/61
        if abs(y)>=1: continue
        r=sqrt(1-y*y)*(.78-.10*y)
        for i in range(128):
            x=(i+.5-64)/61
            if abs(x)>=r: continue
            z=sqrt(max(0,r*r-x*x))
            u=(.62+asin(x/r)/(2*pi))%1
            v=min(.999,max(.0,.5-asin(y)/pi))
            rgb=tex.getpixel((int(u*texture.width),int(v*texture.height)))
            light=.48+.52*max(0,(-.5*x+.34*y+.86*z)*1.46)
            shine=180*max(0,(-.34*x+.5*y+z)*1.1)**16
            rim=45*(1-z/r)**3
            image.putpixel((i,j),tuple(min(255,int(light*c+shine+rim)) for c in rgb)+(255,))
    return image


def prepare(game, dest):
    src=ROOT/f'out/jak{game}/fr3/GAME.fr3'
    atlas=dict(texture_page(src))
    dest.mkdir(parents=True,exist_ok=True)
    glyphs(atlas['ascii.24lo' if game==1 else 'font.24lo'],game).save(dest/'Glyphs.png')
    if game==1:
        names={'Fly':'hud-buzzer','Cell':'hud-powercell','Orbit':'hud-powercell-orbit',
               'Egg':'egg-icon','Halo':'hud-egg','Next':'next','Previous':'previous','Select':'selector',
               'Accept':'headhud-button-01','Return':'headhud-button-04','Other':'headhud-button-02',
               'Extra':'headhud-button-03','Right':'right','Left':'left'}
    else:
        names={'Egg':'hud-orb','Halo':'hud-egg-glow','Select':'hud-npcring-01','Ring':'hud-mapring-01',
               'Next':'hud-screen-uparrow','Previous':'hud-screen-downarrow','Arrow':'hud-screen-lftrt-arrow',
               'Bolt':'loadsave-02','Plate':'loadsave-01','Seam':'loadsave-04','Rim':'loadsave-05',
               'Map':'loadsave-map','Missions':'loadsave-mission','Journal':'loadsave-journal','Back':'loadsave-back',
               'Save':'loadsave-save','Load':'loadsave-load','Settings':'loadsave-game-options','Gem':'hud-skullgem'}
        if game==3:
            names.update({'Post':'loadsave-post','Hinge':'loadsave-metalframe','Top':'loadsave-frametop'})
    for target,key in names.items():
        pic=render_orb(atlas['egg-ndimadman']) if game==1 and target=='Egg' else atlas[key]
        if target in ('Left','Right'):
            pic=pic.crop((0,0,pic.width,448))
        pic.save(dest/(target+'.png'))
    print(f'Jak {game}   {len(names)} pieces and four lettering colours')


if __name__ == '__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('--game',type=int,choices=(1,2,3))
    parser.add_argument('--dest',type=Path,default=DEST)
    args=parser.parse_args()
    for g in ([args.game] if args.game else (1,2,3)):
        if (ROOT/f'out/jak{g}/fr3/GAME.fr3').is_file():
            prepare(g,args.dest/f'jak{g}')
