using DarkSun.Content;
using System.Globalization;
using DarkSun.Content.Gff;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;
using DarkSun.Presentation;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>
/// DarkSun --save SAVE.SAV [--snapshot OUT.png [--click X Y] [--act ACTION X Y] [--frames N]]: plays the saved game's region. Left click walks the
/// selected party member, right click on an object opens its menu, the arrow keys scroll, C centers on the selected member, 1-4
/// select one, Escape quits. --snapshot runs hidden: one frame after the load (the world drawn at the selected member), then
/// the click at the screen point (X, Y) if given, the action (Talk, Use, Look, Open) a right click on the object at (X, Y) offers if
/// given (its script answers its own text window: dismissed, first item; each such screen is written as OUT-textN.png), then N more frames (default 1), and writes the screen as a PNG.
/// </summary>
internal static class PlayCommand
{
    /// <summary>The frames of a snapshot are paced as the window's 30 per second would be.</summary>
    private const int FramesPerSecond = 30;

    /// <summary>Whether a snapshot run plays its sound on the real devices (--audible); a visible window always does.</summary>
    internal static bool Audible { get; set; }

    /// <summary>The devices a run plays its sound on: the real ones in a visible window or with --audible, else silent ones.</summary>
    internal static SdlSoundOutputs SoundOutputs(string folder, string? snapshot)
    {
        // the settings can silence the effects or the music (HostSettings.Current is null in a test and then both play)
        var settings = HostSettings.Current;
        return snapshot is null || Audible ? SdlSoundOutputs.Open(folder, settings?.Sound ?? true, settings?.Music ?? true, settings?.MusicDevice ?? MusicDevice.Auto, settings?.Mt32Roms)
            : SdlSoundOutputs.Silent(folder);
    }

    public static int Run(string folder, string[] args, string savePath)
    {
        Audible = args.Contains("--audible");
        string? Option(string name) => CommandLine.Option(args, name);
        var culture = CultureInfo.InvariantCulture;
        var output = Option("--snapshot");
        var steps = ParseSteps(args, culture);
        if (!File.Exists(savePath))
        {
            Console.Error.WriteLine($"{savePath}: no such file.");
            return 2;
        }
        return SdlRuntime.Run(() =>
        {
                _folder = folder;
                var shared = GameFiles.Open(folder, "GPLDATA.GFF");
                var art = TextWindowArt.Load(GameFiles.Open(folder, "RESOURCE.GFF"), shared);
                using var window = new WorldWindow(art, visible: output is null);
                var session = GameSession.Open(folder, savePath, window.Text, MakeView, Console.WriteLine);
                var resource = GameFiles.Open(folder, "RESOURCE.GFF");
                var gui = GuiArt.Load(resource, shared, GameFiles.Open(folder, "SEGOBJEX.GFF"), resource);
                using var sound = session.ConnectSound(SoundOutputs(folder, output));
                window.Attach(session, gui);
                ConnectEncounters(session, resource);
                if (output is null)
                {
                    // the sound steps of a visible run happen before the window takes over (the window then keeps the sound and the music going)
                    foreach (var step in steps.Where(s => s.Kind is StepKind.Sound or StepKind.Music or StepKind.Wait))
                    {
                        DrivingAudio(session, step);
                    }
                    window.Run();
                    return 0;
                }
                return Snapshot(window, session, output, steps);
        });
    }

    private static string _folder = "";

    /// <summary>The game folder (set by the run or the application).</summary>
    internal static string Folder => _folder;

    /// <summary>The game folder the views read their archives from (the application sets it before it makes a view).</summary>
    internal static void SetFolder(string folder) => _folder = folder;

