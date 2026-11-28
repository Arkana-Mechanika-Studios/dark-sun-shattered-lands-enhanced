namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The effect screen of a party member (window 0x2CEC of overlay 187): a list of the effects on the member followed by the psionic powers the member has
/// prepared, each of which the player can end. This type holds the list's words and the two rules that end an entry; the window, its drawing and its callbacks
/// are not part of it yet.
/// </summary>
// orig: overlay 187: sub_86F62 exe 0x7F142 (matched C), sub_86FBD exe 0x7F19D (matched C); the words are DS:9396 (the list, three bytes an entry) and DS:9401
// (the number of effect entries); the member shown is 3931:025B; tests: EffectScreenTests
public sealed partial class EffectScreen(GameWorld world)
{
    /// <summary>The entries the list holds (effects and prepared powers together).</summary>
    public const int ListSize = 0x23;

    /// <summary>The bytes of an entry: its effect kind is the first.</summary>
    public const int EntrySize = 3;

    /// <summary>The mode of <see cref="Dismiss"/> that ends an effect of the list, and the mode that clears a prepared power.</summary>
    public const byte EndEffect = 0;
    public const byte EndPreparedPower = 1;

    // the powers the list may show prepared are 0x18 to 0x21 except these; bit 1 of the power's flag byte says it is prepared
    private const int FirstListedPower = 0x18;
    private const int PowerEnd = 0x22;
    private const byte PreparedMask = 0x02;
    private static readonly int[] UnlistedPowers = [0x19, 0x1A, 0x1D, 0x1F, 0x20];

    // an effect whose parameter is 0x8A to 0xAB belongs to the psionic power parameter - 0x8A
    private const int FirstPowerParameter = 0x8A;
    private const int PowerParameterEnd = 0xAC;
    private const int FlagsPerMember = 0x22;

    /// <summary>The world whose party the screen shows.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The list: <see cref="EntrySize"/> bytes an entry, the effect kind first.</summary>
    // orig: DS:9396 (35 entries of 3 bytes, up to DS:93FF)
    public byte[] List { get; } = new byte[ListSize * EntrySize];

    /// <summary>The number of entries of the list that are effects; the prepared powers follow them.</summary>
    // orig: DS:9401
    public short EffectCount { get; set; }

    /// <summary>The member whose effects are shown.</summary>
    // orig: 3931:025B
    public short Member => World.Inventory.State.SelectedActor;

    /// <summary>The effect kind of a list entry, as the signed byte it is stored as.</summary>
    public sbyte Kind(int index) => (sbyte)List[index * EntrySize];

    /// <summary>
    /// The power that the list entry <paramref name="index"/> stands for when it is one of the prepared powers: the entry counts on from the effect entries, and
    /// the powers 0x18 to 0x21 (not 0x19, 0x1A, 0x1D, 0x1F and 0x20) whose bit 1 is set in the member's flag byte are counted until the entry's turn.
    /// </summary>
    /// <param name="index">The list index (at least <see cref="EffectCount"/> for a prepared power).</param>
    /// <returns>The power index; 0x21 when the list has fewer prepared powers than the index asks for.</returns>
    // orig: sub_86F62 exe 0x7F142 (matched): cx = index + 1 - DS:9401, dx = 0x18; while cx is not 0 and dx is below 0x22: a power that is not one of the five and
    // has bit 1 of 37F0:0077 + 0x22 * member + dx set takes 1 off cx; dx goes up; the answer is dx - 1
    // C: cx is a word; an index below the effect count starts it at 0 or below, and a start below 0 never reaches 0, so the loop runs to dx = 0x22 and answers 0x21
    public int PreparedPower(int index)
    {
        var count = unchecked((short)(index + 1 - EffectCount));
        var power = FirstListedPower;
        while (count != 0 && power < PowerEnd)
        {
            if (!UnlistedPowers.Contains(power) && (World.Psionics.Flags(Member, power) & PreparedMask) != 0)
            {
                count--;
            }
            power++;
        }
        return power - 1;
    }

    /// <summary>
    /// Ends an entry of the list. Mode 0 ends the effect: the first effect of the member with the entry's kind is found, a psionic effect the member cast on
    /// themselves loses its power's prepared bit, and the effect is removed. Mode 1 clears the prepared bit of the power the entry stands for.
    /// </summary>
    /// <param name="mode"><see cref="EndEffect"/> or <see cref="EndPreparedPower"/>; any other mode does nothing.</param>
    /// <param name="index">The list index.</param>
    // orig: sub_86FBD exe 0x7F19D (matched; member of the lifted unit of sub_86F62): mode 0 takes the kind byte of DS:9396 + 3 * index, scans the effect list
    // (3BF6:0106, ten bytes a record, DS:1E24 records) for the first record of the member's (word +0) with that kind (signed byte +6), and stops without one; a
    // record whose parameter (word +4) is from 0x8A to 0xAB (signed) and whose source (word +2) is the member clears bit 1 of the byte 37F0:0077 + 0x22 * member
    // + parameter - 0x8A; then sub_7ED32 (ActorEffects.RemoveSerial) removes the record's serial from the member; mode 1 clears bit 1 of the byte of the power
    // sub_86F62 gives for the index
    // C: the kind compares as signed bytes; the parameter's range test is signed; the scan ends at the first match
    // DIVERGENCE: a list index outside the list's 35 entries is ignored (the original reads the words after DS:9396); a world without effects has no record to
    // find; a flag byte outside the party's rows is not written (the original writes whatever lies there)
    public void Dismiss(byte mode, int index)
    {
        switch (mode)
        {
            case EndEffect:
                EndListedEffect(index);
                break;
            case EndPreparedPower:
                ClearPrepared(PreparedPower(index));
                break;
        }
    }

    private void EndListedEffect(int index)
    {
        if ((uint)index >= ListSize || World.Effects is not { } effects)
        {
            return;
        }
        var table = effects.Table;
        var kind = Kind(index);
        var found = -1;
        for (var i = 0; i < table.Count && found == -1; i++)
        {
            if ((sbyte)table.Kind(i) == kind && table.Owner(i) == Member)
            {
                found = i;
            }
        }
        if (found == -1)
        {
            return;
        }
        var parameter = table.Parameter(found);
        if (parameter >= FirstPowerParameter && parameter < PowerParameterEnd && table.Source(found) == Member)
        {
            ClearPrepared(parameter - FirstPowerParameter);
        }
        effects.RemoveSerial(Member, table.Serial(found));
    }

    // clears bit 1 of the member's flag byte of a power (the byte at 37F0:0077 + 0x22 * member + power)
    private void ClearPrepared(int power)
    {
        var at = Member * FlagsPerMember + power;
        var flags = World.CombatState.PowerFlags;
        if ((uint)at < (uint)flags.Length)
        {
            flags[at] &= unchecked((byte)~PreparedMask);
        }
    }
}
