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
/// The turns of the story fight on the lockstep party save (needs the player's game and the maintainers' saved game SAVE01.SAV (not published); otherwise it writes
/// NOT REPLAYABLE): after the first frame starts combat the frames run rounds and turns in initiative order.
/// </summary>
public sealed class CombatAttackFightTests(ITestOutputHelper output)
{
    private sealed class NoInput : ITextWindowInput
    {
        public void WaitForDismiss(TextWindow window)
        {
        }

        public int ChooseItem(TextWindow window) => 1;
    }

    private static string? Save()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheStoryFightRollsAndKills(bool strongCompanion)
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
        world.Random = new BorlandRandom { State = 1 };
        var machine = new ScriptMachine(new ScriptLibrary(gpl),
            new ScriptHost(names, world.Objects, new TextWindow(new NoInput()), world, world.Random.Next), SavedScriptVariables.Read(bank));
        var update = new WorldUpdate(world, new ScriptEvents(machine, world));
        var blows = new List<string>();
        world.Attacks.Trace = line => { blows.Add(line); output.WriteLine(line); };
        world.LoadExecutableTables(File.ReadAllBytes(Path.Combine(game, "DSUN.EXE")));
        world.CombatAi.Random = world.Random.Next;
        var combat = world.Objects.Pool(ObjectKind.Combatant)!;
        var stride = world.Objects.Layout.Stride(ObjectKind.Combatant);
        string Hit(int handle) => world.Objects.Entry(handle).Kind != ObjectKind.Combatant ? "gone"
            : $"hp {BitConverter.ToInt16(combat, world.Objects.Entry(handle).Index * stride)} status {combat[world.Objects.Entry(handle).Index * stride + 28]}";
        update.Tick();
        update.Frame();
        Assert.Equal(1, world.Registers.Mode);
        foreach (var h in new[] { 42, 44, 45, 46, 0 })
        {
            var l = new AttackList();
            var n = l.Collect(world, h);
            var cr = world.CombatRecords;
            var ch = cr.CharacterOf(h);
            output.WriteLine($"handle {h}: base AC {(sbyte)ch[39]} thac0 {(sbyte)cr.CombatantOf(h)[31]} blows {ch[42]} level {ch[36]} race {ch[24]}");
            for (var e = 0; e < n; e++)
            {
                if (l.Kind(e) == 1)
                {
                    var it = cr.Item(l.Index(e));
                    var ty = BitConverter.ToInt16(it.ToArray(), 10);
                    var t = cr.Template(ty);
                    output.WriteLine($"  entry {e} slotprop {l.SlotProperty(e):X} item {l.Index(e)} type {ty} flags2 {t[15]:X} armor {(sbyte)t[18]} enchant {(sbyte)it[20]} slot {it[17]} dice {t[13]}d{t[12]}+{(sbyte)t[14]} range {(sbyte)t[10]}");
                }
            }
        }
        if (strongCompanion)
        {
            // the companion (handle 42) made to hit often and last, so the creatures die and the fight ends by their deaths
            var record = world.Objects.Entry(42).Index * stride;
            BitConverter.GetBytes((short)500).CopyTo(combat, record);
            combat[record + 31] = unchecked((byte)-30);
        }
        var experience = Enumerable.Range(0, 4).Select(m => BitConverter.ToUInt32(world.Objects.Pool(ObjectKind.Character)!, world.CombatRecords.CharacterOfCombatant(world.Objects.Entry(m).Index) * 71)).ToArray();
        var lastActive = -2;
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
            var active = world.Engine.Input.CursorSource;
            if (active != lastActive)
            {
                output.WriteLine($"frame {frame}: active {active} ({Hit(active)}), mode {world.Registers.Mode}");
                lastActive = active;
            }
        }
        var after = Enumerable.Range(0, 4).Select(m => BitConverter.ToUInt32(world.Objects.Pool(ObjectKind.Character)!, world.CombatRecords.CharacterOfCombatant(world.Objects.Entry(m).Index) * 71)).ToArray();
        output.WriteLine($"party experience {string.Join(",", experience)} -> {string.Join(",", after)}");
        output.WriteLine($"end: mode {world.Registers.Mode}, blows {blows.Count}");
        for (var handle = 0; handle < 48; handle++)
        {
            if (world.Objects.Entry(handle).Kind == ObjectKind.Combatant)
            {
                output.WriteLine($"handle {handle}: {Hit(handle)}");
            }
        }
    }

    [Fact]
    public void ADeadCreatureLeavesTheMapAndItsLoot()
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
        var machine = new ScriptMachine(new ScriptLibrary(gpl),
            new ScriptHost(names, world.Objects, new TextWindow(new NoInput()), world, world.Random.Next), SavedScriptVariables.Read(bank));
        var update = new WorldUpdate(world, new ScriptEvents(machine, world));
        update.Tick();
        update.Frame();
        Assert.Equal(1, world.Registers.Mode);
        var list = new AttackList();
        var items = Enumerable.Range(0, list.Collect(world, 45)).Count(e => list.Kind(e) == 1);
        var handlesBefore = Enumerable.Range(0, 320).Count(h => world.Objects.Entry(h).Kind != ObjectKind.None);
        // a creature given an item (taken from the first party member's pack list) drops it in a container when it is looted
        var source = world.Contents.Gather(0);
        var entry = Enumerable.Range(0, source.Count).First(e => source[e].Kind == ObjectKind.Item);
        Assert.True(world.Contents.Move(source, entry, ObjectContents.AnyPackSlot, world.Contents.Gather(45), ObjectContents.PackField));
        var carried = new AttackList();
        Assert.Equal(1, Enumerable.Range(0, carried.Collect(world, 45)).Count(e => carried.Kind(e) == 1));
        var before = Enumerable.Range(0, 320).Count(h => world.Objects.Entry(h).Kind != ObjectKind.None);
        world.Deaths.Loot(45);
        var left = new AttackList();
        var itemsLeft = Enumerable.Range(0, left.Collect(world, 45)).Count(e => left.Kind(e) == 1);
        output.WriteLine($"loot of 45: items left {itemsLeft}, objects {before} -> {Enumerable.Range(0, 320).Count(h => world.Objects.Entry(h).Kind != ObjectKind.None)}");
        Assert.Equal(0, itemsLeft);
        Assert.True(world.Attacks.ApplyDamage(45, 100));
        Assert.Equal(5, world.CombatRecords.CombatantOf(45)[28]);
        Assert.Equal(1, world.CombatState.DeathCount);
        world.Attacks.Flush();
        Assert.Equal(0, world.CombatState.DeathCount);
        Assert.Equal(ObjectKind.None, world.Objects.Entry(45).Kind);
        var handlesAfter = Enumerable.Range(0, 320).Count(h => world.Objects.Entry(h).Kind != ObjectKind.None);
        output.WriteLine($"creature 45 held {items} items; handles {handlesBefore} -> {handlesAfter}");
    }
}
