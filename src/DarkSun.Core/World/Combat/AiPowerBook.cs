using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.World.Combat;

/// <summary>
/// The power book the combat AI casts from: for a creature (handle 4 or more) the powers of its character's spell list with the number of uses the
/// level of its spell slots and its hit points give, memorised the first time anything asks and kept in a cache of 28 creatures until combat ends;
/// for a party member the prepared-power bytes the memorising screens fill. Each power has one byte: the low nibble says the power is held, the
/// high nibble counts its uses.
/// </summary>
// orig: overlay 160 (exe 0x5D9xx): the cache sub_67980 exe 0x5D990 (find or memorise), sub_679D9 exe 0x5D9E9 (the memorising), sub_67B85 exe 0x5DB95
// (a free entry), sub_67C14 exe 0x5DC24, sub_67C42 exe 0x5DC52 (forget all), sub_67C79 exe 0x5DC89, sub_67CAB exe 0x5DCBB (position in a list),
// sub_67CE6 exe 0x5DCF6 (the power's byte), sub_67DEB exe 0x5DDFB (the usable powers), sub_68065 exe 0x5E075 (held), sub_6809C exe 0x5E0AC (the slots of
// a spell level), sub_684B2 exe 0x5E4C2 (the slot table), and sub_6518B exe 0x5AE4B (a use spent); all matched C except sub_6809C, sub_684B2 and sub_68065
// (mechanical asm). The cache is 3800:0000 (28 entries of 10 bytes: the handle, seven power bytes, a stamp), its entry count DS:0662, its stamp
// counter DS:0663; the party's bytes are 3800:0168 (4 x 0x8A) and its slot counters DS:4B08 (4 x 30)
// DIVERGENCE: the party's bytes and counters are filled by the memorising screens, which are not ported: they start at zero (a party member holds no
// power) and a test or host may set them; the cache starts empty as at the game's start
public sealed class AiPowerBook(GameWorld world)
{
    private const int Entries = 0x1C;
    private const int PowerSlots = 7;
    private const int PowersPerMember = 0x8A;
    private const int PartyCounterRow = 30;
    private const int FirstPriestPower = 0x45;
    private const int PriestCounters = 9;
    private const int SpellLevels = 9;
    private const int SlotClassMask = 3;
    private const int NoOwner = -1;
    private const int ListCapacity = 0xAB;
    private const int GroupCapacity = 0x13;
    private const int WisdomScore = 4;
    private const int SpellPowers = 0x8A;

    private readonly int[] _owner = NewOwners();
    private readonly byte[] _flags = new byte[Entries * PowerSlots];
    private readonly byte[] _stamp = new byte[Entries];
    private byte _count;
    private byte _stamps;

    /// <summary>The prepared-power bytes of the four party members, 0x8A powers each.</summary>
    // orig: 3800:0168 + 0x8A * member + power
    public byte[] PartyBytes { get; } = new byte[PartyRoster.Size * PowersPerMember];

    /// <summary>The remaining spell slots of the four party members, 30 bytes each (nine wizard levels, nine priest levels).</summary>
    // orig: DS:4B08 + 30 * member + level (powers below 0x45), DS:4B11 + 30 * member + level for the others
    public byte[] PartyCounters { get; } = new byte[PartyRoster.Size * PartyCounterRow];

    /// <summary>The word DS:1164 equal to 1 gives every party member 0x13 slots of every spell level.</summary>
    // UNCERTAIN: DS:1164 is a debug command-line option of _main, set only together with DS:11B0 (nothing else writes it): 0 in play, so the party never gets unlimited slots
    public bool PartyUnlimited { get; set; }

    private AiTables Tables => world.CombatAi.Tables;

    private static int[] NewOwners()
    {
        var owners = new int[Entries];
        Array.Fill(owners, NoOwner);
        return owners;
    }

    /// <summary>Forgets every memorised creature.</summary>
    // orig: sub_67C42 exe 0x5DC52 (matched), called at the end of a combat (sub_273B3 and sub_28BF2 through sub_7F81A)
    // orig: sub_7F81A exe 0x770CA (mapped by the gap audit: this reproduces it)
    public void Clear()
    {
        for (var entry = 0; entry < _count; entry++)
        {
            if (_owner[entry] != NoOwner)
            {
                Release(_owner[entry]);
            }
        }
    }

    // orig: sub_67C14 exe 0x5DC24 (matched)
    private bool Release(int handle)
    {
        var entry = Find(handle);
        if (entry < 0)
        {
            return false;
        }
        _owner[entry] = NoOwner;
        return true;
    }

