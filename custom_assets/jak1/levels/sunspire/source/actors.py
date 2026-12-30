"""Actor IDs, routes and clearances. Existing Sunspire IDs stay in their slots."""
from math import cos, hypot, radians, sin

from garden import BED_Y, LAKE, line_dist
from mesh import add, circle, xyz
from valley import ARENAS, CHUTE, DIAL, DISCS, DRIFT, GATE, LIFTS, SPRINGS, STAIR, VAULT, WELLS

FOOTPRINT = {"sunspire-chest":1.32, "sunspire-fly-crate":1.36,
             "ventblue":1.94, "orb-cache-top":2.08}


def cameras():
    """Lift the regular player-controlled camera at steep changes of grade.
    Native activation volumes preserve stick input and the distance setting.
    """
    def region(name, box, height, length):
        west,bottom,north,east,top,south = box
        return dict(trans=[(west+east)*.5,(bottom+top)*.5,(north+south)*.5],
                    quat=[0,0,0,1],lump={
            "name":"sunspire-view-"+name,
            "stringMinHeight":["meters",height[0]],"stringMaxHeight":["meters",height[1]],
            "stringMinLength":["meters",length[0]],"stringMaxLength":["meters",length[1]],
            "vol":["vector-vol@0",[1.,0.,0.,east],[-1.,0.,0.,-west],
                   [0.,1.,0.,top],[0.,-1.,0.,-bottom],[0.,0.,1.,south],[0.,0.,-1.,-north]]})
    return [
        region("switchback",(-44.,32.9,-38.,-22.,61.,-17.4),(5.85,8.58),(4.96,6.46)),
        region("chute",(-51.2,41.5,-17.4,-34.1,62.,8.1),(4.7,7.66),(5.5,8.5)),
        # Look past the lip during the dive and stay high enough to follow
        # the spring back up. Leave the main bridge and launch path alone.
        region("spring",(-29.,32.,9.25,-13.,54.,16.7),(6.65,8.98),(4.8,6.72)),
        region("ford",(-5.8,32.,-27.8,6.5,51.,-21.8),(5.8,8.65),(4.9,7.35)),
    ]


