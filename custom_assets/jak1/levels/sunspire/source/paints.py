"""Tileable paints for the aqueduct. All coordinates are local UVs.

The water is several distinct speeds of pigment over a solid colour wash.
Their names select the scrolling layers in TFragment. Static renderers can
still draw all the geometry and all the paints without a separate effect.
"""
import io
from math import tau

import numpy as np
from PIL import Image


NAMES = {key: "ssp-"+key for key in (
    "lake", "glints", "spill", "lace", "foam", "canal", "glaze", "skyrock", "basalt", "meadow",
    "strata", "flagstone", "shale", "lichen", "deck", "brass", "fret", "boss")}


def sat(x):
    return np.clip(x, 0, 1)


def smooth(x):
    t = sat(x)
    return t*t*(3.-2.*t)


def pigment(lo, hi, amount):
    return np.array(lo)+(np.subtract(hi,lo))*sat(amount)[...,None]


def png(rgb, alpha=1.):
    a = np.broadcast_to(alpha, rgb.shape[:2])*255
    rgba = np.dstack([rgb, a]).round().clip(0,255).astype(np.uint8)
    stream = io.BytesIO()
    Image.fromarray(rgba).save(stream, format="PNG")
    return stream.getvalue()


class Tile:
    def __init__(self, seed, w=256, h=256):
        self.rng = np.random.default_rng(seed)
        v, u = np.mgrid[0:h,0:w]
        self.u, self.v = (u+.5)/w, (v+.5)/h

    def field(self, nx, ny, u=None, v=None):
        """Periodic, differentiable value noise, one independent lattice per octave."""
        u = (self.u if u is None else u)*nx
        v = (self.v if v is None else v)*ny
        x, y = np.floor(u).astype(int), np.floor(v).astype(int)
        fx, fy = smooth(u-x), smooth(v-y)
        x1, y1, x0, y0 = (x+1)%nx, (y+1)%ny, x%nx, y%ny
        grid = self.rng.uniform(-1.,1.,(ny,nx))
        return ((1-fy)*((1-fx)*grid[y0,x0]+fx*grid[y0,x1])+
                fy*((1-fx)*grid[y1,x0]+fx*grid[y1,x1]))

    def fractal(self, nx, ny, u=None, v=None, octaves=4):
        return sum(self.field(nx<<i,ny<<i,u,v)*(.55**i) for i in range(octaves))


def pool(key, seed):
    t = Tile(seed)
    u = t.u + .036*t.fractal(4,6)
    v = t.v + .028*t.fractal(4,5)
    run = t.fractal(6,20,u,v)
    wave = t.field(7,32,u,v)
    small = t.field(18,57,u,v)
    if key=="glints":
        glint = smooth((wave+.21*small-.47)*3.2)*smooth(run+.64)
        return png(pigment((96,198,206),(235,255,252),wave*.74+.35), .72*glint)
    if key=="canal":
        shear = .012*t.fractal(6,5)
        lanes = t.fractal(14,4,t.u+shear,t.v)
        lace = smooth(2.5*(.85*lanes+.32*small-.5))
        return png(pigment((22,93,121),(100,214,217),.43+.34*lanes+.21*wave)+lace[...,None]*62)
    wash = t.fractal(4,6)
    light = .48+.15*wash+.105*run+.052*small
    crest = smooth((wave+.33*run-.66)*3.6)*.39
    return png(pigment((13,83,125),(83,202,195),light)+pigment((0,0,0),(94,66,52),crest))


def curtain(key):
    t = Tile(911 if key=="spill" else 781, 256,512)
    u = t.u+.014*t.fractal(5,4)+.004*t.field(14,7)
    v = t.v+.05*t.fractal(3,4)
    line = t.fractal(19,5,u,v,3)
    fine = t.field(74,13,u,v)
    tint = t.fractal(6,3,u,v)
    if key=="lace":
        lace = smooth(1.8*(line+.5*fine+.17*tint-.36))
        return png(pigment((144,240,237),(253,253,246),.34+line*.61), .9*lace)
    col = pigment((23,108,144),(164,223,218),.57+.14*tint+.23*line+.086*fine)
    return png(col + 43*smooth((line+.3*fine-.69)*2.3)[...,None])


