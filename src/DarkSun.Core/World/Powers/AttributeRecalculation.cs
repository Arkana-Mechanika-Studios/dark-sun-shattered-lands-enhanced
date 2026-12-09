using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Powers;

/// <summary>
/// The recalculation of a combatant's six attributes (the combat record's bytes at +0x22) from its character's base values, its
/// effects and the items it holds.
/// </summary>
// orig: sub_83B48 exe 0x7B758 (mechanical asm; the switch tables at exe 0x7BA84 are read from the bytes); the effect list's first
// position for the actor is effect_lower_bound sub_7F1E9 exe 0x76A99 (the stub 428F:00B1) and the list of what it holds sub_2BACD
// exe 0x20ECD; tests: PowerEffectsTests
public static class AttributeRecalculation
{
    private const int Attributes = 6;
    private const int BaseAttributeOffset = 0x1B;
    private const int Cap = 0x19;
    private const int BonusItemFirst = 0xFA;
    private const int ItemBonusSmall = 0x10;
    private const int ItemBonusLarge = 0x20;

    // the position bytes (+17) of the worn cells: the 14 cells of the body and the hands; the backpack's begin at 14
    private const int WornPositions = 14;

    /// <summary>
    /// Recalculates the attributes of an actor that is a combatant with a character; any other actor is left alone.
    /// </summary>
    /// <remarks>
    /// Two working tables of six words start as the character's base values (signed bytes): a floor and a sum. The effects of the actor
    /// add to them: kind 63 raises the floor of attribute 0 to 24 and flags the floors as used; kinds 64 to 68 add their auxiliary
    /// byte (signed) to the sum of attribute 0, kept between 3 and 24; kind 19 flags attributes 3 and 4 to be set to 3. Each item the
    /// actor holds whose special byte (+15) is 0xFA..0xFF belongs to attribute special - 0xFA, with its byte at +14: below 0x10 it
    /// is added to the sum; from 0x10 to 0x1F it raises the floor (and flags it as used); 0x20 and above takes
    /// (value - 31) off the sum. Each attribute is then the sum, or the higher of sum and floor when the floors are flagged, or 3
    /// for attributes 3 and 4 when the kind-19 flag is set; a value above 25 becomes 25.
    /// </remarks>
    // C: the stores are bytes and the compares with 0x19 are signed bytes, so a negative stays; the item's byte +14 is an unsigned byte
    // in the range tests and a signed byte (cbw) in the sum, which agree below 0x10; the sums are words
    // BUG: every item the actor holds is counted whatever its position, so an ability item in the backpack does as much as one worn
    public static void Run(GameWorld world, short actor)
    {
        ArgumentNullException.ThrowIfNull(world);
        var objects = world.Objects;
        if (ActorFootprint.Character(objects, actor) is not { } characterIndex)
        {
            return;
        }
        var records = world.CombatRecords;
        var combatIndex = objects.Entry(actor).Index;
        var character = records.Character(characterIndex);
        Span<short> floor = stackalloc short[Attributes];
        Span<short> sum = stackalloc short[Attributes];
        for (var attribute = 0; attribute < Attributes; attribute++)
        {
            floor[attribute] = sum[attribute] = (sbyte)character[BaseAttributeOffset + attribute];
        }
        var (floorUsed, fixedThree) = (false, false);
        var effects = world.Effects ?? throw new Scripting.ScriptUnsupportedException("The world holds no effects.");
        var table = effects.Table;
        // orig: the owner is read before the position is compared with the count, also at the end of the list
        for (var index = table.LowerBound(actor); table.Owner(index) == actor && index < table.Count; index++)
        {
            switch ((sbyte)table.Kind(index))
            {
                case 0x13:
                    fixedThree = true;
                    break;
                case 0x3F:
                    floorUsed = true;
                    floor[0] = (short)Math.Max(floor[0], (short)0x18);
                    break;
                case >= 0x40 and <= 0x44:
                    sum[0] = (short)(sum[0] + (sbyte)table.Auxiliary(index));
                    sum[0] = Math.Min(sum[0], (short)0x18);
                    sum[0] = Math.Max(sum[0], (short)3);
                    break;
            }
        }
        var held = world.Contents.Gather(actor);
        for (var entry = 0; entry < held.Count; entry++)
        {
            if (held[entry].Kind != ObjectKind.Item)
            {
                continue;
            }
            var item = records.Item(held[entry].Index);
            var special = item[CombatRecords.ItemSpecial];
            if ((uint)(special - BonusItemFirst) > Attributes - 1 || !ItemCounts(item[CombatRecords.ItemSlot], world.Fixed))
            {
                continue;
            }
            var attribute = special - BonusItemFirst;
            var value = item[CombatRecords.ItemCooldown];
            if (value < ItemBonusSmall)
            {
                sum[attribute] = (short)(sum[attribute] + (sbyte)value);
            }
            else if (value < ItemBonusLarge)
            {
                floorUsed = true;
                floor[attribute] = value > floor[attribute] ? value : floor[attribute];
            }
            else
            {
                sum[attribute] = (short)(sum[attribute] - (short)(value - 31));
            }
        }
        var combatant = records.Combatant(combatIndex);
        for (var attribute = 0; attribute < Attributes; attribute++)
        {
            var at = CombatRecords.Abilities + attribute;
            if (attribute is 3 or 4 && fixedThree)
            {
                combatant[at] = 3;
            }
            else if (floorUsed)
            {
                combatant[at] = (byte)(sum[attribute] > floor[attribute] ? sum[attribute] : floor[attribute]);
            }
            else
            {
                combatant[at] = (byte)sum[attribute];
            }
            if ((sbyte)combatant[at] > Cap)
            {
                combatant[at] = Cap;
            }
        }
    }

    /// <summary>Whether an item at this position byte (+17) counts towards the attributes.</summary>
    // C: the item step of Run (see its BUG): every item counts in the Classic mode
    internal static bool ItemCounts(byte position, bool fixedMode) =>
        // FIX(ability-items-count-when-carried): only an item worn on the body or held in a hand (positions 0 to 13) counts
        !fixedMode || (uint)(sbyte)position < WornPositions;
}
