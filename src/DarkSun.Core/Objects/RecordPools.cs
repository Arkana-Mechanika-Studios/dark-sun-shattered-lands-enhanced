using System.Buffers.Binary;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.Objects;

/// <summary>
/// The record pools of the object system as creation uses them: the free list of item records, the choice of a free combat
/// or character slot (reclaiming memory when there is none), and the copy of one record from a resource into its slot.
/// </summary>
// orig: item pop sub_2AAA6 exe 0x1FEA6 and release sub_2AADA exe 0x1FEDA, pool selection sub_2C56C exe 0x2196C, record copy
// sub_71CA2 exe 0x68732 (named symbolic assembly; sub_2AAA6 matched); tests: RecordPoolReplayTests
public sealed class RecordPools(ObjectStore store)
{
    private const int ItemSize = 21;
    private const int CombatSize = 58;
    private const int CharacterSize = 71;

    /// <summary>The first slot the selector may hand out for a record that was not asked for by number; 0..4 are the party.</summary>
    private const int FirstFreeSlot = 5;
    private const int CombatSlots = 42;
    private const int CharacterSlots = 17;
    private const short Unset = ObjectStore.NoObject;
    private const int None = -1;

    // item record
    private const int ItemLink = 4;
    private const int ItemOwner = 8;
    private const int ItemSecond = 12;
    private const int ItemPriority = 16;

    // combat record
    private const int CombatCharacter = 4;
    // the word at +6 (the external id): a combat slot is in use while it is not 0
    private const int CombatExternalId = 6;
    private const int CombatAfterStatus = 8;
    private const int CombatPriority = 32;
    private const int CombatFlags = 33;
    private const byte NonPartyFlag = 0x20;
    private const int CombatQuantity = 28;
    private const int CombatFacing = 56;

    // character record
    private const int CharacterBaseHitPoints = 8;
    private const int CharacterTemplate = 16;

    // item record, once it is carried
    private const int ItemSlotByte = 17;

    /// <summary>The first free item record (9999: none); a record's own +4 word links to the next. The store's, as the original has one.</summary>
    // orig: DS:4D76
    public int ItemFreeHead
    {
        get => store.FreeItemRecord;
        set => store.FreeItemRecord = value;
    }

    /// <summary>The combat slot the last copied combat record took.</summary>
    // orig: DS:4C3C
    public int CombatSlot { get; set; }

    /// <summary>
    /// How many levels of reclaiming a selection may spend (a retry budget, not an ordering: the original calls it the priority); a negative value
    /// is replaced by the one the record itself says when the next record is copied.
    /// </summary>
    // orig: DS:4C3E, set from the caller's priority by the RDFF reader (exe 0x68000)
    public int ReclaimBudget { get; set; }

    /// <summary>The difficulty (1 is normal); a monster's character record scales its hit points by it.</summary>
    // orig: DS:11AE
    // C: the game keeps one word; the world gives its own (GameWorld.Difficulty, which the options window changes) through DifficultySource
    public int Difficulty
    {
        get => DifficultySource?.Invoke() ?? _difficulty;
        set => _difficulty = value;
    }

    private int _difficulty = 1;

    /// <summary>Where the difficulty word is read from when the pools belong to a world (null: <see cref="Difficulty"/> is the pools' own).</summary>
    public Func<int>? DifficultySource { get; set; }

    /// <summary>What frees objects when the pools run out; the default frees nothing.</summary>
    public IReclaimer Reclaimer { get; set; } = NoReclaimer.Instance;

    /// <summary>Chains the unused item records (those with no id) in order, as a loaded game needs them.</summary>
    // orig: for a world without a saved item head (the save holds it, block 13), which is a new game: the native creation stage
    // (oracle/contracts/sweeps/creations/creation-halfling-cleric-c1, cr16_reads item_free_head, item_free_chain, item_links_sha256 and
    // item_pool_sha256) has DS:4D76 = 0 and the chain 0, 1, ..., 399 through the +4 words at the title, and equals this chain and pool after every event
    // to the title's Start (the members' equipment takes 0..3, then 4.., from the head)
    public void RebuildItemList()
    {
        ItemFreeHead = ObjectStore.NoObject;
        var pool = store.Pool(ObjectKind.Item) ?? throw new ScriptUnsupportedException("The Item pool is not loaded.");
        for (var index = pool.Length / ItemSize - 1; index >= 0; index--)
        {
            var at = Record(ObjectKind.Item, index, ItemSize);
            if (BinaryPrimitives.ReadInt16LittleEndian(at) == 0)
            {
                BinaryPrimitives.WriteInt16LittleEndian(at[ItemLink..], (short)ItemFreeHead);
                ItemFreeHead = index;
            }
        }
    }

