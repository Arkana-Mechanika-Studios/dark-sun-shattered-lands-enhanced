using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Combat;

/// <summary>
/// The combat engine's scratch: the per-combatant arrays of the data segment 37BD (and two of 3931), which the region banks do not
/// save, and the loose DS words combat keeps. Arrays are indexed by the combatant's pool index (the catalog index of a handle), 42 entries.
/// </summary>
// orig: 37BD:xxxx arrays (combat call map section 0), cleared by sub_619A2 exe 0x57382; sub_636D2 exe 0x590B2, sub_63876 exe 0x59256
public sealed class CombatState(ObjectStore objects, Func<byte[]>? waiting = null, Func<BorlandRandom>? random = null)
{
    private readonly byte[] _ownWaiting = new byte[Pool];
    /// <summary>Combatants in the pool.</summary>
    public const int Pool = 42;

    /// <summary>The initiative of a combatant that has none (out of the round).</summary>
    public const short NoInitiative = -1;

    /// <summary>The handle word meaning no actor.</summary>
    public const int NoActor = ObjectStore.NoObject;

    /// <summary>Action permission bit: the combatant has moves left.</summary>
    public const int HasMoves = 0x01;

    /// <summary>Action permission bit: an attack is available.</summary>
    public const int CanAttack = 0x02;

    /// <summary>Action permission bit: the turn was delayed (done for now, initiative kept).</summary>
    public const int TurnDone = 0x10;

    /// <summary>Initiative (a combatant's slot in the round); -1: none.</summary>
    // orig: 37BD:00D9 + 4 * pool
    // C: the table is zero in the executable's data until the first combat start fills it (rows of non-combatants keep 0 for the bytes below)
    public short[] Initiative { get; } = new short[Pool];

    /// <summary>Tie-break roll.</summary>
    // orig: 37BD:00DB + 4 * pool
    public short[] TieBreak { get; } = new short[Pool];

    /// <summary>Action permission words, 42 x u16 (the maintainers' notes (not published); not actor targets): 1 move, 2 attack, 0x10 action pending; 0x3FF at round start (other bits UNCERTAIN).</summary>
    // orig: 37BD:01D5 + 2 * pool
    public ushort[] ActionWords { get; } = new ushort[Pool];

    /// <summary>The planned target handle of the AI.</summary>
    // orig: 3931:01DD + 2 * pool (the call map also names it 37BD:01DD)
    public short[] PlannedTarget { get; } = new short[Pool];

    /// <summary>The "wait" flags.</summary>
    // orig: 3931:0231 + pool
    // DIVERGENCE: shared with OrderPath.Reactions (the same original array); a state made without a world keeps its own
    public byte[] Waiting => waiting?.Invoke() ?? _ownWaiting;

    /// <summary>Target found by the AI (1) or not (FF).</summary>
    // orig: 37BD:0085 + pool
    public byte[] TargetFound { get; } = new byte[Pool];

    /// <summary>The direction of the first attack made against each combatant this round (FF for none); the flank and backstab tests compare later attacks with it. The headless projection calls it <c>attack_direction</c>.</summary>
    // orig: 37BD:005B + pool
    public byte[] FirstAttackDirection { get; } = new byte[Pool];

    /// <summary>Set when the combatant was hurt or acted.</summary>
    // orig: 37BD:00AF + pool
    public byte[] Acted { get; } = new byte[Pool];

    /// <summary>The blows each attacker has used this round (0x63 once it is exhausted). The headless projection calls it <c>attack_count</c>.</summary>
    // orig: 37BD:0181 + pool
    public byte[] BlowsUsed { get; } = new byte[Pool];

    /// <summary>The swing counter of an attack.</summary>
    // orig: 37BD:01AB + pool
    public byte[] Swings { get; } = new byte[Pool];

    private readonly short[] _moves = new short[Pool];

