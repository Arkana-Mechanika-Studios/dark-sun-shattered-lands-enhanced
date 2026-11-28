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
using DarkSun.Core.World.Powers;
using DarkSun.Persistence;
using DarkSun.Presentation;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The story fight on the lockstep party save with the combat AI's power book: what Gabor (handle 42) and the creatures hold and what they cast
/// (needs the player's game and the maintainers' saved game SAVE01.SAV (not published); otherwise it writes NOT REPLAYABLE). The original's first action of the companion is a
/// spell of descriptor 58 that hits all three creatures (oracle/contracts/powers/arena-power-partial.json).
/// </summary>
public sealed class CombatAiPowersFightTests(ITestOutputHelper output)
{
    private sealed class NoInput : ITextWindowInput
    {
        public void WaitForDismiss(TextWindow window)
        {
        }

        public int ChooseItem(TextWindow window) => 1;
    }

    // the presentation that shows nothing but writes down the generator at the effect visual's end and at each damage number
    private sealed class StateProbe(BorlandRandom random) : IPowerPresentation
    {
        public List<uint> AfterVisual { get; } = [];

        public List<uint> AtDamage { get; } = [];

        public int Mode => 0;

        public void Sound(int sound)
        {
        }

        public void BeginAnimation()
        {
        }

        public int CreateObject(int image, int x, int y, int z) => -1;

        public void PlayObject(int handle)
        {
        }

        public void StartImpact(int handle, int x, int y)
        {
        }

        public void EndAnimation()
        {
        }

        public void EffectVisual(int descriptor, int level, int allegiance, int sourceX, int sourceY, int x1, int y1, int x2, int y2)
        {
        }

        public void EffectDrawn(EffectVisualDrawing drawing) => AfterVisual.Add(random.State);

        public void FlagVisual(int descriptor, int x1, int y1, int allegiance)
        {
        }

        public void Pump()
        {
        }

        public void AfterDamage(int source, int descriptor)
        {
        }

        public void Message(int text)
        {
        }

        public void DamageShown(short damage, short target, ushort mask) => AtDamage.Add(random.State);

        public void TargetShown(short target)
        {
        }
    }

    // the links as the world has them, with every cast written down
    private sealed class RecordingLinks(IAiLinks inner, Action<string> note, Func<string> state) : IAiLinks
    {
        public int AiMode(int actor) => inner.AiMode(actor);

        public int Resolve(int attacker, int target, byte[] list, int distance) => inner.Resolve(attacker, target, list, distance);

        public int AmmoLeft(byte[] list, int item, int itemType, bool use) => inner.AmmoLeft(list, item, itemType, use);

        public int DamageBonus(int actor) => inner.DamageBonus(actor);

        public int SizeModifier(int item, int itemType) => inner.SizeModifier(item, itemType);

        public int SkillLevel(int actor, int skill) => inner.SkillLevel(actor, skill);

        public int CasterLevel(int actor) => inner.CasterLevel(actor);

        public void EndTurn(int actor) => inner.EndTurn(actor);

        public void Hold(int actor, int mode) => inner.Hold(actor, mode);

        public void BeginTurn(int actor) => inner.BeginTurn(actor);

        public void CastPower(int caster, int target, int power, int level, int pixelX, int pixelY, int tileX, int tileY)
        {
            note($"CAST by {caster} at target {target} power {power} level argument {level} at pixel ({pixelX},{pixelY}); before: {state()}");
            inner.CastPower(caster, target, power, level, pixelX, pixelY, tileX, tileY);
            note($"  after: {state()}");
        }

        public int UsablePowers(int actor, Span<short> into, int kinds, int group)
        {
            var count = inner.UsablePowers(actor, into, kinds, group);
            note($"usable powers of {actor} (kinds {kinds}, group {group}): {count} [{string.Join(",", into[..Math.Min(count, into.Length)].ToArray())}]");
            return count;
        }

        public int PowerUses(int actor, int power) => inner.PowerUses(actor, power);

        public void SpendPowerUse(int actor, int power)
        {
            inner.SpendPowerUse(actor, power);
            note($"  spent a use of {power} for {actor}: {inner.PowerUses(actor, power)} left");
        }

        public int PowerRange(int actor, int power) => inner.PowerRange(actor, power);

        public IReadOnlyList<int> AreaTargets(int actor, int power, int pixelX, int pixelY, int mask) => inner.AreaTargets(actor, power, pixelX, pixelY, mask);

        public bool InnateAvailable(int actor, int power) => inner.InnateAvailable(actor, power);
    }

