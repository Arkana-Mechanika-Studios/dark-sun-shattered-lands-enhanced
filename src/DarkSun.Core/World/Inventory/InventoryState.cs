using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Inventory;

/// <summary>
/// The inventory screens' state cells: the selected actor, the secondary owner, the held item and its graph, the character graphs and
/// the cell map, the six-cell container and the item-details / item-use context (part "sinv" owns it; the others read and write it
/// through the members their routines use).
/// </summary>
// orig: the maintainers' notes (not published): 3931:025B, DS:179C, DS:179E / 17A0, 3B6A:0040, DS:541A, DS:540C, DS:5410..5418,
// DS:05E6 / 05EA, DS:494E / 4952 / 4956, DS:33BC / 0846 / 9CF6, DS:4AF5 / 4AF7, DS:54F9 / 54FB / 54FC, DS:4AF9, 3781:0357
public sealed class InventoryState(PartyRoster party, WorldRegisters registers)
{
    /// <summary>A state of its own (tests): the held owner on a roster and the money in registers nobody else reads.</summary>
    public InventoryState()
        : this(new PartyRoster(), new WorldRegisters())
    {
    }

    /// <summary>No secondary owner (the ordinary character inventory).</summary>
    public const int NoSecondary = ObjectStore.NoObject;

    /// <summary>The guest handle's start value (DS:179E, which is also the held owner), as the party roster has it.</summary>
    public const short GuestHandle = PartyRoster.InitialGuestHandle;

    /// <summary>The cells of the character screen's map: 0..3 are the portraits, 4..17 worn, 18..29 stored, 36..47 the two open containers.</summary>
    public const int Cells = 48;

    /// <summary>The bytes of a graph buffer (80 nodes of 10 bytes).</summary>
    public const int GraphBytes = 800;

    /// <summary>The selected party actor.</summary>
    // orig: 3931:025B
    public short SelectedActor { get; set; }

    /// <summary>The secondary owner; 9999 for the ordinary character inventory.</summary>
    // orig: DS:179C
    public short SecondaryOwner { get; set; } = NoSecondary;

    /// <summary>The held owner handle (the object the cursor's item is moved under): the party guest's handle word, 0x20B from the game's start.</summary>
    // orig: DS:179E, one word with the party guest's handle (PartyRoster.GuestHandle, sub_742A5 sets it to 0x20B)
    public short HeldOwner { get => (short)party.GuestHandle; set => party.GuestHandle = value; }

    /// <summary>The selected node of the held graph; -1 for an empty cursor.</summary>
    // orig: DS:17A0
    public short HeldNode { get; set; } = -1;

    /// <summary>The party's money: script name slot 0x2A, one cell with <see cref="WorldRegisters.Money"/>.</summary>
    // orig: 3781:0357 (u32), the cell the name pointer table binds to slot 0x2A
    public uint Currency { get => unchecked((uint)registers.Money); set => registers.Money = unchecked((int)value); }

    /// <summary>The held graph: the held owner's contents, collected by the operations that move the held item.</summary>
    // orig: 3B6A:0040 (80 nodes; the first item's pool index at 3B6A:0044)
    public byte[] HeldGraph { get; set; } = EmptyGather(GuestHandle);

    /// <summary>The four party characters' graphs.</summary>
    // orig: DS:541A (four far pointers, stride 4), allocated by the screen's opener
    public byte[][] CharacterGraphs { get; set; } = [new byte[GraphBytes], new byte[GraphBytes], new byte[GraphBytes], new byte[GraphBytes]];

    /// <summary>The cell map: the graph node shown in each cell, -1 for none. Cells 0..3 and 30..35 are never written by a rebuild.</summary>
    // orig: DS:540C (far pointer to 48 words; null before the opener and after the closer)
    public short[] CellMap { get; set; } = new short[Cells];

    /// <summary>Whether the active actor's character and combat record pointers are set (DS:119C / 11A0, set by the inventory's opener and never
    /// cleared by its closer).</summary>
    public bool ActiveRecordsSet { get; set; }