    // orig: sub_67C79 exe 0x5DC89 (matched): the entry holding the handle, 0xFF for none
    private int Find(int handle)
    {
        for (var entry = 0; entry < _count; entry++)
        {
            if (_owner[entry] == handle)
            {
                return entry;
            }
        }
        return -1;
    }

    // orig: sub_67B85 exe 0x5DB95 (matched): the first free entry, else a new one, else the oldest
    // BUG (changed): the original starts its search for the oldest at 0 and compares unsigned bytes below it, so none ever qualifies and the entry it
    // returns is an uninitialised local; here entry 0 stands for it
    private int Allocate()
    {
        for (var entry = 0; entry < _count; entry++)
        {
            if (_owner[entry] == NoOwner)
            {
                return entry;
            }
        }
        if (_count < Entries)
        {
            return _count++;
        }
        _owner[0] = NoOwner;
        return 0;
    }

    /// <summary>The cache entry of a creature, memorising it when it has none.</summary>
    // orig: sub_67980 exe 0x5D990 (matched)
    public int Memorise(int handle)
    {
        var entry = Find(handle);
        if (entry < 0)
        {
            entry = Allocate();
            _owner[entry] = handle;
            _stamp[entry] = _stamps;
            _stamps++;
            Fill(handle);
        }
        return entry;
    }

    // orig: sub_679D9 exe 0x5D9E9 (matched): the uses of each spell level are the slots of that level times the creature's hit points over its
    // base hit points (8.8 fixed point, truncated); they are dealt out one at a time over the seven powers of its list whose level they belong to,
    // until none is left
    // BUG (changed): a base hit point word of zero is a division fault in the original (the program stops); here the ratio is zero and the fill goes on
    private void Fill(int handle)
    {
        var entry = Find(handle);
        if (entry < 0)
        {
            return;
        }
        var at = entry * PowerSlots;
        Array.Clear(_flags, at, PowerSlots);
        var records = world.CombatRecords;
        var combat = records.Combatant(world.Objects.Entry(handle).Index);
        var character = records.Character(records.CharacterOfCombatant(world.Objects.Entry(handle).Index));
        var baseHitPoints = (int)CombatRecords.Word(character, 8);
        var ratio = baseHitPoints == 0 ? 0 : ((long)CombatRecords.Word(combat, CombatRecords.HitPoints) << 8) / baseHitPoints;
        var scaled = new sbyte[SpellLevels + 1];
        for (scaled[0] = 1; scaled[0] <= SpellLevels; scaled[0]++)
        {
            var raw = (sbyte)SpellSlots(handle, SlotClassMask, scaled[0]);
            scaled[scaled[0]] = (sbyte)(((long)raw * ratio) >> 8);
        }
        var list = (sbyte)character[62];
        bool dealt;
        do
        {
            dealt = false;
            for (var slot = 0; slot < PowerSlots; slot++)
            {
                var power = Tables.SpellListPower(list, slot);
                scaled[0] = (sbyte)(power >= 0 ? Tables.PowerGroup(power) : 0);
                // UNCERTAIN: a negative group byte indexes the original's frame before the array; it is taken as no slots
                if (power >= 0 && scaled[0] is >= 0 and <= SpellLevels && scaled[scaled[0]] != 0)
                {
                    scaled[scaled[0]]--;
                    _flags[at + slot] = (byte)(((_flags[at + slot] >> 4) + 1 & 0xF) << 4 | 1);
                    dealt = true;
                }
            }
        }
        while (dealt);
    }

    // orig: sub_67CAB exe 0x5DCBB (matched): the position of a power (a signed byte) in the list a signed byte names, -1 for none or a list of 10 or more
    private int Position(int list, int power)
    {
        if ((sbyte)list >= 10)
        {
            return -1;
        }
        for (var slot = 0; slot < PowerSlots; slot++)
        {
            if (Tables.SpellListPower((sbyte)list, slot) == (sbyte)power)
            {
                return slot;
            }
        }
        return -1;
    }

    /// <summary>
    /// Where the byte of a power is: a party member's own, a creature's in the cache (memorising it); false when the creature's list lacks the
    /// power or the party row is past the table.
    /// </summary>
    // orig: sub_67CE6 exe 0x5DCF6 (matched): a null pointer for a creature whose list lacks the power
    private bool Locate(int handle, int power, out byte[] bytes, out int at)
    {
        (bytes, at) = (_flags, 0);
        if (handle < PartyRoster.Size)
        {
            (bytes, at) = (PartyBytes, handle * PowersPerMember + power);
            return (uint)at < (uint)bytes.Length;
        }
        var records = world.CombatRecords;
        var character = records.Character(records.CharacterOfCombatant(world.Objects.Entry(handle).Index));
        var slot = Position(character[62], power);
        if (slot < 0)
        {
            return false;
        }
        at = Memorise(handle) * PowerSlots + slot;
        return true;
    }