def foam():
    t = Tile(244)
    u = t.u + .045*t.fractal(5,6)
    v = t.v + .033*t.fractal(5,8)
    froth = t.fractal(9,11,u,v,3)
    bubbles = t.field(32,27,u,v)
    f = .5*froth+.22*bubbles
    lace = np.maximum(smooth((f+.29)*1.8), .8*smooth((.19-np.abs(f+.37))*10))
    return png(pigment((107,209,214), (252,254,247), .7+.71*f),lace)


def ochre(key):
    t = Tile(188, 512, 256)
    u = t.u+.018*t.fractal(6,7)
    v = t.v+.08*t.fractal(4,3)+.02*np.cos(tau*u*4)
    drift = t.fractal(4,5,u,v)
    rock = t.fractal(12,11,u,v)
    seam = (v*6+.2*drift)%1.
    strike = np.minimum(np.abs(seam-.34),np.abs(seam-.76))
    lit = .56+.20*drift+.14*rock-.29*smooth(1-strike*16)
    lit += .15*smooth(1-np.abs(strike-.055)*27)
    if key=="skyrock":
        # Only hints of strata in the distance. Broken diagonal facets carry
        # the mountain silhouettes without drawing horizontal contour lines.
        facets = t.fractal(11,4,u+.12*np.sin(tau*v),v,3)
        light = .47+.12*drift+.065*rock+.062*facets+.08*lit
        return png(pigment((117,135,163),(219,209,201),light))
    if key=="basalt":
        return png(pigment((63,59,72),(169,145,117),lit))
    fleck = t.fractal(41,29,u,v,3)
    return pigment((135,92,57),(232,205,148),.57+.16*drift+.15*fleck+.08*rock)


def glaze():
    t = Tile(287,256,64)
    # A strip of cast turquoise glass, copper edges and recessed grooves.
    u,v = t.u,t.v
    light = .57+.1*t.fractal(7,4)+.08*np.cos(4*tau*u)-1.8*(v-.39)**2
    edge = smooth((np.abs(v-.5)-.38)*22)
    ribs = np.abs((u*4)%1-.5)
    rim = np.maximum(edge,smooth((ribs-.467)*56))
    pane = pigment((13,74,89),(65,222,216),light)
    pane += (54*smooth(1-np.abs(v-.245)*14))[...,None]
    frame = pigment((48,33,40),(231,164,83),.42+.3*np.sin(v*24)+.2*np.cos(8*tau*u))
    return png(pane+(frame-pane)*rim[...,None])


