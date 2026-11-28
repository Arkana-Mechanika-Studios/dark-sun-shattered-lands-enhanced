using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.Scripting;
using DarkSun.Content.World;
using DarkSun.Core;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Persistence;
using DarkSun.Presentation;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The combat AI on the lockstep party save (needs the player's game and the maintainers' saved game SAVE01.SAV (not published); otherwise it writes NOT REPLAYABLE):
/// after the story fight starts, every arena creature takes its first turn through CombatAi.TakeTurn. The attack, the stat tables and
/// the effect engine are other batches, so the attack is recorded (not resolved) and the ability bonuses read as zero.
/// </summary>
public sealed class CombatAiFightTests(ITestOutputHelper output)
{
    private sealed class NoInput : ITextWindowInput
    {
        public void WaitForDismiss(TextWindow window)
        {
        }

        public int ChooseItem(TextWindow window) => 1;
    }

    /// <summary>The pending links, with the attack recorded and the stat accessors at zero.</summary>
    private sealed class RecordingLinks(GameWorld world, List<string> log) : IAiLinks
    {
        private readonly AiLinks _inner = new(world);

        public int AiMode(int actor) => _inner.AiMode(actor);

        public int Resolve(int attacker, int target, byte[] list, int distance)
        {
            log.Add($"attack {attacker} -> {target} at distance {distance}");
            // the attack ends the attacker's turn for the record
            world.CombatState.GrantActions(attacker, 0);
            return 1;
        }

        public int AmmoLeft(byte[] list, int item, int itemType, bool use) => 999;

        public int DamageBonus(int actor) => 0;

        public int SizeModifier(int item, int itemType) => 0;

        public int SkillLevel(int actor, int skill) => _inner.SkillLevel(actor, skill);

        public int CasterLevel(int actor) => _inner.CasterLevel(actor);

        public void EndTurn(int actor)
        {
            log.Add($"end turn {actor}");
            _inner.EndTurn(actor);
        }

        public void Hold(int actor, int mode)
        {
            log.Add($"hold {actor} mode {mode}");
            _inner.Hold(actor, mode);
        }

        public void BeginTurn(int actor) => _inner.BeginTurn(actor);

        public void CastPower(int caster, int target, int power, int level, int pixelX, int pixelY, int tileX, int tileY) =>
            log.Add($"cast {power} by {caster}");

        // the fight here is about targets, walking and attacks: no creature casts (the power book is CombatAiPowersFightTests')
        public int UsablePowers(int actor, Span<short> into, int kinds, int group) => 0;

        public int PowerUses(int actor, int power) => _inner.PowerUses(actor, power);

        public void SpendPowerUse(int actor, int power) => _inner.SpendPowerUse(actor, power);

        public int PowerRange(int actor, int power) => _inner.PowerRange(actor, power);

        public IReadOnlyList<int> AreaTargets(int actor, int power, int pixelX, int pixelY, int mask) => _inner.AreaTargets(actor, power, pixelX, pixelY, mask);

        public bool InnateAvailable(int actor, int power) => false;
    }

    private static string? Save()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    private sealed record Fight(GameWorld World, BorlandRandom Random, List<string> Log, List<int> Creatures, byte[] Combat, int Stride, WorldUpdate Update);

