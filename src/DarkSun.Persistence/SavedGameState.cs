using System.Buffers.Binary;
using DarkSun.Content.Records;
using DarkSun.Core.Game;

namespace DarkSun.Persistence;

/// <summary>
/// A <see cref="GameState"/> restored from bank 0 of a saved game's blocks: the region (block 17), the party's actor
/// records (block 1: the visible-object index at +1), combat records (block 5), character records (block 6), visible
/// objects (block 8: x, y at +0, +2), the item pool (block 7: a slot is occupied when its id is negative) and the
/// script variables (blocks 29..36).
/// </summary>
// orig: save_restore_bank sub_7234E exe 0x68DDE matched; tests: SavedGameStateTests
// DIVERGENCE: only the blocks are read; the restorer's later steps (actor recreation, reference decoding, the item
// fixups that the oracle shows adding items after a load) are not reproduced here. Headless only: the game's restorer is SavedWorld.Restore / RestoreBank.
public static class SavedGameState
{
    public const int Region = 17;
    public const int Actors = 1;
    public const int Combat = 5;
    public const int Characters = 6;
    public const int Items = 7;
    public const int Visible = 8;
    private const int ActorSize = 32;
    private const int VisibleSize = 8;

    public static GameState Read(SaveGame save)
    {
        ArgumentNullException.ThrowIfNull(save);
        if (!save.Banks.TryGetValue(0, out var bank))
        {
            throw new InvalidDataException("The save has no bank 0.");
        }
        byte[] Block(int number) => bank.Blocks.TryGetValue(number, out var b) ? b
            : throw new InvalidDataException($"The save has no block {number}.");
        var actors = Block(Actors);
        var combat = Block(Combat);
        var characters = Block(Characters);
        var visible = Block(Visible);
        var party = new List<PartyMember>(GameState.PartySize);
        for (var slot = 0; slot < GameState.PartySize; slot++)
        {
            var record = CombatantRecord.Read(combat.AsSpan(slot * CombatantRecord.Size, CombatantRecord.Size)).Combatant;
            int index = record.CharacterIndex;
            int visibleIndex = BinaryPrimitives.ReadUInt16LittleEndian(actors.AsSpan(slot * ActorSize + 1));
            if ((uint)index >= characters.Length / CharacterRecord.Size || (visibleIndex + 1) * VisibleSize > visible.Length)
            {
                throw new InvalidDataException($"Party slot {slot} points outside the saved pools.");
            }
            var sheet = CharacterRecord.Read(characters.AsSpan(index * CharacterRecord.Size, CharacterRecord.Size)).Character;
            var at = visible.AsSpan(visibleIndex * VisibleSize);
            party.Add(new PartyMember(index, record, sheet,
                new Position(BinaryPrimitives.ReadUInt16LittleEndian(at), BinaryPrimitives.ReadUInt16LittleEndian(at[2..]))));
        }
        var pool = Block(Items);
        var items = new List<PoolItem>();
        for (var slot = 0; slot < GameState.ItemPoolSize && (slot + 1) * ItemRecord.Size <= pool.Length; slot++)
        {
            var record = ItemRecord.Read(pool.AsSpan(slot * ItemRecord.Size, ItemRecord.Size));
            if (record.Item.Id < 0)
            {
                items.Add(new PoolItem(slot, record.Item, record.Enchantment));
            }
        }
        return new GameState(BinaryPrimitives.ReadUInt16LittleEndian(Block(Region)), party, items, SavedScriptVariables.Read(bank));
    }

    /// <summary>
    /// The save with bank 0 updated from a state: each record the state models is re-encoded over the save's own
    /// record, so fields the state does not model keep their saved bytes.
    /// </summary>
    /// <param name="save">the save the state was read from (or one in the same game)</param>
    // orig: save_serialize_bank sub_721D4 exe 0x68C64 matched; tests: SavedGameStateTests
    // DIVERGENCE: an item the state no longer holds cannot be freed yet (the free-slot encoding is not traced); writing
    // such a state is refused. Only the headless host (SaveCommand, LockstepCommand) calls it; the game saves through SavedBanks.
    public static SaveGame Write(GameState state, SaveGame save)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(save);
        if (!save.Banks.TryGetValue(0, out var bank))
        {
            throw new InvalidDataException("The save has no bank 0.");
        }
        var blocks = bank.Blocks.ToDictionary(b => b.Key, b => (byte[])b.Value.Clone());
        byte[] Block(int number) => blocks.TryGetValue(number, out var b) ? b
            : throw new InvalidDataException($"The save has no block {number}.");
        BinaryPrimitives.WriteUInt16LittleEndian(Block(Region), (ushort)state.Region);
        var actors = Block(Actors);
        var combat = Block(Combat);
        var characters = Block(Characters);
        var visible = Block(Visible);
        for (var slot = 0; slot < state.Party.Count; slot++)
        {
            var member = state.Party[slot];
            var combatAt = combat.AsSpan(slot * CombatantRecord.Size, CombatantRecord.Size);
            (CombatantRecord.Read(combatAt) with { Combatant = member.Combatant }).ToBytes().CopyTo(combatAt);
            var sheetAt = characters.AsSpan(member.CharacterIndex * CharacterRecord.Size, CharacterRecord.Size);
            (CharacterRecord.Read(sheetAt) with { Character = member.Character }).ToBytes().CopyTo(sheetAt);
            int visibleIndex = BinaryPrimitives.ReadUInt16LittleEndian(actors.AsSpan(slot * ActorSize + 1));
            var at = visible.AsSpan(visibleIndex * VisibleSize);
            BinaryPrimitives.WriteUInt16LittleEndian(at, member.Position.X);
            BinaryPrimitives.WriteUInt16LittleEndian(at[2..], member.Position.Y);
        }
        var pool = Block(Items);
        var held = state.Items.ToDictionary(i => i.Slot);
        for (var slot = 0; slot < GameState.ItemPoolSize && (slot + 1) * ItemRecord.Size <= pool.Length; slot++)
        {
            var at = pool.AsSpan(slot * ItemRecord.Size, ItemRecord.Size);
            var record = ItemRecord.Read(at);
            if (held.TryGetValue(slot, out var item))
            {
                (record with { Item = item.Item, Enchantment = item.Enchantment }).ToBytes().CopyTo(at);
            }
            else if (record.Item.Id < 0)
            {
                throw new NotSupportedException($"Item slot {slot} is no longer held; freeing a pool slot is not ported yet.");
            }
        }
        foreach (var (number, bytes) in SavedScriptVariables.Write(state.Variables))
        {
            blocks[number] = bytes;
        }
        return save.WithBank(new SaveBank(0, blocks));
    }
}

