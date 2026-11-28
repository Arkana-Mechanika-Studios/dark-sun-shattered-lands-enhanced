using System.Buffers.Binary;
using DarkSun.Content.Gff;
using DarkSun.Content.Records;
using DarkSun.Core.Game;
using DarkSun.Core.Scripting;

namespace DarkSun.Persistence.Tests;

public sealed class SavedGameStateTests
{
    /// <summary>A save with the party in bank 0: HP 20.., characters 3..0, visible objects 1..4, two pool slots.</summary>
    private static GffArchive PartySave()
    {
        var actors = new byte[320 * 32];
        var combat = new byte[42 * CombatantRecord.Size];
        var characters = new byte[17 * CharacterRecord.Size];
        var visible = new byte[4 * 8 + 16];
        for (var slot = 0; slot < GameState.PartySize; slot++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(actors.AsSpan(slot * 32 + 1), (ushort)(slot + 1));   // visible index
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(slot * 58), (short)(20 + slot));       // HP
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(slot * 58 + 4), (short)(3 - slot));    // character index
        }
        BinaryPrimitives.WriteUInt32LittleEndian(characters.AsSpan(3 * 71), 4000);                        // XP of character 3
        BinaryPrimitives.WriteUInt16LittleEndian(characters.AsSpan(3 * 71 + 8), 27);                       // its base HP
        BinaryPrimitives.WriteUInt16LittleEndian(visible.AsSpan(8), 600);                                  // visible 1: x
        BinaryPrimitives.WriteUInt16LittleEndian(visible.AsSpan(10), 420);                                 //            y
        var items = new byte[400 * ItemRecord.Size];
        BinaryPrimitives.WriteInt16LittleEndian(items.AsSpan(5 * 21), -1010);                              // slot 5 occupied
        BinaryPrimitives.WriteInt16LittleEndian(items.AsSpan(9 * 21), 3);                                  // slot 9: not
        var variables = new ScriptVariables();
        variables.GlobalFlags[7] = 1;
        byte[] region = [2, 0];
        var builder = new GffBuilder();
        foreach (var (number, block) in SavedScriptVariables.Write(variables))
        {
            builder.Add(SaveGame.SaveType, SaveBlocks.ChunkId(0, number), block);
        }
        var archive = builder
            .Add(SaveGame.SaveType, SaveBlocks.ChunkId(0, SavedGameState.Actors), actors)
            .Add(SaveGame.SaveType, SaveBlocks.ChunkId(0, SavedGameState.Combat), combat)
            .Add(SaveGame.SaveType, SaveBlocks.ChunkId(0, SavedGameState.Characters), characters)
            .Add(SaveGame.SaveType, SaveBlocks.ChunkId(0, SavedGameState.Items), items)
            .Add(SaveGame.SaveType, SaveBlocks.ChunkId(0, SavedGameState.Visible), visible)
            .Add(SaveGame.SaveType, SaveBlocks.ChunkId(0, SavedGameState.Region), region)
            .Build();

        return archive;
    }

    [Fact]
    public void TheStateIsRestoredFromBankZeroBlocks()
    {
        var archive = PartySave();
        var state = SavedGameState.Read(SaveGame.Read(archive));

        Assert.Equal(2, state.Region);
        var first = state.Party[0];
        Assert.Equal((3, 20, 4000u, (ushort)27), (first.CharacterIndex, (int)first.Combatant.HitPoints, first.Character.Experience,
            first.Character.BaseHitPoints));
        Assert.Equal(new Position(600, 420), first.Position);
        Assert.Equal(5, Assert.Single(state.Items).Slot);
        Assert.Equal(1, state.Variables.GlobalFlags[7]);
    }

    [Fact]
    public void AMissingBlockIsReported()
    {
        var archive = new GffBuilder().Add(SaveGame.SaveType, SaveBlocks.ChunkId(0, SavedGameState.Region), [2, 0]).Build();
        Assert.Throws<InvalidDataException>(() => SavedGameState.Read(SaveGame.Read(archive)));
    }

    [Fact]
    public void AStateWritesBackOverItsSave()
    {
        var save = SaveGame.Read(PartySave());
        var state = SavedGameState.Read(save);
        Assert.Equal(save.ToArchive().ToBytes(), SavedGameState.Write(state, save).ToArchive().ToBytes());   // unchanged

        var first = state.Party[0];
        var moved = first with
        {
            Combatant = first.Combatant with { HitPoints = 3 },
            Character = first.Character with { Experience = 4500 },
            Position = new Position(10, 11),
        };
        state.Variables.GlobalWords[2] = 77;
        var changed = state with { Region = 5, Party = [moved, .. state.Party.Skip(1)] };
        var back = SavedGameState.Read(SaveGame.Read(SavedGameState.Write(changed, save).ToArchive()));
        Assert.Equal((5, 3, 4500u, new Position(10, 11), (short)77), (back.Region, (int)back.Party[0].Combatant.HitPoints,
            back.Party[0].Character.Experience, back.Party[0].Position, back.Variables.GlobalWords[2]));
        static object Key(PartyMember m) => (m.CharacterIndex, m.Combatant.HitPoints, m.Character.Experience, m.Position);
        Assert.Equal(state.Party.Skip(1).Select(Key), back.Party.Skip(1).Select(Key));      // the others are unchanged
    }

    [Fact]
    public void DroppingAHeldItemIsRefusedUntilFreeingIsPorted()
    {
        var save = SaveGame.Read(PartySave());
        var state = SavedGameState.Read(save);
        Assert.Throws<NotSupportedException>(() => SavedGameState.Write(state with { Items = [] }, save));
    }
}