    /// <summary>Whether the actor holds the power.</summary>
    // orig: sub_68065 exe 0x5E075 (mechanical asm): the low nibble of the power's byte, false for no byte
    public bool Holds(int handle, int power) => Locate(handle, power, out var bytes, out var at) && (bytes[at] & 0xF) != 0;

    /// <summary>The uses of a power the actor has left: the high nibble of its byte, 0 for no byte.</summary>
    // orig: the byte of sub_67CE6 read as sub_64718 does (value > 0)
    public int Uses(int handle, int power) => Locate(handle, power, out var bytes, out var at) ? bytes[at] >> 4 : 0;

    /// <summary>Spends one use of a power.</summary>
    // orig: sub_6518B exe 0x5AE4B (matched): a party member decrements its slot counter of the power's level (the memorised byte is not touched);
    // a creature its byte's high nibble
    public void Spend(int handle, int power)
    {
        if (handle < PartyRoster.Size)
        {
            var at = handle * PartyCounterRow + Tables.PowerGroup(power) + (power < FirstPriestPower ? 0 : PriestCounters);
            if ((uint)at < (uint)PartyCounters.Length && PartyCounters[at] != 0)
            {
                PartyCounters[at]--;
            }
            return;
        }
        if (Locate(handle, power, out var bytes, out var index) && bytes[index] >> 4 > 0)
        {
            bytes[index] -= 0x10;
        }
    }

    /// <summary>The powers below 0x8A the actor holds whose kinds byte shares a bit with <paramref name="kinds"/> and, unless the group is 0xFF, whose group matches.</summary>
    /// <returns>the count of powers, at most 0xAB (0x13 for a group)</returns>
    // orig: sub_67DEB exe 0x5DDFB (matched): the group byte is 3FB9:019C + 7 * power, the kinds byte the one after; the buffer takes the first 0xAB (0x13)
    public int Usable(int handle, Span<short> into, int kinds, int group)
    {
        var limit = (byte)group == 0xFF ? ListCapacity : GroupCapacity;
        var count = 0;
        for (var power = 0; power < SpellPowers; power++)
        {
            if ((byte)group != 0xFF && (sbyte)Tables.PowerGroup(power) != (sbyte)group)
            {
                continue;
            }
            if ((Tables.PowerKinds(power) & (sbyte)kinds) == 0 || !Holds(handle, power))
            {
                continue;
            }
            if (count < limit && count < into.Length)
            {
                into[count] = (short)power;
            }
            count++;
        }
        return Math.Min(count, limit);
    }

    /// <summary>The spell slots of a spell level over the actor's three class slots whose class mask shares a bit with the mask.</summary>
    // orig: sub_6809C exe 0x5E0AC (mechanical asm): 0x13 for a party member while DS:1164 is 1; a class slot counts when its class byte is not 0, a
    // human's later slot only when its level is below the first slot's, and the class mask's low byte (3800:0118 + 4 * class) tests against the mask;
    // the count is sub_684B2 over the slot's level and the wisdom score (sub_68B7C(actor, 4))
    public int SpellSlots(int handle, int mask, int level)
    {
        if (handle < PartyRoster.Size && PartyUnlimited)
        {
            return 0x13;
        }
        var records = world.CombatRecords;
        var character = records.Character(records.CharacterOfCombatant(world.Objects.Entry(handle).Index));
        var total = 0;
        for (var slot = 0; slot < 3; slot++)
        {
            var classId = (sbyte)character[CombatRecords.ClassIds + slot];
            if (classId == 0)
            {
                continue;
            }
            if (slot != 0 && character[CombatRecords.Race] == 1
                && !((sbyte)character[CombatRecords.ClassLevels + slot] < (sbyte)character[CombatRecords.ClassLevels]))
            {
                continue;
            }
            if ((AiTables.ClassMask(classId) & (uint)mask & 0xFF) == 0)
            {
                continue;
            }
            Span<sbyte> scores = [(sbyte)character[CombatRecords.ClassLevels + slot], (sbyte)CombatStats.AbilityScore(world.Objects, handle, WisdomScore)];
            total += (sbyte)SlotsOfLevel(classId, scores, level);
        }
        return total;
    }

