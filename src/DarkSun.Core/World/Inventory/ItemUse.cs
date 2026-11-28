using DarkSun.Core.Items;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Core.World.Resting;

namespace DarkSun.Core.World.Inventory;

/// <summary>Item details and item activation: the details window's state and use, the active cast / item context and its finalize (part "scontainer").</summary>
// orig: overlays 200, 176 and 177; the details window is ItemUse.Details.cs
public sealed partial class ItemUse(GameWorld world)
{
    /// <summary>No item / power active (DS:54F9).</summary>
    public const int NoIndex = ObjectStore.NoObject;

    /// <summary>No mode active (DS:54FB).</summary>
    public const byte NoMode = 0xFF;

    private const int ItemMode = 3;
    private const int SpellMode = 0;
    private const int SecondKindMode = 1;
    private const int HistorySlots = 6;
    private const int MemoryStride = 30;
    private const int HistoryBase = 0x4AFD;
    private const int SpellCounters = 0x4B08;
    private const int SecondKindCounters = 0x4B11;
    private const int FirstPsionicPrompt = ScreenIds.SpellIconBase;
    private const int FirstPlainPrompt = ScreenIds.PsionicIconBase;
    private const int NoPrompt = ScreenIds.UnknownIcon;
    private const int FirstPsionicIndex = 0x8A;
    private const int PowerCount = 0xAC;
    private const int ScriptItemPower = 0xBE;

    private readonly Dictionary<int, byte> _memory = [];

    private InventoryState State => World.Inventory.State;

    /// <summary>The world whose items are used.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>What the details window and the container draw; nothing by default.</summary>
    public IItemUsePresentation Presentation { get; set; } = NullItemUseHost.Instance;

    /// <summary>The screens an item use closes; none by default.</summary>
    public IItemUseScreens Screens { get; set; } = NullItemUseHost.Instance;

    /// <summary>The scripts, power learning and object flags behind the special items and use-with; they report themselves unported by default.</summary>
    public IItemUseServices Services { get; set; } = NullItemUseHost.Instance;

    /// <summary>The active power or item index; 9999 for none (item pool index in mode 3).</summary>
    // orig: DS:54F9 (word)
    public short ActiveIndex { get => State.ActiveIndex; set => State.ActiveIndex = value; }

    /// <summary>The active mode: 0 spell, 1 psionic power, 3 item, 255 none.</summary>
    // orig: DS:54FB (byte)
    public byte ActiveMode { get => State.ActiveMode; set => State.ActiveMode = value; }

    /// <summary>The source actor (the low byte of 9999 when none).</summary>
    // orig: DS:54FC (byte)
    public byte ActiveActor { get => State.ActiveActor; set => State.ActiveActor = value; }

    /// <summary>The prompt / resource id derived from the context.</summary>
    // orig: DS:4AF9 (word)
    public ushort Prompt { get => State.ActivePrompt; set => State.ActivePrompt = value; }

    /// <summary>The descriptor a portrait-targeted item waits to cast.</summary>
    // orig: DS:4AF5 (word)
    public short PendingDescriptor { get => State.PendingDescriptor; set => State.PendingDescriptor = value; }

    /// <summary>Nonzero while an item waits for a portrait to be chosen.</summary>
    // orig: DS:4AF7 (word)
    public short PortraitPending { get => State.PortraitTarget; set => State.PortraitTarget = value; }

    /// <summary>The word that is set to -1 when a use ends (the cursor line).</summary>
    // orig: DS:0D98 (word)
    public short CursorLine { get; set; }

    /// <summary>
    /// The counter slot of a spell or psionic power in the per-actor memory table (the byte at 3FB9:019C + 7 * index); the host fills it from the
    /// executable (<see cref="SlotsFromExecutable"/>).
    /// </summary>
    public Func<int, int>? MemorySlot { get; set; }

    /// <summary>Reads the counter slots of 3FB9:019C + 7 * power out of the executable.</summary>
    // orig: exe 0x45290 = image 3FB9:019C (3FB9:0000 is exe 282512)
    public static Func<int, int> SlotsFromExecutable(byte[] exe) => power => exe[282512 + 0x19C + 7 * power];