    /// <summary>Consecutive steps of the last mover.</summary>
    // orig: 37BD:0000
    public short StepCount { get; set; }

    /// <summary>The last actor that stepped.</summary>
    // orig: 37BD:0002
    public short LastStepper { get; set; }

    /// <summary>The cursor of the target-cycling command; 9999 at round start.</summary>
    // orig: 37BD:0229
    // C: zero in the executable's data until the first combat start sets it to 9999
    public ushort CycleCursor { get; set; }

    /// <summary>The enchantment of the ammunition the attack code last looked at; the attack resolver counts the larger of it and the weapon's, and adds it to the damage.</summary>
    // orig: 37BD:0006
    public byte AmmunitionEnchant { get; set; }

    /// <summary>The death queue: count and handles.</summary>
    // orig: 37BD:0004 (count), 37BD:0007 (words)
    public short DeathCount { get; set; }

    public short[] DeathQueue { get; } = new short[Pool];

    /// <summary>The combat animation mode: 1 animates movement (the default), 0 uses the stepper that jumps tile by tile.</summary>
    // orig: DS:11AC, 1 in the executable's initial data; 0 picks the combat stepper sub_2FE55
    public short AnimationMode { get; set; } = 1;

    /// <summary>The round clock: counts to 10, then resets and ticks the minute counter.</summary>
    // orig: 3C80:0000 (sub_80560 reads it, sub_808D4 counts it)
    // orig: sub_80560 exe 0x780C0 (mapped by the gap audit: this reproduces it)
    public byte RoundClock { get; set; }

    /// <summary>The minute-like counter the periodic tick uses (counts to 60).</summary>
    // orig: 3C80:0001 (sub_808FE)
    public byte MinuteClock { get; set; }

    /// <summary>The handle whose player turn is open.</summary>
    // orig: DS:4B75
    // C: zero in the executable's data until combat sets it (the playthrough's load shows 0)
    public int TurnActor { get; set; }

    /// <summary>The pre-combat active actor, restored when combat ends.</summary>
    // orig: DS:0BC1; -1 (none) in the executable's data, as the playthrough observation's load shows
    public short SavedActor { get; set; } = -1;

    /// <summary>Set by the turn focus: the command menu is due for the actor.</summary>
    // orig: DS:0BC3
    public short MenuDue { get; set; }

    /// <summary>The actor the camera was last focused on.</summary>
    // orig: DS:0BC7
    public short FocusedActor { get; set; }

    /// <summary>The game time the camera was last focused.</summary>
    // orig: DS:0BD5
    public int FocusedAt { get; set; }

    /// <summary>Set at combat start, so the first new round does not tick the clocks.</summary>
    // orig: DS:055A; 1 in the executable's data (the playthrough observation's load shows it), the combat start sets it again
    public bool FirstRound { get; set; } = true;

    /// <summary>The byte that the combat music id is derived from (id + 0x0F at the start, id - 0x0F at the end).</summary>
    // orig: byte 3931:02AE
    // UNCERTAIN: what stores it is not traced
    public byte MusicByte { get; set; }

    // orig: DS:494A, DS:494C, DS:496C, DS:496E, DS:4946, DS:4964, DS:4966, DS:4968 (the eight attack and turn scratch words below, in this order)

    /// <summary>The target of the attack being made.</summary>
    public short AttackTarget { get; set; }

    /// <summary>The direction of the attack being made.</summary>
    public short AttackDirection { get; set; }

    /// <summary>The footprint distance of the attack being made.</summary>
    public short AttackDistance { get; set; }

    /// <summary>The target the player clicked.</summary>
    public short ClickedTarget { get; set; }

    /// <summary>The AI's mode of the turn.</summary>
    public short AiMode { get; set; }

    /// <summary>The moves the actor had at the start of its turn.</summary>
    public short TurnMoves { get; set; }

    /// <summary>The pixel row of the actor at the start of its turn.</summary>
    public short TurnY { get; set; }

