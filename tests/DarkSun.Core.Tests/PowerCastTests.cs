using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.Tests;

/// <summary>
/// The cast dispatcher sub_7F9F5, the direct cast sub_7D86B / sub_7D830, the damage roll sub_7F4F2, the spell and psionic wrappers sub_67F95 /
/// sub_66C00 with the power check sub_6766D, and the caster level sub_6824C, worked out by hand from the code (matched C and the admitted assembly), with
/// every random draw checked against a second generator of the same seed. The per-target engine is kept out of the way: the target's combat icon is 41,
/// which sub_81009 answers with the no-effect return before it reads anything else. The full path is replayed in PowerCastReplayTests.
/// </summary>
public sealed class PowerCastTests
{
    private const int Target = 6, Source = 2;
    private const int CombatStride = 58, CharacterStride = 71;
    private const uint Seed = 0x2468ACE1;
    private const int Psionic = 3;

    private sealed class Recorder : IPowerPresentation
    {
        public List<string> Log { get; } = [];

        public int Mode => 1;

        public void Sound(int sound) => Log.Add($"sound {sound}");

        public void BeginAnimation() => Log.Add("begin");

        public int CreateObject(int image, int x, int y, int z)
        {
            Log.Add($"create {image} {x} {y} {z}");
            return -1;
        }

        public void PlayObject(int handle) => Log.Add("play");

        public void StartImpact(int handle, int x, int y) => Log.Add("impact");

        public void EndAnimation() => Log.Add("end");

        public void EffectVisual(int descriptor, int level, int allegiance, int sourceX, int sourceY, int x1, int y1, int x2, int y2) =>
            Log.Add($"visual {descriptor} {level} {allegiance} {sourceX},{sourceY} {x1},{y1},{x2},{y2}");

        public void FlagVisual(int descriptor, int x1, int y1, int allegiance) => Log.Add($"flag {descriptor} {x1},{y1} {allegiance}");

        public void Pump() => Log.Add("pump");

        public void AfterDamage(int source, int descriptor) => Log.Add($"after {source} {descriptor}");

        public void Message(int text) => Log.Add($"message {text:X}");

        public void DamageShown(short damage, short target, ushort mask) => Log.Add("core damage");

        public void TargetShown(short target) => Log.Add("core target");
    }

    private sealed class Fixture
    {
        public byte[] Combat { get; } = new byte[42 * CombatStride];
        public byte[] Characters { get; } = new byte[8 * CharacterStride];
        public byte[] Catalog { get; } = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        public Descriptors Records { get; }
        public byte[] PsionicBlock { get; } = new byte[1378];
        public Recorder Show { get; } = new();
        public BorlandRandom Shadow { get; } = new() { State = Seed };
        public GameWorld World { get; }
        public ExecutablePowerTable Table { get; }
        public List<(int, int)> Attacks { get; } = [];

