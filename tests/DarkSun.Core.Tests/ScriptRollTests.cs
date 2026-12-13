using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The opcodes NearestObject (exe 0xA639 with the helper sub_17C52 exe 0xD052), RollSkill (0xB367), RollAbility (0xB413) and Drop (0xAA75), and
/// the machine's start-up sub_5DAA0 (exe 0x52EB0), worked out by hand from the original's code (the party walk from 9999, the accumulator
/// cleared before the parameters, the rolls' byte answers).
/// </summary>
public sealed class ScriptRollTests
{
    private sealed class Library(params byte[][] chunks) : IScriptLibrary
    {
        public int Loads { get; private set; }

        public byte[]? Load(int chunk, int type)
        {
            Loads++;
            return type == ScriptMachine.Gpl && chunk >= 1 && chunk <= chunks.Length ? chunks[chunk - 1] : null;
        }
    }

    /// <summary>A library whose master script (MAS 99) is the given code.</summary>
    private sealed class Master(byte[] code) : IScriptLibrary
    {
        public int Runs { get; private set; }

        public byte[]? Load(int chunk, int type)
        {
            if (chunk == 99 && type == ScriptMachine.Mas)
            {
                Runs++;
                return code;
            }
            return null;
        }
    }

    private sealed class NoText : IScriptText
    {
        public void Print(ReadOnlySpan<byte> text, int mode) { }
        public void PrintValue(int value, int mode) { }
        public void NewLine() { }
        public void Continue() { }
        public int YesNo() => 0;
        public void ShowPicture(int picture) { }
        public void ClearPicture() { }
        public void MenuLine(int line, ReadOnlySpan<byte> text) { }
        public int MenuChoice() => 1;
    }

    /// <summary>A world with a party of four (handles 10 to 13) whose answers the test decides.</summary>
    private sealed class Rolls : IScriptWorld
    {
        public List<string> Calls { get; } = [];
        public Func<int, int> Range { get; set; } = _ => 999;
        public Func<int, int> Skill { get; set; } = _ => 0;
        public Func<int, int> Stat { get; set; } = _ => 0;
        public Func<int, int> Dropped { get; set; } = _ => 0;

        public int GetRange(int source, int selector)
        {
            Calls.Add($"range {source} {selector}");
            return Range(source);
        }

        public int NextPartyMember(int previous) => previous == 9999 ? 10 : previous < 13 ? previous + 1 : 9999;

        public int SkillRoll(int actor, int difficulty, int skill)
        {
            Calls.Add($"skill {actor} {difficulty} {skill}");
            return Skill(actor);
        }

        public int StatRoll(int actor, int difficulty, int ability)
        {
            Calls.Add($"stat {actor} {difficulty} {ability}");
            return Stat(actor);
        }

        public int Drop(int count, int item, int selector)
        {
            Calls.Add($"drop {count} {item} {selector}");
            return Dropped(selector);
        }

        public int Request(int kind, int target, int a, int b) => throw new NotSupportedException();
        public void BindEventTile(int selector) => throw new NotSupportedException();
        public void RegisterTrigger(TriggerList list, TriggerRegistration trigger) => throw new NotSupportedException();
        public void ClearVisibility(int selector) => throw new NotSupportedException();
        public void WriteOrderScript(OrderScriptPacket packet, OrderScriptMode mode, int extra, byte flags) => throw new NotSupportedException();
        public int Clone(int template, int count, int tileX, int tileY, int placementClass, int search) => throw new NotSupportedException();
        public void PassTime(int amount) => throw new NotSupportedException();
        public void IssueOrder(int selector, int kind, int first, int second) => throw new NotSupportedException();
        public int ReadOrderKind(int slot) => throw new NotSupportedException();
        public int? Teleport(int selector, int region, int tileX, int tileY, int search) => throw new NotSupportedException();
        public int TeleportParty(int region, int tileX, int tileY) => throw new NotSupportedException();
        public void Sound(int sound) => throw new NotSupportedException();
        public void Music(int music) => throw new NotSupportedException();
        public void Fight() => throw new NotSupportedException();
        public int LineOfSight(int source, int selector, int radius) => throw new NotSupportedException();
        public int RecordedStatus(int id) => throw new NotSupportedException();
        public void AwardExperience(int actor, int amount) => throw new NotSupportedException();
        public int Give(int count, int item, int receiver, int giver) => throw new NotSupportedException();
        public int NextThing(int container, int previous) => throw new NotSupportedException();
    }

