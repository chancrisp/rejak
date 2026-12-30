"""The walkable layout. All points on the plan are (east, south), in metres."""
from math import atan2, cos, hypot, pi, sin, tau
from random import Random
from typing import NamedTuple

from garden import Shelf, basin, boulder, flowers, stem, tree
from masonry import (BRASS, JADE, TILE, band, beam, bollard, cascade, compass, drum,
                     flat_poly, gateway, medallion, observatory, pedestal, shade, span)
from mesh import COPPER, GRASS, STONE, UP, add, circle, mix, mul, norm, pairs, sub, xyz


class Spring(NamedTuple):
    seat: tuple[float, float, float]
    rise: float
    bank: str
    radius: float
    toward: tuple[float, float]


class Lift(NamedTuple):
    slot: int
    name: str
    start: tuple[float, float, float]
    top: float
    drift: tuple[float, float]
    seconds: float


# A level bridge, a two-part ascent, an upper return and a route below the falls.
BRIDGE_A, BRIDGE_B = (-29., 8.), (3., -8.5)
START = (-38.5, 42.1, 18.5)
GATE = (-46., 27.)
WELLS = [("arrival",-38.3,5.55), ("east",21.,-21.)]
DIAL = (50., -79.)
DISCS = [(13.,42.62,-36.),(16.6,43.32,-42.35),
         (24.35,44.64,-61.35),(30.95,45.40,-64.)]
# First landing holds its line. The next glides across it. A fixed centre
# orb marks a target inside the landing area at both extremes of travel.
DRIFT = [(0.,0.),(.61,.18),(0.,0.),(.22,.83)]
# Keep the first two IDs and append the outer rescue docks after the last
# collectible. Disembark beside the missed jump, clear of its landing.
LIFTS = [
    Lift(10, "mid-lift", (1.65,33.42,-29.9),42.14,(1.1,.55),1.84),
    Lift(11, "pool-lift", (32.,33.2,-56.8),46.06,(.52,-.22),2.30),
    Lift(105,"islet-lift", (29.65,33.1,3.35),42.46,(.20,-.77),1.92),
    Lift(106,"race-lift", (26.55,33.12,-88.4),51.48,(.62,.74),2.97),
    Lift(107,"gate-lift", (-48.85,33.13,38.8),42.14,(.08,-.73),1.88),
    Lift(108,"temple-lift", (73.90,33.12,-76.82),46.1,(-.65,.07),2.34),
]
SPRINGS = [Spring((-48.,42.14,-3.),15.8,"arrival",3.21,(0,-1)),
           Spring((-19.6,33.12,10.),13.1,"spring",2.84,(-1,0))]
ARENAS = [("east",12.,42.,-14.,4.7), ("mid",-10.,33.32,-26.,3.65),
          ("aq",1.,53.,-73.,3.85), ("sanc",45.,46.,-63.,4.15)]
CROWN = [((-40., -40.), 5.72), ((-24., -58.), 6.22),
         ((1., -73.), 9.4), ((22., -79.), 5.31)]
SPRING_POOL = (-18., 11.)
VAULT = (-24., -50.35)
# A lower trail curls around the exposed strata of the western cliff.
# Each rise can be climbed in one double jump. A missed jump ends in water.
STAIR = [(-36.42,49.10,-25.3,2.88),(-36.22,45.25,-31.72,2.78),
         (-30.16,41.26,-34.14,2.94),(-25.60,37.27,-29.51,2.68)]
CHUTE = ((-44.15,-13.12),(-41.08,-1.23))