    /// <summary>The pixel column of the actor at the start of its turn.</summary>
    public short TurnX { get; set; }

    /// <summary>When nonzero, combat flow does not re-form the party when combat ends (zero in play; only <c>CombatFlow</c> reads it).</summary>
    // orig: word DS:496A
    // UNCERTAIN: what sets it is not traced
    public short SuppressPartyReform { get; set; }

    /// <summary>The saved selected party member of the combat snapshot.</summary>
    // orig: DS:4C4C (the saved orders themselves are the order table's headers, DS:4C4E)
    public short SavedSelected { get; set; }

    /// <summary>The moves left of a combatant.</summary>
    // orig: 37BD:022B + 2 * pool
    public short Moves(int pool) => _moves[pool];

    public void SetMoves(int pool, short value) => _moves[pool] = value;

    /// <summary>The action permission word of a handle: the word when it is a combatant with a live initiative, else 0.</summary>
    // orig: sub_636D2 exe 0x590B2 matched: catalog kind 2 and 37BD:00D9[4 * pool] != -1
    public int Actions(int handle)
    {
        var (kind, index) = objects.Entry(handle);
        if (kind != ObjectKind.Combatant || Initiative[index] == NoInitiative)
        {
            return 0;
        }
        return ActionWords[index];
    }

    /// <summary>Grants action permission bits; 0 ends the turn (the initiative is consumed and the word cleared).</summary>
    // orig: sub_63876 exe 0x59256 matched: acts only when sub_2D38F finds the combatant's character
    public void GrantActions(int handle, int bits)
    {
        if (ActorFootprint.Character(objects, handle) is null)
        {
            return;
        }
        var index = objects.Entry(handle).Index;
        if (bits == 0)
        {
            Initiative[index] = NoInitiative;
            ActionWords[index] = 0;
            return;
        }
        ActionWords[index] |= (ushort)bits;
    }

    /// <summary>A byte of a combatant's 58-byte combat record, by pool index.</summary>
    public byte Field(int pool, int offset) => Record(pool)[offset];

    public void SetField(int pool, int offset, byte value) => Record(pool)[offset] = value;

    /// <summary>A word of a combatant's combat record, by pool index.</summary>
    public short Word(int pool, int offset) => System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(Record(pool)[offset..]);

    public void SetWord(int pool, int offset, short value) => System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(Record(pool)[offset..], value);

    private Span<byte> Record(int pool)
    {
        var stride = objects.Layout.Stride(ObjectKind.Combatant);
        return (objects.Pool(ObjectKind.Combatant) ?? throw new Scripting.ScriptUnsupportedException("The Combatant pool is not loaded."))
            .AsSpan(pool * stride, stride);
    }

    /// <summary>The C library random numbers combat draws from: the world's one generator.</summary>
    // orig: seed DS:4122
    public BorlandRandom Random => random?.Invoke() ?? _ownRandom;

    private readonly BorlandRandom _ownRandom = new();

    /// <summary>The prepared-power flags of the four party members, 34 slots each (bit 1: prepared).</summary>
    // orig: 37F0:0077 + 0x22 * member + slot
    public byte[] PowerFlags { get; } = new byte[4 * 0x22];

    /// <summary>sub_6E311: count dice of the sides (the dice helper's roll with no bonus).</summary>
    // orig: sub_6E311 exe 0x648C1 (matched)
    public int Roll(int count, int sides) => Dice.Roll(Random.Next, count, sides);

    /// <summary>The pool index of a handle's combatant record.</summary>
    public int PoolIndex(int handle) => objects.Entry(handle).Index;

    private static short[] NewFilled(short value)
    {
        var array = new short[Pool];
        Array.Fill(array, value);
        return array;
    }

    private static byte[] NewFilledBytes(byte value)
    {
        var array = new byte[Pool];
        Array.Fill(array, value);
        return array;
    }
}