    /// <summary>A byte of the history table (DS:4AFD + 30 * actor, six words) and of the counters outside the rest cache's five party slots; unread bytes are zero.</summary>
    public byte MemoryByte(int address) => _memory.TryGetValue(address, out var value) ? value : (byte)0;

    /// <summary>Writes a byte of the per-actor spell memory.</summary>
    public void SetMemoryByte(int address, byte value) => _memory[address] = value;

    private int HistoryAddress(int cell) => HistoryBase + (sbyte)ActiveActor * MemoryStride + 2 * cell;

    private int HistoryWord(int cell) => MemoryByte(HistoryAddress(cell)) | MemoryByte(HistoryAddress(cell) + 1) << 8;

    private void SetHistoryWord(int cell, int value)
    {
        SetMemoryByte(HistoryAddress(cell), (byte)value);
        SetMemoryByte(HistoryAddress(cell) + 1, (byte)(value >> 8));
    }

    /// <summary>Establishes the active cast / item context (actor byte, mode byte, index: an item pool index in mode 3).</summary>
    // orig: sub_7AD16 exe 0x72026 (mechanical asm): stores DS:54FC, 54FB, 54F9; the prompt DS:4AF9 is 0 for mode 255; for mode 3 it comes from the
    // item's counter (byte +14 for a template with flag +15&2, else the low byte of +2) less one; other modes use the index itself. A value
    // below 0x8A (unsigned in mode 3, signed otherwise) adds 0x5208, below 0xAC adds 0xB2E, else the prompt is 0x2B5F
    public void SetContext(byte actor, byte mode, int index)
    {
        ActiveActor = actor;
        ActiveMode = mode;
        ActiveIndex = (short)index;
        if (mode == NoMode)
        {
            Prompt = 0;
            return;
        }
        if (mode != ItemMode)
        {
            Prompt = ActiveIndex < FirstPsionicIndex ? (ushort)(ActiveIndex + FirstPsionicPrompt)
                : ActiveIndex >= PowerCount ? (ushort)NoPrompt : (ushort)(ActiveIndex + FirstPlainPrompt);
            return;
        }
        var counter = (ushort)(ItemCounterByte(ActiveIndex) - 1);
        Prompt = counter < FirstPsionicIndex ? (ushort)(counter + FirstPsionicPrompt)
            : counter < PowerCount ? (ushort)(counter + FirstPlainPrompt) : (ushort)NoPrompt;
    }

    /// <summary>The byte an item's counter reads as in the prompt and the description: byte +14 when its template has flag 2, else the low byte of word +2.</summary>
    // orig: the expression of sub_7AD16, sub_92390 (the word form is the same read widened) and sub_91FC0
    internal byte ItemCounterByte(int item)
    {
        var record = World.CombatRecords.Item(item);
        return TemplateHasFlag2(record) ? record[CombatRecords.ItemCooldown] : record[CombatRecords.ItemCount];
    }

    private bool TemplateHasFlag2(ReadOnlySpan<byte> item)
    {
        var template = (ushort)CombatRecords.Word(item, CombatRecords.ItemType);
        return template < NoIndex && (World.CombatRecords.Template(template)[CombatRecords.TypeFlags2] & ItemTemplateFlags.Quantity) != 0;
    }

    /// <summary>Finalizes the active power / item use (commit 1 consumes the item's charge).</summary>
    // orig: sub_7ADE4 exe 0x720F4 (mechanical asm, links 24E7 = the action mark, 24F5 = the reset, 2590 = the return, 33A6 = sub_7BE66): mode 255
    // marks the action spent only in combat with index 0xBE and then resets; a spell or psionic mode first enters the index in the actor's
    // six-entry history (most recent first); commit 0 goes to the reset; item mode 3 resets the contextual counter (sub_7BE66), then for a
    // template without flag +15&2 (or an invalid one) decrements the signed counter at +14 and removes the item from the actor at zero
    // (sub_7C8E6); mode 0 / 1 (the two spell kinds) decrement the actor's memorised counter of the power's slot (DS:4B08 / 4B11 + 30 * actor + slot) when nonzero;
    // in combat the active actor's action is spent (sub_63876(DS:4979, 0)); then the context clears and the input mode returns to 1
    // (sub_28197(1): DS:11B8 = DS:4C25 = 1 and the cursor), which is how a cancelled or finished targeting leaves mode 5
    public void Finalize(int commit)
    {
        if (ActiveMode == NoMode)
        {
            if (World.Registers.Mode == 0 || ActiveIndex != ScriptItemPower)
            {
                return;
            }
            SpendAction();
            Reset();
            return;
        }
        if (ActiveMode != ItemMode)
        {
            RecordHistory();
        }
        if (commit != 0)
        {
            Consume();
            if (World.Registers.Mode != 0)
            {
                SpendAction();
            }
        }
        Reset();
    }

