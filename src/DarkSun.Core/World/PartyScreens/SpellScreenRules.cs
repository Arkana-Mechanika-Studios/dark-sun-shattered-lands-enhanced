using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The rules the party's spell and psionic screen (overlay 198) asks of the game: which psionic powers a member's list shows, and whether a party
/// slot is out of play for the screen's list. The screen itself (its drawing and callbacks) is not part of this type.
/// </summary>
// orig: overlay 198: sub_90F6F exe 0x89A4F (mechanical asm), sub_9106D exe 0x89B4D (matched); overlay 191: sub_89184 exe 0x81664 (mechanical asm); tests:
// PartyScreenRulesTests, FirstCastableLevelTests
public sealed class SpellScreenRules(GameWorld world)
{
    /// <summary>The level argument that asks for the powers of every level.</summary>
    public const byte AnyLevel = 0xFF;

    /// <summary>The psionic powers the table holds.</summary>
    public const int Powers = 0x22;

    /// <summary>The most powers a list of one level holds.</summary>
    public const int LevelLimit = 0x0E;

    /// <summary>The most powers the list of every level holds.</summary>
    public const int FullLimit = 0x2A;

    // the group byte of a power's record (3FB9:0003 + 8 * power): bits 0..5 the level, bit 6 and bit 7 the kind
    private const int GroupByte = 3;
    private const int LevelMask = 0x3F;
    private const int SecondKind = 0x40;
    private const int ThirdKind = 0x80;

    // effect kind 0x32 (the condition a descriptor 132 adds, the maintainers' notes (not published))
    // UNCERTAIN: what the condition means for the screen is not traced; the list greys the member who holds it
    private const int UnavailableEffect = 0x32;

    private const int ActiveStatus = (int)CombatStatus.Okay;

    /// <summary>The world whose party is listed.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>
    /// Lists the psionic powers the member has: the powers 0 to 0x21 the member knows, of the level asked for (any level for <see cref="AnyLevel"/>) and
    /// of a kind the mask asks for. The powers go into <paramref name="output"/> when there is one; with none they are only counted. Returns the count,
    /// or the limit when the list is full.
    /// </summary>
    /// <param name="member">The party member.</param>
    /// <param name="level">The level the power's group byte holds in its low six bits, or <see cref="AnyLevel"/>.</param>
    /// <param name="kinds">The kinds wanted: 4 the powers whose group byte has bit 6, 2 those without it, 1 those with bit 7 (bit 7 adds 1 to either).</param>
    /// <param name="output">Where the powers go, or null to count them.</param>
    // orig: sub_90F6F exe 0x89A4F (mechanical asm, overlay 198; checked against the asm): the limit is 0x2A for any level and 0x0E for one; the power is
    // kept when 41DD:0039 (PsionicPermission.Knows) holds, the level (byte & 0x3F) equals the level asked for, and the kind bits meet the mask
    // C: the level and the mask are bytes (the caller's words are read at their low byte); a level of 0xFF cannot equal a level of at most 0x3F, so it is
    // tested before; the kind of a power is (bit 6 ? 4 : 2) | (bit 7 ? 1 : 0)
    // C: with an output a full list returns the limit at once, at the next power that matches; the count never goes past it. A list that is not
    // full is counted to the last power
    public int ListPowers(int member, byte level, byte kinds, ushort[]? output)
    {
        var limit = level == AnyLevel ? FullLimit : LevelLimit;
        var count = 0;
        for (var power = 0; power < Powers; power++)
        {
            if (!World.Psionics.Knows(member, power))
            {
                continue;
            }
            var group = World.PowerTable?.PsionicRecordByte(power, GroupByte) ?? 0;
            if (level != AnyLevel && (group & LevelMask) != level)
            {
                continue;
            }
            var kind = ((group & SecondKind) != 0 ? 4 : 2) | ((group & ThirdKind) != 0 ? 1 : 0);
            if ((kinds & kind) == 0)
            {
                continue;
            }
            if (output is not null)
            {
                if (limit <= count)
                {
                    return limit;
                }
                output[count] = (ushort)power;
            }
            count++;
        }
        return count;
    }

