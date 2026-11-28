using DarkSun.Core.Frontend;
using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.Text;

namespace DarkSun.Host.Tests;

/// <summary>
/// The player's combat commands, worked out from the original's view callback (sub_25F48 exe 0x1B348 with its jump table read by hand),
/// the command menu (sub_2871F), the right button (sub_25A37) and the targeting (sub_8B820 and its callees) on a small world of
/// combatants in open ground; no original cases exist for them yet.
/// </summary>
public sealed class CombatCommandsTests
{
    private const int Foe = 7;

    private sealed class Recorder : ICombatHost
    {
        public List<string> Log { get; } = [];
        public int Answer { get; set; }

        public void Pump() => Log.Add("pump");
        public void Redraw() => Log.Add("redraw");
        public void CenterOn(int actor) => Log.Add($"centre {actor}");

        public int Menu(string title, IReadOnlyList<string> options)
        {
            Log.Add($"menu {title}: {string.Join("/", options)}");
            return Answer;
        }

        public void Message(string text) => Log.Add($"message {text}");
        public void Sound(int id) => Log.Add($"sound {id}");
        public void Music(int id) => Log.Add($"music {id}");
    }

    private sealed class Table : IPowerTable
    {
        public byte[] Bytes { get; } = new byte[32 * 4];
        public bool Doubles { get; set; }

        public ReadOnlySpan<byte> Record(int power) => Bytes.AsSpan(power * 32, 32);
        public int Level(int caster, int power) => 3;
        public bool DoublesReach(int condition) => Doubles;
    }

    private sealed class Geometry(int answer) : IPowerGeometry
    {
        public int Legality(int caster, int power, ref int x, ref int y, ref int secondX, ref int secondY) => answer;
    }

    // a cast that works answers nonzero until its repeat counter has run out (PowerEngine.CloseCast): the first `successes` casts, then 0
    private sealed class Caster(bool works, int successes = int.MaxValue) : ICastService
    {
        public int Casts { get; private set; }
        public Targeting.TargetingSession? Last { get; private set; }

        public bool Cast(Targeting.TargetingSession descriptor)
        {
            Casts++;
            Last = descriptor;
            return works && Casts <= successes;
        }
    }

    private sealed record Game(GameWorld World, Recorder Host, List<(int Attacker, int Target, int Distance)> Attacks)
    {
        public int? HitAt { get; set; }
    }