    /// <summary>Whether the cell map exists (the far pointer DS:540C is not null).</summary>
    public bool CellMapPresent { get; set; }

    /// <summary>The container selection words in memory order: 5410, 5412, 5414, 5416, 5418.</summary>
    // orig: DS:5410..5418
    public short[] SelectionWords { get; } = new short[5];

    /// <summary>The graph node of the open container's parent when it is stored in another container, else 0.</summary>
    // orig: DS:5410 (set by sub_6652D)
    public short ContainerParent { get => SelectionWords[0]; set => SelectionWords[0] = value; }

    /// <summary>The character cell that holds the container open in the lower region (cells 36..41, a pack).</summary>
    // orig: DS:5412
    public short PackCell { get => SelectionWords[1]; set => SelectionWords[1] = value; }

    /// <summary>The character cell that holds the container open in the upper region (cells 42..47, a pouch).</summary>
    // orig: DS:5414
    public short PouchCell { get => SelectionWords[2]; set => SelectionWords[2] = value; }

    /// <summary>Whether a pack is open in cells 36..41.</summary>
    // orig: DS:5416
    public bool PackOpen { get => SelectionWords[3] != 0; set => SelectionWords[3] = (short)(value ? 1 : 0); }

    /// <summary>Whether a pouch is open in cells 42..47.</summary>
    // orig: DS:5418
    public bool PouchOpen { get => SelectionWords[4] != 0; set => SelectionWords[4] = (short)(value ? 1 : 0); }

    /// <summary>The six-cell container's owner (9999: none).</summary>
    // orig: DS:05E6
    public short SixCellOwner { get; set; } = NoSecondary;

    /// <summary>The six-cell container's state flag.</summary>
    // orig: DS:05EA
    public short SixCellState { get; set; }

    /// <summary>The six-cell container's graph.</summary>
    // orig: DS:494E (far pointer to an 80-node graph)
    public byte[] SixCellGraph { get; set; } = new byte[GraphBytes];

    /// <summary>The six-cell container's cell nodes.</summary>
    // orig: DS:4956 (six words)
    public short[] SixCellNodes { get; } = new short[6];

    /// <summary>The item-details window's item (pool index; -1 none).</summary>
    // orig: DS:33BC
    public short DetailsItem { get; set; } = -1;

    /// <summary>The item-details display toggle.</summary>
    // orig: DS:0846
    public short DetailsToggle { get; set; } = 1;

    /// <summary>The item-details use flag.</summary>
    // orig: DS:9CF6
    public short DetailsUse { get; set; }

    /// <summary>The pending portrait-target descriptor.</summary>
    // orig: DS:4AF5
    public short PendingDescriptor { get; set; }

    /// <summary>Whether a portrait target is pending.</summary>
    // orig: DS:4AF7
    public short PortraitTarget { get; set; }

    /// <summary>The active cast / item index (a spell, or an item pool index in item mode; 9999 none).</summary>
    // orig: DS:54F9
    public short ActiveIndex { get; set; }

    /// <summary>The active mode (3: item; 255: none).</summary>
    // orig: DS:54FB
    public byte ActiveMode { get; set; }

    /// <summary>The active source actor.</summary>
    // orig: DS:54FC
    public byte ActiveActor { get; set; }

    /// <summary>The active prompt / resource id.</summary>
    // orig: DS:4AF9
    public ushort ActivePrompt { get; set; }

    /// <summary>The character-dialog flag the screens read.</summary>
    // orig: DS:11DA
    // 1 in the executable's data: the title / main loop runs while it is set (the playthrough observation's load shows 1)
    public short CharacterDialog { get; set; } = 1;

    /// <summary>A graph buffer after a gather of an owner with no contents: node 0 is the terminator (operation -1, count 0) carrying the owner.</summary>
    // orig: sub_2BACD exe 0x20ECD on an owner without contents; the load gathers the guest's graph into the held buffer
    public static byte[] EmptyGather(short owner)
    {
        var buffer = new byte[GraphBytes];
        buffer[0] = 0xFF;
        buffer[6] = (byte)owner;
        buffer[7] = (byte)(owner >> 8);
        return buffer;
    }
}