def sandstone(key):
    """Soft rock beds with staggered joints and a lit lip on each split."""
    t = Tile(906,512,256)
    u = t.u+.013*t.fractal(6,7)
    v = t.v+.048*t.fractal(5,3)+.014*t.fractal(11,6)
    body = t.fractal(6,7,u,v)
    grit = t.fractal(47,38,u,v,3)
    roll = t.fractal(8,18,u,v)
    if key=="flagstone":
        p = .55+.13*body+.082*grit+.06*roll
        paint = pigment((99,76,64),(215,183,130),p)
        return png(paint+12*smooth((grit-.56)*3)[...,None])
    if key in ("shale","lichen"):
        # Chipped slate on the high walls. Short planes catch sunlight on
        # one side. A narrow, crumbling edge sits under each horizontal bed.
        scar = v + .06*t.fractal(3,4) - .092*np.cos(tau*u)
        ridge = u+.094*np.sin(tau*v)+.021*body
        slabs = t.fractal(8,4,ridge,scar)
        grain = t.fractal(22,7,ridge,scar)
        edge = (scar*3+.13*slabs)%1
        rift = np.abs((ridge*10 + .21*slabs)%1-.5)
        weather = smooth(.32 + .82*grain)
        light = .55+.13*body+.09*roll+.114*slabs+.048*grit+.062*grain
        light -= smooth(1.-rift*10.)*.32*smooth(.56+slabs)
        light -= smooth(1.-np.abs(edge-.66)*9)*weather*.37
        light += smooth(1.-np.abs(edge-.52)*10)*weather*.23
        base = pigment((64,57,76),(213,180,138),light)
        if key=="lichen":
            moss = pigment((45,70,56),(166,165,83),.54+.22*roll+.13*grit)
            brushed = smooth((.7-t.v+.32*grain+.19*body)*1.72)
            base += (moss-base)*brushed[...,None]
        return png(base)
    drift = t.fractal(3,3)
    x,y = (u+.07*np.sin(2*tau*v))*5,(v+.031*drift)*4
    # Weather away most of the horizontal bedding. Stagger short fissures
    # independently in adjacent layers to avoid a regular brick grid.
    row = np.floor(y).astype(int)%4
    x += np.array([.23,.79,.12,.51])[row]
    seams = np.minimum(x%1,1-x%1)
    seam = np.abs(y%1-.5)
    strength = smooth(.65+body*.58)
    cracks = smooth(1.-seams*19)*smooth(1.04-seam*2.4)*strength
    split = smooth(1.-seam*14)*smooth(.42+roll*.84)
    edge = smooth(1.-np.abs(y%1-.60)*15)*smooth(.78+roll*.79)
    value = .49+.16*body+.083*roll+.063*grit-.32*cracks-.29*split+.15*edge
    base = pigment((82,62,64),(233,187,129),value)
    base += (t.fractal(12,38,u,v,2)*4.8)[...,None]
    return png(base+np.array([17.,18.,7.])*smooth((grit-.58)*3)[...,None])


def meadow():
    t = Tile(6632,512,512)
    turf = t.fractal(6,5)
    x = t.u+.012*t.fractal(5,6)+.006*np.sin(t.v*tau*4)
    y = t.v+.010*t.fractal(7,5)
    leaf = t.fractal(47,37,x,y,3)
    ochre = smooth(.33+.42*t.fractal(8,9,x,y,3))
    soil = t.fractal(17,15,x,y)
    value = .53+.14*turf+.093*soil+.092*leaf
    grass = pigment((39,80,40),(136,182,66),value)
    grass += np.array((24,6,-11))*ochre[...,None]
    # Overlapping brush strokes at two scales. Tapered blades have a curved
    # central fold, a warm tip and a little shadow on their downhill side.
    for count,size in ((29,.70),(51,.48)):
        ux,vy=x*count,y*count
        ids=(np.floor(vy).astype(int)%count,np.floor(ux).astype(int)%count)
        def sample():
            return t.rng.random((count,count))[ids]
        cx = (ux%1-.5)+(sample()-.5)*.26
        cy = (vy%1-.5)+(sample()-.5)*.22
        theta = tau*sample()
        long = (cx*np.cos(theta)+cy*np.sin(theta))/.64
        wide = cx*np.sin(theta)-cy*np.cos(theta)
        h = long+.5
        bend = .20*sample()+.11
        blades = np.zeros_like(ux)
        for direction in (-1,0,1):
            radius = (.059+.041*sample())*(1-h*.75)
            gap = abs(wide-bend*(h*h-.14)*direction-.04*np.sin(h*3))
            blades = np.maximum(blades,smooth((radius-gap)*17))
        brush = blades*smooth(h*6)*smooth(6-6*h)*(sample()*.8+.2)*size
        grass += (brush*(h*122.-44.))[...,None]*np.array([1.32,1.,.33])
    return grass


