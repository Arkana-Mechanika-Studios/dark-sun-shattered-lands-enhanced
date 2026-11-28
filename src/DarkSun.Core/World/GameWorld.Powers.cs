using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Core.World.Powers;
using DarkSun.Core.World.Time;

namespace DarkSun.Core.World;

// The power engine, the effect rules and the game clock.
public sealed partial class GameWorld
{
    private PowerEngine? _powers;
    private EffectServices? _effectServices;
    private GameTime? _time;

    /// <summary>The power descriptors (image 3CB4:0030), read from the player's DSUN.EXE; null until a host or test loads them.</summary>
    public IPowerTable? PowerTable { get; set; }

    /// <summary>The power engine (overlays 179 and 183).</summary>
    public PowerEngine Powers => _powers ??= new PowerEngine(this);

    /// <summary>The rules behind the effect list.</summary>
    public EffectServices EffectServices => _effectServices ??= new EffectServices(this);

    /// <summary>The game clock and the timed event queue.</summary>
    public GameTime Time => _time ??= new GameTime(this);

    private QueuedEffectVisuals? _queuedVisuals;

    /// <summary>The queued-effect visuals (the awareness pass of an actor, the effect rows an actor shows): one set for the world.</summary>
    // orig: overlay 179 sub_7E49E exe 0x75D4E, sub_7E21A exe 0x75ACA, sub_7E7CD exe 0x7607D
    public QueuedEffectVisuals QueuedVisuals => _queuedVisuals ??= new QueuedEffectVisuals(this);

    /// <summary>
    /// Loads the tables combat and the power engine read out of the player's DSUN.EXE: the AI tables, the power descriptors (also the
    /// targeting's) and the gate tables.
    /// </summary>
    // orig: sub_7F824 exe 0x770D4 (matched, overlay 179; the power engine's start-up, called by the game's load and travel code): sub_68583 (the
    // twenty class masks, ExecutablePowerTable.StartupClassMasks, written into the table read here), the empty overlay-resident sub_o159_00e63,
    // sub_6A930 (loads the VECT angle table: the host reads it with the region, AreaCollectors.AngleTable) and sub_32DC0 (the clock start-up: the
    // divisors 1 and 4 of GameTime)
    // DIVERGENCE: the four steps are constants here, set once when the tables and the world are built, so the original's repeats on a load or a
    // travel change nothing and no method re-runs them
    public void LoadExecutableTables(byte[] exe)
    {
        ArgumentNullException.ThrowIfNull(exe);
        CombatAi.Tables = AiTables.FromExecutable(exe);
        var powers = ExecutablePowerTable.FromExecutable(exe);
        powers.Objects = Objects;
        PowerTable = powers;
        Targeting.Powers = powers;
        Powers.GateTables = PowerGateTables.FromExecutable(exe);
        ItemUse.MemorySlot = DarkSun.Core.World.Inventory.ItemUse.SlotsFromExecutable(exe);
        Traps.Skills.Tables = Resting.SkillTables.FromExecutable(exe);
        Inventory.Tables = InventoryTables.FromExecutable(exe);
        InterfaceData = PartsData.FromExecutable(exe);
        Spells.LoadTables(exe);
        RollTable = RollModifiers.FromExecutable(exe);
        SpellLists.LoadTables(exe);
        EffectScreen.KindFlags = EffectKindFlags.FromExecutable(exe);
        EffectScreen.Kinds = EffectKindTable.FromExecutable(exe);
        CreationData = DarkSun.Core.Frontend.CreationTables.FromExecutable(exe);
    }
}
