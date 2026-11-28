using System.Text;
using DarkSun.Content.Gff;
using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Persistence;

/// <summary>
/// What a game does for the characters of its party outside the world's rules: the saved-character file the roster adds from and the creation exports to, the world object and equipment a new member
/// gets, the class a member takes, and the powers and names the creation reads. One instance serves the creation screen (<see cref="ICreationServices"/>), the roster and the class window.
/// </summary>
/// <param name="world">the world whose party the characters are in</param>
/// <param name="tables">the executable's creation tables</param>
/// <param name="characters">the saved-character file (the player's save folder's copy of CHARSAVE.GFF)</param>
/// <param name="resource">RESOURCE.GFF, whose TEXT chunks hold the names the creation proposes</param>
/// <param name="editSlot">the slot of the character the creation is editing, or -1 for a new one (the equipment pass reads it)</param>
// orig: the services the character creation and the roster call: sub_71268 / sub_70866's vm_resource_read (CACT), sub_71485 (the names), sub_70113 (CharacterExport), sub_70C51 (StartingEquipmentPass),
// the placement block of sub_6FCEC (MemberPlacement), sub_8E430 (PartyClassAdder); tests: PartyCharactersTests
// DIVERGENCE: the character file is the player's save folder's copy, never the game's; ClearActionTable (sub_88F90) is left at its default (the table is not modelled)
public sealed class PartyCharacters : ICreationServices
{
    private readonly GameWorld _world;
    private readonly GffArchive? _resource;
    private readonly Func<int> _editSlot;

    /// <summary>The services over a world and the player's files.</summary>
    public PartyCharacters(GameWorld world, CreationTables tables, SavedCharacterFile characters, GffArchive? resource = null, Func<int>? editSlot = null)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        Tables = tables ?? throw new ArgumentNullException(nameof(tables));
        File = characters ?? throw new ArgumentNullException(nameof(characters));
        _resource = resource;
        _editSlot = editSlot ?? (() => -1);
        Rules = new CharacterRules(world, tables);
        SpellChunks = new SlotSpellChunks(world, characters);
        Export = new CharacterExport(world, characters, characters, SpellChunks);
        Placement = new MemberPlacement(world);
        var equipment = new StartingEquipment(world, tables, (handle, template, priority) =>
            (world.ItemTrade.Instantiate ?? throw new InvalidOperationException("The world's item trade has no instantiator (ActorCreationServices.Attach)."))(handle, template, priority));
        Equipment = new StartingEquipmentPass(world, equipment);
        ClassAdder = new PartyClassAdder(Rules, world.Spells, Equipment);
        ClassRules = new PartyClassRules(Rules, tables);
    }

    /// <summary>The executable's creation tables.</summary>
    public CreationTables Tables { get; }

    /// <summary>The saved-character file.</summary>
    public SavedCharacterFile File { get; }

    /// <summary>The character rules.</summary>
    public CharacterRules Rules { get; }

    /// <summary>The export of a member to the character file.</summary>
    public CharacterExport Export { get; }

    /// <summary>The spell tables of a slot as chunks of the character file.</summary>
    public SlotSpellChunks SpellChunks { get; }

    /// <summary>The placement of a new member in the world.</summary>
    public MemberPlacement Placement { get; }

    /// <summary>The starting equipment pass.</summary>
    public StartingEquipmentPass Equipment { get; }

    /// <summary>The rule that gives a member a class.</summary>
    public PartyClassAdder ClassAdder { get; }

    /// <summary>The rule that says which classes a member may take.</summary>
    public PartyClassRules ClassRules { get; }

    /// <summary>Whether every one of the nineteen places of the roster holds a character.</summary>
    // orig: sub_71268 (CharacterRoster.IsComplete) between sub_71419 and sub_71455
    public bool RosterComplete()
    {
        File.Open();
        try
        {
            return DarkSun.Core.Characters.CharacterRoster.IsComplete(this);
        }
        finally
        {
            File.Close();
        }
    }

    /// <inheritdoc />
    public int? SavedCharacterId(int chunk) => File.ReadId(chunk);

    /// <inheritdoc />
    public string? NameText(int id) => _resource?.ReadChunk(GffTag.Parse("TEXT"), id) is { } text ? Encoding.Latin1.GetString(text) : null;

    /// <summary>The host's spell and psionic screen and effect screen, which a finished creation returns to when the member was last on one (null: none).</summary>
    public Func<int, bool>? SpellScreen { get; set; }

    /// <inheritdoc cref="SpellScreen"/>
    public Func<int, bool>? EffectScreen { get; set; }

    /// <inheritdoc />
    public bool OpenSpells(int slot) => SpellScreen?.Invoke(slot) ?? false;

    /// <inheritdoc />
    public bool OpenEffects(int slot) => EffectScreen?.Invoke(slot) ?? false;

    /// <inheritdoc />
    public void ForgetPower(int slot, int power) => _world.Spells.ForgetPower(slot, power);

    /// <inheritdoc />
    public void LearnPower(int slot, int power) => _world.Spells.LearnPower(slot, power);

    /// <inheritdoc />
    public void SetUpSpellLists(int slot, int preserverLevel, int priestClass, bool arcane, bool divine) =>
        _world.Spells.SetUpSpellLists(slot, preserverLevel, priestClass, arcane, divine);

    /// <inheritdoc />
    // orig: sub_70C51 (slot), with the edit slot DS:0E9C
    public void GiveStartingEquipment(int slot) => Equipment.Run(slot, _editSlot());

    /// <inheritdoc />
    // orig: sub_70113
    public void ExportCharacter(int slot) => Export.Export(slot);

    /// <inheritdoc />
    // orig: the placement block of sub_6FCEC
    public void PlaceMember(int slot) => Placement.Place(slot);
}