    /// <summary>The party save after the story fight started, the AI wired to recording links, and the creatures ready for a round.</summary>
    private Fight? Start()
    {
        var game = GameDirectory.Locate();
        var savePath = Save();
        if (game is null || savePath is null || !File.Exists(Path.Combine(game, "RGN02.GFF")) || !File.Exists(Path.Combine(game, "DSUN.EXE")))
        {
            output.WriteLine("NOT REPLAYABLE: the game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return null;
        }
        var bank = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(savePath))).Banks[0];
        var gpl = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "GPLDATA.GFF")));
        var region = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "RGN02.GFF")));
        var segobj = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "SEGOBJEX.GFF")));
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "RESOURCE.GFF")));
        var names = new WorldRegisters();
        var world = SavedWorld.Restore(bank, gpl, region, names, new LoggedScriptWorld(_ => { }), new GameResources(segobj, resource));
        world.BitmapSizes = new BitmapSizes(resource, segobj, gpl, region);
        var random = new BorlandRandom { State = 1 };
        var machine = new ScriptMachine(new ScriptLibrary(gpl),
            new ScriptHost(names, world.Objects, new TextWindow(new NoInput()), world, random.Next), SavedScriptVariables.Read(bank));
        var update = new WorldUpdate(world, new ScriptEvents(machine, world));
        update.Tick();
        update.Frame();
        Assert.Equal(1, world.Registers.Mode);

        var log = new List<string>();
        world.CombatAi.Links = new RecordingLinks(world, log);
        world.LoadExecutableTables(File.ReadAllBytes(Path.Combine(game, "DSUN.EXE")));
        world.CombatAi.Random = random.Next;
        var state = world.CombatState;
        var combat = world.Objects.Pool(ObjectKind.Combatant)!;
        var stride = world.Objects.Layout.Stride(ObjectKind.Combatant);
        var creatures = new List<int>();
        for (var handle = 4; handle < 48; handle++)
        {
            var (kind, index) = world.Objects.Entry(handle);
            if (kind == ObjectKind.Combatant && combat[index * stride + 29] == 2 && combat[index * stride + 28] <= 2)
            {
                creatures.Add(handle);
            }
        }
        Assert.NotEmpty(creatures);
        foreach (var handle in creatures)
        {
            // what the new round (sub_61A34) sets for a combatant: initiative, all status bits, its moves
            var pool = state.PoolIndex(handle);
            state.Initiative[pool] = 20;
            state.ActionWords[pool] = 0x3FF;
            state.SetMoves(pool, (short)(combat[pool * stride + 0x1B] * 10));
        }
        return new Fight(world, random, log, creatures, combat, stride, update);
    }

    private string Describe(Fight fight, int handle, int result)
    {
        var world = fight.World;
        var pool = world.CombatState.PoolIndex(handle);
        var (x, y) = world.Actors.CachedPosition(handle);
        return $"creature {handle} (pool {pool}) at tile ({x >> 4}, {y >> 4}), behaviour {world.CombatState.AiMode}, " +
            $"moves {fight.Combat[pool * fight.Stride + 0x1B] * 10}: result {result}, planned target {world.CombatState.PlannedTarget[pool]}, " +
            $"order kind {world.Orders.Kind(handle)} -> ({world.Orders.Target(handle)}, " +
            $"{System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(world.Orders.Record(handle)[2..])}), path direction {world.Paths.Direction(handle)}, " +
            $"events [{string.Join("; ", fight.Log)}]";
    }

    [Fact]
    public void EveryArenaCreatureChoosesATargetOnItsFirstTurn()
    {
        if (Start() is not { } fight)
        {
            return;
        }
        foreach (var handle in fight.Creatures)
        {
            fight.Log.Clear();
            var result = fight.World.CombatAi.TakeTurn(handle);
            output.WriteLine(Describe(fight, handle, result));
            Assert.True(result is CombatAi.TurnContinues or CombatAi.MoveOrdered);
            Assert.NotEqual(-1, (int)fight.World.CombatState.PlannedTarget[fight.World.CombatState.PoolIndex(handle)]);
        }
    }

    [Fact]
    public void ACreatureBesideItsTargetAttacksIt()
    {
        if (Start() is not { } fight)
        {
            return;
        }
        var world = fight.World;
        var creature = fight.Creatures[0];
        var first = world.CombatAi.TakeTurn(creature);
        var target = world.CombatState.PlannedTarget[world.CombatState.PoolIndex(creature)];
        var (tx, ty) = world.Actors.CachedPosition(target);
        world.Actors.SetCachedPosition(creature, (ushort)(tx + 16), (ushort)ty);
        fight.Log.Clear();
        world.CombatState.ActionWords[world.CombatState.PoolIndex(creature)] = 0x3FF;
        world.CombatState.Initiative[world.CombatState.PoolIndex(creature)] = 20;
        var result = world.CombatAi.TakeTurn(creature);
        output.WriteLine($"first turn {first}; beside the target: {Describe(fight, creature, result)}");
        Assert.Contains(fight.Log, line => line.StartsWith($"attack {creature} -> {target}"));
        Assert.Equal(CombatAi.TurnContinues, result);
    }

    [Fact]
    public void AFleeingCreatureOrdersAFleeAndAnImmobileOneEndsItsTurn()
    {
        if (Start() is not { } fight)
        {
            return;
        }
        var world = fight.World;
        var (flee, still) = (fight.Creatures[0], fight.Creatures[1]);
        fight.Combat[world.CombatState.PoolIndex(flee) * fight.Stride + CombatAi.CombatBehaviourOffset] = 1;
        fight.Combat[world.CombatState.PoolIndex(still) * fight.Stride + CombatAi.CombatBehaviourOffset] = 8;
        var result = world.CombatAi.TakeTurn(flee);
        output.WriteLine(Describe(fight, flee, result));
        Assert.Equal(1, world.Orders.Kind(flee));
        fight.Log.Clear();
        result = world.CombatAi.TakeTurn(still);
        output.WriteLine(Describe(fight, still, result));
        Assert.Equal(CombatAi.TurnContinues, result);
        Assert.Contains($"end turn {still}", fight.Log);
        Assert.Equal(0, world.CombatState.Actions(still));
    }

    [Fact]
    public void FramesInTheFightCallTheAiForTheCreatures()
    {
        if (Start() is not { } fight)
        {
            return;
        }
        var world = fight.World;
        var turns = new List<string>();
        world.Flow.Links.AiTurn = actor =>
        {
            var result = world.CombatAi.TakeTurn(actor);
            turns.Add($"AI turn of {actor} -> {result}");
            return result;
        };
        for (var frame = 0; frame < 400 && turns.Count < 12; frame++)
        {
            fight.Update.Tick();
            fight.Update.Frame();
        }
        output.WriteLine($"mode {world.Registers.Mode}; turns: {string.Join("; ", turns)}; events [{string.Join("; ", fight.Log)}]");
        Assert.NotEmpty(turns);
        Assert.Contains(fight.Log, line => line.StartsWith("attack "));
    }
}
