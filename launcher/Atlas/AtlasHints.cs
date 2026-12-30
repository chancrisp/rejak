namespace ReJak.Launcher;

internal static class AtlasHints
{
    public static string For(AtlasArea area, AtlasMarker? p)
    {
        if (p is not null)
        {
            switch (p.Kind)
            {
                case AtlasKind.Cache: return "Find blue eco first. Bring it to the cache before it runs out.";
                case AtlasKind.Gnawer: return "Shoot the Lurker with yellow eco. Check the floor below its route for loose orbs.";
                case AtlasKind.Bonus: return p.Total == 3 ? "Smash the red crate for a fly and three orbs." : "Defeat the Lurker on this patrol route.";
                case AtlasKind.Fly: return p.Name.Contains("pipe")
                    ? "Track the fly through the pipes. Race it to the far end before it returns."
                    : "Listen for the buzzing. Jump and dive onto the red crate.";
                case AtlasKind.Container: return p.Name switch
                {
                    "Dark Eco Plant" => "After the fight, jump on the plant's head repeatedly. There are five orbs.",
                    "Urn" => "Smash the urn at this spot and collect what falls out.",
                    "Metal crate" => "Bring a weapon that can break metal. Pick up the orb after the crate opens.",
                    _ => $"Look for the {p.Name.ToLowerInvariant()} at this spot. Check around it for loose orbs."
                };
            }
            if (Reference(area,p) is { } direction) return direction;
        }
        return area.Id switch
        {
            "training" => "Follow the lower path first, then look back down from the cliff above the door.",
            "village1" => "Check the docks and the high ground. Bring blue eco to the cache.",
            "sunspire" => "Follow the two branches of the aqueduct. The seventh fly unlocks the last cell.",
            "jungle" => "Check above and below the temple. Jump on the plant after the fight for extra orbs.",
            "maincave" => "A Lurker can drop several orbs. Check below its path after shooting it.",
            "sunken" => "Two Scout Flies are sealed in the pipe puzzle. Look for jars beside the pipes.",
            "nest" => "Collect all seven before leaving the nest. Returning through the story can be difficult.",
            "prison" => "The escape route continues beyond the cells. Check the ledges by the guard towers.",
            "waspala" => "Two of the palace orbs are inside urns.",
            "sewb" => "These rooms belong to separate visits. Check the crates on each route through the sewers.",
            "wascityb" => "Check the market goods as well as the rooftops. Some stalls hide orbs.",
            _ => RegionHint(area)
        };
    }

    static string RegionHint(AtlasArea area)
    {
        int hidden = area.Markers.Sum(m => m.Hidden ? m.Total : 0);
        if (hidden > 0) return $"{hidden} of this region's orbs come from objects or enemies. Use the hidden orbs filter.";
        int above = (int)Math.Round(area.Markers.Max(p => p.Y) - area.Markers.Min(p => p.Y));
        return above >= 5 ? $"Pickups span {above} m of elevation here. Check one height at a time."
            : "These pickups are close in height. Sweep the area from one side to the other.";
    }

    static string? Reference(AtlasArea area, AtlasMarker p)
    {
        var reference = area.Markers.Where(m => m != p && m.Room == p.Room && m.Kind != AtlasKind.Loose &&
            m.Name != p.Name && m.Name.Length < 20 && m.Kind != AtlasKind.Cell)
            .MinBy(m => Math.Pow(m.X-p.X,2) + Math.Pow(m.Z-p.Z,2) + Math.Pow(m.Y-p.Y,2));
        if (reference is null) return null;
        double x = p.X-reference.X, z = p.Z-reference.Z, y = p.Y-reference.Y;
        var d = Math.Sqrt(x*x + z*z);
        if (d < 1 || d > 110) return null;
        string[] dirs = ["north","northeast","east","southeast","south","southwest","west","northwest"];
        string direction = dirs[((int)Math.Round(Math.Atan2(x,-z)*4/Math.PI)+8)%8];
        string rise = Math.Abs(y) < 4 ? "" : $", {Math.Abs(y):0} m {(y>0 ? "higher" : "lower")}";
        return $"About {d:0} m {direction} of the {reference.Name.ToLowerInvariant()}{rise}.";
    }
}