    // the six-entry history: found -> unchanged; not found -> the entries shift down and the index + 1 goes first
    private void RecordHistory()
    {
        var wanted = ActiveIndex + 1;
        for (var cell = 0; cell < HistorySlots; cell++)
        {
            if (HistoryWord(cell) == (ushort)wanted)
            {
                return;
            }
        }
        for (var cell = HistorySlots - 1; cell > 0; cell--)
        {
            SetHistoryWord(cell, HistoryWord(cell - 1));
        }
        SetHistoryWord(0, wanted);
    }

    // the item or the memorised counter that a committed use spends
    private void Consume()
    {
        if (ActiveMode == ItemMode)
        {
            World.Rules.ResetCharge(ActiveIndex);
            var item = World.CombatRecords.Item(ActiveIndex);
            if (!TemplateHasFlag2(item))
            {
                item[CombatRecords.ItemCooldown]--;
                if ((sbyte)item[CombatRecords.ItemCooldown] == 0)
                {
                    RemoveOwned((sbyte)ActiveActor, ActiveIndex);
                }
            }
        }
        if (ActiveMode is SpellMode or SecondKindMode)
        {
            // DIVERGENCE: without the executable's slot table (LoadExecutableTables) no counter is spent
            if (MemorySlot?.Invoke(ActiveIndex) is { } slot)
            {
                SpendMemorised(ActiveMode == SpellMode ? 1 : 2, (sbyte)ActiveActor, slot);
            }
        }
    }

    // orig: the byte DS:4B08 (kind 1) or 4B11 (kind 2) + 30 * actor + slot, decremented when nonzero. The table is the rest cache's (RestCache, srest:
    // levels 1..9 of the party slots 0..4, 30 bytes apart); any other address the original would write is kept here as plain memory
    // UNCERTAIN: the slot byte of 3FB9:019C is taken for the spell level of the counter
    private void SpendMemorised(int kind, int actor, int slot)
    {
        var cache = World.Rest.Cache;
        if ((uint)actor < RestCache.Slots && slot is >= 1 and <= RestCache.Levels)
        {
            var value = cache.Counter(kind, actor, slot);
            if (value != 0)
            {
                cache.SetCounter(kind, actor, slot, (byte)(value - 1));
            }
            return;
        }
        var address = (kind == 1 ? SpellCounters : SecondKindCounters) + actor * MemoryStride + slot;
        if (MemoryByte(address) != 0)
        {
            SetMemoryByte(address, (byte)(MemoryByte(address) - 1));
        }
    }

    private void SpendAction() => World.CombatState.GrantActions(World.CombatInput.ActiveActor, 0);

    // the reset at the end of every use (link 24F5 onward): the sentinels, the display flush, the prompt and the three temporary resources
    private void Reset()
    {
        ActiveIndex = NoIndex;
        ActiveActor = unchecked((byte)NoIndex);
        ActiveMode = NoMode;
        CursorLine = -1;
        World.Engine.Input.Set(1);
        Prompt = 0;
    }

    /// <summary>Finds an item the owner holds and removes it from its graph.</summary>
    // orig: sub_7C8E6 exe 0x73F36 (matched, overlay 177): Gather(owner); the first kind-1 entry with the pool index is released (sub_2BD76)
    public void RemoveOwned(int owner, int item)
    {
        var list = World.Contents.Gather(owner);
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].Kind == ObjectKind.Item && list[i].Index == item)
            {
                World.Contents.Graphs.Release(list.Graph, i);
                return;
            }
        }
    }
}