    /// <summary>Clears the word at +12 of every item record, as a loaded game does after its actors are rebuilt.</summary>
    // orig: save_restore_bank exe 0x68DDE (the loop over 400 records of 21 bytes after the reference decoding)
    public void ClearItemSecondWords()
    {
        var count = (store.Pool(ObjectKind.Item)?.Length ?? 0) / ItemSize;
        for (var index = 0; index < count; index++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(Record(ObjectKind.Item, index, ItemSize)[ItemSecond..], 0);
        }
    }

    /// <summary>Takes the first free item record and marks its links unset; 9999 when none is free.</summary>
    // orig: sub_2AAA6 exe 0x1FEA6 matched
    public int PopItem()
    {
        var index = ItemFreeHead;
        if (index != ObjectStore.NoObject)
        {
            var at = Record(ObjectKind.Item, index, ItemSize);
            ItemFreeHead = BinaryPrimitives.ReadInt16LittleEndian(at[ItemLink..]);
            BinaryPrimitives.WriteInt16LittleEndian(at[ItemLink..], Unset);
        }
        return index;
    }

    /// <summary>Gives an item record back: its id is cleared and it becomes the first free one.</summary>
    // orig: sub_2AADA exe 0x1FEDA
    public void ReleaseItem(int index)
    {
        var at = Record(ObjectKind.Item, index, ItemSize);
        BinaryPrimitives.WriteInt16LittleEndian(at[ItemLink..], (short)ItemFreeHead);
        BinaryPrimitives.WriteInt16LittleEndian(at, 0);
        ItemFreeHead = index;
    }

    /// <summary>The next item of a chain of item records (the record's +4 link).</summary>
    public short ItemNext(int index) => BinaryPrimitives.ReadInt16LittleEndian(Record(ObjectKind.Item, index, ItemSize)[ItemLink..]);

    /// <summary>Sets the next item of a chain of item records (the record's +4 link).</summary>
    public void SetItemNext(int index, short next) =>
        BinaryPrimitives.WriteInt16LittleEndian(Record(ObjectKind.Item, index, ItemSize)[ItemLink..], next);

    /// <summary>The equipment slot an item record is worn or carried in (0xFF: none yet).</summary>
    public byte ItemSlot(int index) => Record(ObjectKind.Item, index, ItemSize)[ItemSlotByte];

    /// <summary>Sets the equipment slot an item record is worn or carried in.</summary>
    public void SetItemSlot(int index, byte slot) => Record(ObjectKind.Item, index, ItemSize)[ItemSlotByte] = slot;

    /// <summary>The character record a combat record names, or null when it names none (an index of 9999 or more).</summary>
    // orig: the check of sub_71570 exe 0x68000 after the records are copied
    public int? CharacterOf(int combatSlot)
    {
        var index = BinaryPrimitives.ReadUInt16LittleEndian(Record(ObjectKind.Combatant, combatSlot, CombatSize)[CombatCharacter..]);
        return index < ObjectStore.NoObject ? index : null;
    }

    /// <summary>Starts a combat record's current hit points (its first word) from its character's base hit points.</summary>
    // orig: sub_71570 exe 0x68000: combat +0 = character +8
    public void StartHitPoints(int combatSlot, int character) => BinaryPrimitives.WriteInt16LittleEndian(
        Record(ObjectKind.Combatant, combatSlot, CombatSize),
        BinaryPrimitives.ReadInt16LittleEndian(Record(ObjectKind.Character, character, CharacterSize)[CharacterBaseHitPoints..]));

    /// <summary>The facing word of a combat record (+56), the index of the animation selector the actor starts with.</summary>
    // orig: sub_2F087 exe 0x24487 reads it unsigned-checked against 0..7
    public short Facing(int combatSlot) => BinaryPrimitives.ReadInt16LittleEndian(Record(ObjectKind.Combatant, combatSlot, CombatSize)[CombatFacing..]);

    /// <summary>Frees a combat slot: its external id word (+6, the word that marks a slot in use) is cleared.</summary>
    // orig: the kind 2 branch of sub_2BDB1 exe 0x211B1
    public void ReleaseCombat(int slot) => BinaryPrimitives.WriteInt16LittleEndian(Record(ObjectKind.Combatant, slot, CombatSize)[CombatExternalId..], 0);