    // orig: sub_684B2 exe 0x5E4C2 (mechanical asm): the class's packed rows (DS:0664 + class) each give, for the score in turn (the class level, then
    // the wisdom score), a number of slots: half the score rounded by the row's parity, less the spell level and the row's offset, clamped to
    // 0 and the row's limit (DS:0678 + 2 * row)
    private int SlotsOfLevel(int classId, ReadOnlySpan<sbyte> scores, int level)
    {
        var total = 0;
        var packed = Tables.SlotRows(classId);
        for (var turn = 0; packed != 0 && turn < scores.Length; turn++, packed >>= 4)
        {
            var row = Tables.SlotLimit(packed & 0xF);
            var offset = ((row & 0xF0) >> 4) - 1;
            var parity = row & 1;
            var limit = (row & 0xF00) >> 8;
            int score = scores[turn];
            var count = score - (score + parity) / 2 - (level + offset);
            if (count == 1 && ((score & 1) ^ parity) == 0)
            {
                count++;
            }
            total += Math.Min(Math.Max(count, 0), limit);
        }
        return (sbyte)total;
    }
}

/// <summary>The upkeep of a party member's psionic powers at the start of a round.</summary>
// orig: sub_66E47 exe 0x5CD77 (mechanical asm, overlay 159), called by sub_61A34 for every combatant it resets; sub_66B9C exe 0x5CACC (mechanical asm)
// UNCERTAIN: the call map names it the AI's memorising; the code is the upkeep of the prepared (active) psionic powers of a party member
public sealed class PsionicUpkeep(GameWorld world)
{
    private const int Powers = 0x22;
    private const int PreparedBit = 1;
    private const int FirstPsionicDescriptor = 0x8A;
    private const int HoldPower = 0x13;
    private const int PsionicDiscipline = 12;
    private const int DownStatus = (int)CombatStatus.OutCold;

    /// <summary>The cast of a prepared power again (caster, target, descriptor, level); the power engine's direct cast when null.</summary>
    // DIVERGENCE: a seam for tests, which have no gate tables; the original calls sub_7D830
    public Action<int, int, int, byte>? CastOverride { get; set; }

    /// <summary>
    /// For a party member, each prepared psionic power is cast again on its target (the member itself, or for power 19 the target of its effect of
    /// kind 0x40 sourced from the member) and its upkeep cost is taken from the psionic points when the member is present, not down, and can pay;
    /// otherwise the power is forgotten.
    /// </summary>
    public void Run(int handle)
    {
        if (handle >= PartyRoster.Size)
        {
            return;
        }
        for (var power = 0; power < Powers; power++)
        {
            if (world.Objects.Entry(handle).Kind == ObjectKind.None || (sbyte)Record(handle)[CombatRecords.Status] >= DownStatus || !CanPay(handle, power))
            {
                // orig: the else branch at 0x5CE8C: a prepared power of a member that cannot keep it goes through sub_66F8D
                if ((Flags(handle, power) >> PreparedBit & 1) != 0)
                {
                    world.Flow.End.ForgetPower(handle, power);
                }
                continue;
            }
            var target = handle;
            if (power == HoldPower)
            {
                var effects = world.Effects;
                for (var index = 0; effects is not null && index < effects.Table.Count && handle == target; index++)
                {
                    if (effects.Table.Kind(index) == (byte)EffectKind.StrengthBorrowed && effects.Table.Source(index) == handle)
                    {
                        target = effects.Table.Owner(index);
                    }
                }
            }
            var level = CombatStats.ClassLevel(world.Objects, handle, PsionicDiscipline);
            if (CastOverride is { } cast)
            {
                cast(handle, target, power + FirstPsionicDescriptor, (byte)level);
            }
            else
            {
                // orig: sub_7D830(handle, target, power + 0x8A, level, 0, 0, 0, 0, far null counter, display 1)
                world.Powers.DirectCast(handle, target, power + FirstPsionicDescriptor, (byte)level, 0, 0, 0, 0, null, 1);
            }
            var combat = world.CombatRecords.CombatantOf(handle);
            CombatRecords.SetWord(combat, CombatRecords.PsionicPoints, CombatRecords.Word(combat, CombatRecords.PsionicPoints) - world.CombatAi.Tables.UpkeepCost(power));
        }
    }

    // orig: sub_66B9C exe 0x5CACC (mechanical asm): a party member's power that is prepared (bit 1) and whose upkeep cost (3FB9:0002 + 8 * power) its psionic
    // points (the combat record of its catalog entry, +2, signed) cover
    private bool CanPay(int handle, int power) =>
        handle < PartyRoster.Size && (Flags(handle, power) >> PreparedBit & 1) != 0
        && world.CombatAi.Tables.UpkeepCost(power) <= CombatRecords.Word(world.CombatRecords.CombatantOf(handle), CombatRecords.PsionicPoints);

    private byte Flags(int handle, int power) => world.CombatState.PowerFlags[handle * Powers + power];

    // the combat record numbered by the handle itself, not through the catalog
    private Span<byte> Record(int handle) => world.CombatRecords.Combatant(handle);
}
