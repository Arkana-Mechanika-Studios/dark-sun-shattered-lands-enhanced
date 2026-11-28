using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The effect list's scans and edits of the power code (sub_7F052, sub_7F280, sub_7E96A) and the kind classification (sub_7F3D1), on hand-made lists.
/// The expectations are worked out from the original's code; the original has no captured case for them.
/// </summary>
public sealed class EffectListOperationsTests
{
    private sealed class Services : IEffectServices
    {
        public List<string> Calls { get; } = [];

        public int Clock => 0;

        public sbyte ClockDivisor => 1;

        public void ScheduleExpiry(int due, short owner, byte serial) => Calls.Add($"schedule {owner} {serial}");

        public void CancelExpiry(short owner, byte serial) => Calls.Add($"cancel {owner} {serial}");

        public bool Accepts(short actor, short source, sbyte kind) => true;

        public void BeforeRemove(short actor, short kind) => Calls.Add($"before {actor} {kind}");

        public void Recalculate(short actor) => Calls.Add($"recalculate {actor}");

        public void RewriteTimedOwners(short oldHandle, short newHandle)
        {
        }
    }

    // a list from (owner, kind, parameter, serial) rows already ordered by owner
    private static EffectTable List(params (short Owner, byte Kind, short Parameter, byte Serial)[] rows)
    {
        var table = new EffectTable();
        foreach (var (owner, kind, parameter, serial) in rows)
        {
            table.Open(table.Count);
            table.Write(table.Count - 1, owner, 0, parameter, kind, serial, 0, 0);
        }
        return table;
    }

    // the kind table: kinds 3 and 10 are classified (bit 3 of byte 0, bit 2 of byte 1)
    private static EffectKindFlags Flags()
    {
        var bits = new byte[EffectKindFlags.Size];
        bits[0] = 1 << 3;
        bits[1] = 1 << 2;
        return new EffectKindFlags(bits);
    }

    [Fact]
    public void TheKindTableTestsBitKindModEightOfByteKindOverEight()
    {
        var flags = Flags();
        Assert.True(flags.Has(3));
        Assert.True(flags.Has(10));
        Assert.False(flags.Has(4));
        Assert.False(flags.Has(80));
    }

    [Fact]
    public void ASmallNegativeKindTestsByteZeroAsTheSignedQuotientDoes()
    {
        var bits = new byte[EffectKindFlags.Size];
        bits[0] = 1 << 5;
        var flags = new EffectKindFlags(bits);
        // -3 / 8 truncates to byte 0 and -3 & 7 is bit 5
        Assert.True(flags.Has(-3));
        Assert.False(flags.Has(-9));
    }

    [Fact]
    public void TheKindTableComesFromTheTenBytesAtTheOriginalsLabel()
    {
        var exe = new byte[300_000];
        exe[267104] = 0x08;
        exe[267104 + 9] = 0x80;
        var flags = EffectKindFlags.FromExecutable(exe);
        Assert.True(flags.Has(3));
        Assert.True(flags.Has(79));
        Assert.False(flags.Has(0));
        Assert.Throws<InvalidDataException>(() => EffectKindFlags.FromExecutable(new byte[1000]));
    }

    [Fact]
    public void SetCountdownWritesTheByteOfTheRecordWithTheOwnersSerial()
    {
        var table = List((3, 1, 0, 0), (7, 2, 0, 0), (7, 5, 0, 1), (9, 4, 0, 0));
        EffectListOperations.SetCountdown(table, 7, 1, 42);
        Assert.Equal([0, 0, 42, 0], Enumerable.Range(0, 4).Select(table.Countdown));
    }

    [Fact]
    public void SetCountdownLeavesTheListWhenTheOwnerHasNoSuchSerial()
    {
        var table = List((3, 1, 0, 0), (7, 2, 0, 0));
        var before = table.Bytes.ToArray();
        EffectListOperations.SetCountdown(table, 7, 9, 42);
        EffectListOperations.SetCountdown(table, 5, 0, 42);
        Assert.Equal(before, table.Bytes.ToArray());
    }

    [Fact]
    public void CollectKindsStoresTheOwnersKindsTheMaskNames()
    {
        var table = List((3, 1, 0, 0), (7, 3, 0, 0), (7, 10, 0, 1), (7, 4, 0, 2), (9, 3, 0, 0));
        var mask = new byte[EffectKindFlags.Size];
        mask[0] = 1 << 3 | 1 << 4;
        mask[1] = 1 << 2;
        var output = new byte[EffectListOperations.MaxKinds];
        var count = EffectListOperations.CollectKinds(table, Flags(), 7, EffectListOperations.AnyKind, mask, output);
        Assert.Equal(3, count);
        Assert.Equal([3, 10, 4], output[..3]);
    }

