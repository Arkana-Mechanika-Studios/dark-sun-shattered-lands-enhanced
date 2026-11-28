using DarkSun.Core.Frontend;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;
using DarkSun.Persistence;
using DarkSun.Core.Text;

namespace DarkSun.Host.Headless.Playthrough;

/// <summary>
/// The controlled original services of a playthrough (the maintainers' notes (not published), the service table; the maintainers' notes (not published), the regional
/// vocabulary): each name calls the ported C# function the original's file offset maps to (docs/source-map/map.csv), with the arguments the
/// recording gives. The host reimplements no rule here: it only calls. A service the recordings do not exercise stops the event as unsupported.
/// </summary>
internal static class PlaythroughServices
{
    /// <summary>Runs one service event on the session's world.</summary>
    public static void Run(PlaythroughSession session, PlaythroughEvent e)
    {
        var world = session.Game.World;
        var a = e.Arguments;
        switch (e.Service)
        {
            case "rest":
                // orig: sub_882AD exe 0x8066D (revive, hours)
                world.Rest.Run((short)a[0], (short)a[1]);
                break;
            case "inventory_open":
                // orig: sub_7536B exe 0x6C1AB (party actor, counterpart; 9999 = none)
                world.Screens.OpenInventory((short)a[0], (short)a[1]);
                break;
            case "inventory_rebuild":
                // orig: sub_769CB exe 0x6D80B (party actor)
                world.Inventory.Rebuild((short)a[0]);
                break;
            case "inventory_pickup":
                // orig: sub_77C9A exe 0x6EADA (original inventory cell)
                world.Inventory.Pickup(a[0]);
                break;
            case "inventory_place":
                // orig: sub_77D5B exe 0x6EB9B (original inventory cell)
                world.Inventory.Place(a[0]);
                break;
            case "inventory_close":
                // orig: sub_75780 exe 0x6C5C0
                world.Screens.CloseInventory();
                break;
            case "party_tport":
                // orig: actor_teleport_party exe 0x6AC07 (region, tileX, tileY)
                world.TeleportParty(a[0], a[1], a[2]);
                break;
            case "cr15_scene":
                // orig: Movie.Run sub_98640 exe 0x91D10 (the 32-bit scene id: low word, high word) inside the CINE lifecycle the recorder drives (StoryScenes.Play); the recorder refuses a scene
                // whose Movie.Run does not return 1
                if (!session.PlayScene((uint)(ushort)a[0] | (uint)(ushort)a[1] << 16))
                {
                    throw new ScriptUnsupportedException($"Movie.Run did not finish scene {(uint)(ushort)a[0] | (uint)(ushort)a[1] << 16}");
                }
                break;
            case "cr15_music":
                // orig: sub_2A712 exe 0x1FB12 (the Music opcode's service, GameWorld.Music: the sequence-bank id)
                world.Music((short)a[0]);
                break;
            case "cr16_sound":
                // orig: sub_41C11 exe 0x37011 (SoundEngine.Play): the sound id is the low byte of the first word, then the volume and pan words as signed 16-bit cells (6000 / 6001 = the descriptor's defaults);
                // the sound engine is the host's (the SDL rig connects it); a headless run has none, so the request is only recorded
                session.SoundPlay?.Invoke((byte)a[0], (short)a[1], (short)a[2]);
                break;
            case "cr16_regeneration":
                // orig: sub_2D3E5 exe 0x227E5 (far 1A0A:3345), the tail of a _main pass: a frame event followed by this call is GameSession.RunFrame
                // (RunIdleFrame, then World.Regeneration.Tick)
                world.Regeneration.Tick();
                break;
            case "order":
                // orig: actor_issue_order exe 0x1F86A (actor selector, order kind, x, y)
                world.IssueOrder(a[0], a[1], a[2], a[3]);
                break;
            case "automap_open":
                // orig: exe 0x7E204 (Automap.Open)
                world.Automap.Open();
                break;
            case "automap_close":
                // orig: exe 0x7E412 (Automap.Close)
                world.Automap.Close();
                break;
            case "secondary_select":
                // orig: exe 0x839A2 (SecondaryOwnerCells.Select: the counterpart's cell, the held-item path of the trade)
                world.SecondaryCells.Select(a[0]);
                break;
            case "target_begin":
                // orig: sub_8BCF1 exe 0x84471 (caster, auxiliary, power, second auxiliary, level)
                world.Targeting.Begin(a[0], a[1], a[2], a[3], (byte)a[4]);
                break;
            case "target_cancel":
                // orig: sub_8BD65 exe 0x844E5
                world.Targeting.Cancel();
                break;
            case "cast_power":
                Cast(world, a);
                break;
            case "combat_command_at":
                // orig: sub_2871F exe 0x1DB1F: the popup is placed at the two words (screen coordinates: the host's display), the choice is the event's menu answer
                world.CombatInput.CommandMenu();
                break;
            case "award_experience":
                // orig: character_award_experience sub_74BA7 exe 0x6B817 (party actor, points)
                world.AwardExperience(a[0], (short)a[1]);
                break;
            case "level_check":
                // orig: sub_8F066 exe 0x87AF6 (nonzero: one level for every member, whatever its experience)
                world.LevelUp.Advance(a[0] != 0);
                break;
            case "save_selector":
                // orig: sub_7CC06 exe 0x74316
                OpenSelector(session, load: false);
                break;
            case "load_selector":
                // orig: sub_7CBF0 exe 0x74300
                OpenSelector(session, load: true);
                break;
            case "save_dialog_callback":
                // orig: sub_7D1BA exe 0x748CA: the GUI message of twelve words (type, control...)
                var menu = session.SaveMenu ?? throw new ScriptUnsupportedException("save_dialog_callback: no selector is open");
                menu.Callback([.. a.Select(w => (ushort)w)]);
                break;
            case "statistics_open":
                // orig: sub_916D2 exe 0x8A492 (character far, combat far, actor): the pools are the world's own, so only the actor (the fifth word) is used
                world.Screens.OpenStatistics((short)a[4]);
                break;
            case "statistics_close":
                // orig: sub_9199B exe 0x8A75B
                world.Screens.CloseStatistics();
                break;
            case "trade_give_member":
                // orig: sub_7C5F0 exe 0x73C40 (party member)
                world.ItemTrade.GiveHeldToMember((short)a[0]);
                break;
            case "trade_open_inventory":
                // orig: sub_7C530 exe 0x73B80 (owner)
                world.ItemTrade.OpenInventory((short)a[0]);
                break;
            case "inventory_exchange":
                // orig: sub_77EBC exe 0x6ECFC (original inventory cell)
                world.Inventory.Exchange(a[0]);
                break;
            case "encounter_select":
                // orig: request_monster_table exe 0x80BE4 (reuse-last mode, use region 255)
                (world.Encounters ?? throw new ScriptUnsupportedException("encounter_select: the monster table (MONR/1) is not attached to the world")).Select((short)a[0], (short)a[1]);
                break;
            case "world_request":
                // orig: the Request dispatcher exe 0x7FF30 (kind, selector, P2 low and high word, P3 low and high word)
                world.Request(a[0], (short)a[1], unchecked((int)((uint)(ushort)a[2] | (uint)(ushort)a[3] << 16)), unchecked((int)((uint)(ushort)a[4] | (uint)(ushort)a[5] << 16)));
                break;
            default:
                throw new ScriptUnsupportedException($"The service \"{e.Service}\" is in the vocabulary but no recording exercises it yet.");
        }
    }

