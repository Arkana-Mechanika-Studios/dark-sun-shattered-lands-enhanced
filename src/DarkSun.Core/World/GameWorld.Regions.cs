using DarkSun.Core.World.Regions;

namespace DarkSun.Core.World;

// Region travel: the transition between regions, the region master script and the automap.
public sealed partial class GameWorld
{
    private RegionTransition? _regions;
    private Automap? _automap;

    /// <summary>The party's moves between regions and the region master script.</summary>
    public RegionTransition Regions => _regions ??= new RegionTransition(this);

    /// <summary>The automap window.</summary>
    public Automap Automap => _automap ??= new Automap(this);
}
