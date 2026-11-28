using DarkSun.Core.World.Powers;

namespace DarkSun.Core.World;

// The party's spell and psionic memory (part "fpanel"): a file of its own so the world's other files stay the project lead's.
public sealed partial class GameWorld
{
    private SpellMemory? _spells;

    /// <summary>The party's spells, psionic powers, sphere words and slot counters; <see cref="SpellMemory.LoadTables"/> gives it the executable's tables.</summary>
    // orig: 3800:0168, 37F0:0077, 37F0:0000 and DS:4AFD (save blocks 19 to 22)
    public SpellMemory Spells => _spells ??= new SpellMemory(this);

    private ActorUse? _actorUse;

    /// <summary>The use of an actor by the party (doors, beds, toggles); the host sets <see cref="ActorUse.Door"/> to the door-list event.</summary>
    // orig: sub_6C6D6 exe 0x62B86
    public ActorUse ActorUse => _actorUse ??= new ActorUse(this);

    private SpellLists? _spellLists;

    /// <summary>The lists of spells the spell screens show (learnable, castable) and the spell records' name pointers; <see cref="SpellLists.LoadTables"/> reads the records.</summary>
    // orig: overlay 160 sub_67D61 / sub_67E78 / sub_67F02 / sub_68546
    public SpellLists SpellLists => _spellLists ??= new SpellLists(this);

    private PowerLists? _powerLists;

    /// <summary>The power lists that depend on a target's conditions (the cure powers).</summary>
    // orig: overlay 179 sub_7F618 / sub_7F730
    public PowerLists PowerLists => _powerLists ??= new PowerLists(this);
}
