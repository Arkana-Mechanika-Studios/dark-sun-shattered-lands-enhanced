using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The attack, damage and death part of the original-engine combat cases (oracle/contracts/combat, the maintainers' notes (not published)
/// sections 4 and 5), replayed against the C#: <c>controlled-death-return</c>, <c>controlled-lethal-queue</c>,
/// <c>controlled-order19-arrival</c> and <c>controlled-party-order19-arrival</c>. Each stretch between two recorded states (a
/// checkpoint, or the before and after state of a controlled call) is rebuilt in the C# world from the case's cells, the C# function
/// runs, and every projected cell is compared (<see cref="CombatSegment"/>). A stretch the C# cannot run is reported NOT REPLAYABLE
/// with the reason, never counted as a pass. The test needs the player's game and the maintainers' saved game SAVE01.SAV (not published).
/// </summary>
public sealed class CombatAttackReplayTests(ITestOutputHelper output)
{
    private static (string Game, string Save)? Inputs() =>
        GameDirectory.Locate() is { } game && CombatWorld.SavePath() is { } save && File.Exists(Path.Combine(game, "RGN02.GFF")) ? (game, save) : null;

    private static int Checkpoint(CombatCase c, int callSequence) =>
        c.Checkpoints.Select((x, i) => (x, i)).First(p => (int)p.x!["call_sequence"]! == callSequence).i;

    private static JsonObject Prep(CombatCase c, int firstCall) =>
        c.Preparations.Select(p => p!.AsObject()).First(p => (int)p["first_call_sequence"]! == firstCall);

    private static int[] Args(CombatCase c, int callSequence) =>
        [.. c.Calls.First(x => (int)x!["sequence"]! == callSequence)!["argument_words"]!.AsArray().Select(a => (int)a!)];

    private List<CombatSegment> _segments = [];

    private void Report()
    {
        foreach (var s in _segments)
        {
            output.WriteLine(s.ToString());
        }
        var failed = _segments.Where(s => s.Failures.Count > 0).Select(s => s.Name).ToList();
        Assert.True(failed.Count == 0, "replay differences in: " + string.Join(", ", failed));
    }

    [Fact]
    public void DamageStretchesReplay()
    {
        if (Inputs() is not var (game, save))
        {
            output.WriteLine("NOT REPLAYABLE: the game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var world = CombatWorld.Create(game, save);

        // controlled-death-return: the injected apply_damage(42, 1000)
        var death = CombatCase.Load("controlled-death-return", game);
        var prep = death.Preparations[0]!.AsObject();
        _segments.Add(new CombatSegment("death-return: apply_damage(42,1000)").Clock().Replay(world, death.States[Checkpoint(death, 62)],
            death.ControlState(prep, "after", null)!, () => Assert.True(world.World.Damage.Apply(42, 1000))));

        // controlled-lethal-queue: the same injection later in the fight
        var queue = CombatCase.Load("controlled-lethal-queue", game);
        prep = queue.Preparations[0]!.AsObject();
        _segments.Add(new CombatSegment("lethal-queue: apply_damage(42,1000)").Clock().Replay(world, queue.States[Checkpoint(queue, 166)],
            queue.ControlState(prep, "after", null)!, () => Assert.True(world.World.Damage.Apply(42, 1000))));

        // controlled-order19-arrival: the injection after the rejected arrival attack
        var arrival = CombatCase.Load("controlled-order19-arrival", game);
        prep = Prep(arrival, 78);
        _segments.Add(new CombatSegment("order19-arrival: apply_damage(42,1000)").Clock().Replay(world, arrival.ControlState(prep, "before", null)!,
            arrival.ControlState(prep, "after", null)!, () => Assert.True(world.World.Damage.Apply(42, 1000))));

        // controlled-party-order19-arrival: the natural kill of the fight, before the controlled calls
        var party = CombatCase.Load("controlled-party-order19-arrival", game);
        _segments.Add(new CombatSegment("party: apply_damage(46,31), then the attacker's action mark").Clock().Replay(world, party.States[Checkpoint(party, 66)],
            party.States[Checkpoint(party, 70)], () =>
            {
                Assert.True(world.World.Damage.Apply(46, 31));
                world.World.CombatState.GrantActions(42, 0);
            }));

        Report();
    }

    [Fact]
    public void DeathDrainsReplay()
    {
        if (Inputs() is not var (game, save))
        {
            output.WriteLine("NOT REPLAYABLE: the game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var world = CombatWorld.Create(game, save);
        world.World.Deaths.Fade = (l, t, r, b) => output.WriteLine($"fade box {l},{t},{r},{b}");
        var death = CombatCase.Load("controlled-death-return", game);
        _segments.Add(new CombatSegment("death-return: drain of actor 42 (mode 3, a combat drain)").Clock().AnimationPass()
            .ForeignPrefix("mode", "the driver's caller stores the mode the driver returned after the drain, outside the drain")
            .Replay(world, death.States[Checkpoint(death, 79)], death.States[Checkpoint(death, 84)], () => world.World.Deaths.Flush()));
        var party = CombatCase.Load("controlled-party-order19-arrival", game);
        _segments.Add(new CombatSegment("party: drain of actor 46").Clock().AnimationPass()
            .Replay(world, party.States[Checkpoint(party, 70)], party.States[Checkpoint(party, 75)], () => world.World.Deaths.Flush()));
        Report();
    }

    [Fact]
    public void ArrivalStretchesReplay()
    {
        if (Inputs() is not var (game, save))
        {
            output.WriteLine("NOT REPLAYABLE: the game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var world = CombatWorld.Create(game, save);
        var arrival = CombatCase.Load("controlled-order19-arrival", game);

        // the order 19 that the arrival check then finds (issued by the controlled call actor_issue_order)
        var issue = Prep(arrival, 75);
        _segments.Add(new CombatSegment("order19-arrival: issue_order(46,19,42,0)").Clock().Replay(world, arrival.ControlState(issue, "before", null)!,
            arrival.ControlState(issue, "after", null)!, () => world.World.IssueOrder(46, 19, 42, 0)));

        // the original arrival check for actor 46 (order 19 on 42, adjacent): it clears the order and the path direction, then the attack
        // wrapper reads the action word of handle 46 (not of its pool 9) and rejects
        var prep = Prep(arrival, 76);
        _segments.Add(new CombatSegment("order19-arrival: arrival check(46) -> rejected attack wrapper(46,42,1)").Clock().Replay(world,
            arrival.ControlState(prep, "before", null)!, arrival.ControlState(prep, "after", null)!, () => world.World.CombatMove.Arrival.Check(46)));
        Report();
    }

    [Fact]
    public void PartyArrivalAttackReplays()
    {
        if (Inputs() is not var (game, save))
        {
            output.WriteLine("NOT REPLAYABLE: the game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var world = CombatWorld.Create(game, save);
        var party = CombatCase.Load("controlled-party-order19-arrival", game);
        var issue = Prep(party, 84);
        _segments.Add(new CombatSegment("party: issue_order(0,19,44,0)").Clock().Replay(world, party.ControlState(issue, "before", null)!,
            party.ControlState(issue, "after", null)!, () => world.World.IssueOrder(0, 19, 44, 0)));
        var arrival = Prep(party, 85);
        _segments.Add(new CombatSegment("party: arrival check(0) -> attack wrapper(0,44,1) -> resolver -> death drain").Clock().AnimationPass()
            .ForeignPrefix("visible[72].flags", "the animation pass draws the attacker's swing: its visible entry goes from marked for redraw (0x40) to drawn (0x80)")
            .Replay(world, party.ControlState(arrival, "before", null)!, party.ControlState(arrival, "after", null)!,
                () => world.World.CombatMove.Arrival.Check(0)));
        Report();
    }

    [Fact]
    public void NaturalResolverReplays()
    {
        if (Inputs() is not var (game, save))
        {
            output.WriteLine("NOT REPLAYABLE: the game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var world = CombatWorld.Create(game, save);
        var queue = CombatCase.Load("controlled-lethal-queue", game);
        _segments.Add(new CombatSegment("lethal-queue: resolver(45,42) with its blow, damage 3, end of the turn").Clock()
            .ForeignPrefix("mode", "the driver's caller stores the mode the driver returned after the attack").AnimationPass()
            .Replay(world, queue.States[Checkpoint(queue, 157)], queue.States[Checkpoint(queue, 166)], () =>
            {
                var list = new AttackList();
                list.Collect(world.World, 45);
                world.World.Attacks.Resolve(45, 42, list, 1);
            }));
        // arena-turns (the turns part's case): the AI's resolver entries of actors 46 and 44 against 42, with no damage
        var turns = CombatCase.Load("arena-turns", game);
        foreach (var (attacker, call, next) in new[] { (46, 163, 172), (44, 276, 285) })
        {
            _segments.Add(new CombatSegment($"arena-turns: resolver({attacker},42) of call {call}").Clock().AnimationPass()
                .ForeignPrefix("mode", "the driver's caller stores the mode the driver returned after the attack")
                .Replay(world, turns.States[Checkpoint(turns, call)], turns.States[Checkpoint(turns, next)], () =>
                {
                    // the AI collects its own buffer through the contents gather (CombatAi.TakeTurn)
                    var buffer = new byte[DarkSun.Core.Objects.ObjectGraphs.BufferSize];
                    world.World.Contents.Gather(attacker, buffer);
                    world.World.Attacks.Resolve(attacker, 42, new AttackList(buffer), 1);
                }));
        }
        Report();
    }

    [Fact]
    public void ReturnToTheWorldReplays()
    {
        if (Inputs() is not var (game, save))
        {
            output.WriteLine("NOT REPLAYABLE: the game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var world = CombatWorld.Create(game, save);
        world.World.Deaths.Fade = null;

        // the pump after the last creature is gone: the combat driver finds no continuation, the story fight is cleaned up, the party goes
        // back to the world and is placed away from the arena (sub_273B3 -> sub_61787 -> sub_88D1C ..., sub_28B52)
        foreach (var (caseName, from, to) in new[] { ("controlled-death-return", 84, 128), ("controlled-order19-arrival", 102, 146) })
        {
            var c = CombatCase.Load(caseName, game);
            _segments.Add(new CombatSegment($"{caseName}: the pump that ends the fight and returns to the world").Clock().AnimationPass()
                .ForeignPrefix("game_time", "the timer advances the game time again once the world mode is back")
                .ForeignPrefix("animation_pending", "the timer's tick-pending word")
                .TolerateAlways("animation_pending", "the timer's tick-pending word is set by a tick between the checkpoints")
                .Replay(world, c.States[Checkpoint(c, from)], c.States[Checkpoint(c, to)], () => world.Update.Frame()));
        }
        Report();
    }

    [Fact]
    public void OrderArrivalDeathDrainReplays()
    {
        if (Inputs() is not var (game, save))
        {
            output.WriteLine("NOT REPLAYABLE: the game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var world = CombatWorld.Create(game, save);
        var c = CombatCase.Load("controlled-order19-arrival", game);
        _segments.Add(new CombatSegment("order19-arrival: drain of actor 42").Clock().AnimationPass()
            .ForeignPrefix("mode", "the driver's caller stores the mode the driver returned after the drain, outside the drain")
            .Replay(world, c.States[Checkpoint(c, 97)], c.States[Checkpoint(c, 102)], () => world.World.Deaths.Flush()));
        Report();
    }

    /// <summary>The spec's boundary variants, which no case records: damage at
    /// HP-1, HP, HP+9, HP+10, the 10000 boundary, the signed 16-bit wrap, and the death queue capacity.</summary>
    [Fact]
    public void SpecBoundaryVariantsHold()
    {
        if (Inputs() is not var (game, save))
        {
            output.WriteLine("NOT REPLAYABLE: the game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var world = CombatWorld.Create(game, save);
        var party = CombatCase.Load("controlled-party-order19-arrival", game);
        // actor 44 (pool 7, hostile, 72 hit points) is the target; the table is the spec's
        (int HitPoints, int Amount, int Status, int Left, bool Result)[] table =
        [
            (72, 71, 1, 1, false), (72, 72, 3, 0, false), (72, 81, 3, 0, false), (72, 82, 5, 0, true), (72, 9999, 5, 0, true),
            (72, 10000, 8, 0, true), (72, 0, 1, 72, false), (72, -5, 1, 72, false),
            // HP + 10 wraps to a negative 16-bit value: any positive amount kills outright
            (32762, 5, 5, 0, true), (32766, 1, 5, 0, true),
        ];
        foreach (var (hitPoints, amount, status, left, result) in table)
        {
            world.Load(party.States[Checkpoint(party, 66)]);
            var index = world.World.Objects.Entry(44).Index;
            var record = world.World.CombatRecords.Combatant(index);
            DarkSun.Core.World.Combat.CombatRecords.SetWord(record, DarkSun.Core.World.Combat.CombatRecords.HitPoints, hitPoints);
            record[DarkSun.Core.World.Combat.CombatRecords.Status] = 1;
            world.World.CombatState.DeathCount = 0;
            var returned = world.World.Damage.Apply(44, amount);
            Assert.Equal(result, returned);
            Assert.Equal(status, record[DarkSun.Core.World.Combat.CombatRecords.Status]);
            Assert.Equal(left, DarkSun.Core.World.Combat.CombatRecords.Word(record, DarkSun.Core.World.Combat.CombatRecords.HitPoints));
            Assert.Equal(status > 2 ? 1 : 0, (int)world.World.CombatState.DeathCount);
        }
        // the queue holds 42 handles and drops the 43rd; the drain is last in, first out
        world.Load(party.States[Checkpoint(party, 66)]);
        var queued = new List<int>();
        for (var i = 0; i < 43; i++)
        {
            world.World.Deaths.Queue(100 + i);
        }
        Assert.Equal(42, world.World.CombatState.DeathCount);
        Assert.Equal(100, world.World.CombatState.DeathQueue[0]);
        Assert.Equal(141, world.World.CombatState.DeathQueue[41]);
        _ = queued;
        // the wrapper's permission word is read past the pool array by the attacker handle (the movement allowances and the scratch word)
        world.World.CombatState.CycleCursor = 0x1234;
        world.World.CombatState.SetMoves(3, 0x5678);
        Assert.Equal(0x1234, world.World.Attacks.WordAtHandle(42));
        Assert.Equal(0x5678, world.World.Attacks.WordAtHandle(46));
        Assert.Equal(world.World.CombatState.ActionWords[5], world.World.Attacks.WordAtHandle(5));
    }

    /// <summary>The harness must be able to fail: a stretch that does nothing differs from the original's outcome.</summary>
    [Fact]
    public void ADoNothingStretchIsDetected()
    {
        if (Inputs() is not var (game, save))
        {
            return;
        }
        var world = CombatWorld.Create(game, save);
        var death = CombatCase.Load("controlled-death-return", game);
        var prep = death.Preparations[0]!.AsObject();
        var segment = new CombatSegment("do nothing").Clock().Replay(world, death.States[Checkpoint(death, 62)], death.ControlState(prep, "after", null)!, () => { });
        Assert.NotEmpty(segment.Failures);
    }
}