def shelves(w):
    # No coplanar patchwork. Each named terrace has one closed perimeter.
    lands = {
        "arrival": Shelf(w, "arrival",(-44,12),42.1,
            [(-64,11),(-58,-4),(-50,-8),(-39,-8),(-28,-3),(-25.7,4),(-25,15),
             (-29,26),(-42,35),(-55,32),(-63,23)], seed=101),
        "east": Shelf(w, "east",(16,-15),42.,
            [(0,-3),(-1,-16),(5.34,-27.38),(10,-31),(19,-31),(32,-28),
             (36,-20),(34,-12),(27,-3),(18,1),(7,1)], seed=111),
        "rest": Shelf(w, "rest",(17,-52.8),44.,
            [(8,-51),(12,-47),(19,-46.45),(24.2,-50),(23.7,-56.7),(18,-59),(10,-57)], seed=121),
        "sundial": Shelf(w, "sundial",(50,-72),46.,
            [(35.65,-67),(34.8,-61),(39,-55),(55,-54),(67,-60),(69,-72),(64,-87),
             (52,-95),(41,-93),(34.8,-86),(34.8,-73)], seed=131),
        "head": Shelf(w, "head",(-49,-21),53.,
            [(-60,-25),(-56,-15),(-50,-11.5),(-43,-12.4),(-40.6,-18),(-39.15,-25),
             (-46,-30),(-55,-31)], seed=141),
        "garden": Shelf(w, "garden",(-10,-25),33.32,
            [(-22,-26),(-19,-33),(-12,-36),(-6,-35),(-2,-31),(-1.9,-19),
             (-8,-14),(-16,-15),(-21,-20)], beach=True, seed=151),
        "spring": Shelf(w, "spring",SPRING_POOL,33.08,
            [(-24,11),(-22,5),(-16,4.92),(-11,8),(-12,15),(-17,18),(-23,16)],
            beach=True, seed=161),
        "falls": Shelf(w, "falls",(-33.45,-25),33.2,
            [(-38.95,-23),(-38.6,-31),(-31,-32),(-27,-26),(-28,-20),(-34,-17),(-38.5,-18)],
            beach=True, seed=171),
        "orchard": Shelf(w, "orchard",(30,-45),33.1,
            [(24.5,-47),(27,-51.4),(36,-52),(41,-46),(38,-40),(31,-38),(26,-40)],
            beach=True, seed=181)
    }
    lands["arrival"].road([GATE, (-39,18),(-35,12),BRIDGE_A])
    lands["arrival"].road([(-38,15),(-42,7),(-48,-3)],1.58)
    lands["east"].road([BRIDGE_B,(9,-11.8),(14,-16),(14,-24),(13.4,-30.5)])
    lands["east"].road([(15,-14),(22,-12),(29,-8.6)],1.58)
    lands["rest"].road([(16,-48),(17,-52),(21,-56.5)],1.6)
    lands["sundial"].road([(36,-64.5),(44,-63),(47,-69),(49,-74)])
    lands["sundial"].road([(48,-63),(55,-65),(60.3,-70.44),(61,-74)],1.6)
    lands["head"].road([CHUTE[0],(-48,-20),(-44,-24),(-39.62,-24.68)])
    lands["garden"].road([(-4,-25),(-10,-26),(-13,-32)],1.72)
    return lands