def shore_distance(x, z, line):
    """Signed metres inland from the intersection of the beach and water."""
    inside = np.zeros((z.size,x.size),bool)
    d2 = np.full(inside.shape,4.,np.float32)
    for (cx,cz),(dx,dz) in zip(line,line[1:]+line[:1]):
        ax,az = dx-cx,dz-cz
        if az:
            inside ^= ((cz>z)!=(dz>z)) & (x<cx+ax*(z-cz)/az)
        # Only paint changes within the first two metres of the shore.
        i = np.searchsorted(x[0], [min(cx,dx)-2.,max(cx,dx)+2.])
        j = np.searchsorted(z[:,0], [min(cz,dz)-2.,max(cz,dz)+2.])
        patch = d2[j[0]:j[1],i[0]:i[1]]
        u, v = x[:,i[0]:i[1]]-cx, z[j[0]:j[1]]-cz
        t = sat((u*ax+v*az)/(ax*ax+az*az))
        np.minimum(patch,(u-ax*t)**2+(v-az*t)**2,out=patch)
    return np.where(inside,1.,-1.)*np.sqrt(d2)


def walking_surface(land, grass, sand):
    """Paint the roads into the turf in world space. Adjacent branch strokes
    share one mask, so joins stay round and there is no second depth layer."""
    x0,z0,span = land.mapping
    size = 1024 if span>29 else (512 if span>16 else 256)
    pixels = (np.arange(size,dtype=np.float32)+.5)*(span/size)
    x,z = x0+pixels[None,:],z0+pixels[:,None]
    # Shift each atlas window to keep the small leaf groups off the grid.
    def noise(fx,fz,phase,channel):
        i = ((x*fx-z*fz+phase).astype(np.int32)%512)
        j = ((z*fx+x*fz-phase).astype(np.int32)%512)
        return grass[j,i,channel].astype(np.float32)
    cover = grass[((z*24.8+x*6.2).astype(np.int32)%512),
                  ((x*24.8-z*6.2).astype(np.int32)%512)].astype(np.float32)
    brush = (noise(34.,11.,283,0)-98.)/14.
    grit = (noise(123.,43.,33,1)-136.)/13.
    drift = (noise(18.,-6.,45,0)-98.)/17.
    cover += (grit*4.7)[...,None]
    distance = np.full((size,size),1.67 if land.roads else 4.,np.float32)
    for (cx,cz),(dx,dz),width in land.roads:
        ax,az = dx-cx,dz-cz
        t = sat(((x-cx)*ax+(z-cz)*az)/(ax*ax+az*az))
        dist = np.hypot(x-cx-ax*t,z-cz-az*t)/width
        np.minimum(distance,dist,out=distance)
    distance += .096*brush+.066*grit+.097*drift
    path = smooth((1.08-distance)*1.84)*(.95+grit*.039)
    # Warm highlights at worn edges and darker earth in the small cuts in
    # the turf. A few pale chips of sandstone catch the same light as paving.
    rough = (noise(59.,-25.,6,1)-131.)/19.
    dirt = pigment((92,57,43),(206,158,99),.56+.115*brush+.078*grit+.12*drift)
    dirt += np.array([43,41,32])*smooth((grit+.16*rough-1.17)*3.4)[...,None]
    dirt -= np.array([29,24,19])*smooth((rough-1.08)*2.4)[...,None]
    cut = smooth(1.0-np.abs(distance-.77)*3.7)
    gold = smooth(1.0-np.abs(distance-.98)*5.7)
    rgb = cover+(dirt-cover)*path[...,None]
    rgb += gold[...,None]*np.array((22,10,-6))-cut[...,None]*np.array((21,23,12))
    if land.beach:
        # A dark water stain under the foam, a band of dry ochre, then a
        # ragged lip of roots and scattered chips. This is a single texture
        # across the grass/sand contact, with no transparent overlay.
        dist = shore_distance(x,z,land.waterline)
        edge = dist-.92+.21*drift+.126*brush+.055*grit
        beach = sand[np.floor(z*256/5).astype(int)%256,np.floor(x*512/5).astype(int)%512].copy()
        wet = smooth((.46-dist+.066*brush+.032*grit)*2.7)
        beach -= wet[...,None]*np.array((68,43,14))
        beach += smooth((grit+.34*brush-1.36)*2.8)[...,None]*np.array((54,49,35))
        beach -= smooth((rough+.21*drift-1.17)*2.9)[...,None]*np.array((56,50,29))
        rgb += (beach-rgb)*smooth(.50-2.45*edge)[...,None]
        rgb -= smooth(1.-abs(edge+.14)*4.3)[...,None]*np.array((32,30,15))
        rgb += smooth(1.-abs(edge-.23)*2.9)[...,None]*np.array((24,11,-3))
    # Keep soft, large shadows in vertex light, and paint their dappled
    # contact with the ground here. Only shade texels inside each footprint.
    shade = np.ones((size,size),np.float32)
    for px,pz,rx,rz,c,s,op in land.shade:
        i = np.searchsorted(x[0], [px-rx-rz,px+rx+rz])
        j = np.searchsorted(z[:,0], [pz-rx-rz,pz+rx+rz])
        area = np.s_[j[0]:j[1],i[0]:i[1]]
        dx = x[:,i[0]:i[1]]-px
        dz = z[j[0]:j[1]]-pz
        d2 = ((dx*c+dz*s)/rx)**2+((dz*c-dx*s)/rz)**2
        ruffled = d2 + .058*brush[area]+.037*rough[area]
        shade[area] *= 1-op*smooth((.93-ruffled)*1.35)*.64
    rgb *= 1-(1-np.maximum(.43,shade))[...,None]*np.array((1.,.87,.54))
    return png(np.round(rgb/3.)*3.)