    /// <summary>Frees a character slot, unless a combat record that is in use still names it: its template word is cleared.</summary>
    // orig: the kind 4 branch of sub_2BDB1 exe 0x211B1
    public void ReleaseCharacter(int index)
    {
        for (var slot = 0; slot < CombatSlots; slot++)
        {
            var combat = Record(ObjectKind.Combatant, slot, CombatSize);
            if (BinaryPrimitives.ReadInt16LittleEndian(combat[CombatExternalId..]) != 0
                && BinaryPrimitives.ReadInt16LittleEndian(combat[CombatCharacter..]) == index)
            {
                return;
            }
        }
        BinaryPrimitives.WriteInt16LittleEndian(Record(ObjectKind.Character, index, CharacterSize)[CharacterTemplate..], 0);
    }

    /// <summary>
    /// The pool slot for a new record of a kind, or -1. Items pop the free list. A combat or character record is given the
    /// slot asked for when that is one of the party's (at most 4, whatever it is); otherwise the first free combat slot, or the
    /// character slot that already holds the same template, else the last free one. When nothing fits, memory is reclaimed at
    /// levels 0 up to the priority less one, with one more attempt after each.
    /// </summary>
    // orig: sub_2C56C exe 0x2196C (named symbolic assembly); the retry loop counts the level up and stops after the attempt
    // at the priority; a kind other than 1, 2 and 4 fails at once without reclaiming
    // C: the free character slot found last stays in the second spare across attempts; a template equal to the source's wins
    // at once, even when both are 0
    public int Select(int requestedSlot, int priority, int kind, ReadOnlySpan<byte> source)
    {
        var level = 0;
        var spare = None;
        while (true)
        {
            var slot = kind switch
            {
                (int)ObjectKind.Item => TakeItem(),
                (int)ObjectKind.Combatant => TakeCombatSlot(requestedSlot),
                (int)ObjectKind.Character => TakeCharacterSlot(requestedSlot, source, ref spare),
                _ => int.MinValue,
            };
            if (slot == int.MinValue)
            {
                return None;
            }
            if (slot == None && level < priority)
            {
                Reclaimer.DropObjects(level, kind);
            }
            level++;
            if (slot != None || level > priority)
            {
                return slot;
            }
        }
    }

    /// <summary>
    /// Copies the record that follows a resource header into a new pool slot of the kind the handle's catalog entry has: the
    /// handle's entry and the header's index then name the slot, and the links of the copy are unset. On failure the entry's
    /// kind is cleared and nothing else changes.
    /// </summary>
    // orig: sub_71CA2 exe 0x68732 (named symbolic assembly); the source and header pointers are returned unchanged in the
    // original, success is reported here
    // C: a negative priority is replaced first by the record's own (item byte 16, combat byte 32, else 0), and stays set
    // DIVERGENCE: a source shorter than its record would be read past the buffer's end by the original; here it is fatal
    public bool Copy(ReadOnlySpan<byte> source, RdffHeader header, int handle, int requestedSlot)
    {
        var kind = store.Entry(handle).Kind;
        if (ReclaimBudget < 0)
        {
            ReclaimBudget = kind switch
            {
                ObjectKind.Item => (sbyte)Source(source, ItemSize)[ItemPriority],
                ObjectKind.Combatant => (sbyte)Source(source, CombatSize)[CombatPriority],
                _ => 0,
            };
        }
        var slot = Select(requestedSlot, ReclaimBudget, (int)kind, source);
        if (slot == None)
        {
            store.ClearKind(handle);
            return false;
        }
        switch (kind)
        {
            case ObjectKind.Combatant:
                CopyCombat(source, slot);
                break;
            case ObjectKind.Item:
                CopyItem(source, slot);
                break;
            case ObjectKind.Character:
                CopyCharacter(source, slot);
                break;
        }
        header.Index = (short)slot;
        store.SetIndex(handle, slot);
        return true;
    }

    private int TakeItem()
    {
        var index = PopItem();
        if (index == ObjectStore.NoObject)
        {
            return None;
        }
        var at = Record(ObjectKind.Item, index, ItemSize);
        BinaryPrimitives.WriteInt16LittleEndian(at[ItemOwner..], Unset);
        BinaryPrimitives.WriteInt16LittleEndian(at[ItemLink..], Unset);
        return index;
    }