def crossing(w, lands):
    cross = span(w, BRIDGE_A, BRIDGE_B, 42.19, 42.09, timber=True, crown=1.4)
    gateway(w, GATE, 42.1)
    for land,x,z in WELLS:
        y = 42.1 if land=="arrival" else 42.
        drum(w,(x,z),[(y-.13,1.89),(y+.07,1.79,"seam"),(y+.11,1.62,"trim")],
             n=24,cap="bronze",cap_color=(92,105,132))
        for r1,r2,mat,col in ((1.18,1.58,"valve",BRASS),(.89,1.14,"glaze",JADE),
                              (.69,.83,"trim",TILE),(.22,.64,"glaze",(134,186,190))):
            band(w,(x,z),y+.132,r1,r2,mat,col,n=24)
        w.shadow((x,y,z),(2.55,2.4),.64)
    for p in ((9.35,-28.1),(17.8,-28.55)):
        bollard(w, p, 42., .93, True)
    # A small branch that can be seen from the entrance. The exposed edges
    # of both stepping stones lead back to open water if the jump is missed.
    pedestal(w, (31.92,-4.55),43.03,2.45)
    pedestal(w, (37.8,-.1),44.26,3.47)
    for lift in LIFTS:
        x,y,z = lift.start
        w.platforms.append((lift.start,lift.top,2.65,lift.drift))
        # The circular dock seals the space under the descending platform.
        # Its submerged footing and dark seat remain when the lift leaves.
        drum(w,(x,z),[(24.9,2.54),(31.79,2.54,"basalt"), (32.1,2.64,"seam"),
                      (y-.58,2.58,"glaze"), (y-.25,2.47,"trim")],
             cap="bronze",cap_color=(93,99,112),surface=COPPER,n=16,noedge=True,contour=(2,))
        band(w,(x,z),y-.224,1.45,1.69,"glaze",JADE,n=16)
        band(w,(x,z),y-.228,1.7,2.19,"valve",BRASS,n=16)
    for (x, y, z), drift in zip(DISCS, DRIFT, strict=True):
        # The unmounted discs expose the whole lower casting. Reserve its
        # depth as well as the bob and travel at both ends of the swing.
        w.platforms.append(((x,y-.26-1.7,z),y+.26,2.65+hypot(*drift),(0.,0.)))
    for (x,y,z),rise,bank,outer,d in SPRINGS:
        w.platforms.append(((x,y,z), y+rise, 2.65,(0.,0.)))
        # Fit the outer casting to the level part of each bank. The same
        # moving glyph sits in both recesses, including on the smaller beach.
        land = lands[bank]
        for p in circle((x,z),outer+.032,64):
            if not land.contains(p) or abs(y-land.height(p)) > .10:
                raise ValueError(f"Launch rim leaves the bank at {p}")
        drum(w,(x,z),[(y-.16,outer+.032),(y-.02,outer+.01,"bronze")],
             n=32,rot=0,cap="bronze",cap_color=(82,91,109))
        band(w,(x,z),y+.006,1.79,1.93,"glaze",JADE,n=32)
        middle = (1.93+outer)*.5
        band(w,(x,z),y+.006,1.98,middle-.05,"valve",BRASS,n=32)
        band(w,(x,z),y+.006,middle+.02,outer-.13,"fret",BRASS,n=32)
        band(w,(x,z),y+.008,outer-.11,outer,"glaze",JADE,n=32)
        # Cast the launch direction into the ring. Free-standing marks on
        # the far side of the beach used to hang in the air above the water.
        side = (-d[1], d[0])
        for j in (middle-.135,middle+.245):
            for s in (-1,1):
                pts = [add((x,z),add(mul(d,j+b),mul(side,s*a)))
                       for a,b in ((0.,0.),(.77,-.29),(.77,-.09),(0.,.20))]
                assert all(hypot(*sub(p,(x,z))) < outer for p in pts)
                w.face("glaze",[xyz(p,y+.031) for p in pts],rgb=(161,190,169),aim=UP)
    for name,x,y,z,radius in ARENAS:
        w.arenas.append((name,(x,y,z),radius))
    return cross


