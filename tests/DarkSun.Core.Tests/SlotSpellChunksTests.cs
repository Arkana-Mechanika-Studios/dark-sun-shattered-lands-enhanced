using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using CharacterRoster = DarkSun.Core.Characters.CharacterRoster;

namespace DarkSun.Core.Tests;

/// <summary>
/// A slot's spell tables as chunks (sub_71036 exe 0x67A46, sub_7110E exe 0x67B1E) and the roster check (sub_71268 exe 0x67C78), worked out from the matched C; the original has
/// no captured case for them.
/// </summary>
public sealed class SlotSpellChunksTests
{
    private sealed class Chunks : ICharacterChunks
    {
        public Dictionary<(uint Tag, int Id), byte[]> Held { get; } = [];

        public List<string> Calls { get; } = [];

        public HashSet<uint> Failing { get; } = [];

        public byte[]? Read(uint tag, int id) => Held.GetValueOrDefault((tag, id));

        public void Delete(uint tag, int id)
        {
            Calls.Add($"delete {tag:X8} {id}");
            Held.Remove((tag, id));
        }

        public bool Write(uint tag, int id, ReadOnlySpan<byte> bytes)
        {
            Calls.Add($"write {tag:X8} {id} {bytes.Length}");
            if (Failing.Contains(tag))
            {
                return false;
            }
            Held[(tag, id)] = bytes.ToArray();
            return true;
        }
    }

    private static GameWorld World()
    {
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var store = new ObjectStore(new ObjectLayout(Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray(),
            new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]), catalog, [null, new byte[58], null, new byte[71], null]);
        return new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(8),
            new LoggedScriptWorld(_ => { }));
    }

    [Fact]
    public void SaveDeletesAndWritesTheThreeTablesOfTheSlotInOrder()
    {
        var world = World();
        var chunks = new Chunks();
        world.CombatAi.Book.PartyBytes[2 * 0x8A + 5] = 0x31;
        world.CombatState.PowerFlags[2 * 0x22 + 7] = 0x0A;
        world.Spells.Spheres[2 * 7 + 3] = 9;
        Assert.True(new SlotSpellChunks(world, chunks).Save(2, 77));
        Assert.Equal(["delete 54535053 77", "write 54535053 77 138", "delete 54535350 77", "write 54535350 77 34", "delete 4E495350 77", "write 4E495350 77 7"], chunks.Calls);
        Assert.Equal(0x31, chunks.Held[(SlotSpellChunks.SpellTag, 77)][5]);
        Assert.Equal(0x0A, chunks.Held[(SlotSpellChunks.PsionicTag, 77)][7]);
        Assert.Equal(9, chunks.Held[(SlotSpellChunks.SphereTag, 77)][3]);
    }

    [Fact]
    public void SaveEndsAtTheFirstFailedWrite()
    {
        var chunks = new Chunks();
        chunks.Failing.Add(SlotSpellChunks.PsionicTag);
        Assert.False(new SlotSpellChunks(World(), chunks).Save(0, 1));
        Assert.Equal(["delete 54535053 1", "write 54535053 1 138", "delete 54535350 1", "write 54535350 1 34"], chunks.Calls);
    }

    [Fact]
    public void LoadFillsTheTablesOfTheSlotAndLeavesTheOthers()
    {
        var world = World();
        var chunks = new Chunks();
        chunks.Held[(SlotSpellChunks.SpellTag, 4)] = Enumerable.Repeat((byte)0x11, 0x8A).ToArray();
        chunks.Held[(SlotSpellChunks.PsionicTag, 4)] = Enumerable.Repeat((byte)0x22, 0x22).ToArray();
        chunks.Held[(SlotSpellChunks.SphereTag, 4)] = [1, 2, 3, 4, 5, 6, 7];
        Assert.True(new SlotSpellChunks(world, chunks).Load(1, 4));
        Assert.Equal(0x11, world.CombatAi.Book.PartyBytes[0x8A]);
        Assert.Equal(0x11, world.CombatAi.Book.PartyBytes[0x8A * 2 - 1]);
        Assert.Equal(0, world.CombatAi.Book.PartyBytes[0x8A * 2]);
        Assert.Equal(0, world.CombatAi.Book.PartyBytes[0x89]);
        Assert.Equal(0x22, world.CombatState.PowerFlags[0x22 + 33]);
        Assert.Equal(0, world.CombatState.PowerFlags[0x22 * 2]);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], world.Spells.Spheres.AsSpan(7, 7).ToArray());
    }

    [Fact]
    public void LoadEndsAtTheFirstMissingChunkAfterReadingTheEarlierOnes()
    {
        var world = World();
        var chunks = new Chunks();
        chunks.Held[(SlotSpellChunks.SpellTag, 4)] = Enumerable.Repeat((byte)0x11, 0x8A).ToArray();
        Assert.False(new SlotSpellChunks(world, chunks).Load(0, 4));
        Assert.Equal(0x11, world.CombatAi.Book.PartyBytes[0]);
    }

    [Fact]
    public void LoadTakesNoMoreThanTheWidthOfATableAndASlotOutsideThePartyThrows()
    {
        var world = World();
        var chunks = new Chunks();
        chunks.Held[(SlotSpellChunks.SpellTag, 1)] = Enumerable.Repeat((byte)0x55, 0x100).ToArray();
        chunks.Held[(SlotSpellChunks.PsionicTag, 1)] = [1, 2];
        chunks.Held[(SlotSpellChunks.SphereTag, 1)] = [];
        Assert.True(new SlotSpellChunks(world, chunks).Load(0, 1));
        Assert.Equal(0, world.CombatAi.Book.PartyBytes[0x8A]);
        Assert.Equal(2, world.CombatState.PowerFlags[1]);
        Assert.Equal(0, world.CombatState.PowerFlags[2]);
        Assert.Throws<ArgumentOutOfRangeException>(() => new SlotSpellChunks(world, chunks).Save(4, 1));
    }

    private sealed class Roster(Func<int, int?> ids) : ICreationServices
    {
        public int? SavedCharacterId(int chunk) => ids(chunk);
    }

    [Fact]
    public void TheRosterIsCompleteWhenAllNineteenPlacesHoldANonzeroId()
    {
        Assert.True(CharacterRoster.IsComplete(new Roster(chunk => -32000 - chunk)));
    }

    [Fact]
    public void TheRosterIsIncompleteForAMissingChunkOrAZeroId()
    {
        Assert.False(CharacterRoster.IsComplete(new Roster(chunk => chunk == 19 ? null : 5)));
        Assert.False(CharacterRoster.IsComplete(new Roster(chunk => chunk == 7 ? 0 : 5)));
        Assert.False(CharacterRoster.IsComplete(new Roster(chunk => null)));
    }

    [Fact]
    public void TheRosterAsksForChunksOneToNineteenOnly()
    {
        var asked = new List<int>();
        CharacterRoster.IsComplete(new Roster(chunk => { asked.Add(chunk); return 1; }));
        Assert.Equal(Enumerable.Range(1, 19), asked);
    }
}
