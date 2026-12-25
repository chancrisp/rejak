# Reimagined • Ideas for our first playtest

These are pitches. No new mechanics, characters, dialogue, missions or rewards have been added. Faithful keeps the original campaign. My first choice for Reimagined is **The Bell Below**, a small detour from Sentinel Beach that could become the entrance to a larger level if the first few jumps feel good.

## The Bell Below

Stand on the beach facing the windmills. A brass bell sticks out of the shallows. Every few turns of a windmill, a wooden pole rises beside it. A gull lands on the pole, rides it down and gets a face full of water. A second gull, perched higher up, knows better. That gag shows the player where to jump and when.

| First five minutes | What the player discovers |
| --- | --- |
| First sight | The first pole surfaces within an ordinary jump. An old rope runs from the bell to a shutter on the cliff. |
| First success | A ground slam on the bell pulls the rope, opens the shutter briefly and spits a startled crab out onto the sand. A wooden footbridge unfolds and stays open. |
| First choice | Follow the bridge to the rocks for a safe climb, or use blue eco to ride a second pole to a high ledge. Both routes reach the cliff. |
| A second look | From above, the rope is visibly knotted around a second bell under the bridge. Dropping onto it swings the first bell back up, lifting a hidden walkway. |
| Payoff | A sluice opens. Water pours down the cliff and turns a little waterwheel beside the village path. Ride the current back to the beach in seconds. The waterwheel stays turning for the visit. |

**The trick worth testing** is that the player can see where the rope goes from the start. The same landmark becomes a platform, a switch and the way home. If the camera has to cut away to explain the mechanism, move the bell or the rope until both ends fit in the shot.

**A cheap first build** would use one rising pole, a slam trigger, two platforms and a short return path in a test area. Borrow the existing movement rules. Leave the gull gag, crab, custom art and permanent rewards for later. Falling should put the player back on dry sand within a few seconds. Keep the ocean boundary intact.

Useful starting points include the [beach poles and windmills](../goal_src/jak1/levels/beach/beach-obs.gc), [seagull behavior](../goal_src/jak1/levels/beach/seagull.gc), and [blue eco platforms](../goal_src/jak1/engine/common-obs/plat-eco.gc). These are references for a prototype. A proper route still needs collision, camera and loading tests.

## Three mechanics to try one at a time

### Blue eco • Pass the charge

A pair of copper plates shares a cable. Step on one while charged and its partner powers up. The first plate slowly sinks underfoot, so the player has a moment to choose a destination. Jump early to take the high route. Stay aboard to find a low tunnel as the plate descends. The plates reset when the player walks away. Start with a local trigger so existing eco timers and movement remain unchanged.

### Daxter • A second pair of eyes

At a fork, one of two drains blows air hard enough to lift a wooden lid. Daxter notices the draft before the player can see the lid, leans toward it and then ducks as it flies past. A loose leaf and a rattling latch carry the same clue for players who miss the reaction. Limit the gag to the first approach and let an observant player go straight through. Prototype the lid and leaf before commissioning any character animation.

### The Zoomer • Ride the wake

A delivery skiff cuts across a stretch of open water. Riding its wake gives the Zoomer enough lift to clear a low sea wall. A slower inlet winds behind the wall and reaches the same destination. The skiff loops, so missing it never restarts a mission. Test the jump from both directions and make sure leaving the wake restores normal handling immediately. This needs more physics work than the beach route.

## Two larger places worth exploring

**The upside-down harbor.** Inside the cliff, buoyant fishing boats are pressed against the roof of a flooded cavern. Drain the chamber and they settle into a walkable chain of decks. Refill it and ride a mast up through a broken skylight. For the first experiment, move one boat between two heights while keeping the water fixed. Only attempt a whole changing water level once the camera, swimming and collision work together.

**The storm orchard.** Beyond Forbidden Jungle, wind bends giant seedpods into temporary bridges. A tall lightning rod casts a moving shadow over the next safe pod before each gust. The slow route follows roots under the canopy. The fast route chains launches above it. A final gust blows loose seeds back toward the entrance, where they sprout into a shortcut. Reuse the visual language of the [jungle reflectors](../goal_src/jak1/levels/jungle/jungle-mirrors.gc) to show where the current is going.

## Characters who can tell a story without a recording session

- **Pip, the bell keeper.** A tiny beach crab has been collecting the brass clappers. It drags one away sideways, stops to look innocent, then tries to hide under a shell much too small for it. Its tracks lead to the lower bell. An early build can use a moving prop and tracks. The comic timing needs new animation later.
- **Marn, the boatwright.** A village repairer is stranded on the underside of a boat stuck to the cavern ceiling. Every time the water changes, Marn calmly moves the stool and keeps working. At the end the repaired skiff carries the player home. A full speaking role can wait until the level works without instructions.
- **The gull that learns.** The soaked gull from the first pole turns up again at the final sluice. This time it opens its wings before the water hits and sails up to a secret perch. Following it reveals a view back over the whole route. No quest log required.

## Rewards and ground rules

For the first test, the shortcut and the changed shoreline are the reward. Later, completing optional routes could add little handmade souvenirs to one shelf in Sandover. Let the player inspect each one and replay the associated challenge. Keep the original Power Cell, orb and Scout Fly totals intact. Any persistent additions would need a separate Reimagined save format and a migration test.

**First playtest questions**

1. Can a new player infer the slam from the bell and rope without a text prompt?
2. Is the low route interesting enough to choose even after mastering the high jump?
3. Can someone miss the shortcut, finish the original beach and come back later?
4. Do the pole, slam and jump windows feel the same at 60 and 120 FPS?
5. Which moment would someone tell a friend about the next day?

If we only have time for one thing, build the two bells. If ringing the lower one and watching the whole route change is fun with plain geometry, the harbor is worth making.
