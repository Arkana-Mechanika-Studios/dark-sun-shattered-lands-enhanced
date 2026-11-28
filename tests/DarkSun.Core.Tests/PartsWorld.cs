using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>
/// A small world for the inventory work's tests: the party (handles 0..3, combat and character records 0..3), an item pool of 60 records, eight item
/// templates, a held item (handle 342) and the executable's texts the hand-over messages read. The layout is the one of <see cref="Step6ScontainerTests"/>
/// (whose world is fixed to one actor and one chest).
/// </summary>
internal sealed class PartsWorld
{
    public const int Held = 342;
    public const int PackBase = 300;
    public const int Pool = 60;

    private const int DataSegment = 297312;
    private const int LoadTable = 299168;
    private const int MaterialTable = 264832;
    private const int CombatStride = 58;
    private const int CharacterStride = 71;

    public GameWorld World { get; }
    public ObjectStore Store { get; }
    public byte[] Items { get; } = new byte[Pool * 21];
    public byte[] Templates { get; } = new byte[8 * 20];
    public byte[] Combat { get; } = new byte[8 * CombatStride];
    public byte[] Characters { get; } = new byte[8 * CharacterStride];
    public byte[] Catalog { get; }
    public Spy Host { get; } = new();

    public PartsWorld()
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        void At(ObjectKind kind, int field, int offset) => offsets[((int)kind - 1) * ObjectLayout.FieldCount + field] = (short)offset;
        At(ObjectKind.Item, 72, 0);
        At(ObjectKind.Item, 82, 2);
        At(ObjectKind.Item, 1, 4);
        At(ObjectKind.Item, 79, 8);
        At(ObjectKind.Item, 4, 10);
        At(ObjectKind.Item, 85, 17);
        At(ObjectKind.Item, 2, 18);
        At(ObjectKind.Combatant, 6, 31);                             // the load field the placement validator searches for: a word of the combat record
        At(ObjectKind.Combatant, 71, 4);
        At(ObjectKind.Combatant, 72, 6);
        foreach (var (link, at) in new[] { (77, 8), (78, 10), (79, 12), (80, 14), (81, 16) })
        {
            At(ObjectKind.Combatant, link, at);
        }
        At(ObjectKind.Character, 72, 16);
        At(ObjectKind.ItemTemplate, 16, 15);
        var types = new byte[ObjectLayout.FieldCount];
        types[1] = 0x16;
        types[2] = (byte)ObjectKind.Name;
        types[4] = (byte)ObjectKind.ItemTemplate;
        types[71] = (byte)ObjectKind.Character;
        types[6] = 0x12;
        types[72] = 0x12;
        types[82] = 0x13;
        types[85] = types[16] = 0x10;
        foreach (var link in new[] { 77, 78, 79, 80, 81 })
        {
            types[link] = 0x15;
        }
        var edges = new short[ObjectLayout.Kinds * ObjectLayout.EdgeWords];
        short[] item = [2, 1, 79];
        item.CopyTo(edges, 0);
        edges[16] = 2;
        short[] combatant = [71, 0, 77, 78, 79, 80, 81];
        combatant.CopyTo(edges, ObjectLayout.EdgeWords);
        edges[ObjectLayout.EdgeWords + 16] = 6;
        var layout = new ObjectLayout(offsets, types, [21, CombatStride, 25, CharacterStride, 20], edges);
        Catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        for (var i = 0; i < Pool; i++)
        {
            Word(Items, i * 21 + 4, 9999);
            Word(Items, i * 21 + 8, 9999);
            Word(Items, i * 21 + 18, 9999);
        }
        for (var member = 0; member < 8; member++)
        {
            foreach (var at in new[] { 8, 10, 12, 14, 16 })
            {
                Word(Combat, member * CombatStride + at, 9999);
            }
            Word(Combat, member * CombatStride + 4, member);
            Word(Characters, member * CharacterStride + 16, 1);
        }
        for (var member = 0; member < 4; member++)
        {
            Handle(member, ObjectKind.Combatant, member);
        }
        Store = new ObjectStore(layout, Catalog, [Items, Combat, new byte[25 * 4], Characters, Templates]) { FreeItemRecord = Pool - 1 };
        World = new GameWorld(Store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(0),
            new LoggedScriptWorld(_ => { }));
        World.ItemUse.Presentation = Host;
        World.ItemUse.Services = Host;
        World.Inventory.Presentation = Host;
        var exe = Executable();
        World.Inventory.Tables = InventoryTables.FromExecutable(exe);
        World.InterfaceData = PartsData.FromExecutable(exe);
        World.Inventory.State.HeldOwner = Held;
    }

    public static void Word(byte[] bytes, int at, int value) => BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(at), (short)value);

    public Span<byte> Item(int index) => Items.AsSpan(index * 21, 21);

    public Span<byte> Template(int index) => Templates.AsSpan(index * 20, 20);

    /// <summary>Sets the catalog entry of a handle.</summary>
    public void Handle(int handle, ObjectKind kind, int index)
    {
        Catalog[handle * 3] = (byte)kind;
        BinaryPrimitives.WriteInt16LittleEndian(Catalog.AsSpan(handle * 3 + 1), (short)index);
    }

    /// <summary>Describes an item record: its external id (stored negated), template and storage position.</summary>
    public void Describe(int item, int id, int template, int position, int count = 1)
    {
        var row = Item(item);
        BinaryPrimitives.WriteInt16LittleEndian(row, (short)-id);
        BinaryPrimitives.WriteInt16LittleEndian(row[2..], (short)count);
        BinaryPrimitives.WriteInt16LittleEndian(row[10..], (short)template);
        row[17] = (byte)position;
    }

    /// <summary>Puts items into a member's pack, the first one given at the head of the chain the member's pack link names.</summary>
    public void Pack(int member, params int[] items)
    {
        var handle = PackBase + member;
        foreach (var item in items.Reverse())
        {
            var combat = member * CombatStride + 12;
            if (BinaryPrimitives.ReadInt16LittleEndian(Combat.AsSpan(combat)) == 9999)
            {
                Word(Combat, combat, handle);
                Word(Items, item * 21 + 4, 9999);
            }
            else
            {
                Word(Items, item * 21 + 4, Store.Entry(handle).Index);
            }
            Handle(handle, ObjectKind.Item, item);
        }
    }

    /// <summary>Makes the held handle name an item.</summary>
    public void Hold(int item) => Handle(Held, ObjectKind.Item, item);

    /// <summary>Writes an entry of the name pool (25 bytes each; the world has four).</summary>
    public void NameEntry(int index, string text) => Encoding.Latin1.GetBytes(text).CopyTo(Store.Pool(ObjectKind.Name)!, index * 25);

    /// <summary>Sets a member's name (the combat record's +40).</summary>
    public void Name(int member, string name) => Encoding.Latin1.GetBytes(name).CopyTo(Combat, member * CombatStride + 40);

    internal static byte[] Executable()
    {
        var exe = new byte[DataSegment + 0x3600];
        for (var i = 0; i < 52; i++)
        {
            exe[LoadTable + i * 2] = 0xFF;                           // a load limit of 32767 for every strength
            exe[LoadTable + i * 2 + 1] = 0x7F;
        }
        void Text(int offset, string text) => Encoding.Latin1.GetBytes(text).CopyTo(exe, DataSegment + offset);
        foreach (var offset in new[] { 0x181E, 0x18C4, 0x18D5, 0x18E9, 0x18FE, 0x190D, 0x191D, 0x192E, 0x194A, 0x1966, 0x1978, 0x1994, 0x19B0, 0x19CA, 0x19E2, 0x19FB, 0x1A18, 0x1A2C })
        {
            Text(offset, $"refusal {offset:X}");                        // the inventory's refusal texts, told apart by their offsets
        }
        Text(0x1D8A, OriginalText.Get(OriginalMessage.FindMoneyFormat));
        Text(0x1D97, OriginalText.Get(OriginalMessage.TooBigToCarry));
        Text(0x1DA8, OriginalText.Get(OriginalMessage.TooManyItems));
        Text(0x1DC0, OriginalText.Get(OriginalMessage.GetsItemFormat));
        InterfaceTexts(exe);
        return exe;
    }

    // the formats and texts of the interface routines (overlays 158, 175, 176 and 200), at the offsets of the data segment they have in the executable
    private static void InterfaceTexts(byte[] exe)
    {
        void Text(int offset, string text) => Encoding.Latin1.GetBytes(text).CopyTo(exe, DataSegment + offset);
        void Word(int offset, int value) => BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(DataSegment + offset), (ushort)value);
        Text(0x185C, "%d,%03d,%03d,%03d$");
        Text(0x186F, "%5d,%03d,%03d$");
        Text(0x187E, "%9d,%03d$");
        Text(0x1888, "%12d$");
        Text(0x188E, "%C%C%C%s");
        Text(0x1897, " ");
        Text(0x1A7F, OriginalText.Get(OriginalMessage.SelectFormat));
        Text(0x1A89, "");
        Text(0x1A8A, OriginalText.Get(OriginalMessage.PressRightButton));
        Text(0x1AA0, "ON");
        Text(0x1AA3, OriginalText.Get(OriginalMessage.IsLeaderFormat));
        Text(0x1AB1, OriginalText.Get(OriginalMessage.MakeLeaderFormat));
        Text(0x1AC1, OriginalText.Get(OriginalMessage.InactiveCharacter));
        Text(0x1AD4, OriginalText.Get(OriginalMessage.ComputerControlPrefix));
        Text(0x1AE9, "LOCKED ");
        Text(0x1AF1, "OFF");
        Text(0x1BF6, "LEVEL %d");
        Text(0x1CEA, "%C%C%C%s");
        Text(0x1D3E, "%+d %Fs");
        Text(0x1D46, "%d%s*%dD%d%+d");
        Text(0x1D4B, "%dD%d%+d");
        Text(0x1D54, ".5");
        Text(0x1D57, "%d%s*%dD%d");
        Text(0x1D5C, "%dD%d");
        Text(0x1D62, "%C%C%C%s%C/%C%s%C/%C%s");
        Text(0x1D79, "%C%C%C%s%C/%C%s");
        Text(0x345C, "%d ");
        Text(0x3460, OriginalText.Get(OriginalMessage.TwoHandedFormat));
        Text(0x3469, "%Fs");
        Text(0x346D, "2 handed");
        Text(0x3476, "%Fs%+d");
        Text(0x347D, "%u$");
        Text(0x3481, "HEAVY");
        Text(0x3487, OriginalText.Get(OriginalMessage.ArmorBonusFormat));
        Text(0x3493, OriginalText.Get(OriginalMessage.UseableBy));
        Text(0x349F, "NO ONE");
        Text(0x34A6, "     UNKNOWN");
        // the materials (3B68:0000: six far pointers into the data segment), the screen buttons' help (DS:3272, seven) and the statistics buttons' (DS:328E, three)
        string[] materials = ["Wooden", "Bone", "Stone", "Obsidian", "Metal", "Leather"];
        for (var i = 0; i < materials.Length; i++)
        {
            Text(0x17A2 + i * 10, materials[i]);
            BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(MaterialTable + i * 4), (ushort)(0x17A2 + i * 10));
        }
        string[] help = ["GAME MENU", OriginalText.Get(OriginalMessage.HelpReturnToGame), OriginalText.Get(OriginalMessage.HelpViewCharacter), OriginalText.Get(OriginalMessage.HelpViewInventory), OriginalText.Get(OriginalMessage.HelpCastSpell), OriginalText.Get(OriginalMessage.HelpSpellEffects), OriginalText.Get(OriginalMessage.HelpMemorizeSpells),
            OriginalText.Get(OriginalMessage.HelpHitPoints), OriginalText.Get(OriginalMessage.HelpPsionicPoints), OriginalText.Get(OriginalMessage.HelpCurrentStatus)];
        for (var i = 0; i < help.Length; i++)
        {
            Text(0x3000 + i * 32, help[i]);
            Word((i < 7 ? 0x3272 + i * 4 : 0x328E + (i - 7) * 4), 0x3000 + i * 32);
        }
        // the table of picture ids at DS:1A5B: the ids 1000, 1001, ... (18 words)
        for (var i = 0; i < 18; i++)
        {
            Word(0x1A5B + i * 2, 1000 + i);
        }
    }

    /// <summary>The presentation and services behind the inventory: everything is logged.</summary>
    public sealed class Spy : IItemUsePresentation, IItemUseServices, IInventoryPresentation
    {
        public List<string> Log { get; } = [];

        public void SetPrompt(int id, int flag) => Log.Add($"prompt {id:X} {flag}");

        /// <summary>Whether a description window is shown (DescribeItem opens one, CloseDescription takes it away).</summary>
        public bool DescriptionOpen { get; set; }

        public void DescribeItem(int counter)
        {
            Log.Add($"describe {counter}");
            DescriptionOpen = true;
        }

        public void CloseDescription()
        {
            Log.Add("close description");
            DescriptionOpen = false;
        }

        void IItemUsePresentation.Message(string text) => Log.Add($"message {text}");

        void IInventoryPresentation.Message(string text) => Log.Add($"inventory message {text}");

        public void DrawCellFrame(int cell, int bitmap) => Log.Add($"frame {cell} {bitmap}");

        public void DrawCellItem(int cell) => Log.Add($"item {cell}");

        public void DrawPortraits(int actor) => Log.Add($"portraits {actor}");

        public int ObjectFlags(int handle) => 0;

        public void PutDownHeld(int actor, int heldOwner) => Log.Add($"putdown {actor} {heldOwner}");

        /// <summary>What the use-with script answers (sub_13D0F: whether a script ran).</summary>
        public bool UseWithRuns { get; set; }

        public bool UseWith(int actor, int heldOwner, int target)
        {
            Log.Add($"usewith {actor} {heldOwner} {target}");
            return UseWithRuns;
        }
    }
}