def terrace(w, point, y, radius, uphill):
    """A basalt foot, layers of eroded sandstone, then a small grassy cap."""
    rng = Random(round(100*y))
    n = 11
    rot = rng.random()
    offset = [rng.uniform(.91,1.036) for i in range(n)]
    record = [(24.75,.86),(31.7,.95),(32.6,1.)]
    if y>39:
        record += [(33.+(y-35.0)*t,k) for t,k in ((.26,.89),(.55,.78),(.64,.89))]
    record += [(y-1.51,.86),(y-.72,1.),(y-.29,1.02),(y,1.)]
    low = None
    for h,s in record:
        high = []
        for i,p in enumerate(circle(point,radius*s,n,rot)):
            f = 0 if h==y else (-.12 if h==y-.29 else rng.uniform(-.23,.14))
            high.append(xyz(mix(point,p,offset[i]),h+f))
        if low:
            for i,(a,b) in enumerate(pairs(low)):
                j=(i+1)%n
                pts=(a,b,high[j],high[i])
                normal=norm((b[2]-a[2],0,a[0]-b[0]))
                tex = "basalt" if h<33. else ("rim" if h==y else "strata")
                colors=shade(normal,(121,142,155),rng.uniform(.9,1.1))
                if tex=="rim":
                    uv=[(0,.92),(.64,.92),(.64,.047),(0,.047)]
                    colors=shade(normal,(136,151,132))
                else:
                    uv=[(u*3/n,-p[1]/4.9) for u,p in zip((i,i+1,i+1,i),pts)]
                w.face("strata" if tex=="rim" else tex,pts,uv,colors,aim=normal,
                       surface=STONE,noedge=h!=y)
                if tex=="rim":
                    # Fold grass over the rock. Join the upper edge to the
                    # landing and vary how far the blades hang down the face.
                    length = .38+.24*cos(4*i+rot)
                    edge = [add(add(p,mul(normal,.068)),(0,-length,0)) for p in pts[:2]]
                    edge += [add(add(p,mul(normal,.012)),(0,.034,0)) for p in pts[2:]]
                    w.face("rim",edge,uv,colors,aim=normal)
        low=high
    # Differentiate the stepping trail from the mechanical disks. Broken
    # castings, partly reclaimed by turf, point back up towards the race.
    flat_poly(w,low,"meadow",(129,148,119),scale=5.8,surface=GRASS)
    heading = atan2(uphill[1]-point[1], uphill[0]-point[0])
    def polar(angle, r, lift):
        return xyz(add(point, mul((cos(angle),sin(angle)),r*radius)),y+lift)
    for i in range(7):
        if i and rng.random()<.28:
            continue
        mid = heading+tau*i/7
        arc = .408 if i==0 else rng.uniform(.23,.42)
        inner = rng.uniform(.545,.628)
        outer = inner+rng.uniform(.114,.181)
        for j in range(4):
            a, b = mid+arc*(.5*j-1), mid+arc*(.5*j-.5)
            uv = [(j/4,0),((j+1)/4,0),((j+1)/4,1),(j/4,1)]
            for left,right,mat,tint in ((inner,outer,"fret",(128,137,108)),
                                        (inner-.047,inner-.013,"glaze",JADE)):
                w.face(mat,[polar(t,r,.028) for t,r in ((a,right),(b,right),(b,left),(a,left))],
                       uv,tint,aim=UP)
    for scale, lift, mat, tint in ((1.,.036,"brass",BRASS),(.71,.057,"glaze",JADE)):
        pts = [polar(heading+u*scale,.34+v*scale,lift)
               for u,v in ((0,.137),(.33,-.029),(0,-.129),(-.33,-.029))]
        w.face(mat,pts,rgb=tint,aim=UP)
    # Root the small patches on the outermost lip, clear of the jump line.
    for i in rng.sample(range(n),4):
        a,b = low[i],low[(i+1)%n]
        tangent = norm(sub(b,a))
        outward = (tangent[2],0.,-tangent[0])
        angle = atan2(tangent[2],tangent[0])
        for k in range(2):
            foot = mix(a,b,.29+.38*k)
            edge = add(add(foot,mul(outward,.112+.045*k)),(0,-.047,0))
            stem(w,edge,"ivy",rng.uniform(.83,1.96),rng.uniform(.53,1.),angle,
                 shade(outward,(141,161,128)),hanging=True,lean=(outward[0]*.11,outward[2]*.11))
            tuft = add(sub(foot,mul(outward,.104)),(0,-.066,0))
            h = rng.uniform(.23,.48)
            stem(w,tuft,"fern" if k else "wheat",h,h*1.17,angle,(129,148,108))
    w.solid("western ledge",xyz(point,24.75),radius*1.07,y-24.75)
    w.shadow(xyz(point,33.2),(radius*1.5,radius*1.4),.52)


