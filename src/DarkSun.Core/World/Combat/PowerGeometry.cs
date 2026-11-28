using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World.Combat;

/// <summary>
/// Whether a cell is a legal target of a power: the creature kinds are resolved by the creature finder (the view's hit test at the clicked point), the
/// point kinds by sight and reach.
/// </summary>
// orig: targeting legality sub_8C484 exe 0x84C54 (mechanical asm, read by hand), the creature finder sub_64563 (ovl_156, exe 0x59F43, matched C);
// tests: AreaCollectorTests, CombatInputReplayTests
public sealed class PowerGeometry(GameWorld world, Targeting targeting) : IPowerGeometry
{
    private const int FirstPsionic = 0x8A;
    private const int PowerLimit = 0xAC;
    private const byte DefaultLevel = 6;
    private const int PsionicDiscipline = 12;
    private const int NotInSight = -4;
    private const int TooFar = -5;
    private const int SecondTooFar = -3;
    private const int WrongAllegiance = -2;
    private const int NothingThere = -1;
    private const int NoCreature = ObjectStore.NoObject;

    /// <summary>Finds the creature a creature-kind power can target near a point: (caster, x, y, range, allegiance mask) gives a handle or a code below 0.</summary>
    /// <remarks>Null (the default) is <see cref="FindCreature"/>; a test may supply its own.</remarks>
    public Func<int, int, int, int, int, int>? CreatureFinder { get; set; }

    /// <summary>
    /// The creature of a power's target kinds at a map point: the object under the point (the hit test sub_30752 at the point less the view's origin, which
    /// the host supplies as <see cref="CombatCommands.HitTest"/>) when it is a combatant, whose allegiance the mask admits, within the range (pixels / 16 against
    /// the footprint distance) and in sight of the caster.
    /// </summary>
    /// <returns>the handle; -1 when nothing combatant is there, -2 when its allegiance is not admitted, -5 when it is out of range, -4 when it is out of sight</returns>
    // orig: sub_64563 (ovl_156) exe 0x59F43 (matched): sub_30752(viewX, viewY, x - viewX, y - viewY); catalog kind 2; combat record of its catalog index +29 & mask;
    // sub_2CC45(caster, target) <= range / 16 (signed); sub_18A24 from the two cached positions >> 4
    public int FindCreature(int caster, int x, int y, int range, int mask)
    {
        var view = world.Engine.View;
        if (world.CombatInput.HitTest(x - view.X, y - view.Y) is not { } target || world.Objects.Entry(target).Kind != ObjectKind.Combatant)
        {
            return NothingThere;
        }
        if ((mask & world.CombatRecords.CombatantOf(target)[CombatRecords.Allegiance]) == 0)
        {
            return WrongAllegiance;
        }
        if (world.PathService.FootprintDistance(caster, target) > (short)range / 16)
        {
            return TooFar;
        }
        var (cx, cy) = world.Actors.CachedPosition(caster);
        var (tx, ty) = world.Actors.CachedPosition(target);
        return world.Obstructed(cx >> RegionGrid.TileShift, cy >> RegionGrid.TileShift, tx >> RegionGrid.TileShift, ty >> RegionGrid.TileShift) ? NotInSight : target;
    }

    /// <summary>The legality of the cell (x, y) with a second cell (secondX, secondY): the creature or a code.</summary>
    /// <returns>for the point kinds 0x270F when legal, -4 when the caster does not see a cell, -5 when the first is beyond the power's range,
    /// -3 when the second is beyond the area's reach; for the creature kinds what the finder says</returns>
    // orig: sub_8C484: the level is the caster's for a power below 0x8A (sub_6824C), for a psionic power below 0xAC the one of discipline 12 (sub_675D4,
    // CombatStats.ClassLevel), else 6; the mask is sub_8CA43 of the caster's allegiance & 7; the range is the area reach (sub_8C76F) for kind 6, else the
    // power's range (sub_8C6F3); the area reach is that of sub_8C76F, kept for kind 2 only; sight is sub_18A24 from the caster's tile to the first and to
    // the second cell's tiles (the cell / 16, signed), distances are the pixel distance sub_2CE86 from the caster's position and between the cells
    // DORMANT: the closing test for the creature kinds returns -2; they have returned before it
    public int Legality(int caster, int power, ref int x, ref int y, ref int secondX, ref int secondY)
    {
        var powers = targeting.Powers ?? throw new ScriptUnsupportedException("The power table is not loaded.");
        if (power < 0)
        {
            return -1;
        }
        var level = (byte)(power < FirstPsionic ? powers.Level(caster, power)
            : power < PowerLimit ? CombatStats.ClassLevel(world.Objects, caster, PsionicDiscipline) : DefaultLevel);
        var mask = targeting.AllegianceMask(power, (byte)(Allegiance(caster) & 7));
        var kind = new PowerRecord(powers.Record(power)).Kind;
        var range = kind == 6 ? targeting.ReachOf(power, level) : targeting.RangeAtLevel(power, level);
        var reach = targeting.ReachOf(power, level);
        var second = kind == 2 ? reach : 0;
        if (kind is 7 or 8 or 3 or 4 or 5)
        {
            return (CreatureFinder ?? FindCreature)(caster, x, y, range, mask);
        }
        var (cx, cy) = world.Actors.CachedPosition(caster);
        if (world.Obstructed(cx >> 4, cy >> 4, x / 16, y / 16) || world.Obstructed(cx >> 4, cy >> 4, secondX / 16, secondY / 16))
        {
            return NotInSight;
        }
        if (world.Areas.PixelDistance(cx, cy, x, y) > range)
        {
            return TooFar;
        }
        if (world.Areas.PixelDistance(x, y, secondX, secondY) > second)
        {
            return SecondTooFar;
        }
        return NoCreature;
    }

    private int Allegiance(int caster) => world.CombatRecords.CombatantOf(caster)[CombatRecords.Allegiance];
}
