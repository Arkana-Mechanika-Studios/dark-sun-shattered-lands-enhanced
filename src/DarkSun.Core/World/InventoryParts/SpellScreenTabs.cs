using System.Buffers.Binary;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.World.Inventory;

/// <summary>Which list a party member's spell and psionic screen shows: it keeps the kind, the spell levels and the power group of the member valid and picks another list when the shown one is empty.</summary>
// orig: overlay 176 sub_7B052 exe 0x72362 (named symbolic assembly, read against it; its jumps at link 266F, 26BB, 26C5 are inside it); tests: SpellScreenTabsTests
public sealed class SpellScreenTabs(GameWorld world)
{
    private const byte WizardKind = 2;
    private const byte PriestKind = 1;
    private const byte NoGroup = CastGroups.NoGroup;

    private readonly CastGroups _groups = new(world);

    /// <summary>The world whose party is checked.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    private SpellScreenState State => World.SpellScreenState;

    /// <summary>
    /// Makes the member's screen state valid. With a list showing: a member with no character is reset; else the wizard level and the priest level are each
    /// moved to the first castable level when the kept one is not the level found below it, and the power group is moved to the last group the member has a
    /// sphere word for when it is none or has no word. With no list showing: a member with a character gets the first castable levels and the first group
    /// with a power, one without has its levels zeroed and is reset. Then a list that is empty (or no list at all for a member with a character) is replaced by
    /// the first of the priest list, the wizard list and the power list that has anything, or by none.
    /// </summary>
    /// <param name="member">the party slot (0..3)</param>
    // orig: sub_7B052 exe 0x72362 (a0 the slot): DS:4AE8 + slot is the kind (0 none, 1 priest spells, 2 wizard spells, 3 psionic powers), DS:4AE0 / 4AE4 the priest /
    // wizard level, DS:9CE2 the power group, the character record DS:1661 + 0x47 * slot word +16 the member exists, the sphere words 37F0:0000 + 7 * slot + 2 * group;
    // sub_89184 (SpellScreenRules.FirstCastableLevel) of (slot, kind, level - 1) as a byte; sub_7B203 (CastGroups.NextWithPowers) of -1
    // C: the levels are signed bytes (cbw) when compared and tested for more than zero; the level before is passed as a byte, so a level of 0 reaches the
    // routine as 0xFF and starts it at 0
    // C: the group is a signed byte when it indexes the sphere words (cbw); the only value that is not a group is 0xFF
    // C: sub_7B203 is asked of the selected member (3931:025B), not of the slot being checked
    // DIVERGENCE: a slot outside 0..3 is not handled; a group above 2 reads the words past the member's row, here zero past the table
    public void Validate(int member)
    {
        var state = State;
        var present = Present(member);
        if (state.Kind[member] != SpellScreenState.NoList)
        {
            if (!present)
            {
                Reset(member);
            }
            else
            {
                Settle(member);
            }
        }
        else if (present)
        {
            state.WizardLevel[member] = (byte)World.SpellScreens.FirstCastableLevel(member, WizardKind, 0);
            state.PriestLevel[member] = (byte)World.SpellScreens.FirstCastableLevel(member, PriestKind, 0);
            state.PowerGroup[member] = _groups.NextWithPowers(-1);
        }
        else
        {
            state.WizardLevel[member] = 0;
            state.PriestLevel[member] = 0;
            Reset(member);
        }
        Choose(member, present);
    }

    // the part for a member with a character and a list showing: the levels, then the power group
    private void Settle(int member)
    {
        var state = State;
        var rules = World.SpellScreens;
        var wizard = (sbyte)rules.FirstCastableLevel(member, WizardKind, (byte)(state.WizardLevel[member] - 1));
        if ((sbyte)state.WizardLevel[member] != wizard)
        {
            state.WizardLevel[member] = (byte)rules.FirstCastableLevel(member, WizardKind, 0);
        }
        var priest = (sbyte)rules.FirstCastableLevel(member, PriestKind, (byte)(state.PriestLevel[member] - 1));
        if ((sbyte)state.PriestLevel[member] != priest)
        {
            state.PriestLevel[member] = (byte)rules.FirstCastableLevel(member, PriestKind, 0);
        }
        var group = state.PowerGroup[member];
        if (group != NoGroup && SphereWord(member, (sbyte)group) != 0)
        {
            return;
        }
        state.PowerGroup[member] = NoGroup;
        for (var candidate = 0; candidate < CastGroups.GroupCount; candidate++)
        {
            if (SphereWord(member, candidate) != 0)
            {
                state.PowerGroup[member] = (byte)candidate;
            }
        }
    }

    // the tail: when what is showing is empty (or nothing shows for a member with a character) the screen takes the first list that has something
    private void Choose(int member, bool present)
    {
        var state = State;
        var kind = state.Kind[member];
        var empty = kind switch
        {
            SpellScreenState.PriestSpells => state.PriestLevel[member] == 0,
            SpellScreenState.WizardSpells => state.WizardLevel[member] == 0,
            SpellScreenState.PsionicPowers => state.PowerGroup[member] == NoGroup,
            _ => kind == SpellScreenState.NoList && present,
        };
        if (!empty)
        {
            return;
        }
        if ((sbyte)state.PriestLevel[member] > 0)
        {
            state.Kind[member] = SpellScreenState.PriestSpells;
        }
        else if ((sbyte)state.WizardLevel[member] > 0)
        {
            state.Kind[member] = SpellScreenState.WizardSpells;
        }
        else if (state.PowerGroup[member] != NoGroup)
        {
            state.Kind[member] = SpellScreenState.PsionicPowers;
        }
        else
        {
            Reset(member);
        }
    }

    private void Reset(int member)
    {
        State.Kind[member] = SpellScreenState.NoList;
        State.PowerGroup[member] = NoGroup;
    }

    private bool Present(int member) => CombatRecords.Word(World.CombatRecords.Character(member), CombatRecords.CharacterExternalId) != 0;

    // the word of the member's sphere row for a group: 37F0:0000 + 7 * member + 2 * group
    private short SphereWord(int member, int group)
    {
        var spheres = World.Spells.Spheres;
        var at = member * SpellMemory.SphereRow + group * 2;
        return at >= 0 && at + 2 <= spheres.Length ? BinaryPrimitives.ReadInt16LittleEndian(spheres.AsSpan(at)) : (short)0;
    }
}
