using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Inventory;

/// <summary>The lines that tell what a character attacks with: the weapons it holds, and for a party member the attacks of its classes.</summary>
// orig: overlay 176 sub_7B39C exe 0x726AC (named symbolic assembly, read against it; the shared tails of the overlay are at link 2A8F = the next attack, 2A98 =
// the end and 2A9F = sub_7B55F); tests: InterfaceRowsTests
public sealed class AttackLines(GameWorld world)
{
    private const int RowHeight = 7;
    private const int Attacks = 3;

    /// <summary>The world whose records are read.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    private CombatRecords Records => World.CombatRecords;

    private PartsData Data => World.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    /// <summary>
    /// Draws the lines of an actor: the first ranged weapon it holds, then the first melee weapon and the next one, each as <see cref="ItemRows"/> gives it;
    /// and for a party member the dice of each of its three attack slots between angle brackets (the first slot only when no melee weapon was drawn).
    /// </summary>
    /// <param name="window">the window drawn into</param>
    /// <param name="actor">the actor's handle</param>
    /// <param name="x">the left edge of the lines, in window coordinates</param>
    /// <param name="y">the top of the first line; each line is 7 pixels high</param>
    /// <param name="foreground">the text colour</param>
    /// <param name="background">the shade colour</param>
    /// <returns>the number of lines drawn</returns>
    // orig: sub_7B39C exe 0x726AC: sub_2BACD(actor), then three finds with sub_6362A (previous -2 and distance 2; previous -2 and distance 1; the second find's
    // result and distance 1, only when that one found a weapon), each drawn by sub_7B55F (the item of the entry's index, +4) which moves the line down by 7
    // per row; the first slot is skipped later when the second find drew rows. An actor of 4 or more ends it; else for each slot 0..2 whose attack count
    // byte (character record +43 + slot) is not 0: sub_83A5C (blows, dice, sides, bonus), '<', sub_7B7A1 with the bonus plus the strength bonus sub_6898D,
    // '>', drawn by sub_29C30, 7 lower
    // C: the actor handle is unsigned in the test for the party (a negative handle is not a party member); the combat record is taken from the catalog
    // index without a kind check
    public int Draw(IWindowCanvas window, int actor, int x, int y, int foreground, int background)
    {
        ArgumentNullException.ThrowIfNull(window);
        var lines = 0;
        var firstSlot = true;
        var list = new AttackList();
        list.Collect(World, actor);
        var rows = new ItemRows(World);
        var found = WeaponLines.None;
        for (var slot = 0; slot < Attacks; slot++)
        {
            found = WeaponLines.Next(list, Records, slot, found);
            if (found == WeaponLines.None)
            {
                continue;
            }
            var drawn = rows.Draw(window, list.Index(found), x, y, foreground, background, actor);
            y += drawn * RowHeight;
            lines += drawn;
            if (slot == 1 && drawn != 0)
            {
                firstSlot = false;
            }
        }
        if ((ushort)actor >= PartyRoster.Size)
        {
            return lines;
        }
        for (var slot = 0; slot < Attacks; slot++)
        {
            if ((slot == 0 && !firstSlot) || Records.CharacterOf(actor)[CombatRecords.AttackCounts + slot] == 0)
            {
                continue;
            }
            var (blows, dice, sides, bonus) = World.Rules.WeaponDice(actor, slot);
            var shown = World.Fixed ? DiceText.ShownBlows(blows, CombatStats.SpeedClass(World, actor), true) : blows;
            var text = DiceText.Format(Data, shown, dice, sides,
                (short)(bonus + CombatStats.StrengthDamage(World.Objects, actor)), World.Fixed);
            window.DrawText($"<{text}>", x, y, foreground, background);
            y += RowHeight;
            lines++;
        }
        return lines;
    }
}
