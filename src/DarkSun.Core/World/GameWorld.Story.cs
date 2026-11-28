namespace DarkSun.Core.World;

// The story fight (Request 14) and the entry into combat it ends with.
public sealed partial class GameWorld
{

    private CombatEntry? _combat;
    private StoryEncounter? _story;

    /// <summary>Entering combat: promotion to order slots, the gate, the first hostile and the combat music.</summary>
    public CombatEntry Combat => _combat ??= new CombatEntry(this);

    /// <summary>
    /// The story fight Request 14 starts. Built on first use over <see cref="Cloning"/>; the removal its companion needs is set on it.
    /// </summary>
    // DIVERGENCE: without a cloning service the request goes to the host, which does not port it
    public StoryEncounter? Story => _story ??= Cloning is null ? null : new StoryEncounter(this, new StoryActors(Cloning, Objects, Registers)) { Remove = (index, mode, flags) => Removal.Remove(index, mode, flags) };
}