    /// <summary>
    /// Whether the screen treats a party slot as out of play: the slot holds no character, or its combat status is not 1, or it holds effect 0x32.
    /// </summary>
    // orig: sub_9106D exe 0x89B4D (matched): the character pool DS:1661 + 0x47 * slot, word +16 zero -> 1; the combat pool DS:1665 + 0x3A * slot, byte
    // +28 not 1 -> 1; else sub_7F1C9 (CombatRules.HasEffect, exe 0x76A79) of the slot and 0x32
    // C: the slot indexes the two pools directly, not through the catalog (the party's slots are the pools' first four records)
    public bool IsOutOfPlay(int slot)
    {
        var records = World.CombatRecords;
        if (CombatRecords.Word(records.Character(slot), CombatRecords.CharacterExternalId) == 0)
        {
            return true;
        }
        if (records.Combatant(slot)[CombatRecords.Status] != ActiveStatus)
        {
            return true;
        }
        return World.Rules.HasEffect(slot, UnavailableEffect);
    }

    // the last spell level tried
    private const int LastLevel = 0x16;

    // the powers whose caster level caps the first level: the first of the first kind and the first of the second
    private const int FirstKindPower = 0;
    private const int SecondKindPower = 0x45;

    /// <summary>
    /// The caster level of a member for a power (sub_89636). The default is the power effects' (<see cref="PowerEffects.CasterLevel"/>); a test or a host can supply
    /// another.
    /// </summary>
    public Func<int, int, int>? CasterLevelOf { get; set; }

    /// <summary>
    /// Finds the first spell level above a level at which a member has spells to cast: a level whose spells the member can cast now and whose slots the member has.
    /// While the party does not have unlimited slots the level is also held down to half the caster level, rounded up.
    /// </summary>
    /// <param name="slot">The party member.</param>
    /// <param name="kind">The kind of spell: 1 for the first, 2 for the second.</param>
    /// <param name="start">The level to start after; the levels from the one above it to 0x16 are tried.</param>
    /// <returns>The level, 0 when none is found.</returns>
    // orig: sub_89184 exe 0x81664 (mechanical asm; a6 the member, a8 the kind, a10 the level): the level, a byte, is raised by 1 and tried while it is at most 0x16
    // (signed): 41E8:002F (SpellLists.CastableCount: the member, a null list, the kind and the level) and sub_6809C (AiPowerBook.SpellSlots with the same) must both
    // answer nonzero, and the first level they do is kept; then with DS:1164 zero (AiPowerBook.PartyUnlimited false): the kind 1 gives sub_89636 (caster level) of the
    // member and power 0, the kind 2 of power 0x45, plus 1 as a byte, which is halved by an arithmetic shift of the byte, and the level is held to it when it is higher
    // C: the level and the cap are signed bytes (the shift is arithmetic, the compare signed); the kind is a byte read as a signed word for its two tests
    // DIVERGENCE: any other kind leaves the cap's local uninitialised in the original and compares the level with whatever the stack held; here the level is not capped
    // UNCERTAIN: the caster level of a power below 0x8A is 0 in PowerEffects.CasterLevel until the school tables of sub_89636 are read, so with the default the cap is 0
    public int FirstCastableLevel(int slot, int kind, int start)
    {
        var found = (sbyte)0;
        var level = unchecked((sbyte)(start + 1));
        while (level <= LastLevel)
        {
            if (World.SpellLists.CastableCount(slot, (byte)kind, level) != 0 && World.CombatAi.Book.SpellSlots(slot, (byte)kind, level) != 0)
            {
                found = level;
                break;
            }
            level++;
        }
        if (World.CombatAi.Book.PartyUnlimited || (sbyte)kind is not (1 or 2))
        {
            return found;
        }
        var cap = unchecked((sbyte)((CasterLevelOf ?? DefaultCasterLevel)(slot, (sbyte)kind == 1 ? FirstKindPower : SecondKindPower) + 1));
        cap >>= 1;
        return found > cap ? cap : found;
    }

    private int DefaultCasterLevel(int slot, int power) => new PowerEffects(World).CasterLevel(slot, power);
}