def deck():
    """Seven boards to a course. Grain, bevels, splits and plugs share the
    same bowed coordinates, so a knot never crosses into the next board."""
    t = Tile(490,512,512)
    u = t.u
    v = 7*t.v + .021*t.fractal(4,7) + .007*t.fractal(22,14)
    i = np.floor(v).astype(int)%7
    y = v%1
    warp = t.fractal(3,16,u,v/7)
    knots = np.zeros_like(u)
    for row,cx,cy,r in ((1,.76,.39,.92),(3,.26,.67,.83),(4,.55,.36,.69),(6,.37,.56,1.23)):
        x0,y0 = (u-cx)*9/r, (v-row-cy)/r
        d2 = x0*x0+y0*y0
        warp += 7*y0*np.exp(-d2*15)
        knots += np.exp(-d2*88)+.35*np.exp(-((np.sqrt(d2)-.15)*39)**2)
    b = v+.17*warp
    streak = t.fractal(3,43,u,b/7)
    rough = t.fractal(26,72)
    grain = np.sin(tau*(b*6.0+.19*streak))
    cuts = smooth((streak-.42)*6)*smooth((.16+grain)*2.4)
    color = np.array([.50,.61,.42,.56,.46,.63,.55])[i]
    color += .18*streak + .055*rough + .035*grain - .20*cuts - .47*knots
    color += .10*np.exp(-((u-.47)*2.75)**2) - .21*smooth((abs(u-.5)-.26)*4.6)
    # Faces catch light at one lip. The opposing edge falls into the joint.
    color += .31*smooth(1-abs(y-.098)*26) - .23*smooth((y-.88)*10)
    color -= .50*smooth((abs(y-.5)-.432)*32)
    color += .08*smooth((.17-abs(y-.13))*7)
    rgb = pigment((61,29,24),(226,163,84),color)
    # Worked copper fasteners are countersunk into the two edge stringers.
    x0 = (abs(u-.5)-.273+.003*np.sin(8*i))*6.2
    y0 = y-.48-.09*np.cos(9*i)
    d = np.hypot(x0,y0)
    seal = smooth((.143-d)*32)[...,None]
    metal = pigment((46,29,26),(247,195,118),
                    .35+.39*smooth((.097-d)*34)-1.7*y0-.24*smooth((.045-abs(y0+x0))*47))
    return png(rgb+(metal-rgb)*seal)