    /// <summary>Combatants 0..9 on tile (handle, handle); the party's allegiance byte 1, handle 7 a foe; combat mode 2 and actor 1 active.</summary>
    private static Game Build(bool combat = true)
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 72] = 6;
        var types = new byte[ObjectLayout.FieldCount];
        types[72] = 0x12;
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var records = new byte[10 * 58];
        foreach (var handle in Enumerable.Range(0, 10))
        {
            catalog[handle * 3] = (byte)ObjectKind.Combatant;
            BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(handle * 3 + 1), (short)handle);
            records[handle * 58 + 29] = handle < 4 ? (byte)1 : (byte)4;
            "Hero"u8.CopyTo(records.AsSpan(handle * 58 + 40));
        }
        var store = new ObjectStore(new ObjectLayout(offsets, types, [1, 58, 1, 71, 1]), catalog, [null, records, null, new byte[71], null]);
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        foreach (var handle in Enumerable.Range(0, 10))
        {
            actors.SetCachedPosition(handle, (ushort)(handle * 16 + 8), (ushort)(handle * 16 + 8));
        }
        var registers = new WorldRegisters { Mode = (short)(combat ? 2 : 0), SelectedActor = 1 };
        var world = new GameWorld(store, actors, registers, new TriggerTable(8), new LoggedScriptWorld(_ => { }))
        {
            Map = new RegionGrid(new byte[RegionGrid.Cells]),
        };
        var host = new Recorder();
        world.CombatHost = host;
        world.Engine.Input.CursorSource = 1;
        world.CombatState.TurnActor = 1;
        var attacks = new List<(int, int, int)>();
        var game = new Game(world, host, attacks);
        world.CombatInput.HitTest = (_, _) => game.HitAt;
        world.CombatInput.AttackHandler = (a, t, d) => attacks.Add((a, t, d));
        world.CombatInput.ShiftState = () => 0;
        return game;
    }

    [Fact]
    public void ClicksAreAcceptedOutsideCombatAndFromAPlayerControlledPartyTurn()
    {
        var game = Build();
        Assert.True(game.World.CombatInput.AcceptsClicks());
        game.World.CombatState.TurnActor = 5;                           // not a party member
        Assert.False(game.World.CombatInput.AcceptsClicks());
        game.World.CombatState.TurnActor = 2;
        game.World.Objects.Pool(ObjectKind.Combatant)![2 * 58 + 33] = 0x20;   // flagged: not player controlled
        Assert.False(game.World.CombatInput.AcceptsClicks());
        game.World.Registers.Mode = 0;
        Assert.True(game.World.CombatInput.AcceptsClicks());
    }

    [Fact]
    public void ACombatClickOnTheActiveActorOffersTheCommandMenu()
    {
        var game = Build();
        game.HitAt = 1;
        game.Host.Answer = 2;
        var pool = game.World.CombatState.PoolIndex(1);
        game.World.CombatState.Initiative[pool] = 30;
        Assert.Equal(ClickResult.Menu, game.World.CombatInput.LeftClick(10, 10));
        Assert.Contains("menu END Hero's MOVE: GUARD/WAIT/END TURN", game.Host.Log);
        // WAIT is sub_637F4(actor, 2): the initiative (37BD:00D9) is capped at ten and the turn is done for now
        Assert.Equal(10, game.World.CombatState.Initiative[pool]);
    }

    [Fact]
    public void TheCommandMenuPopsUpBesideTheActorWhenThePopupIsWired()
    {
        // orig: sub_2871F: sub_5F861 at x = sub_6C296(screen x, frame width, 0x92), y = sub_6C2B7(screen y, frame height, 0x44), cancel allowed
        var game = Build();
        game.HitAt = 1;
        game.World.Actors.SetBitmapSize(1, 20, 30);
        (int X, int Y, string Title, string[] Labels)? asked = null;
        game.World.PlacedButtonMenuHost = (x, y, title, labels) =>
        {
            asked = (x, y, title, [.. labels]);
            return 3;
        };
        Assert.Equal(ClickResult.Menu, game.World.CombatInput.LeftClick(10, 10));
        Assert.NotNull(asked);
        var origin = game.World.Actors.SpriteOrigin(1);
        var view = game.World.Engine.View;
        Assert.Equal(PopupPlacement.Horizontal(origin.X - view.X, 20, 0x92), asked!.Value.X);
        Assert.Equal(PopupPlacement.Vertical(origin.Y - view.Y, 30, 0x44), asked.Value.Y);
        Assert.Equal(["GUARD", "WAIT", "END TURN"], asked.Value.Labels);
        Assert.DoesNotContain(game.Host.Log, line => line.StartsWith("menu ", StringComparison.Ordinal));
    }

    [Fact]
    public void AMenuTitleOverTwentyCharactersIsShortened()
    {
        var game = Build();
        "A very long creature name"u8.CopyTo(game.World.Objects.Pool(ObjectKind.Combatant)!.AsSpan(1 * 58 + 40));
        game.HitAt = 1;
        game.World.CombatInput.LeftClick(10, 10);
        Assert.Contains(game.Host.Log, line => line.StartsWith("menu END MOVE:", StringComparison.Ordinal));
    }

    [Fact]
    public void AGuardChoiceSetsTheWaitingFlag()
    {
        var game = Build();
        game.HitAt = 1;
        game.Host.Answer = 1;
        game.World.CombatInput.LeftClick(10, 10);
        Assert.Equal(1, game.World.CombatState.Waiting[1]);
    }

    [Fact]
    public void ACombatClickOnGroundOrdersTheActiveActorToWalk()
    {
        var game = Build();
        game.HitAt = null;
        Assert.Equal(ClickResult.ToTile, game.World.CombatInput.LeftClick(100, 50));
        Assert.Equal(OrderKind.Coordinate, game.World.Orders.Kind(1));
    }

    // orig: sub_25C97: in combat a party member's walk click on a hostile combatant above handle 4 at footprint distance 1 is the attack sub_28BF2(actor, hit, 1)
    [Fact]
    public void ACombatWalkClickOnAnAdjacentHostileAttacksAtOnce()
    {
        var game = Build();
        game.World.Actors.SetCachedPosition(Foe, 2 * 16 + 8, 1 * 16 + 8);
        game.World.Objects.Pool(ObjectKind.Combatant)![Foe * 58 + 29] = 2;
        game.HitAt = Foe;
        Assert.Equal(ClickResult.Attacked, game.World.CombatInput.LeftClick(40, 24));
        Assert.Equal([(1, Foe, 1)], game.Attacks);
    }

    [Fact]
    public void AWalkClickOnACreatureThatIsNotAnAdjacentHostileWalksToIt()
    {
        var game = Build();
        game.World.Actors.SetCachedPosition(Foe, 2 * 16 + 8, 1 * 16 + 8);
        game.HitAt = Foe;                                               // allegiance 4: not hostile
        Assert.Equal(ClickResult.ToCreature, game.World.CombatInput.LeftClick(40, 24));
        Assert.Empty(game.Attacks);
        Assert.Equal(19, game.World.Orders.Kind(1));
        game.World.Objects.Pool(ObjectKind.Combatant)![Foe * 58 + 29] = 2;
        game.World.Registers.Mode = 0;                                  // outside combat a hostile is walked to as well
        Assert.Equal(ClickResult.ToCreature, game.World.CombatInput.LeftClick(40, 24));
        Assert.Empty(game.Attacks);
    }

    [Fact]
    public void TheAttackModeAttacksACreatureInSightAndMakesItHostile()
    {
        var game = Build();
        game.World.Engine.Input.UpdateMode = 4;
        game.HitAt = Foe;
        game.World.Objects.Pool(ObjectKind.Combatant)![Foe * 58 + 29] = 1;
        Assert.Equal(ClickResult.Attacked, game.World.CombatInput.LeftClick(10, 10));
        Assert.Equal([(1, Foe, 8)], game.Attacks);                      // the footprint distance of tiles (1,1) and (7,7): the integer distance of (6, 6)
        Assert.Equal(2, game.World.Objects.Pool(ObjectKind.Combatant)![Foe * 58 + 29]);
    }

    [Fact]
    public void TheAttackModeIgnoresNothingTheActorItselfAndTheBlocked()
    {
        var game = Build();
        game.World.Engine.Input.UpdateMode = 4;
        game.HitAt = null;
        Assert.Equal(ClickResult.Ignored, game.World.CombatInput.LeftClick(10, 10));
        game.HitAt = 1;
        Assert.Equal(ClickResult.Ignored, game.World.CombatInput.LeftClick(10, 10));
        game.HitAt = Foe;
        RegionGrid.SetFlag(game.World.Map!, 4, 4, RegionGrid.Flag80);
        Assert.Equal(ClickResult.Ignored, game.World.CombatInput.LeftClick(10, 10));
        Assert.Empty(game.Attacks);
    }

    [Fact]
    public void TheAttackModeDoesNothingWhileTheActorIsMoving()
    {
        var game = Build();
        game.World.Engine.Input.UpdateMode = 4;
        game.World.Actors.SetFlags(1, 0x20);
        game.HitAt = Foe;
        Assert.Equal(ClickResult.Ignored, game.World.CombatInput.LeftClick(10, 10));
    }

    [Fact]
    public void TheAttackWithoutAHandlerStopsAsNotPorted()
    {
        var game = Build();
        game.World.CombatInput.AttackHandler = null;
        game.World.Engine.Input.UpdateMode = 4;
        game.HitAt = Foe;
        Assert.Throws<ScriptUnsupportedException>(() => game.World.CombatInput.LeftClick(10, 10));
    }

    [Fact]
    public void TheRightButtonCyclesTheModesAsTheOriginalDoes()
    {
        var game = Build(combat: false);
        var input = game.World.Engine.Input;
        var seen = new List<int>();
        for (var i = 0; i < 4; i++)
        {
            Assert.True(game.World.CombatInput.CycleMode(1));
            seen.Add(input.UpdateMode);
        }
        Assert.Equal([4, 2, 1, 4], seen);                               // walk, attack, look, walk, attack: mode 2 goes back to 1 with no use-with pending
        Assert.False(game.World.CombatInput.CycleMode(0));              // only while the scene mode is 1
        game.World.Registers.Mode = 2;
        game.World.CombatState.TurnActor = 6;
        Assert.False(game.World.CombatInput.CycleMode(1));              // a creature's turn
    }

    [Fact]
    public void TheLookModeSaysWhyItCannotReachABlockedOrFarCreature()
    {
        var game = Build();
        game.World.Engine.Input.UpdateMode = 2;
        game.HitAt = Foe;
        RegionGrid.SetFlag(game.World.Map!, 4, 4, RegionGrid.Flag80);
        game.World.CombatInput.LeftClick(10, 10);
        Assert.Contains(("message " + OriginalText.Get(OriginalMessage.NoLineOfSight)), game.Host.Log);
        game.World.Map = new RegionGrid(new byte[RegionGrid.Cells]);
        game.World.Actors.SetCachedPosition(Foe, 30 * 16, 30 * 16);
        game.World.CombatInput.LeftClick(10, 10);
        Assert.Contains(("message " + OriginalText.Get(OriginalMessage.TooFarAway)), game.Host.Log);
    }

    [Fact]
    public void RangesFollowThePowerRecord()
    {
        var game = Build();
        var table = new Table();
        var targeting = game.World.Targeting;
        targeting.Powers = table;
        BinaryPrimitives.WriteInt16LittleEndian(table.Bytes.AsSpan(32 + 1), 2);      // power 1: base 2, step 3
        table.Bytes[32 + 3] = 3;
        BinaryPrimitives.WriteInt16LittleEndian(table.Bytes.AsSpan(64 + 1), -2);     // power 2: the whole view
        BinaryPrimitives.WriteInt16LittleEndian(table.Bytes.AsSpan(96 + 1), -1);     // power 3: touch
        Assert.Equal((2 + 3 * 3) << 2, targeting.RangeAtLevel(1, 3));
        Assert.Equal(28, targeting.RangeAtLevel(2, 3));
        Assert.Equal(8, targeting.RangeAtLevel(3, 3));
        Assert.Equal(0, targeting.RangeAtLevel(-1, 3));
        table.Bytes[32 + 9] = 4;                                                       // reach: base 4 + 2 per level
        table.Bytes[32 + 11] = 2;
        table.Bytes[32 + 23] = 0xFF;
        Assert.Equal(10, targeting.ReachOf(1, 3));
        table.Bytes[32 + 23] = 0;
        table.Doubles = true;
        Assert.Equal(20, targeting.ReachOf(1, 3));
        table.Bytes[32 + 12] = 7;                                                      // a self power
        Assert.Equal(8, targeting.ReachOf(1, 3));
    }

    [Fact]
    public void AClickInTargetingModeChoosesTheTargetCastsAndEndsTheTurn()
    {
        var game = Build();
        var table = new Table();
        table.Bytes[32 + 12] = 3;                                                      // power 1 picks a creature
        var caster = new Caster(works: true);
        var targeting = game.World.Targeting;
        (targeting.Powers, targeting.Geometry, targeting.Caster) = (table, new Geometry(Foe), caster);
        targeting.Begin(1, 0, 1, 0, 3);
        Assert.Equal(5, game.World.Engine.Input.UpdateMode);
        Assert.Equal(ClickResult.Targeted, game.World.CombatInput.LeftClick(10, 10));
        Assert.Equal(1, caster.Casts);
        Assert.Equal(Foe, caster.Last!.Target);
        Assert.True(targeting.Active);                                                 // a cast power leaves the mode to the turn's end
    }

    [Fact]
    public void ACastThatFailsCancelsTheTargetingBackToTheWalkMode()
    {
        var game = Build();
        var table = new Table();
        table.Bytes[32 + 12] = 3;
        var targeting = game.World.Targeting;
        (targeting.Powers, targeting.Geometry, targeting.Caster) = (table, new Geometry(-1), new Caster(works: false));
        targeting.Begin(1, 0, 1, 0, 3);
        game.World.CombatInput.ShiftState = () => 1;                                   // an illegal cell still casts with a shift key down
        game.World.CombatInput.LeftClick(10, 10);
        Assert.False(targeting.Active);
        Assert.Equal(1, game.World.Engine.Input.UpdateMode);
    }

    [Fact]
    public void AnIllegalCellDoesNotCastWithoutAShiftKey()
    {
        var game = Build();
        var table = new Table();
        table.Bytes[32 + 12] = 3;
        var caster = new Caster(works: true);
        var targeting = game.World.Targeting;
        (targeting.Powers, targeting.Geometry, targeting.Caster) = (table, new Geometry(-1), caster);
        targeting.Begin(1, 0, 1, 0, 3);
        game.World.CombatInput.ShiftState = () => 4;                                   // a bit above the two shift bits
        game.World.CombatInput.LeftClick(10, 10);
        Assert.Equal(0, caster.Casts);
        Assert.True(targeting.Active);
    }

    [Fact]
    public void ASelfPowerIsCastAtOnceAtTheCastersOwnPosition()
    {
        var game = Build();
        var table = new Table();
        table.Bytes[32 + 12] = 7;
        var caster = new Caster(works: true, successes: 0);
        var targeting = game.World.Targeting;
        (targeting.Powers, targeting.Caster) = (table, caster);
        targeting.Begin(1, 0, 1, 0, 3);
        Assert.Equal(1, caster.Casts);
        Assert.Equal((24, 24), (caster.Last!.X, caster.Last.Y));
    }

    // orig: sub_8BE47 -> sub_8BEBF after every nonzero cast: a self power of three applications is cast three times, then the targeting is cancelled
    [Fact]
    public void ASelfPowerOfSeveralApplicationsIsCastUntilItsRepeatCounterRunsOut()
    {
        var game = Build();
        var table = new Table();
        table.Bytes[32 + 12] = 7;
        var caster = new Caster(works: true, successes: 2);
        var targeting = game.World.Targeting;
        (targeting.Powers, targeting.Caster) = (table, caster);
        targeting.Begin(1, 0, 1, 0, 3);
        Assert.Equal(3, caster.Casts);
        Assert.NotEqual(5, game.World.Engine.Input.UpdateMode);
    }

    [Fact]
    public void TheMaskIsEveryoneWithAShiftKeyDownAndByKindOtherwise()
    {
        var game = Build();
        var table = new Table();
        var targeting = game.World.Targeting;
        targeting.Powers = table;
        Assert.Equal(0, targeting.AllegianceMask(-1, 1));
        var rolls = new Queue<int>([1, 0, 0, 0]);
        game.World.CombatInput.ShiftState = () => rolls.Dequeue();
        table.Bytes[32 + 12] = 4;
        Assert.Equal(7, targeting.AllegianceMask(1, 1));                // a shift key down
        Assert.Equal((1 & 3) ^ 3 | 4, targeting.AllegianceMask(1, 1));  // kind 4: the opposite bits plus 4
        table.Bytes[32 + 12] = 3;
        Assert.Equal(1, targeting.AllegianceMask(1, 1));                // kind 3: the caster's own bits
        table.Bytes[32 + 12] = 5;
        Assert.Equal(7, targeting.AllegianceMask(1, 1));
    }

    [Fact]
    public void PixelDistanceIsTheIntegerDistanceScaledForLongReaches()
    {
        var areas = Build().World.Areas;
        Assert.Equal(GameWorld.Distance(0, 0, 30, 40), areas.PixelDistance(0, 0, 30, 40));
        Assert.Equal(areas.PixelDistance(0, 0, 300, 0), areas.PixelDistance(300, 0, 0, 0));
        Assert.InRange(areas.PixelDistance(0, 0, 300, 0), 295, 305);
    }

    [Fact]
    public void AnglesRunClockwiseFromUpInTwoHundredFiftySixths()
    {
        var areas = Build().World.Areas;
        Assert.Equal(0, areas.Angle(100, 100, 100, 50));
        Assert.InRange(areas.Angle(100, 100, 150, 100), 62, 66);
        Assert.InRange(areas.Angle(100, 100, 100, 150), 126, 130);
        Assert.InRange(areas.Angle(100, 100, 50, 100), 190, 194);
        Assert.Equal(0, areas.Angle(100, 100, 100, 100));
    }

    [Fact]
    public void TheRingCollectsCreaturesByTheMaskNearestFirst()
    {
        var game = Build();
        var found = game.World.Areas.Ring(5 * 16 + 8, 5 * 16 + 8, 40, 4, sight: false);
        Assert.Equal(5, found[0].Handle);
        Assert.Equal([4, 5, 6], found.Select(f => f.Handle).Order());
        Assert.All(found, f => Assert.True(f.Handle >= 4));              // the mask 4 hits only the allegiance-4 creatures
        Assert.Equal(found.OrderBy(f => f.Distance).Select(f => f.Distance), found.Select(f => f.Distance));
    }

    [Fact]
    public void TheRectangleKeepsTheOriginalsCornerSwapQuirk()
    {
        var game = Build();
        // corners given in order: the rectangle is simply the box
        var box = game.World.Areas.Rectangle(4 * 16, 4 * 16, 7 * 16 + 15, 7 * 16 + 15, sight: false, mask: 4);
        Assert.Equal([4, 5, 6, 7], box.Select(f => f.Handle).Order());
        // x1 above x2: the box collapses to the column x1 with a top edge of x2 (BUG reproduced)
        Assert.Empty(game.World.Areas.Rectangle(7 * 16 + 15, 4 * 16, 4 * 16, 7 * 16 + 15, sight: false, mask: 4));
    }

    [Fact]
    public void LegalityOfAPointPowerIsSightThenRange()
    {
        var game = Build();
        var table = new Table();
        table.Bytes[32 + 12] = 1;                                        // power 1: a point
        BinaryPrimitives.WriteInt16LittleEndian(table.Bytes.AsSpan(32 + 1), 2);
        table.Bytes[32 + 3] = 3;                                         // range (2 + 3 * 3) * 4 = 44 pixels
        var targeting = game.World.Targeting;
        targeting.Powers = table;
        var geometry = new PowerGeometry(game.World, targeting);
        int x = 2 * 16 + 8, y = 2 * 16 + 8, x2 = x, y2 = y;
        Assert.Equal(ObjectStore.NoObject, geometry.Legality(1, 1, ref x, ref y, ref x2, ref y2));
        x = y = x2 = y2 = 9 * 16;
        Assert.Equal(-5, geometry.Legality(1, 1, ref x, ref y, ref x2, ref y2));
        RegionGrid.SetFlag(game.World.Map!, 2, 2, RegionGrid.Flag80);
        x = y = x2 = y2 = 3 * 16 + 8;
        Assert.Equal(-4, geometry.Legality(1, 1, ref x, ref y, ref x2, ref y2));
    }
}