def placements(w, lands, bridge, falls):
    table = {}
    def put(i, kind, name, p, radius=9, **fields):
        assert i not in table
        v = [round(float(n), 4) for n in p]
        # Generic persistence marker. Sunspire owns its own progress and never
        # takes a task number away from the campaign's 101 power cells.
        task = "complete" if kind in ("sunspire-fly-crate","fuel-cell","sunspire-prize","sunspire-lurker") else "none"
        table[i] = dict(trans=v, etype=kind, game_task=f"(game-task {task})", quat=[0,0,0,1],
                        bsphere=[*v, float(radius)], lump={"name": "sunspire-"+name, **fields})

    def on(shelf, x, z, lift=0):
        land = lands[shelf]
        if not land.contains((x,z), .61):
            raise ValueError(f"{shelf} does not support {(x,z)}")
        return (x, land.height((x,z))+lift, z)

    put(1,"sunspire-portal","return-portal",xyz(GATE,42.34),18)
    # A continuous water level, split into two overlapping volumes. Swimmers can
    # cross the old seam without a 12 metre drop or an uncovered corner.
    for i, name, south, north in ((2,"upper-pool",-24.,-130.), (3,"lower-river",80.,-26.)):
        put(i,"water-vol",name,(0.,LAKE,(south+north)*.5),145,**{
            "water-height":["water-height",LAKE,.55,1.85,"(water-flags wt01 wt02 wt03 wt05 wt06 wt22 wt23)",LAKE-BED_Y],
            "vol":["vector-vol@0",[1.,0.,0.,110.],[-1.,0.,0.,110.],[0.,1.,0.,LAKE+2.5],
                   [0.,-1.,0.,-BED_Y+1.],[0.,0.,1.,south],[0.,0.,-1.,-north]]})
    for i,(land,x,z) in enumerate(WELLS):
        put(4+i,"ventblue",("vent-west","vent-east")[i],on(land,x,z,.135),13)
    for i,p in enumerate(DISCS):
        dx,dz = DRIFT[i]
        put(6+i,"sunspire-plat",f"eco-plat-{i+1}",p,9,**{
            "phase-offset":["float",i*.79],"drift-x":["meters",dx],"drift-z":["meters",dz]})
    for lift in LIFTS:
        dx,dz = lift.drift
        put(lift.slot,"sunspire-plat",lift.name,lift.start,23,
            **{"lift-height":["meters",lift.top-lift.start[1]], "travel-secs":["float",lift.seconds],
               "lift-x":["meters",dx], "lift-z":["meters",dz]})
    for i,name,p,base,angle in ((12,"sanctuary",DIAL,50.24,18.),(13,"waterfall",VAULT,37.21,-68.)):
        put(i,"fuel-cell",name+"-cell",xyz(p,base+1.67),13,
            **{"eco-info":["cell-info","(game-task none)"],
               "movie-pos":["movie-pos",[*xyz(p,base+.012),angle]]})
    chests = [("w1","arrival",-43.1,15.7,"wood",3), ("w2","arrival",-46.46,14.12,"wood",3),
              ("w3","rest",14.7,-54.8,"wood",1), ("w4","sundial",53.2,-61.54,"wood",3),
              ("e1","east",24.12,-7.28,"wood",4), ("e2","east",20.46,-8.68,"wood",4),
              ("e3","east",27,-20.3,"wood",5), ("m1","garden",-13,-18,"wood",4),
              ("m2","orchard",30,-46,"wood",5)]
    for i,(name,shelf,x,z,kind,count) in enumerate(chests):
        pickup = "eco-green" if name=="w3" else "money"
        # Keep the normal burst and blue eco interaction. A shorter throw
        # keeps even the outer drops on the level part of the bank.
        scatter = {"pickup-radius":["meters",1.16]} if pickup=="money" else {}
        put(14+i,"sunspire-chest","crate-"+name,on(shelf,x,z),8,**{
            "crate-type":"'"+kind,"eco-info":["eco-info",f"(pickup-type {pickup})",count],**scatter})
        angle = radians((35,19,-37,-60,-23,11,35,-41,-21)[i])/2
        table[14+i]["quat"] = [0,round(sin(angle),6),0,round(cos(angle),6)]
    # Orbs follow the running line and climb through jumps rather than marking
    # unrelated empty corners. Each disc has its own centre-line target.
    orbs = [bridge(t,0,1.08) for t in (.08,.215,.35,.485,.62,.755,.89)]
    orbs += [(7.3,43.08,-10.4),(12.9,43.08,-20.8),(13.1,43.08,-25.1),(13.05,43.12,-29.)]
    orbs += [add(p,(0,1.24,0)) for p in DISCS]
    orbs += [(16.65,45.,-48.76),(20.6,45.08,-55.54),(37.4,47.08,-64.),
             (46.,47.,-68.35),(47.,48.5,-71.46),(48.5,49.9,-73.12)]
    orbs += [(39.2,49.02,-75.56),(37.8,51.,-81.8),(30.,52.78,-80.55),
             (22.,54.12,-79.),(16.,54.3,-77.28),(11.2,54.24,-75.9),
             (-8.45,54.28,-67.33),(-13.1,54.45,-64.54),(-17.76,54.29,-61.75),
             (-24.,54.1,-58.),(-32.,53.82,-49.),(-40.,54.1,-40.),(-42.7,54.2,-33.2),
             (-44.5,54.2,-28.43),(-47.25,54.15,-21.),(-48.,54.14,-16.6),(-48.,54.12,-13.53)]
    assert len(orbs)==38
    for i,p in enumerate(orbs):
        put(23+i,"money",f"orb-{i+1}",p,6)
    for i,spring in enumerate(SPRINGS):
        # Lift only the spring's illuminated glyph above its bronze seat.
        put(61+i,"sunspire-bouncer",("bouncer-west","bouncer-low")[i],add(spring.seat,(0,.066,0)),13,
            **{"spring-height":["meters",spring.rise]})
    for i,name,p,count in ((63,"west",on("arrival",-49.3,8.3),12),
                            (64,"east",on("east",23.4,-15.18),15)):
        put(i,"orb-cache-top","orb-cache-"+name,p,13,**{"orb-cache-count":["int32",count]})
    for i,p in enumerate([(-42.5,43.17,5.3),(-45.34,43.2,1.35),(-48.,43.69,-3.)]):
        put(65+i,"money",f"orb-lp{i+1}",p,6)
    for i,(name,x,y,z,r) in enumerate(ARENAS):
        put(68+i,"sunspire-lurker","lurker-"+name,(x,y,z),r+10,
            **{"patrol-radius":["meters",r]})
    flies = [on("arrival",-33.9,17.3),on("garden",-16,-20), (37.8,44.26,-.1),
             on("rest",11.6,-51.73),(1.,53.05,-80.12),
             on("sundial",61,-75.3),on("falls",-31.46,-25.85)]
    for i,p in enumerate(flies):
        put(72+i,"sunspire-fly-crate",f"fly-{i+1}",p,10,
            **{"crate-type":"'iron","fly-bit":["int32",i]})
    for i,p in enumerate(falls):
        put(79+i,"sunspire-waterfall-sfx",f"wf-sfx-{i+1}",p,32)
    low = [(-7.,34.45,-29.6),(-12.1,34.49,-32.8),(-15.4,35.52,-38.42),
           (-20.7,36.95,-43.38),(-32.8,34.26,-29.64),(-19.6,34.74,10.),
           (-15.9,34.03,9.55),(29.9,34.18,-49.),(27.82,43.2,-7.7),
           (31.92,44.15,-4.55),(57.1,47.07,-66.4),(60.25,47.15,-71.54)]
    for i,p in enumerate(low):
        put(82+i,"money",f"orb-branch-{i+1}",p,6)
    home = on("arrival",-42.3,24.5)
    movies = [[x,y+.012,z,a] for (x,y,z),a in zip([home]+flies, (110.,160.,10.,-40.,105.,10.,90.,45.))]
    put(94,"sunspire-prize","fly-reward",add(home,(0,1.67,0)),15,
        **{"eco-info":["cell-info","(game-task none)"],"movie-pos":["movie-pos",*movies]})
    for i,(x,h,z,r) in enumerate(STAIR):
        put(95+i,"money",f"orb-stair-{i+1}",(x,h+1.14,z),6)
    for i,t in enumerate((.18,.48,.78,1.)):
        x,z = (a+(b-a)*t for a,b in zip(*CHUTE))
        put(99+i,"money",f"orb-chute-{i+1}",(x,54.43-6.8*t+.88*t*(1.-t),z),6)
    # Join the first fly box to the bridge. Append to preserve all saved IDs.
    for i,(x,z) in enumerate(((-33.3,13.35),(-30.65,10.15))):
        put(103+i,"money",f"orb-approach-{i+1}",on("arrival",x,z,1.08),6)
    # Every source has a persistent claim. The pause screen reads these same
    # actor records, including partially emptied chests and blue-eco caches.
    total = sum(a["etype"]=="money" for a in table.values())
    total += sum(c[-1] for c in chests if c[0]!="w3")
    total += sum(a["lump"]["orb-cache-count"][1] for a in table.values() if a["etype"]=="orb-cache-top")
    assert total + len(flies)*3 + len(ARENAS)*2 == 150
    return [table[i] for i in range(1, len(table)+1)]