def aqueduct(w):
    # At each bend, wide circular foundations separate the spans. The floor
    # of the aqueduct sits a few centimetres above the castings at each join.
    for p,r in CROWN:
        pedestal(w, p, 53., r)
    # The last reach of the race slopes down to a catch basin, leaving the
    # western launch plate clear on the other side of the channel.
    span(w,*CHUTE,53.31,46.51,crown=.22,arch=False,chute=True)
    drum(w,CHUTE[1],[(41.91,2.88),(42.48,3.07,"seam"),(42.82,2.82,"trim"),
                     (45.34,2.51,"wall",TILE),(45.94,2.88,"pillar"),
                     (46.13,3.04,"glaze",JADE),(46.43,3.10,"seam")],
         n=16,surface=COPPER,contour=(1,2,3,5),reserve=True)
    compass(w,CHUTE[1],46.43,3.03)
    w.shadow(xyz(CHUTE[1],42.1),(4.81,4.28),.60)
    uphill = (-40.55,-24.2)
    for x,h,z,r in STAIR:
        terrace(w,(x,z),h,r,uphill)
        uphill = (x,z)
    a = (-46.,-24.5)
    b,r = CROWN[0]
    unit = norm(sub(b,a))
    span(w,a,add(b,mul(unit,-r+1.98)),53.09,53.09)
    # The old middle section has fallen away. One capped pier remains.
    pedestal(w, (-32.,-49.),52.65,3.10)
    for (a,ra),(b,rb) in zip(CROWN[1:],CROWN[2:]):
        delta = norm(sub(b,a))
        start = add(a,mul(delta,ra-1.74))
        end = add(b,mul(delta,-rb+1.74))
        span(w,start,end,53.09,53.09, crown=.32)
    pedestal(w,(30.,-80.55),51.48,3.36)
    # Two lip heights turn the west face of the temple into a climbable exit.
    towards = (30.,-80.55)
    for p,h,r in (((37.83,-81.75),49.88,3.34), ((39.35,-76.),47.96,2.86)):
        drum(w,p,[(45.8,r), (h-.91,r,"wall"),(h-.66,r,"brass"),(h-.46,r,"teal",JADE),
                  (h,r,"fret")], n=16, surface=COPPER, reserve=True)
        band(w,p,h+.026,r-.66,r-.15,"brass",BRASS,n=32,repeats=7)
        band(w,p,h+.028,r-.78,r-.68,"glaze",JADE,n=32)
        medallion(w,p,h+.026,r*.275,20,TILE)
        d = norm(sub(towards,p))
        side = (-d[1],d[0])
        for sign in (-1,1):
            points = [xyz(add(add(p,mul(d,r*u)),mul(side,r*v*sign)),h+.031)
                      for u,v in ((.61,0),(.40,.24),(.30,.24),(.45,0))]
            w.face("glaze",points,rgb=JADE,aim=UP)
        towards = p
        w.shadow(xyz(p,46),(r+1.8,r+1.8),.48)
    falls = []
    for i, (index, heading, width, length) in enumerate((
            (1,(.63,.80),6.45,3.35), (2,(.07,1.),7.,3.45), (0,(-.22,1.),4.5,2.1))):
        p,r = CROWN[index]
        unit = norm(heading)
        edge = add(p, mul(unit, r+.76))
        axis = (-unit[1],unit[0])
        # Two stone jaws extend past the supporting pier. The curtain starts
        # outside the collision surface, leaving room beneath the spillway.
        a = add(p,mul(unit,r-1.82))
        for sign in (-1,1):
            o = mul(axis,sign*(width*.5+.31))
            start = sub(add(a,o),mul(unit,.14))
            end = add(add(edge,o),mul(unit,.15))
            beam(w,xyz(start,52.60),xyz(end,52.60),.48,"pillar",BRASS,
                 n=8,closed=True,surface=COPPER)
        # Continuous underside and collision underneath the lip.
        left, right = mul(axis,-width*.52), mul(axis,width*.52)
        contour = [add(a,left), add(a,right), add(edge,right), add(edge,left)]
        for y,mat,dr in ((52.91,"pool",UP),(52.31,"bronze",(0,-1,0))):
            w.face(mat,[xyz(v,y) for v in contour],
                   rgb=(37,91,105) if y>52.8 else (69,72,91),aim=dr,surface=COPPER)
        for j,k,d in ((0,3,left),(1,2,right),(2,3,unit),(0,1,mul(unit,-1))):
            w.face("seam",[xyz(contour[m],h) for m,h in ((j,52.31),(k,52.31),(k,52.91),(j,52.91))],
                   rgb=BRASS,aim=xyz(d,0),surface=COPPER)
        falls.append(cascade(w,edge,52.94,unit,width,length))
    # A stepping line to the sheltered cell just behind the western spill.
    for p,y,r in (((-15.4,-38.42),34.34,2.82),((-20.7,-43.38),35.78,2.64),(VAULT,37.21,3.48)):
        pedestal(w,p,y,r)
    observatory(w, DIAL, 46.)
    return falls


