using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.World.Resting;

/// <summary>What a trap needs from the host: the wait for its animation cycle.</summary>
public interface ITrapHost
{
    /// <summary>Runs the actor's animation for a number of update passes (each loop iteration updates at least once).</summary>
    // orig: sub_89FC8(actor, cycles) exe 0x82528
    void WaitAnimation(int actor, int cycles);
}

/// <summary>A host that shows nothing: the animation does not advance.</summary>
// DIVERGENCE: the default; the wait is not run
public sealed class NullTrapHost : ITrapHost
{
    public static NullTrapHost Instance { get; } = new();

    public void WaitAnimation(int actor, int cycles)
    {
    }
}

/// <summary>Traps: the temporary trap object, the party's bypass, and the damage to the actors in its radius (part "strap").</summary>
// orig: sub_88651 exe 0x80A11
public sealed class Traps(GameWorld world)
{
    private const int TrapClass = 6;
    private const int TrapFlags = 7;
    private const int TileCenter = 8;
    private const int AnimationEntry = 34;
    private const int PartyMask = 1;
    private const int TrapSkill = 2;
    private const int BypassItemFlag = 0x80;
    private const int TrapSource = 2;
    private const int Cycles = 1;

    // orig: the four words at DS:251C (1, 2, 16, 128), copied to the stack by the helper; the damage-mask selector indexes them
    private static readonly ushort[] DamageMasks = [1, 2, 16, 128];

    /// <summary>The world the trap goes off in.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The party skill check the trap's gate uses.</summary>
    public SkillChecks Skills => _skills ??= new SkillChecks(World);

    private SkillChecks? _skills;

    /// <summary>The wait for the trap's animation cycle.</summary>
    // DIVERGENCE: nothing is shown by default
    public ITrapHost Host { get; set; } = NullTrapHost.Instance;

    /// <summary>
    /// Springs a trap of a template at a tile; returns the original's AX: 1 when the party bypassed it (the temporary object stays), else 0.
    /// The native caller supplies five words (the tile coordinates are 32-bit; only their low words are read).
    /// </summary>
    // orig: sub_88651 exe 0x80A11 (signed template, signed 32-bit tile X, signed 32-bit tile Y: five words). The Request 7 dispatcher brackets it with
    // the heap probes sub_2932F (allocator bookkeeping; not modelled)
    public int Spring(short template, int tileX, int tileY)
    {
        var absolute = template < 0 ? (short)-template : template;
        var pixelX = (short)(((short)tileX << RegionGrid.TileShift) + TileCenter);
        var pixelY = (short)(((short)tileY << RegionGrid.TileShift) + TileCenter);
        var creation = World.Creation ?? throw new Scripting.ScriptUnsupportedException("The world has no actor creation.");
        var actor = (short)creation.Create(absolute, -1, pixelX, pixelY, 0, TrapClass, TrapFlags);
        if (actor == -1)
        {
            World.Deaths.Flush();
            return 0;
        }
        var entry = World.Objects.Entry(actor);
        if (entry.Kind != ObjectKind.Item)
        {
            return Finish(actor);
        }
        var item = World.CombatRecords.Item(entry.Index);
        if (Skills.Check(SkillChecks.PartySelector, TrapSkill, 0) == 1
            || (World.Rules.HasEffect(World.Registers.SelectedActor, (byte)EffectKind.DetectTraps) && (item[Combat.CombatRecords.ItemSpecial] & BypassItemFlag) == 0))
        {
            return 1;
        }
        var special = (sbyte)item[Combat.CombatRecords.ItemSpecial];
        var dice = special & 7;
        var radius = special >> 3 & 3;
        var mask = DamageMasks[special >> 5 & 3];
        var targets = World.Combat.Nearby((short)tileX, (short)tileY, PartyMask, radius, true);
        World.Engine.Animations.SetCommand(actor, (byte)World.Engine.Host.AnimationSelector(World.Actors.Animation(actor), AnimationEntry));
        Host.WaitAnimation(actor, Cycles);
        foreach (var (handle, _) in targets)
        {
            var roll = Combat.Dice.Roll(World.Random.Next, dice, 6);
            var damage = (ushort)roll;
            World.Powers.ApplyToTarget(new PowerHit((short)handle, actor, -1, mask, (ushort)(roll * 2), 0, 0, 0, 99, 1, TrapSource), ref damage);
        }
        return Finish(actor);
    }

    // orig: the removal of the temporary visible object, sub_2E839(visible index, 1, 0x00010001), then the death queue sub_62DC1; AX 0
    private int Finish(short actor)
    {
        World.Removal.Remove(World.Actors.VisibleIndex(actor), 1, ActorRemoval.RepaintFlags);
        World.Deaths.Flush();
        return 0;
    }
}