    // word 1 = the accumulator
    private static readonly byte[] KeepAccumulator = [0x16, 0x80, 0x87, 1];

    private static ScriptMachine Run(Rolls world, params byte[][] parts)
    {
        var machine = new ScriptMachine(new Library([.. parts.SelectMany(p => p)]),
            new ScriptHost(new ScriptNameSlots(), new UnportedScriptObjects(), new NoText(), world, () => 0));
        machine.Run(1, 0, ScriptMachine.Gpl);
        return machine;
    }

    private static byte[] Op(byte opcode, params int[] operands) => [opcode, .. operands.SelectMany(Literal)];

    // a 15-bit literal, high byte first
    private static byte[] Literal(int value) => [(byte)(value >> 8), (byte)value];

    private const int Party = 32766;

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    [InlineData(999, 0)]
    [InlineData(0xFFFF, 0)]        // the distance is an unsigned word: -1 is far away
    [InlineData(-1, 0)]
    public void NexttoIsOneForADistanceOfZeroOrOne(int range, int expected)
    {
        var world = new Rolls { Range = _ => range };
        var machine = Run(world, Op(0x1A, 5, 6), KeepAccumulator);
        Assert.Equal(["range 5 6"], world.Calls);
        Assert.Equal(expected, machine.Variables.GlobalWords[1]);
    }

    [Fact]
    public void ASingleRollPassesItsThreeWordsAndKeepsTheByte()
    {
        var world = new Rolls { Skill = _ => 0x1FF, Stat = _ => 1 };
        var machine = Run(world, Op(0x58, 5, 2, 3), KeepAccumulator, Op(0x59, 6, 1, 4), [0x16, 0x80, 0x87, 2]);
        Assert.Equal(["skill 5 2 3", "stat 6 1 4"], world.Calls);
        Assert.Equal((0xFF, 1), (machine.Variables.GlobalWords[1], machine.Variables.GlobalWords[2]));
    }

    [Fact]
    public void AllTheWordsAreSignedWords()
    {
        var world = new Rolls();
        // 0x8F 0xFE is -2 as a byte constant; 0x90 0xFF 0xFB is the word -5
        Run(world, [0x58, 0x8F, 0xFE, 0x90, 0xFF, 0xFB, 0x00, 3]);
        Assert.Equal(["skill -2 -5 3"], world.Calls);
    }

    [Fact]
    public void ThePartyRollsMemberByMemberUntilOneSucceeds()
    {
        var world = new Rolls { Skill = member => member == 12 ? 1 : 0 };
        var machine = Run(world, Op(0x58, Party, 2, 7), KeepAccumulator);
        Assert.Equal(["skill 10 2 7", "skill 11 2 7", "skill 12 2 7"], world.Calls);
        Assert.Equal(1, machine.Variables.GlobalWords[1]);
    }

    [Fact]
    public void ThePartyRollEndsWithTheLastFailureWhenNobodySucceeds()
    {
        var world = new Rolls { Stat = _ => 0 };
        var machine = Run(world, Op(0x59, Party, 0, 3), KeepAccumulator);
        Assert.Equal(["stat 10 0 3", "stat 11 0 3", "stat 12 0 3", "stat 13 0 3"], world.Calls);
        Assert.Equal(0, machine.Variables.GlobalWords[1]);
    }

    [Fact]
    public void ARollClearsTheAccumulatorBeforeTheParametersAreRead()
    {
        var world = new Rolls { Skill = _ => 0 };
        // the accumulator is 1 (a SetAccumulator), then the party roll has to start from 0 and ask the first member
        var machine = Run(world, Op(0x18, 1), Op(0x58, Party, 0, 0), KeepAccumulator);
        Assert.Equal(4, world.Calls.Count);
        Assert.Equal(0, machine.Variables.GlobalWords[1]);
    }

    [Fact]
    public void DropAsksOneActorOnce()
    {
        var world = new Rolls { Dropped = _ => 1 };
        var machine = Run(world, Op(0x2F, 3, 9, 4), KeepAccumulator);
        Assert.Equal(["drop 3 9 4"], world.Calls);
        Assert.Equal(1, machine.Variables.GlobalWords[1]);
    }