def groves(w, lands):
    # Planting follows shelter, paths and sight lines. The large crowns frame
    # corners from outside the walking and enemy areas.
    seed = 103
    for name, trees in {
        "arrival":[(-55,19,14,"spruce"),(-50.8,11.7,11.7,"gold"),(-58,6,14,"spruce"),
                   (-56.1,3,9,"spruce"),(-32.8,24.4,12.6,"red"),(-30.28,22.06,8.72,"spruce"),
                   (-55.2,26.52,12.8,"spruce"),(-41.3,31.7,8.4,"spruce"),(-32.1,-.44,9.8,"gold")],
        "east":[(7.48,-20.32,3.7,"spruce"),(4.65,-18.,9.3,"gold"),(8.86,-2.8,9.66,"spruce"),
                (21.4,-2.38,10.45,"red"),(29.22,-15.2,13,"spruce"),(32,-18,9.8,"spruce"),
                (30.5,-24,12.8,"gold"),(25.8,-26.5,12.3,"spruce"),(22.06,-27.98,9.45,"spruce")],
        "rest":[(11.5,-55.0,10.8,"red")],
        "head":[(-55.1,-20.7,12.4,"spruce"),(-53.9,-27.1,8.35,"gold"),(-52.6,-15.5,8.3,"spruce")],
        "sundial":[(39.2,-89.6,11.7,"spruce"),(41.8,-90.56,10.42,"spruce"),(61.9,-86.43,8.75,"red"),
                   (64.65,-81.28,10.35,"spruce"),(64.3,-66,12.7,"gold"),(56.9,-59.36,10.6,"spruce"),
                   (53.2,-56.68,10.68,"spruce"),(41.7,-57.,8.72,"gold")],
        "garden":[(-18.22,-28.56,3.68,"gold"),(-6.52,-17.62,6.24,"spruce")],
        "falls":[(-35.66,-19.05,6.82,"spruce"),(-31.,-20.8,6.8,"red")],
        "orchard":[(36,-46,9.3,"gold"),(32.3,-41.6,8.2,"spruce")],
    }.items():
        land = lands[name]
        for x,z,h,k in trees:
            seed += 1
            assert land.contains((x,z), .9), (name,x,z)
            tree(w,(x,land.height((x,z)),z),h,k,seed,root_limit=land.clearance((x,z))-.10)
            w.plantings.append((land,(x,z),1.88,seed*3,9))
    for name, rocks in {
        "arrival":[(-59.2,16.1,1.86),(-58.18,21.36,1.41),(-35.68,27.,1.38),(-30,17.97,.96),
                   (-29.66,2.42,1.03),(-36.27,-4.5,1.54),(-52.7,-1.65,1.51)],
        "east":[(24.43,-4.16,1.24),(3.2,-15.56,1.34),(12.1,-3.79,1.24),(30.25,-20.94,1.28),
                (23.73,-24.81,0.94),(18.6,-2.5,1.25)],
        "rest":[(21.5,-51.,1.13)], "head":[(-52.2,-24.55,1.23),(-42.85,-16.58,1.14)],
        "sundial":[(55.72,-89.95,1.21),(59.55,-58.8,1.02),(59.62,-61.56,1.13),(63.41,-62.99,1.18)],
        "garden":[(-6,-32.21,.87),(-18.3,-25.9,.94)], "orchard":[(35,-43,1.18)], "falls":[(-32.64,-22.14,.91)]
    }.items():
        land = lands[name]
        for x,z,r in rocks:
            seed += 1
            assert land.contains((x,z),r*.85), (name,x,z)
            at = (x,land.height((x,z)),z)
            boulder(w,at,(r,1.04*r,.87*r),seed)
            w.plantings.append((land,(x,z),1.62*r,seed*7,8))
    for name, clusters in {
        "arrival":[(-41.2,21),(-38.8,10.8),(-30.4,15.2),(-32,5.6),(-42,5),(-50,24),(-42,31.4),(-37,3.2)],
        "east":[(4,-12),(4.9,-5.8),(10,-25),(18.2,-21),(22.8,-17),(28,-12.4)],
        "rest":[(13.2,-49.8),(20.3,-54)], "head":[(-50.6,-15),(-47.7,-26.)],
        "sundial":[(38,-59.3),(39.6,-69.7),(55,-68.3),(57.5,-72),(62,-77)],
        "garden":[(-13.6,-31.1),(-5.7,-21)], "orchard":[(28,-42)], "spring":[(-15,12.5)],
    }.items():
        for p in clusters:
            seed += 1
            w.plantings.append((lands[name],p,1.26,seed*11,9))