    // orig: sub_7F9F5 exe 0x772A5 (source, target, descriptor, level, x1, y1, x2, y2, [near repeat counter], auxiliary, display): the counter is the targeting's
    // scratch byte (DS:942C, set up by target_begin), as the targeting's own execution passes it (PowerCastService)
    private static void Cast(GameWorld world, int[] a)
    {
        var counter = new RepeatCounter { Value = (sbyte)world.Targeting.State.Scratch };
        world.Powers.Cast(new CastRequest(a[0], (short)a[1], (short)a[2], (byte)a[3], (short)a[4], (short)a[5], (short)a[6], (short)a[7], counter, a[8], a[9]));
        world.Targeting.State.Scratch = (byte)counter.Value;
    }

    private static void OpenSelector(PlaythroughSession session, bool load)
    {
        var folder = session.SaveFolder ?? throw new ScriptUnsupportedException("The save selector needs the host's private save folder.");
        var world = session.Game.World;
        var disk = new SaveMenuDisk(new SaveSlots(folder), world, world.Regions.Banks as RegionBanks, (save, _) =>
        {
            session.LoadInPlace(save);
            return true;
        });
        // orig: the selector's window opens over a suspended scene (sub_27B2A: the world and the animations off, the input mode saved); the callback's tail resumes it (sub_27CC9)
        world.SuspendScene();
        session.SaveMenu = new SaveMenu(disk, null, new SelectorServices(session));
        session.SaveMenu.Open(load);
    }

    /// <summary>What the selector reaches outside itself in this host: the messages are notices (the generic notice of the original takes an acknowledgement),
    /// leaving the selector resumes the scene.</summary>
    private sealed class SelectorServices(PlaythroughSession session) : ISaveMenuServices
    {
        // orig: sub_60B17 exe 0x561D7 (a line while the game is busy: no wait) and sub_5FCAE exe 0x5536E (a message that waits for its acknowledgement)
        public void Message(SaveMenuMessage message)
        {
            var world = session.Game.World;
            switch (message)
            {
                case SaveMenuMessage.Saved:
                    world.Notice(OriginalText.Get(OriginalMessage.GameSaved));
                    break;
                case SaveMenuMessage.SaveFailed:
                    world.Notice("THE GAME COULD NOT BE SAVED");
                    break;
            }
        }

        // orig: sub_7D09B: the preferences record read after the loaded game (PREF/100) sets the difficulty and the animation mode; the headless session has no
        // sound settings, so the record's sound cells are not applied here
        public void RestorePreferences(ReadOnlySpan<byte> frame) => SavedPreferences.Apply(session.Game.World, frame);

        // orig: sub_7CF7B: after the game, the record PREF/100 (the difficulty, the sound settings, the animation mode) is written into CHARSAVE.GFF; the published stage
        // oracle/contracts/playthrough/cr14-stage01-bout1 saves after the options changed the animations, the difficulty and the music volume, and the original's roster
        // holds them
        // DIVERGENCE: a session with no sound settings (the headless host) writes no record, rather than one whose sound cells are made up
        public byte[]? Preferences() => session.Audio is { } audio ? SavedPreferences.Build(session.Game.World, audio) : null;

        // orig: the callback's tail: sub_27CC9 (the scene resumes), then sub_293EF(1, selected member) in a scene
        public void Left(bool confirmed)
        {
            var world = session.Game.World;
            world.ResumeScene();
            if (confirmed)
            {
                world.Engine.View.CenterOn(world.Registers.SelectedActor, 1);
            }
        }
    }
}
