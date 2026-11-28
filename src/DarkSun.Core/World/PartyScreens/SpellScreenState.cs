using DarkSun.Core.Objects;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The cells the party's spell and psionic screen (overlay 198) and the psionic power picker (overlay 196) keep in the data segment: what each member's screen
/// lists, the list itself and the group picture.
/// </summary>
// orig: DS:4AE0 (the priest spell level of each slot), DS:4AE4 (the wizard spell level), DS:4AE8 (the kind of list), DS:9CE2 (the power group), the list DS:9B86
// with its count DS:9B84 and the copy DS:9CE0, and the group picture DS:9B82, DS:9CDE and DS:30F4; the member whose screen it is is 3931:025B
// (InventoryState.SelectedActor); tests: SpellScreenViewTests
public sealed class SpellScreenState
{
    /// <summary>The party slots the per-slot cells hold.</summary>
    public const int Slots = PartyRoster.Size;

    /// <summary>The entries the list holds (the words DS:9B86 to DS:9CDD).</summary>
    public const int Capacity = 0xAC;

    /// <summary>The kinds of list: none, priest spells, wizard spells and psionic powers.</summary>
    public const byte NoList = 0;
    public const byte PriestSpells = 1;
    public const byte WizardSpells = 2;
    public const byte PsionicPowers = 3;

    /// <summary>The kind of list each slot's screen shows.</summary>
    // orig: DS:4AE8 + slot
    public byte[] Kind { get; } = new byte[Slots];

    /// <summary>The spell level whose priest spells each slot's screen lists.</summary>
    // orig: DS:4AE0 + slot, read as a signed byte
    public byte[] PriestLevel { get; } = new byte[Slots];

    /// <summary>The spell level whose wizard spells each slot's screen lists.</summary>
    // orig: DS:4AE4 + slot, read as a signed byte
    public byte[] WizardLevel { get; } = new byte[Slots];

    /// <summary>The group of psionic powers each slot's screen lists (the picker cycles it 0 to 2).</summary>
    // orig: DS:9CE2 + slot; compared with the low six bits of the byte at +3 of a power's record (3FB9:0003 + 8 * power)
    // UNCERTAIN: the picker names its group with the table at DS:30FA (Kinetics, Metabolic, Telepath and Psi-port, texts of four words in the executable), so the
    // group is taken to be the psionic discipline; the spell screen asks the same cell for its psionic list
    public byte[] PowerGroup { get; } = new byte[Slots];

    /// <summary>The list of spells or powers the screen shows: spell numbers, or power numbers for a psionic list; the words after <see cref="Count"/> are stale.</summary>
    // orig: DS:9B86, words
    public short[] Entries { get; } = new short[Capacity];

    /// <summary>The number of entries the list holds.</summary>
    // orig: DS:9B84
    public short Count { get; set; }

    /// <summary>Set when the screen of the shown member has both a priest level and a wizard level.</summary>
    // orig: word DS:4ADE, set by the screen's opener (sub_8F535 exe 0x88015) and the list callback (sub_8FAB2 exe 0x88592) when DS:4AE0 and DS:4AE4 of the member are both not 0
    // UNCERTAIN: the name; only the writes were read
    public short BothKinds { get; set; }

    /// <summary>The number of entries of the list the screen last built (a copy of <see cref="Count"/>).</summary>
    // orig: DS:9CE0
    public short Listed { get; set; }

    /// <summary>The class group of the member whose screen it is: the low four bits of the character record's word +18, 0 when the member has no character.</summary>
    // orig: DS:9B82
    public short GroupId { get; set; }

    /// <summary>The ICON chunk of the group picture: 0xBE4 to 0xBE7 for the class groups 1, 2, 4 and 8, whatever it was before for any other.</summary>
    // orig: DS:9CDE
    public short GroupIconId { get; set; }

    /// <summary>The group picture once it is loaded; it stays until the screen is closed.</summary>
    // orig: the far pointer DS:30F4
    public IPieceBitmap? GroupIcon { get; set; }
}