def casting(engraved):
    """Rolled brass with an oxidised joint at each end. One version carries
    a running sun-and-step pattern, the other is quiet enough for handrails."""
    t = Tile(165,512,96)
    x,y = t.u,t.v
    s = abs(y-.5)
    wear = t.fractal(9,3)
    relief = t.fractal(37,9)
    c = .48+.095*wear+.087*relief+.08*np.cos((y-.42)*5)
    c -= .16*smooth((s-.19)*10)+.29*smooth((s-.428)*62)
    c += .31*smooth(1-abs(y-.145)*17)+.23*smooth(1-abs(y-.845)*19)
    c -= .19*smooth(1-abs(s-.262)*37)
    c -= .42*smooth((abs(x-.5)-.49)*180)
    c += .26*smooth(1-abs(x-.019)*94)
    rgb = pigment((66,28,24),(245,172,86),c)
    patina = smooth((-.45-wear-.34*relief)*2.2)*smooth((s-.15)*4)
    rgb += (np.array((36,108,92))-rgb)*(.71*patina)[...,None]
    # A stepped reveal wraps a central diamond, staying coarse enough to
    # survive the perspective of a long bridge seen from the running camera.
    dx = abs(x-.5)*5.33
    if engraved:
        glyph = abs(dx*.65+s-.224)
        line = abs(s-.106*(1.0-2*smooth((dx-.9)*24)))
        path = np.minimum(glyph,np.where((dx>.34)&(dx<1.7),line,2.))
        indented = smooth((.068-path+.014*relief)*42)
        rgb += (np.array((69,43,33))-rgb)*indented[...,None]
        inlay = np.maximum(smooth((.028-path)*60),smooth((.131-dx*.65-s)*50))
        jade = pigment((9,75,80),(120,215,188),.62+.2*wear+.22*relief-y*.31)
        rgb += (jade-rgb)*inlay[...,None]
    for cx in (.101,.899):
        d = np.hypot((x-cx)*5.33,s)
        c = .16+.52*smooth((.145-d)*32)-1.84*(y-.5)+.08*relief
        stud = pigment((65,32,26),(255,211,124),c)
        rgb += (stud-rgb)*smooth((.183-d)*38)[...,None]
    return png(rgb)


def boss():
    """A radial casting for caps and the heart of each compass rose."""
    t = Tile(913,256,256)
    x,y = 2*t.u-1,2*t.v-1
    r,a = np.hypot(x,y),np.arctan2(y,x)
    q = np.cos(8*a)
    grain = .064*t.fractal(9,9)+.026*t.fractal(53,55)
    h = .54+grain-.12*y-.065*x-.14*r
    for radius in (.30,.41,.79,.91):
        h -= .28*smooth(1-abs(r-radius)*38)
        h += .22*smooth(1-abs(r-radius+.031)*41)
    rays = abs(r-.59-.147*q)
    h -= .31*smooth((.052-rays)*36)
    h += .24*smooth((.026-abs(r-.645-.147*q))*49)
    h += .14*(r<.32)
    rgb = pigment((63,28,24),(240,156,78),h)
    jade = pigment((14,86,92),(102,209,192),.54+grain-.29*y)
    return png(rgb+(jade-rgb)*np.maximum(smooth((.016-rays)*80),smooth((.249-r)*44))[...,None])


def generate(lands):
    data = {key: pool(key,seed) for key,seed in (("lake",53),("glints",78),("canal",231))}
    data.update({key: curtain(key) for key in ("spill","lace")})
    data.update({key: ochre(key) for key in ("skyrock","basalt")})
    data.update({key: sandstone(key) for key in ("strata","flagstone","shale","lichen")})
    grass = meadow()
    data.update(glaze=glaze(), foam=foam(), meadow=png(grass), deck=deck(),
                brass=casting(False), fret=casting(True), boss=boss())
    images = {NAMES[k]: v for k,v in data.items()}
    sand = ochre("sand")
    for land in lands:
        if land.roads or land.beach:
            images["ssp-"+land.ground_map] = walking_surface(land,grass,sand)
    return images