    [Theory]
    [InlineData(1, new byte[] { 3, 10 })]
    [InlineData(0, new byte[] { 4 })]
    public void AFilterKeepsTheKindsWhoseClassificationEqualsIt(int filter, byte[] expected)
    {
        var table = List((7, 3, 0, 0), (7, 10, 0, 1), (7, 4, 0, 2));
        var mask = Enumerable.Repeat((byte)0xFF, EffectKindFlags.Size).ToArray();
        var output = new byte[EffectListOperations.MaxKinds];
        var count = EffectListOperations.CollectKinds(table, Flags(), 7, (sbyte)filter, mask, output);
        Assert.Equal(expected, output[..count]);
    }

    [Fact]
    public void CollectKindsStopsAtSeventyFourKinds()
    {
        var rows = Enumerable.Range(0, 80).Select(k => ((short)7, (byte)k, (short)0, (byte)k)).ToArray();
        var table = List(rows);
        var mask = Enumerable.Repeat((byte)0xFF, EffectKindFlags.Size).ToArray();
        var output = new byte[EffectListOperations.MaxKinds];
        Assert.Equal(74, EffectListOperations.CollectKinds(table, Flags(), 7, EffectListOperations.AnyKind, mask, output));
        Assert.Equal(73, output[73]);
    }

    [Fact]
    public void AKindOutsideTheMaskIsNotNamedByIt()
    {
        var table = List((7, 100, 0, 0));
        var output = new byte[EffectListOperations.MaxKinds];
        var mask = Enumerable.Repeat((byte)0xFF, EffectKindFlags.Size).ToArray();
        Assert.Equal(0, EffectListOperations.CollectKinds(table, Flags(), 7, EffectListOperations.AnyKind, mask, output));
    }

    [Fact]
    public void RemoveByParameterRemovesEveryEffectOfTheOwnerWithTheParameter()
    {
        var services = new Services();
        var table = List((3, 1, 5, 0), (7, 2, 5, 0), (7, 5, 6, 1), (7, 6, 5, 2), (9, 4, 5, 0));
        var effects = new ActorEffects(table, services);
        EffectListOperations.RemoveByParameter(effects, 7, 5);
        Assert.Equal([3, 7, 9], Enumerable.Range(0, table.Count).Select(table.Owner));
        Assert.Equal(6, table.Parameter(1));
        // the removals ran through the removal by serial: the hook, the cancelled expiry and the recalculation, each time
        Assert.Equal(["before 7 2", "cancel 7 0", "recalculate 7", "before 7 6", "cancel 7 2", "recalculate 7"], services.Calls);
    }

    [Fact]
    public void RemoveByParameterWithNoMatchChangesNothing()
    {
        var services = new Services();
        var table = List((7, 2, 5, 0));
        EffectListOperations.RemoveByParameter(new ActorEffects(table, services), 7, 9);
        Assert.Equal(1, table.Count);
        Assert.Empty(services.Calls);
    }

    [Fact]
    public void ApplyToListGivesTheEffectToTheFirstCountActors()
    {
        var services = new Services();
        var table = new EffectTable();
        var effects = new ActorEffects(table, services);
        EffectListOperations.ApplyToList(effects, [9, 4, 6], 2, 3, 0x26, 7, 60, 2);
        // the list is kept by owner: actors 4 and 9, each with the kind, the source, the parameter and the auxiliary byte
        Assert.Equal([4, 9], Enumerable.Range(0, table.Count).Select(table.Owner));
        Assert.Equal([7, 7], Enumerable.Range(0, table.Count).Select(i => (int)table.Kind(i)));
        Assert.Equal([0x26, 0x26], Enumerable.Range(0, table.Count).Select(i => (int)table.Parameter(i)));
        Assert.Equal(["schedule 9 0", "schedule 4 0"], services.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void ApplyToListWithNoPositiveCountDoesNothing(int count)
    {
        var services = new Services();
        var table = new EffectTable();
        EffectListOperations.ApplyToList(new ActorEffects(table, services), [9, 4], (sbyte)count, 3, 1, 7, 60, 0);
        Assert.Equal(0, table.Count);
        Assert.Empty(services.Calls);
    }

    [Fact]
    public void ApplyToListWithANegativeKindRemovesThatKindFromEachActor()
    {
        var services = new Services();
        var table = List((4, 7, 0, 0), (4, 8, 0, 1), (9, 7, 0, 0));
        EffectListOperations.ApplyToList(new ActorEffects(table, services), [4, 9], 2, 0, 0, -7, 0, 0);
        Assert.Equal(1, table.Count);
        Assert.Equal((short)4, table.Owner(0));
        Assert.Equal(8, table.Kind(0));
    }
}