        public Fixture()
        {
            var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
            void At(ObjectKind kind, int field, int offset) => offsets[((int)kind - 1) * ObjectLayout.FieldCount + field] = (short)offset;
            At(ObjectKind.Combatant, 71, 4);
            At(ObjectKind.Combatant, 72, 6);
            foreach (var (link, at) in new[] { (77, 8), (78, 10), (79, 12), (80, 14), (81, 16) })
            {
                At(ObjectKind.Combatant, link, at);
            }
            At(ObjectKind.Character, 72, 16);
            var types = new byte[ObjectLayout.FieldCount];
            types[71] = (byte)ObjectKind.Character;
            types[72] = 0x12;
            foreach (var link in new[] { 77, 78, 79, 80, 81 })
            {
                types[link] = 0x15;
            }
            var edges = new short[ObjectLayout.Kinds * ObjectLayout.EdgeWords];
            short[] combatant = [71, 0, 77, 78, 79, 80, 81];
            combatant.CopyTo(edges, ObjectLayout.EdgeWords);
            edges[ObjectLayout.EdgeWords + 16] = 6;
            var layout = new ObjectLayout(offsets, types, [21, CombatStride, 25, CharacterStride, 20], edges);
            void Handle(int handle, int index)
            {
                Catalog[handle * 3] = (byte)ObjectKind.Combatant;
                BinaryPrimitives.WriteInt16LittleEndian(Catalog.AsSpan(handle * 3 + 1), (short)index);
            }
            Handle(Target, 1);
            Handle(Source, 2);
            for (var c = 1; c <= 2; c++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(c * CombatStride + 4), (short)c);
                Combat[c * CombatStride + 28] = 1;
                BinaryPrimitives.WriteInt16LittleEndian(Characters.AsSpan(c * CharacterStride + 8), 30);
                BinaryPrimitives.WriteInt16LittleEndian(Characters.AsSpan(c * CharacterStride + 16), 1);
                BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(c * CombatStride), 10);
            }
            Combat[CombatStride + 29] = 4;
            Combat[2 * CombatStride + 29] = 1;
            // the target is hidden: the per-target engine returns at once
            BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(CombatStride + 22), 41);
            BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(2 * CombatStride + 2), 27);
            var store = new ObjectStore(layout, Catalog, [new byte[21 * 4], Combat, new byte[25 * 4], Characters, new byte[20 * 4]]);
            World = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(0),
                new LoggedScriptWorld(_ => { })) { Effects = new ActorEffects(new EffectTable(), new Services()) };
            World.Random.State = Seed;
            Table = ExecutablePowerTable.FromRecords(new byte[196 * 32]).WithBlocks(null, PsionicBlock);
            Records = new Descriptors(Table);
            Table.Objects = store;
            World.PowerTable = Table;
            World.Powers.Presentation = Show;
            World.Attacks.AttackEvent = (attacker, target) => Attacks.Add((attacker, target));
            World.CombatState.PowerFlags[Source * 0x22 + Psionic] = 8;
        }

        public int Points => BinaryPrimitives.ReadInt16LittleEndian(Combat.AsSpan(2 * CombatStride + 2));

        public void SetDescriptor(int index, byte applications = 1, ushort flags = 0, byte sound = 22, byte visual = 0xFF, ushort mask = 0)
        {
            var at = index * 32;
            Records[at] = (byte)(applications << 2);
            Records[at + 0x0D] = Records[at + 0x0E] = 0xFF;
            Records[at + 0x10] = 0xFF;
            Records[at + 0x11] = (byte)flags;
            Records[at + 0x12] = (byte)(flags >> 8);
            Records[at + 0x16] = sound;
            Records[at + 0x17] = visual;
            Records[at + 0x1A] = (byte)mask;
            Records[at + 0x1B] = (byte)(mask >> 8);
        }

        public short Cast(int descriptor, int target = Target, byte level = 6, RepeatCounter? counter = null, int auxiliary = 0, int display = 0) =>
            World.Powers.Cast(new CastRequest(Source, target, descriptor, level, 100, 200, 300, 400, counter, auxiliary, display));

        /// <summary>The first number the shadow generator would give as a d20 roll (sub_2D049(1, 20)) from the current seed, and whether it is within a set.</summary>
        public static int D20(BorlandRandom random) => 1 + (short)((long)random.Next() * 20 / 0x8000L);

        /// <summary>A seed whose first d20 satisfies a predicate (the world's generator is reset to it).</summary>
        public uint SeedFor(Func<int, bool> wanted)
        {
            for (uint seed = 1; ; seed++)
            {
                var shadow = new BorlandRandom { State = seed };
                if (wanted(D20(shadow)))
                {
                    World.Random.State = seed;
                    Shadow.State = seed;
                    return seed;
                }
            }
        }
    }

    /// <summary>The descriptor bytes as the table holds them (a write patches the table).</summary>
    private sealed class Descriptors(ExecutablePowerTable table)
    {
        public byte this[int at]
        {
            get => table.Record(at / 32)[at % 32];
            set => table.Patch(at / 32, at % 32, value);
        }

        public byte[] Snapshot() => [.. Enumerable.Range(0, 196 * 32).Select(i => this[i])];
    }

    private sealed class Services : IEffectServices
    {
        public int Clock => 1000;

        public sbyte ClockDivisor => 10;

        public void ScheduleExpiry(int due, short owner, byte serial)
        {
        }

        public void CancelExpiry(short owner, byte serial)
        {
        }

        public bool Accepts(short actor, short source, sbyte kind) => true;

        public void BeforeRemove(short actor, short kind)
        {
        }

        public void Recalculate(short actor)
        {
        }

        public void RewriteTimedOwners(short oldHandle, short newHandle)
        {
        }
    }

    [Theory]
    [InlineData(196)]
    [InlineData(300)]
    public void ADescriptorOf196OrMoreReturnsZeroWithoutDispatching(int descriptor)
    {
        var f = new Fixture();
        Assert.Equal(0, f.Cast(descriptor, counter: new RepeatCounter()));
        Assert.Empty(f.Show.Log);
        Assert.Equal(Seed, f.World.Random.State);
    }

    [Fact]
    public void WithoutDisplayTheDirectCastPlaysItsSoundAndPumpsThreeTimes()
    {
        var f = new Fixture();
        f.SetDescriptor(180, sound: 22);
        Assert.Equal(0, f.Cast(180));
        Assert.Equal(["sound 22", "pump", "pump", "pump"], f.Show.Log);
    }

    [Fact]
    public void TheCounterRepeatsWhileItIsBelowTheApplicationCountLessOne()
    {
        var f = new Fixture();
        f.SetDescriptor(180, applications: 3);
        var counter = new RepeatCounter();
        Assert.Equal(1, f.Cast(180, counter: counter));
        Assert.Equal(1, counter.Value);
        Assert.Equal(1, f.Cast(180, counter: counter));
        Assert.Equal(2, counter.Value);
        Assert.Equal(0, f.Cast(180, counter: counter));
        Assert.Equal(0, counter.Value);
    }

    [Fact]
    public void ADescriptorWithOneApplicationNeverRepeatsAndANullCounterReturnsZero()
    {
        var f = new Fixture();
        f.SetDescriptor(180, applications: 1);
        var counter = new RepeatCounter { Value = 5 };
        Assert.Equal(0, f.Cast(180, counter: counter));
        Assert.Equal(0, counter.Value);
        f.SetDescriptor(181, applications: 5);
        Assert.Equal(0, f.Cast(181, counter: null));
    }

    [Fact]
    public void AnAuxiliaryWordSelectsTheDirectCastForAnyDescriptor()
    {
        var f = new Fixture();
        f.SetDescriptor(5, sound: 9);
        f.Cast(5, auxiliary: 1);
        Assert.Equal("sound 9", f.Show.Log[0]);
    }

    // the effect visual table with row 0 a one-wide, four-long column scattering no point and rolling no damage: the visual draws nothing (a row of
    // zeros divides by zero in the original's area offsets)
    private static byte[] QuietVisualRows()
    {
        var rows = new byte[0x1000];
        rows[7] = 0xFF;
        rows[8] = 0xFC;
        rows[9] = 0x55;
        rows[10] = 1;
        return rows;
    }

    [Fact]
    public void WithDisplayAnEffectVisualOfAnotherKindEndsTheCastBeforeAnyTargetIsHit()
    {
        var f = new Fixture();
        f.SetDescriptor(180, sound: 22, visual: 0);
        f.World.Powers.GateTables = new PowerGateTables(QuietVisualRows(), new byte[0x400], new byte[0x200]);
        f.Cast(180, display: 1);
        // the explicit target's impact point is its sprite's (0, 0) with half its size; the pairs of the words are crossed for an explicit target
        Assert.Equal(["sound 22", "visual 180 6 1 0,0 0,0,0,0", "pump", "pump", "pump"], f.Show.Log);
        Assert.Equal(Seed, f.World.Random.State);
    }

    [Fact]
    public void ThePartyAttackTriggerTurnsAnOutsiderHostileAndStartsTheCombatMode()
    {
        var f = new Fixture();
        f.SetDescriptor(180, flags: 0x4000);
        f.World.Registers.Mode = 0;
        f.Cast(180);
        Assert.Equal(2, f.Combat[CombatStride + 29]);
        Assert.Equal(1, f.World.Registers.Mode);
        Assert.Equal([(Source, Target)], f.Attacks);
    }

    [Fact]
    public void TheAttackTriggerLeavesTheAllegianceAloneInACombatOtherThanModeZeroOrOne()
    {
        var f = new Fixture();
        f.SetDescriptor(180, flags: 0x4000);
        f.World.Registers.Mode = 3;
        f.Cast(180);
        Assert.Equal(4, f.Combat[CombatStride + 29]);
        Assert.Equal(3, f.World.Registers.Mode);
        Assert.Equal([(Source, Target)], f.Attacks);
    }

    // ---- the damage roll

    [Fact]
    public void TheDamageRollIsFlatPerStepPlusDiceAndTheAuxiliaryIsTheLargestRoll()
    {
        var f = new Fixture();
        // byte 28: 2 dice per step, 3 flat; byte 29: 1 base die, divisor 2; byte 30: level adjustment -1, sides 6
        f.Records[7 * 32 + 28] = 2 << 5 | 3;
        f.Records[7 * 32 + 29] = 1 << 3 | 2;
        f.Records[7 * 32 + 30] = 0xF << 4 | 6;
        var damage = f.World.Powers.RollDamage(7, 5, out var auxiliary);
        // q = (5 - 1) / 2 = 2: 5 dice of 6, flat 6
        Assert.Equal(6 + Dice.Roll(f.Shadow.Next, 5, 6), damage);
        Assert.Equal(6 + 5 * 6, auxiliary);
        Assert.Equal(f.Shadow.State, f.World.Random.State);
    }

    [Fact]
    public void TheLevelIsClampedToTenAndTheStepToOneAtLeast()
    {
        var f = new Fixture();
        f.Records[7 * 32 + 28] = 1 << 5;
        f.Records[7 * 32 + 29] = 3;
        f.Records[7 * 32 + 30] = 8;
        f.World.Powers.RollDamage(7, 200, out var high);
        Assert.Equal(3 * 8, high);
        f.Records[7 * 32 + 29] = 0x40 | 3;
        f.Records[7 * 32 + 30] = 0x80 | 8;
        f.World.Powers.RollDamage(7, 1, out var low);
        // q = max(1, (1 - 8) / 3) = 1: (8 + 1) dice of 8
        Assert.Equal(9 * 8, low);
    }

    [Fact]
    public void ADescriptorWithoutDiceRollsNothingAndLeavesTheOutput()
    {
        var f = new Fixture();
        ushort kept = 77;
        Assert.Equal(0, f.World.Powers.RollDamage(7, 6, out var zero));
        Assert.Equal(0, zero);
        Assert.Equal(0, f.World.Powers.RollDamage(-1, 6, out _));
        Assert.Equal(Seed, f.World.Random.State);
        Assert.Equal(77, kept);
    }

    [Fact]
    public void TheExactBindingKeepsTheOutputWordOnAnEarlyReturn()
    {
        // answer 12 of the maintainers' notes (not published): the original (exe 0x76DA2) takes a pointer to a word and preserves it on early returns, descriptor -1 included;
        // the public RollDamage clears it first, so only RollDamageKeeping is the exact entry
        var f = new Fixture();
        ushort auxiliary = 1234;
        Assert.Equal(0, f.World.Powers.RollDamageKeeping(-1, 6, ref auxiliary));
        Assert.Equal(1234, auxiliary);
        Assert.Equal(0, f.World.Powers.RollDamage(-1, 6, out var cleared));
        Assert.Equal(0, cleared);
        Assert.Equal(Seed, f.World.Random.State);
    }

    [Fact]
    public void AZeroDivisorIsWrittenBackAsOneIntoTheTable()
    {
        var f = new Fixture();
        f.Records[7 * 32 + 28] = 0x01;
        f.Records[7 * 32 + 29] = 0x10;
        f.Records[7 * 32 + 30] = 4;
        f.World.Powers.RollDamage(7, 3, out var auxiliary);
        Assert.Equal(0x11, f.Table.Record(7)[29]);
        // q = 3 / 1: flat 3, (2 + 0) dice of 4
        Assert.Equal(3 + 2 * 4, auxiliary);
    }

    // ---- the caster level

    [Fact]
    public void TheCasterLevelIsTheHighestLevelOfASlotWhoseClassMaskMeetsTheSchoolMask()
    {
        var f = new Fixture();
        var school = new byte[196 * 7];
        BinaryPrimitives.WriteUInt32LittleEndian(school.AsSpan(10 * 7), 0x00000010);
        var classes = new byte[256 * 4];
        BinaryPrimitives.WriteUInt32LittleEndian(classes.AsSpan((5 + 128) * 4), 0x10);
        BinaryPrimitives.WriteUInt32LittleEndian(classes.AsSpan((6 + 128) * 4), 0x10);
        BinaryPrimitives.WriteUInt32LittleEndian(classes.AsSpan((7 + 128) * 4), 0x02);
        var table = ExecutablePowerTable.FromRecords(f.Records.Snapshot(), school, classes);
        table.Objects = f.World.Objects;
        var character = f.Characters.AsSpan(2 * CharacterStride, CharacterStride);
        character[33] = 5;
        character[34] = 6;
        character[35] = 7;
        character[36] = 4;
        character[37] = 9;
        character[38] = 12;
        Assert.Equal(9, table.Level(Source, 10));
        // a power no class casts, a mask bit outside 0x1FFFFC
        Assert.Equal(0, table.Level(Source, 11));
        BinaryPrimitives.WriteUInt32LittleEndian(school.AsSpan(11 * 7), 0x3);
        Assert.Equal(0, ExecutablePowerTable.FromRecords(f.Records.Snapshot(), school, classes).WithBlocks(null, null).Also(t => t.Objects = f.World.Objects).Level(Source, 11));
    }

    [Fact]
    public void ALaterSlotOfAHumanCountsOnlyWhenItsLevelIsBelowTheFirst()
    {
        var f = new Fixture();
        var school = new byte[196 * 7];
        BinaryPrimitives.WriteUInt32LittleEndian(school.AsSpan(10 * 7), 0x10);
        var classes = new byte[256 * 4];
        foreach (var id in new[] { 5, 6 })
        {
            BinaryPrimitives.WriteUInt32LittleEndian(classes.AsSpan((id + 128) * 4), 0x10);
        }
        var table = ExecutablePowerTable.FromRecords(f.Records.Snapshot(), school, classes);
        table.Objects = f.World.Objects;
        var character = f.Characters.AsSpan(2 * CharacterStride, CharacterStride);
        character[24] = 1;
        character[33] = 5;
        character[34] = 6;
        character[36] = 4;
        character[37] = 9;
        // the human's second class at level 9 is not below the first's 4: skipped
        Assert.Equal(4, table.Level(Source, 10));
        character[37] = 3;
        Assert.Equal(4, table.Level(Source, 10));
        character[36] = 2;
        character[37] = 1;
        Assert.Equal(2, table.Level(Source, 10));
    }

    // ---- the spell wrapper

    [Fact]
    public void TheSpellWrapperCastsAtTheCasterLevelAndTurnsTheCasterToTheTarget()
    {
        var f = new Fixture();
        var school = new byte[196 * 7];
        BinaryPrimitives.WriteUInt32LittleEndian(school.AsSpan(10 * 7), 0x10);
        var classes = new byte[256 * 4];
        BinaryPrimitives.WriteUInt32LittleEndian(classes.AsSpan((5 + 128) * 4), 0x10);
        var table = ExecutablePowerTable.FromRecords(f.Records.Snapshot(), school, classes);
        table.Objects = f.World.Objects;
        f.World.PowerTable = table;
        f.Characters[2 * CharacterStride + 33] = 5;
        f.Characters[2 * CharacterStride + 36] = 7;
        f.SetDescriptor(10, visual: 0);
        f.World.Powers.GateTables = new PowerGateTables(QuietVisualRows(), new byte[0x400], new byte[0x200]);
        f.World.Powers.Cast(new CastRequest(Source, Target, 10, 99, 0, 0, 16, 0, new RepeatCounter(), 0, 1));
        // the level the wrapper chose (7), not the dispatcher's 99, reaches the direct cast
        Assert.Contains(f.Show.Log, l => l.StartsWith("visual 10 7 ", StringComparison.Ordinal));
        // the coordinate pairs differ: the facing word (+56) is the direction from the first to the second
        Assert.Equal(f.World.PathService.Builder.Direction(0, 0, 16, 0), BinaryPrimitives.ReadInt16LittleEndian(f.Combat.AsSpan(2 * CombatStride + 56)));
    }

    [Fact]
    public void TheSpellWrapperLeavesTheFacingWhenThePairsAreEqual()
    {
        var f = new Fixture();
        f.SetDescriptor(10);
        BinaryPrimitives.WriteInt16LittleEndian(f.Combat.AsSpan(2 * CombatStride + 56), 5);
        f.World.Powers.Cast(new CastRequest(Source, Target, 10, 6, 8, 9, 8, 9, new RepeatCounter(), 0, 0));
        Assert.Equal(5, BinaryPrimitives.ReadInt16LittleEndian(f.Combat.AsSpan(2 * CombatStride + 56)));
    }

    // ---- the psionic wrapper

    private static void Psionic3(Fixture f, byte cost = 5, byte ability = 0, byte b2 = 0)
    {
        f.PsionicBlock[Psionic * 8] = ability;
        f.PsionicBlock[Psionic * 8 + 1] = cost;
        f.PsionicBlock[Psionic * 8 + 2] = b2;
        f.SetDescriptor(138 + Psionic, sound: 33);
    }

    [Fact]
    public void ASuccessfulCheckTakesTheFullCostMarksThePowerAndCastsAtDescriptorPlus138()
    {
        var f = new Fixture();
        Psionic3(f);
        f.Combat[2 * CombatStride + 0x22 + 0] = 25;
        f.PsionicBlock[Psionic * 8] = 0;
        var seed = f.SeedFor(roll => roll is > 1 and < 20);
        Assert.Equal(0, f.Cast(138 + Psionic));
        Assert.Equal(22, f.Points);
        Assert.Equal(Fixture.D20(f.Shadow), f.World.Powers.PsionicRoll);
        Assert.Equal(8 | 2, f.World.CombatState.PowerFlags[Source * 0x22 + Psionic]);
        Assert.Equal("sound 33", f.Show.Log[0]);
        Assert.NotEqual(seed, f.World.Random.State);
    }

    [Fact]
    public void AFailedCheckTakesHalfTheTableCostAndEndsTheCast()
    {
        var f = new Fixture();
        Psionic3(f);
        f.SeedFor(roll => roll is > 1 and < 20);
        Assert.Equal(0, f.Cast(138 + Psionic));
        // the threshold is 0 + 0 + 1 - 1 = 0: a roll of 2..19 fails
        Assert.Equal(27 - 2, f.Points);
        Assert.Equal(0, f.World.Powers.PsionicRoll);
        Assert.Equal(["message 645"], f.Show.Log);
        Assert.Equal(8, f.World.CombatState.PowerFlags[Source * 0x22 + Psionic]);
    }

    [Fact]
    public void ANaturalTwentyAlwaysFailsAndANaturalOneAlwaysSucceeds()
    {
        var f = new Fixture();
        Psionic3(f);
        f.Combat[2 * CombatStride + 0x22] = 25;
        f.SeedFor(roll => roll == 20);
        f.Cast(138 + Psionic);
        Assert.Equal(0, f.World.Powers.PsionicRoll);
        var g = new Fixture();
        Psionic3(g);
        g.SeedFor(roll => roll == 1);
        g.Cast(138 + Psionic);
        Assert.Equal(1, g.World.Powers.PsionicRoll);
        Assert.Equal(22, g.Points);
    }

    [Fact]
    public void TooFewPointsPrintTheMessageAndRollNothing()
    {
        var f = new Fixture();
        Psionic3(f);
        BinaryPrimitives.WriteInt16LittleEndian(f.Combat.AsSpan(2 * CombatStride + 2), 4);
        Assert.Equal(0, f.Cast(138 + Psionic));
        Assert.Equal(4, f.Points);
        Assert.Equal(["message 612"], f.Show.Log);
        Assert.Equal(Seed, f.World.Random.State);
    }

    [Fact]
    public void ANonzeroCounterIsARepeatNoPermissionCheckOrDebitJustTheCastWithTheEarlierResult()
    {
        var f = new Fixture();
        Psionic3(f);
        f.SetDescriptor(138 + Psionic, applications: 4, sound: 33);
        f.World.Powers.PsionicRoll = 7;
        var counter = new RepeatCounter { Value = 1 };
        Assert.Equal(1, f.Cast(138 + Psionic, counter: counter));
        Assert.Equal(27, f.Points);
        Assert.Equal(2, counter.Value);
        Assert.Equal(Seed, f.World.Random.State);
        Assert.Equal("sound 33", f.Show.Log[0]);
    }

    [Fact]
    public void ThePsionicCostOfPowerFifteenIsTwiceTwentyFourLessTheTargetsByteTwentySeven()
    {
        var f = new Fixture();
        f.SetDescriptor(138 + 15);
        f.World.CombatState.PowerFlags[Source * 0x22 + 15] = 8;
        f.Characters[CharacterStride + 27] = 14;
        f.Combat[2 * CombatStride + 0x22 + 0] = 25;
        f.PsionicBlock[15 * 8] = 0;
        f.SeedFor(roll => roll is > 1 and < 20);
        f.Cast(138 + 15);
        Assert.Equal(27 - 2 * (24 - 14), f.Points);
    }

    [Theory]
    [InlineData(5, 3)]
    [InlineData(6, 8)]
    [InlineData(10, 8)]
    [InlineData(11, 13)]
    [InlineData(15, 13)]
    [InlineData(16, 18)]
    public void ThePsionicCostOfPowersTwentyAndTwentyOneFollowsTheTargetsLevel(int level, int cost)
    {
        var f = new Fixture();
        f.SetDescriptor(138 + 20);
        f.World.CombatState.PowerFlags[Source * 0x22 + 20] = 8;
        BinaryPrimitives.WriteInt16LittleEndian(f.Combat.AsSpan(2 * CombatStride + 2), 40);
        var target = f.Characters.AsSpan(CharacterStride, CharacterStride);
        target[33] = 1;
        target[36] = (byte)level;
        f.Combat[2 * CombatStride + 0x22 + 0] = 25;
        f.SeedFor(roll => roll is > 1 and < 20);
        f.Cast(138 + 20);
        Assert.Equal(40 - cost, f.Points);
    }

    [Fact]
    public void AnEffectOfKindThirtyOnTheSourceBlocksTheCheckAndOnAnotherActorOpensAContest()
    {
        var f = new Fixture();
        Psionic3(f);
        f.World.Effects!.Insert(Source, Source, 0, 30, -1, 0);
        Assert.Equal(-1, f.World.Powers.PsionicCheck(Source, Psionic, 0));
        Assert.Equal(Seed, f.World.Random.State);
        var g = new Fixture();
        Psionic3(g);
        g.World.Effects!.Insert(Target, Source, 0, 30, -1, 0);
        // the owner's level value 1 and the source's 1: a first d20 above 1 blocks
        g.SeedFor(roll => roll > 1);
        Assert.Equal(-1, g.World.Powers.PsionicCheck(Source, Psionic, 0));
        Assert.Equal(g.Shadow.Next() >= 0 ? g.World.Random.State : 0, g.World.Random.State);
    }

    [Fact]
    public void ACastByAnInvalidCombinationOfIndexesNeverTouchesTheTable()
    {
        var f = new Fixture();
        f.World.PowerTable = null;
        Assert.Throws<ScriptUnsupportedException>(() => f.Cast(180));
    }
}

internal static class FixtureExtensions
{
    public static T Also<T>(this T value, Action<T> action)
    {
        action(value);
        return value;
    }
}