    private static string? Save()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    [Fact]
    public void TheCompanionCastsAtTheCreatures()
    {
        var game = GameDirectory.Locate();
        var savePath = Save();
        if (game is null || savePath is null || !File.Exists(Path.Combine(game, "RGN02.GFF")))
        {
            output.WriteLine("NOT REPLAYABLE: the game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var bank = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(savePath))).Banks[0];
        var gpl = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "GPLDATA.GFF")));
        var region = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "RGN02.GFF")));
        var segobj = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "SEGOBJEX.GFF")));
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "RESOURCE.GFF")));
        var names = new WorldRegisters();
        var world = SavedWorld.Restore(bank, gpl, region, names, new LoggedScriptWorld(_ => { }), new GameResources(segobj, resource));
        world.BitmapSizes = new BitmapSizes(resource, segobj, gpl, region);
        // the original's generator at its first loaded-world idle (arena-power-partial.json, checkpoint 0: random_state 48665); 14 draws later it casts
        world.Random = new BorlandRandom { State = 48665 };
        var machine = new ScriptMachine(new ScriptLibrary(gpl),
            new ScriptHost(names, world.Objects, new TextWindow(new NoInput()), world, world.Random.Next), SavedScriptVariables.Read(bank));
        var update = new WorldUpdate(world, new ScriptEvents(machine, world));
        // the real angle table, as the game session loads it (the computed default differs by one step at the edges of a cone)
        world.Areas.AngleTable = AreaCollectors.ReadAngleTable(resource.ReadChunk(GffTag.Parse("VECT"), 1)!);
        world.LoadExecutableTables(File.ReadAllBytes(Path.Combine(game, "DSUN.EXE")));
        world.CombatAi.Random = world.Random.Next;
        var combat = world.Objects.Pool(ObjectKind.Combatant)!;
        var stride = world.Objects.Layout.Stride(ObjectKind.Combatant);
        string Hit(int handle) => world.Objects.Entry(handle).Kind != ObjectKind.Combatant ? $"{handle} gone"
            : $"{handle}: hp {BitConverter.ToInt16(combat, world.Objects.Entry(handle).Index * stride)} status {combat[world.Objects.Entry(handle).Index * stride + 28]} at {world.Actors.CachedPosition(handle)}";
        string Creatures() => $"random {world.Random.State}; " + string.Join("; ", new[] { 42, 44, 45, 46 }.Select(Hit));
        var casts = new List<string>();
        void Note(string line)
        {
            casts.Add(line);
            output.WriteLine(line);
        }
        var probe = new StateProbe(world.Random);
        world.Powers.Presentation = probe;
        world.CombatAi.Links = new RecordingLinks(new AiLinks(world), Note, Creatures);
        update.Tick();
        update.Frame();
        Assert.Equal(1, world.Registers.Mode);
        var book = world.CombatAi.Book;
        Assert.Equal([8, 18, 27, 45, 58], Enumerable.Range(0, 0x8A).Where(p => book.Holds(42, p)));
        Assert.Equal([5, 4, 3, 2, 1], new[] { 8, 18, 27, 45, 58 }.Select(p => book.Uses(42, p)));
        foreach (var handle in new[] { 42, 44, 45, 46 })
        {
            var character = world.CombatRecords.CharacterOf(handle);
            var held = Enumerable.Range(0, 0x8A).Where(p => book.Holds(handle, p)).Select(p => $"{p} x{book.Uses(handle, p)}").ToArray();
            output.WriteLine($"handle {handle}: spell list {(sbyte)character[62]}, classes {character[33]}/{character[34]}/{character[35]} levels {(sbyte)character[36]}/{(sbyte)character[37]}/{(sbyte)character[38]}, "
                + $"caster level of power 58 {world.PowerTable!.Level(handle, 58)}, holds [{string.Join(", ", held)}], innate flag {BitConverter.ToInt16(combat, world.Objects.Entry(handle).Index * stride + 22)}");
        }
        for (var frame = 0; frame < 3000 && world.Registers.Mode != 0; frame++)
        {
            update.Tick();
            try
            {
                update.Frame();
            }
            catch (ScriptUnsupportedException exception)
            {
                output.WriteLine($"frame {frame}: stops at a seam not ported in this build: {exception.Message}");
                break;
            }
        }
        var first = casts.First(c => c.StartsWith("CAST"));
        Assert.StartsWith("CAST by 42 at target -1 power 58 level argument 0 at pixel (520,440); before: random 3671020907;", first);
        var after = casts[casts.IndexOf(first) + 1];
        Assert.Contains("random 3434559946;", after);
        Assert.Contains("44: hp 34 status 1", after);
        Assert.Contains("45: hp 0 status 3", after);
        Assert.Contains("46: hp 18 status 1", after);
        // arena-power-partial.json, calls 65 to 68: the generator was 3671020907 at the dispatcher and 4265773633 at the engine's first target, 170 draws
        // later: the effect visual's 161 end where the C# hands the drawing over, the nine-dice damage roll takes the rest
        var replay = new BorlandRandom { State = 3671020907 };
        for (var draw = 0; draw < 161; draw++)
        {
            replay.Next();
        }
        output.WriteLine($"states after the visual {string.Join(",", probe.AfterVisual)}; at damage numbers {string.Join(",", probe.AtDamage)}");
        Assert.Equal(replay.State, probe.AfterVisual[0]);
        for (var draw = 0; draw < 9; draw++)
        {
            replay.Next();
        }
        Assert.Equal(4265773633u, replay.State);
        output.WriteLine($"end: mode {world.Registers.Mode}; {Creatures()}; casts {casts.Count(c => c.StartsWith("CAST"))}");
    }
}