    [Fact]
    public void DropByThePartyStopsAtTheFirstSuccessUnlessAllAreAsked()
    {
        var world = new Rolls { Dropped = member => member == 11 ? 1 : 0 };
        var machine = Run(world, Op(0x2F, 3, 9, Party), KeepAccumulator);
        Assert.Equal(["drop 3 9 10", "drop 3 9 11"], world.Calls);
        Assert.Equal(1, machine.Variables.GlobalWords[1]);

        // a count of 0x7FFF keeps asking the whole party; the answer is the last member's
        world = new Rolls { Dropped = member => member == 11 ? 1 : 0 };
        machine = Run(world, Op(0x2F, 0x7FFF, 9, Party), KeepAccumulator);
        Assert.Equal(["drop 32767 9 10", "drop 32767 9 11", "drop 32767 9 12", "drop 32767 9 13"], world.Calls);
        Assert.Equal(0, machine.Variables.GlobalWords[1]);
    }

    [Fact]
    public void DropToTheSelectorThatMeansNobodyDropsNothing()
    {
        var world = new Rolls { Dropped = _ => 1 };
        var machine = Run(world, Op(0x2F, 3, 9, 32767), KeepAccumulator);
        Assert.Empty(world.Calls);
        Assert.Equal(0, machine.Variables.GlobalWords[1]);
    }

    // ---- the machine's start-up ----

    private static (ScriptMachine Machine, ScriptBoot Boot, Master Library) Boot(byte[] master)
    {
        var library = new Master(master);
        var machine = new ScriptMachine(library, new ScriptHost(new ScriptNameSlots(), new UnportedScriptObjects(), new NoText(), new Rolls(), () => 0));
        return (machine, new ScriptBoot(machine), library);
    }

    [Fact]
    public void TheStartRunsTheMasterScriptAndOpensTheGate()
    {
        var (machine, boot, library) = Boot([0x16, 0x00, 7, 0x87, 5]);
        machine.Variables.GlobalWords[3] = 9;
        machine.Variables.GlobalFlags[1] = 0xFF;
        machine.Variables.GlobalStrings[0] = (byte)'x';
        machine.Variables.GlobalLongs[2] = 4;
        Assert.Equal(0, boot.Gate);
        Assert.Equal(ScriptBoot.Open, boot.Initialize(200, 10000));
        Assert.Equal((2, 1, 10000), (boot.Gate, library.Runs, boot.ArenaSize));
        // the global storage was cleared, then the master wrote its word
        Assert.Equal((0, 7, 0, 0, 0), (machine.Variables.GlobalWords[3], machine.Variables.GlobalWords[5], machine.Variables.GlobalFlags[1],
            machine.Variables.GlobalStrings[0], machine.Variables.GlobalLongs[2]));
        // the trigger pool: every node on the free list in order, the last one ending it
        var triggers = boot.Triggers!;
        Assert.Equal(0, triggers.FreeHead);
        Assert.Equal((1, 199, -1), (triggers.Next(0), triggers.Next(198), triggers.Next(199)));
        Assert.Equal(200 * TriggerTable.NodeSize, triggers.Pool.Length);
    }

    [Fact]
    public void ARunningMachineIsLeftAlone()
    {
        var (machine, boot, library) = Boot([0x16, 0x00, 7, 0x87, 5]);
        boot.Initialize(200, 10000);
        machine.Variables.GlobalWords[5] = 0;
        var triggers = boot.Triggers;
        Assert.Equal(ScriptBoot.Open, boot.Initialize(50, 1));
        Assert.Equal((1, 0), (library.Runs, machine.Variables.GlobalWords[5]));
        Assert.Same(triggers, boot.Triggers);
        Assert.Equal(10000, boot.ArenaSize);
    }

    [Fact]
    public void AMasterScriptThatEndsOnAnUnimplementedOpcodeFailsTheStart()
    {
        var (machine, boot, _) = Boot([0x16, 0x00, 7, 0x87, 5, 0x26]);
        // the original shuts the machine down (exe 0x5302F): the gate is 0 again and 0 is answered (differential script-input-v1)
        Assert.Equal(ScriptBoot.Stopped, boot.Initialize(200, 10000));
        Assert.Equal((0, null), (boot.Gate, boot.Triggers));
        Assert.Equal((-1, 7), (machine.InScript, machine.Variables.GlobalWords[5]));
        // the gate is not above 0, so the next call starts again (the global storage is cleared and the script writes its word again)
        machine.Variables.GlobalWords[5] = 0;
        Assert.Equal(ScriptBoot.Stopped, boot.Initialize(200, 10000));
        Assert.Equal(7, machine.Variables.GlobalWords[5]);
    }
}