    private int TakeCombatSlot(int requestedSlot)
    {
        var slot = None;
        if ((short)requestedSlot <= FirstFreeSlot - 1)
        {
            slot = (short)requestedSlot;
        }
        else
        {
            for (var candidate = FirstFreeSlot; candidate < CombatSlots && slot == None; candidate++)
            {
                if (BinaryPrimitives.ReadInt16LittleEndian(Record(ObjectKind.Combatant, candidate, CombatSize)[CombatExternalId..]) == 0)
                {
                    slot = candidate;
                }
            }
        }
        if (slot != None)
        {
            var at = Record(ObjectKind.Combatant, slot, CombatSize);
            foreach (var offset in new[] { CombatAfterStatus, CombatAfterStatus + 2, CombatAfterStatus + 4 })
            {
                BinaryPrimitives.WriteInt16LittleEndian(at[offset..], Unset);
            }
        }
        return slot;
    }

    private int TakeCharacterSlot(int requestedSlot, ReadOnlySpan<byte> source, ref int spare)
    {
        if ((short)requestedSlot <= FirstFreeSlot - 1)
        {
            return (short)requestedSlot;
        }
        var sourceTemplate = BinaryPrimitives.ReadInt16LittleEndian(Source(source, CharacterSize)[CharacterTemplate..]);
        var slot = None;
        for (var candidate = FirstFreeSlot; candidate < CharacterSlots && slot == None; candidate++)
        {
            var template = BinaryPrimitives.ReadInt16LittleEndian(Record(ObjectKind.Character, candidate, CharacterSize)[CharacterTemplate..]);
            if (template == sourceTemplate)
            {
                slot = candidate;
            }
            else if (template == 0)
            {
                spare = candidate;
            }
        }
        return slot == None ? spare : slot;
    }

    private void CopyCombat(ReadOnlySpan<byte> source, int slot)
    {
        CombatSlot = slot;
        var at = Record(ObjectKind.Combatant, slot, CombatSize);
        Source(source, CombatSize).CopyTo(at);
        foreach (var offset in new[] { CombatCharacter, CombatAfterStatus + 2, CombatAfterStatus, CombatAfterStatus + 4 })
        {
            BinaryPrimitives.WriteInt16LittleEndian(at[offset..], Unset);
        }
        if (slot > FirstFreeSlot - 1)
        {
            at[CombatFlags] |= NonPartyFlag;
        }
        BinaryPrimitives.WriteInt16LittleEndian(at[(CombatAfterStatus + 6)..], Unset);
        BinaryPrimitives.WriteInt16LittleEndian(at[(CombatAfterStatus + 8)..], Unset);
        if (at[CombatQuantity] == 0)
        {
            at[CombatQuantity] = 1;
        }
    }

    private void CopyItem(ReadOnlySpan<byte> source, int slot)
    {
        var at = Record(ObjectKind.Item, slot, ItemSize);
        Source(source, ItemSize).CopyTo(at);
        BinaryPrimitives.WriteInt16LittleEndian(at[ItemLink..], Unset);
        BinaryPrimitives.WriteInt16LittleEndian(at[ItemOwner..], Unset);
        BinaryPrimitives.WriteInt16LittleEndian(at[ItemSecond..], 0);
    }

    private void CopyCharacter(ReadOnlySpan<byte> source, int slot)
    {
        var at = Record(ObjectKind.Character, slot, CharacterSize);
        Source(source, CharacterSize).CopyTo(at);
        if (slot > FirstFreeSlot - 1)
        {
            // orig: a 16-bit multiplication whose high word is dropped, then a signed division of the low word by 100
            var baseHitPoints = BinaryPrimitives.ReadInt16LittleEndian(at[CharacterBaseHitPoints..]);
            var scale = unchecked((short)((Difficulty - 1) * 50 + 100));
            var scaled = unchecked((short)(baseHitPoints * scale));
            BinaryPrimitives.WriteInt16LittleEndian(at[CharacterBaseHitPoints..], (short)(scaled / 100));
        }
    }

    private static ReadOnlySpan<byte> Source(ReadOnlySpan<byte> source, int size) => source.Length >= size ? source[..size]
        : throw new ScriptFatalException($"A resource record of {source.Length} bytes is shorter than its pool record of {size}.");

    // DIVERGENCE: the original indexes outside a pool for a slot beyond it; here that is a fatal error
    private Span<byte> Record(ObjectKind kind, int index, int size)
    {
        var pool = store.Pool(kind) ?? throw new ScriptUnsupportedException($"The {kind} pool is not loaded.");
        return index >= 0 && (index + 1) * size <= pool.Length ? pool.AsSpan(index * size, size)
            : throw new ScriptFatalException($"{kind} record {index} lies outside its pool.");
    }
}