    /// <summary>
    /// What a natural encounter needs and the session's own setup does not give: Request 8's table (MONR/1 of RESOURCE.GFF, which the session's resource
    /// source does not open) and the arrival of a created creature running the tile event of the region's scripts.
    /// </summary>
    // orig: request_monster_table sub_88824 exe 0x80BE4; actor_create sub_2E48A exe 0x2388A calling the move-tile event sub_13BA1 exe 0x8FA1
    internal static void ConnectEncounters(GameSession session, GffArchive resource)
    {
        var world = session.World;
        if (world.Creation is { } creation)
        {
            creation.Arrival = new DarkSun.Core.World.ScriptArrivalEvents(session.Events, new DarkSun.Core.World.AwarenessArrivalEvents(session.World, DarkSun.Core.World.NoArrivalEvents.Instance));
        }
        if (world.Encounters is null && resource.ReadChunk(GffTag.Parse("MONR"), 1) is { } table)
        {
            world.Encounters = new DarkSun.Core.World.MonsterEncounters(world.Objects, table, () => world.Random.Next()) { RegionSource = () => world.Region, ModeSource = () => world.Mode };
        }
    }

    // the palette of the last region drawn: a region with no palette chunk keeps it (WorldRenderer)
    private static DarkSun.Content.Graphics.Palette? _keptPalette;

    internal static IWorldView MakeView(GffArchive region, GffArchive shared, GffArchive objects)
    {
        var renderer = new WorldRenderer(region, shared, _keptPalette, objects,
            GameFiles.Open(_folder, "RESOURCE.GFF"));
        _keptPalette = renderer.Palette;
        return new RendererWorldView(renderer);
    }

    private const byte PartyAllegiance = 1; // the allegiance of the party's members (an ally of the player)

    /// <summary>What a step of a snapshot run does; the option that asks for it is named in <see cref="ParseSteps"/>.</summary>
    internal enum StepKind
    {
        Click, RightButton, Key, RightClick, Hover, KeyWord, OpenScreen, GuiClick, GuiRightClick, Container, Menu, Act, Place, Ally, Teleport, Flag, Title,
        GameOver, Dump, Sound, Music, Wait, Frames,
    }

    /// <summary>One step of a snapshot run.</summary>
    internal sealed record Step(StepKind Kind, int A = 0, int B = 0, string Name = "")
    {
        /// <summary>The step's short word in the run's console lines: "click", "rclick", "gclick" or "grclick" for the clicks.</summary>
        public string Word => Kind switch
        {
            StepKind.RightClick => "rclick",
            StepKind.GuiClick => "gclick",
            StepKind.GuiRightClick => "grclick",
            _ => Kind.ToString().ToLowerInvariant(),
        };
    }

