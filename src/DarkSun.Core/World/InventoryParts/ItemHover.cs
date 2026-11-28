using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Inventory;

/// <summary>The line of text that names the item under the pointer in the character inventory: "Wooden Club".</summary>
// orig: overlay 175 sub_772EA exe 0x6E12A (named symbolic assembly, read against it; its far entry is 4265:002F); tests: InterfaceRowsTests
public sealed class ItemHover(GameWorld world)
{
    /// <summary>The cell that stands for the held item.</summary>
    public const int HeldCell = 0;

    /// <summary>The first of the secondary owner's six cells.</summary>
    public const int FirstSecondaryCell = 30;

    /// <summary>The number of the secondary owner's cells.</summary>
    public const int SecondaryCells = 6;

    private const int NodeSize = 10;
    private const int IndexAt = 4;
    private const int Limit = 0x28;
    private const int Separator = 0x1897;
    private const int NonMaterialFlag = 0x40;
    private const int MaterialMask = 0xF;

    /// <summary>The world whose items the cells hold.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The graph of the secondary owner, collected by the screen's opener (the far pointer DS:542E).</summary>
    // UNCERTAIN: DS:542E is taken to be the secondary owner's graph from this routine's use of it for the cells 30..35; SecondaryOwnerCells.Pointer sets it
    public byte[]? SecondaryGraph { get; set; }

    /// <summary>The graph node each of the secondary owner's six cells holds (the words from DS:9408).</summary>
    // UNCERTAIN: the table is read as the words at DS:93CC + 2 * cell for the cells 30..35; SecondaryOwnerCells.Pointer fills it
    public short[] SecondaryNodes { get; } = new short[SecondaryCells];

    private CombatRecords Records => World.CombatRecords;

    private PartsData Data => World.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    /// <summary>The text for a cell: the material of the item's template (when its class names one) and a space, then the item's name.</summary>
    /// <param name="cell">0 for the held item, 30..35 for the secondary owner's cells, any other cell of the character's map</param>
    // orig: sub_772EA exe 0x6E12A: the item pool index is the word at +4 of the node (10 bytes) of the held graph (3B6A:0040, node DS:17A0), of the secondary
    // graph (node DS:9408 + 2 * (cell - 30)) or of the selected character's graph (node DS:540C[cell]); its template (+10) below 0x270F whose class byte
    // (template +8) has bit 0x40 clear and a material class (low nibble) below 6 starts the text with the material's name (3B68:0000) and a space
    // (DS:1897, sub_2D2EB within 40 characters); a name (+18) in 0..0x270F is appended the same way from the name pool; the text goes to sub_772D1
    // C: a material class of 6 or more leaves the buffer as the stack had it (uninitialised); the text starts empty here
    // C: the cell is a signed word; the map and the graphs are not range-checked (a held node of -1 or a cell outside the map reads outside them in the
    // original; here it throws)
    public string Describe(int cell)
    {
        var state = World.Inventory.State;
        var item = (short)cell switch
        {
            HeldCell => ItemOf(state.HeldGraph, state.HeldNode),
            >= FirstSecondaryCell and < FirstSecondaryCell + SecondaryCells =>
                ItemOf(SecondaryGraph ?? throw new InvalidOperationException("The secondary owner's graph is not set."), SecondaryNodes[cell - FirstSecondaryCell]),
            _ => ItemOf(state.CharacterGraphs[state.SelectedActor], state.CellMap[cell]),
        };
        var record = Records.Item(item);
        var template = (ushort)CombatRecords.Word(record, CombatRecords.ItemType);
        var name = CombatRecords.Word(record, CombatRecords.ItemName);
        var text = string.Empty;
        if (template < ObjectStore.NoObject && ((sbyte)Records.Template(template)[CombatRecords.TypeClass] is var kind) && (kind & NonMaterialFlag) == 0
            && (kind & MaterialMask) < 6)
        {
            text = BoundedText.Append(Data.Material(kind & MaterialMask)!, Data.Text(Separator), Limit);
        }
        if (name >= 0 && name < ObjectStore.NoObject)
        {
            text = BoundedText.Append(text, GameText.CString(Records.Name(name)), Limit);
        }
        World.Inventory.Presentation.Message(text);
        return text;
    }

    private static int ItemOf(byte[] graph, int node) => new ContentEntry(graph, node).Index;
}