def clearance_checks(w, lands, actors):
    """Keep authored actor footprints and the whole enemy reach off solid props."""
    obstacles = list(w.solids)
    issues = []
    for actor in actors:
        if actor["etype"] not in FOOTPRINT:
            continue
        x,y,z = actor["trans"]
        r = FOOTPRINT[actor["etype"]]
        name = actor["lump"]["name"]
        for land in lands.values():
            if abs(y-land.y)<.24 and land.contains((x,z)):
                footing = circle((x,z),r,20)
                if any(not land.contains(q) or abs(land.height(q)-land.y)>.018 for q in footing):
                    issues.append((name,"unsupported edge",land.name))
        for other, (px,py,pz),size,height in obstacles:
            if py < y+2.6 and py+height > y+.08 and hypot(x-px,z-pz) < r+size:
                issues.append((name,other,(px,pz)))
        obstacles.append((name,(x,y,z),r,2.7))
    # The running line must work before any crates are broken. Two clear
    # footprints can still wedge the player between their collision volumes.
    # The fly box is a destination at the end of the sanctuary's side path.
    for height, line, _ in w.paths:
        for name,(x,y,z),r,h in obstacles:
            if y+h < height+.16 or y > height+2.5:
                continue
            if name.startswith("sunspire-fly-") and hypot(x-line[-1][0],z-line[-1][1]) <= r:
                continue
            for a,b in zip(line,line[1:]):
                if line_dist((x,z),a,b) < r+1.22:
                    issues.append((name,"obstructs path",a,b))
    for (x,y,z),top,r,(dx,dz) in w.platforms:
        swept = [(x+dx*k/16,z+dz*k/16) for k in range(17)] if dx or dz else [(x,z)]
        for land in lands.values():
            if land.y < y+.3 or land.contains((x,z)) and abs(land.y-y)<.4:
                continue
            if any(land.clearance(p)<r+.12 or land.contains(p) for p in swept):
                issues.append(("moving disk",(x,z),land.name))
        for other,(px,py,pz),size,height in obstacles:
            if py < top+2.6 and py+height > y-.3 and min(hypot(a-px,b-pz) for a,b in swept) < r+size:
                issues.append(("moving disk",(x,z),other))
    for name, (x,y,z), r in w.arenas:
        # Include the character's shoulders during the charge animation.
        for other,(px,py,pz),size,height in obstacles:
            if py<y+3.4 and py+height>y+.08 and hypot(x-px,z-pz) < r+size+1.58:
                issues.append((name,"patrol",other))
        if name=="aq":
            assert r+1.58 < 9.4
        else:
            land = lands[{"mid":"garden","sanc":"sundial"}.get(name,name)]
            assert land.contains((x,z), r+1.58)
    for i,land in enumerate(lands.values()):
        for other in list(lands.values())[i+1:]:
            if any(land.contains(p) for p in other.boundary) or any(other.contains(p) for p in land.boundary):
                issues.append((land.name,"overlapping terrace",other.name))
    if issues:
        raise ValueError(issues)
    return obstacles