    /// <summary>The steps the options ask for, in the order given: --click X Y, --right, --menu N, --act NAME X Y, --place ACTOR TX TY, --ally ACTOR, --tport REGION TX TY, --flag N, --dump, --frames N.</summary>
    internal static List<Step> ParseSteps(string[] args, CultureInfo culture)
    {
        var steps = new List<Step>();
        int Number(int at) => at < args.Length && int.TryParse(args[at], culture, out var v) ? v : 0;
        var framed = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--click":
                    steps.Add(new Step(StepKind.Click, Number(i + 1), Number(i + 2)));
                    break;
                case "--right":
                    steps.Add(new Step(StepKind.RightButton));
                    break;
                case "--key" when i + 1 < args.Length:
                    steps.Add(new Step(StepKind.Key, Name: args[i + 1]));
                    break;
                case "--rclick":
                    steps.Add(new Step(StepKind.RightClick, Number(i + 1), Number(i + 2)));
                    break;
                case "--hover":
                    steps.Add(new Step(StepKind.Hover, Number(i + 1), Number(i + 2)));
                    break;
                case "--word" when i + 1 < args.Length:
                    // a key as the keyboard driver gives it (BIOS key word, hex): through the session's input queue and the interface, as a pressed key does
                    steps.Add(new Step(StepKind.KeyWord, int.TryParse(args[i + 1].Replace("0x", "", StringComparison.OrdinalIgnoreCase), NumberStyles.HexNumber, culture, out var word) ? word : 0));
                    break;
                case "--open" when i + 1 < args.Length:
                    // a driving aid: a screen of the interface the portrait menus and the command bar open (options, roster N, class N, spells N, powers N, create N, edit N)
                    steps.Add(new Step(StepKind.OpenScreen, Number(i + 2), Name: args[i + 1]));
                    break;
                case "--gclick":
                    steps.Add(new Step(StepKind.GuiClick, Number(i + 1), Number(i + 2)));
                    break;
                case "--grclick":
                    steps.Add(new Step(StepKind.GuiRightClick, Number(i + 1), Number(i + 2)));
                    break;
                case "--container" when i + 1 < args.Length:
                    steps.Add(new Step(StepKind.Container, Number(i + 1)));
                    break;
                case "--menu":
                    steps.Add(new Step(StepKind.Menu, Number(i + 1)));
                    break;
                case "--act" when i + 3 < args.Length:
                    steps.Add(new Step(StepKind.Act, Number(i + 2), Number(i + 3), args[i + 1]));
                    break;
                case "--place" when i + 3 < args.Length:
                    steps.Add(new Step(StepKind.Place, Number(i + 2), Number(i + 3), args[i + 1]));
                    break;
                case "--ally" when i + 1 < args.Length:
                    steps.Add(new Step(StepKind.Ally, Name: args[i + 1]));
                    break;
                case "--tport" when i + 3 < args.Length:
                    steps.Add(new Step(StepKind.Teleport, Number(i + 2), Number(i + 3), args[i + 1]));
                    break;
                case "--flag":
                    steps.Add(new Step(StepKind.Flag, Number(i + 1)));
                    break;
                case "--title" when i + 1 < args.Length:
                    steps.Add(new Step(StepKind.Title, Name: args[i + 1]));
                    break;
                case "--gameover":
                    steps.Add(new Step(StepKind.GameOver));
                    break;
                case "--dump":
                    steps.Add(new Step(StepKind.Dump));
                    break;
                case "--sound":
                    steps.Add(new Step(StepKind.Sound, Number(i + 1)));
                    break;
                case "--music":
                    steps.Add(new Step(StepKind.Music, Number(i + 1)));
                    break;
                case "--wait":
                    steps.Add(new Step(StepKind.Wait, Number(i + 1)));
                    break;
                case "--frames":
                    steps.Add(new Step(StepKind.Frames, Number(i + 1)));
                    framed = true;
                    break;
            }
        }
        if (!framed)
        {
            steps.Add(new Step(StepKind.Frames, 1));
        }
        return steps;
    }

    internal static int Snapshot(WorldWindow window, GameSession session, string output, List<Step> steps)
    {
        var elapsed = 0L;
        void Frame()
        {
            session.SyncClock(elapsed += 1000 / FramesPerSecond);
            session.RunFrame();
        }
        Frame();
        foreach (var step in steps)
        {
            RunStep(window, session, output, step, Frame);
        }
        var view = session.World.Engine.View;
        var world = session.World;
        Console.WriteLine($"selected actor {world.Registers.SelectedActor}, mode {world.Registers.Mode}, region {world.Region}");
        for (var member = 0; member < 4; member++)
        {
            var (px, py) = world.Actors.CachedPosition(member);
            Console.WriteLine($"  party {member}: pixel ({px}, {py}) tile ({px >> 4}, {py >> 4}) order {world.Orders.Kind(member)}"
                + $" to ({world.Orders.Target(member)}) direction {world.Paths.Direction(member)}");
        }
        for (var i = 0; i < window.AnsweredScreens.Count; i++)
        {
            var text = Path.ChangeExtension(output, null) + $"-text{i + 1}.png";
            PngWriter.WriteScreen(text, window.AnsweredScreens[i]);
            Console.WriteLine($"{text}: a text screen the script showed");
        }
        PngWriter.WriteScreen(output, window.Capture());
        Console.WriteLine($"{output}: {session.RegionFile} at ({view.X}, {view.Y}), clock {session.World.Engine.Animations.Clock}");
        return 0;
    }

    // one step of a snapshot run; a step that runs the game frame by frame does it through frame
    private static void RunStep(WorldWindow window, GameSession session, string output, Step step, Action frame)
    {
    switch (step.Kind)
    {
        case StepKind.Key:
        {
            var symbol = step.Name.ToLowerInvariant() switch { "esc" => SdlKeyEscape, "enter" => SdlKeyReturn, var n => n[0] };
            if (window.Automap is { Active: true } map)
            {
                map.Key(symbol);
                Console.WriteLine($"key {step.Name}: {map.Status}");
            }
            else if (window.Screens is { Active: true } open)
            {
                open.Key(symbol);
            }
            else
            {
                // the world window's own key handler (the screens' keys first, then scrolling, members, rest)
                window.Key(symbol);
                Console.WriteLine($"key {step.Name}: {window.Status}");
            }
            Console.WriteLine($"key {step.Name}: {window.Screens?.Status}; {ScreensSummary(window)}");
            break;
        }
        case StepKind.RightClick or StepKind.Click when window.Screens is { Active: true } open:
            open.Click(step.A, step.B, step.Kind == StepKind.RightClick);
            Console.WriteLine($"{step.Word} at ({step.A}, {step.B}): {open.Status}; {ScreensSummary(window)}");
            break;
        case StepKind.Hover:
            // over a character screen its own pointer; anywhere else the world window's, as an SDL motion event moves it (the stack's hover notifications)
            if (window.Screens is { Active: true } screens)
            {
                screens.Move(step.A, step.B);
            }
            else
            {
                window.PointerMove(step.A, step.B);
            }
            frame();
            break;
        case StepKind.KeyWord:
            // the session's input queue, the interface's keys and the stack's windows, as a key of the player's keyboard
            window.KeyWordPressed((ushort)step.A);
            frame();
            Console.WriteLine($"key word {step.A:X4}: {window.Status}; {Summary(session)}");
            break;
        case StepKind.OpenScreen when window.Interface is GuiWorldInterface ui:
            OpenScreen(window, ui, step, output);
            frame();
            break;
        case StepKind.GuiClick or StepKind.GuiRightClick:
            window.PointerClick(step.A, step.B, step.Kind == StepKind.GuiRightClick);
            frame();
            Console.WriteLine($"{step.Word} at ({step.A}, {step.B}): {window.Status}; {Summary(session)}");
            break;
        case StepKind.Container:
            window.Screens?.OpenContainer((short)step.A);
            Console.WriteLine($"container of {step.A}: {window.Screens?.Status}");
            break;
        case StepKind.Click when window.Automap is { Active: true } map:
            map.Click(step.A, step.B);
            Console.WriteLine($"click at ({step.A}, {step.B}): {map.Status}; {Summary(session)}");
            break;
        case StepKind.Click:
        {
            var result = WalkResult.Ignored;
            session.Guard("click", () => result = session.Clicks.Walk(step.A, step.B));
            Console.WriteLine($"click at ({step.A}, {step.B}): {result}; {Summary(session)}");
            break;
        }
        case StepKind.RightButton:
        {
            var changed = false;
            session.Guard("right click", () => changed = session.World.CombatInput.CycleMode(session.Update.SceneMode));
            Console.WriteLine($"right button: {(changed ? "mode changed" : "not accepted")}; {Summary(session)}");
            break;
        }
        case StepKind.Place:
            PlaceActor(session, step);
            break;
        case StepKind.Ally:
            GivePartyAllegiance(session, step);
            break;
        case StepKind.Teleport:
            TeleportParty(session, step);
            break;
        case StepKind.Flag:
            SetGlobalFlag(session, step);
            break;
        case StepKind.Dump:
            Dump(session);
            break;
        case StepKind.Sound or StepKind.Music or StepKind.Wait:
            DrivingAudio(session, step);
            break;
        case StepKind.GameOver:
            // a driving aid, not a game rule: every party member dies and the party is reset as combat's end does it (the game-over window follows)
            KillParty(session);
            break;
        case StepKind.Menu:
            window.HiddenAnswer = Math.Max(0, step.A - 1);
            Console.WriteLine($"menus now answer item {step.A}");
            break;
        case StepKind.Act:
            Act(window, session, (step.Name, step.A, step.B));
            break;
        default:
            for (var i = 0; i < step.A; i++)
            {
                frame();
            }
            Console.WriteLine($"{step.A} frames; {Summary(session)}");
            break;
    }
    }

    // a driving aid, not a game rule: puts an actor at a tile's centre (the placement service of the animation commands)
    private static void PlaceActor(GameSession session, Step step)
    {
        var handle = int.Parse(step.Name, CultureInfo.InvariantCulture);
        session.World.Placer.Place(handle, (ushort)((step.A << 4) + 8), (ushort)((step.B << 4) + 8));
        Console.WriteLine($"actor {handle} placed at tile ({step.A}, {step.B})");
    }

    // a driving aid: the story fight is not the party's (its allegiance is 4), so an actor can be given the party's (1)
    private static void GivePartyAllegiance(GameSession session, Step step)
    {
        var objects = session.World.Objects;
        var handle = int.Parse(step.Name, CultureInfo.InvariantCulture);
        var (_, index) = objects.Entry(handle);
        objects.Pool(DarkSun.Core.Objects.ObjectKind.Combatant)![index * objects.Layout.Stride(DarkSun.Core.Objects.ObjectKind.Combatant) + CombatRecords.Allegiance] = PartyAllegiance;
        Console.WriteLine($"actor {handle} has the party's allegiance");
    }

    // a driving aid, not a game rule: the party's teleport (the Teleport script command with the party selector), which crosses regions through the transition
    private static void TeleportParty(GameSession session, Step step)
    {
        var region = int.Parse(step.Name, CultureInfo.InvariantCulture);
        session.Guard("tport", () => session.World.TeleportParty(region, step.A, step.B));
        Console.WriteLine($"party teleported to region {region}, tile ({step.A}, {step.B}); {Summary(session)}");
    }

    // a driving aid: sets a global story flag (flag N is bit N % 8 of byte N / 8)
    private static void SetGlobalFlag(GameSession session, Step step)
    {
        session.Machine.Memory.Variables.GlobalFlags[step.A >> 3] |= (byte)(1 << (step.A & 7));
        Console.WriteLine($"global flag {step.A} set");
    }

    /// <summary>A driving aid for the sound: the Sound opcode's service (the effect goes through the gate to the session's sound engine), the Music opcode's service (the transition to the music of a slot), or a wait.</summary>
    internal static void DrivingAudio(GameSession session, Step step)
    {
        switch (step.Kind)
        {
            case StepKind.Sound:
                session.Guard("sound", () => session.World.Sound(step.A));
                Console.WriteLine($"sound {step.A}: {session.Sound?.Engine.Table[step.A].Kind switch { 5 => "a digital sample", 0 => "none", _ => "a voice" }}, digital {(session.Sound?.Device.DigitalStatus() == 2 ? "playing" : "idle")}");
                break;
            case StepKind.Music:
                session.Guard("music", () => session.World.Music(step.A));
                Console.WriteLine($"music {step.A}: sequences {session.Sound?.Device.Handles.Count}, active {session.Sound?.Engine.ActiveSequence}");
                break;
            default:
                Thread.Sleep(step.A);
                break;
        }
    }

    // a driving aid: opens a screen of the interface by name; a modal one (the class window) is written to OUT-modal.png at its first wait for input, because a hidden window answers Escape
    private static void OpenScreen(WorldWindow window, GuiWorldInterface ui, Step step, string output)
    {
        var screen = ui.Interface;
        var slot = (short)step.A;
        ui.ModalSnapshot = Path.ChangeExtension(output, null) + "-modal.png";
        // the world is on the page first, as a running window has drawn it before the screen opens over it
        _ = window.Capture();
        switch (step.Name.ToLowerInvariant())
        {
            case "options":
                screen.OpenOptions();
                break;
            case "roster":
                screen.OpenRoster(slot);
                break;
            case "class":
                screen.OpenClasses(slot);
                break;
            case "spells":
                screen.Pickers.OpenSpells(slot);
                break;
            case "powers":
                screen.Pickers.OpenPowers(slot);
                break;
            case "create":
                window.Screens?.BeginCreation(slot, false);
                break;
            case "edit":
                window.Screens?.BeginCreation(slot, true);
                break;
            default:
                Console.WriteLine($"open {step.Name}: unknown (options, roster N, class N, spells N, powers N, create N, edit N)");
                break;
        }
        PngWriter.WriteScreen(Path.ChangeExtension(output, null) + "-page.png", screen.RenderPage());
        var windows = string.Join(", ", ui.Interface.OpenWindowList().Select(open => $"{open.Body.Id}@{open.X},{open.Y}"));
        Console.WriteLine($"open {step.Name} {slot}: windows [{windows}]; {window.Screens?.Status}; {Summary(window.Session)}");
    }

    /// <summary>Kills the four party members (status 5, no hit points) and resets the party as the end of combat does: nobody survives, so game over.</summary>
    private static void KillParty(GameSession session)
    {
        var world = session.World;
        var pool = world.Objects.Pool(DarkSun.Core.Objects.ObjectKind.Combatant)!;
        var stride = world.Objects.Layout.Stride(DarkSun.Core.Objects.ObjectKind.Combatant);
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            if (world.Objects.Entry(member) is (DarkSun.Core.Objects.ObjectKind.Combatant, var index))
            {
                pool[index * stride + CombatRecords.Status] = (byte)CombatStatus.Dead;
                pool[index * stride + CombatRecords.HitPoints] = 0;
                pool[index * stride + CombatRecords.HitPoints + 1] = 0;
            }
        }
        world.Flow.End.ResetParty();
        Console.WriteLine($"the party was killed; game over: {world.GameOver}");
    }

    /// <summary>The combatants of the first 48 handles: position, allegiance, hit points and the combat status word.</summary>
    private static void Dump(GameSession session)
    {
        var world = session.World;
        var pool = world.Objects.Pool(DarkSun.Core.Objects.ObjectKind.Combatant)!;
        var stride = world.Objects.Layout.Stride(DarkSun.Core.Objects.ObjectKind.Combatant);
        for (var handle = 0; handle < 48; handle++)
        {
            var (kind, index) = world.Objects.Entry(handle);
            if (kind != DarkSun.Core.Objects.ObjectKind.Combatant)
            {
                continue;
            }
            var (x, y) = world.Actors.CachedPosition(handle);
            Console.WriteLine($"  actor {handle}: {System.Text.Encoding.Latin1.GetString(world.Objects.NameString(handle))} tile ({x >> 4}, {y >> 4}) allegiance {pool[index * stride + CombatRecords.Allegiance]}"
                + $" status {(sbyte)pool[index * stride + CombatRecords.Status]} order {world.Orders.Kind(handle)} combat status {world.CombatState.Actions(handle):X}");
        }
    }

    private static void Act(WorldWindow window, GameSession session, (string Name, int X, int Y) action)
    {
        var target = session.Clicks.ObjectAt(action.X, action.Y);
        var offered = target is { } t ? session.Clicks.Actions(t) : [];
        Console.WriteLine($"object at ({action.X}, {action.Y}): {target?.ToString(CultureInfo.InvariantCulture) ?? "none"}, actions "
            + string.Join(", ", offered.Select(o => o.Name)));
        if (offered.FirstOrDefault(o => string.Equals(o.Name, action.Name, StringComparison.OrdinalIgnoreCase)) is { } chosen)
        {
            var fired = false;
            session.Guard(chosen.Name, () => fired = chosen.Perform());
            Console.WriteLine($"{chosen.Name}: {(fired ? "a script ran" : "no script")}; text window {(window.Text.TextVisible ? "open" : "closed")}, {window.Text.Buffer.Count} bytes unshown");
        }
    }

    /// <summary>The screens' state in a line.</summary>
    private static string ScreensSummary(WorldWindow window)
    {
        var screens = window.Screens?.Screens;
        return screens is null ? "no screens" : $"screen {screens.Open}, actor {screens.Actor}, details {(screens.DetailsOpen ? screens.DetailsItem.ToString(CultureInfo.InvariantCulture) : "closed")},"
            + $" held node {window.Session.World.Inventory.State.HeldNode}, scene mode {window.Session.World.SceneMode}";
    }

    /// <summary>The combat state in a line: name 0x20, the input mode, the actors of the turn and the party's combat status.</summary>
    private static string Summary(GameSession session)
    {
        var world = session.World;
        var state = world.CombatState;
        return $"combat {world.Registers.Mode}, input mode {world.Engine.Input.UpdateMode}, active {(ushort)world.Engine.Input.CursorSource}, turn {state.TurnActor}, "
            + $"selected {world.Registers.SelectedActor}, last hit {world.CombatInput.HitActor}";
    }
}