def sculpt(w):
    lands = shelves(w)
    bridge = crossing(w, lands)
    falls = aqueduct(w)
    groves(w, lands)
    return lands, bridge, falls


def finish(w, lands, actors):
    w.reserved.append(("gate",xyz(GATE,42.1),3.72,4.35))
    for spring in SPRINGS:
        w.reserved.append(("spring",spring.seat,spring.radius+.07,spring.rise))
    for name,x,y,z,r in ARENAS:
        w.reserved.append(("patrol",(x,y,z),r+1.6,3.4))
    w.reserved.append(("sanctuary",xyz(DIAL,46.),9.1,4.32))
    for patch in w.plantings:
        flowers(w,*patch)
    for actor in actors:
        x,y,z = actor["trans"]
        if actor["etype"] == "orb-cache-top":
            # The stock actor is only the moving lid. Give the orbs a dark
            # outlet and a concentric receiver under the three feet. Keep the
            # rim low enough to cross as the lid rises and the orbs emerge.
            p = (x,z)
            drum(w,p,[(y-.08,2.08),(y+.067,2.02,"seam"),(y+.095,1.91,"brass")],
                 n=24,rot=0,cap="bronze",cap_color=(68,75,98))
            band(w,p,y+.116,1.57,1.86,"fret",BRASS,n=24,repeats=6)
            band(w,p,y+.117,1.37,1.48,"glaze",JADE)
            band(w,p,y+.119,.74,1.28,"valve",(112,108,119),repeats=6)
            band(w,p,y+.122,.47,.65,"glaze",(102,146,154))
            medallion(w,p,y+.115,.4,18,(99,115,125))
            # Only permanent objects bake shadows. Chests and fly crates
            # draw a contact sprite until the player opens them.
            w.shadow((x+.32,y,z-.29),(2.05,1.52),.44,-.58)
            w.shadow((x,y,z),(1.23,1.19),.39)
    for land in lands.values():
        land.build()
    basin(w,Random(83))
