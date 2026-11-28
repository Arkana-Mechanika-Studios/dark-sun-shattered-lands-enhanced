using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Audio;
using DarkSun.Core.Frontend;
using DarkSun.Host.Headless;
using DarkSun.Host.Headless.Playthrough;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// The wired SDL game, hidden, driven by an original recording (oracle/contracts/playthrough, party_arena, overland_playthrough): the game a player runs (a hidden
/// <see cref="GuiSession"/>, the <see cref="GameSession"/> over the recording's save, <see cref="WorldWindow.Attach"/> making the connections the real game makes, one sound engine over
/// counting silent outputs) receives only the recording's inputs and the controlled services that make a replay deterministic: the random state and the manual clock the start seeds, the
/// recorded answers (acknowledgements, menu items, yes/no, typed lines) that the product's own windows take where a player would press a key, the events' timer callbacks and frames, and the
/// original-service calls of the service events (<c>PlaythroughServices</c>). The events run through <see cref="PlaythroughLockstep.Execute"/>, which writes the same
/// dsun.lockstep-playthrough-actual.v1 response the headless host writes, so the same projection comparison applies.
/// </summary>
/// <remarks>
/// What this borrows from the playthrough (listed so that none of it is mistaken for the product's): the script entries and the service calls (PlaythroughServices: inventory, rest,
/// teleport, orders, automap, statistics, targeting, casts, experience, the save and load selectors), the events' timer callbacks and frames (FrameClock, which runs the window's frame as
/// its idle callback), and the response writer. The waits of the source-bound clock yields are not receipted (the product's own waits advance the clock).
/// </remarks>
internal sealed class SdlPlaythroughRig : IDisposable
{
    private const int EnterKey = 0x1C0D;

    private readonly CountingPcm _pcm;
    private readonly SdlSound _sound;

    // the fight's command popup while it is open and not yet answered: its title and labels
    private (string Title, IReadOnlyList<string> Labels)? _popup;

    // the BIOS key word of a lower-case letter (the scan code of the US keyboard in the high byte, the character in the low byte)
    private static int LetterKey(char letter)
    {
        const string rows = "qwertyuiop" + "asdfghjkl" + "zxcvbnm";
        var at = rows.IndexOf(letter);
        var scan = at < 0 ? 0 : at < 10 ? 0x10 + at : at < 19 ? 0x1E + at - 10 : 0x2C + at - 19;
        return scan << 8 | letter;
    }

    private SdlPlaythroughRig(GuiSession gui, WorldWindow window, GameSession session, PlaythroughSession play, EventInput input, SdlSound sound, CountingPcm pcm)
    {
        (Gui, Window, Session, Play, Input, _sound, _pcm) = (gui, window, session, play, input, sound, pcm);
    }

    public GuiSession Gui { get; }
    public WorldWindow Window { get; }
    public GameSession Session { get; }

    /// <summary>The MIDI messages the game's sequences sent, with their service ticks.</summary>
    public RecordingMidiPort Midi { get; private init; } = null!;

    /// <summary>The calls the sound rules made to the sound device, as the original's AIL calls.</summary>
    public AilCallLog Ail { get; private init; } = null!;

    /// <summary>The game's sound: its engine's music driver holds the active music slot the native audio observation's <c>bank</c> is compared with.</summary>
    public SdlSound Sound => _sound;
    public PlaythroughSession Play { get; private set; }
    public EventInput Input { get; }

    /// <summary>The frames of the main loop's iteration the recording's frame events ran.</summary>
    public int FramesRun { get; private set; }

    /// <summary>The times the session's screen was presented while the recording ran.</summary>
    public int FramesPresented => Gui.Presented;

    /// <summary>The clips the digital output was given: rate, length, volume and pan.</summary>
    public IReadOnlyList<(int Rate, int Length, int Volume, int Pan)> Clips => _pcm.Clips;

    /// <summary>The sounds the engine played on the (silent) digital output.</summary>
    public int SoundsPlayed => _pcm.Plays;

    /// <summary>The digital output reports a stream playing from now on (see <see cref="CountingPcm.Playing"/>).</summary>
    public void PretendMusicPlays() => _pcm.Playing = true;

    /// <summary>The digital output plays each clip for its length on a clock of music service ticks (a sound witness replay): it reports playing until then, whatever was pretended.</summary>
    public void TimeDigital(Func<long> ticks) => _pcm.Clock = ticks;

    /// <summary>The acknowledgements the modal message window took from the recording.</summary>
    public int ModalAcknowledgements { get; private set; }

    /// <summary>The damage numbers and the turn icons the interface's bubbles showed, and the text windows (pages, menus) the recording's answers dismissed or chose from.</summary>
    public int DamageBubbles { get; private set; }
    public int TargetBubbles { get; private set; }
    public int TextAnswers { get; private set; }

    /// <summary>Opens the game on the case's save with the start's seeds.</summary>
    /// <param name="pointer">where the original's mouse was (a packet's screen witness), set before the GUI starts and reads it; null: the hidden session's own place</param>
    public static SdlPlaythroughRig Open(PlaythroughCase c, string? saveFolder = null, (int X, int Y)? pointer = null)
    {
        var folder = GameDirectory.Locate()!;
        PlayCommand.SetFolder(folder);
        var shared = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF")));
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "RESOURCE.GFF")));
        var objects = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "SEGOBJEX.GFF")));
        var art = TextWindowArt.Load(resource, shared);
        var gui = new GuiSession(folder, visible: false);
        if (pointer is var (pointerX, pointerY))
        {
            gui.Input.Place(pointerX, pointerY);
        }
        var window = new WorldWindow(art, visible: false, gui);
        var input = new EventInput();
        var services = new List<string>();
        var session = GameSession.Open(folder, c.StartSave, window.Text, PlayCommand.MakeView, services.Add);
        var pcm = new CountingPcm();
        // the music's messages are kept with their service tick (a packet's sound witness compares them; nothing is played)
        var midi = new RecordingMidiPort();
        var outputs = new SdlSoundOutputs(GffSoundResources.Open(folder), pcm, midi, []);
        AilCallLog? ail = null;
        var sound = session.ConnectSound(outputs, audioThread: false, wrap: device => ail = new AilCallLog(device));
        var guiArt = GuiArt.Load(resource, shared, objects, resource);
        window.Attach(session, guiArt);
        PlayCommand.ConnectEncounters(session, resource);
        var rig = new SdlPlaythroughRig(gui, window, session, null!, input, sound, pcm) { Midi = midi, Ail = ail! };
        ((IReplaySeam<ITextWindowInput>)window).Answer = new CountingAnswers(input, () => rig.TextAnswers++);
        // the fight's command menu is the game's own popup (GuiInterface: ButtonMenu.Run, sub_5F861 exe 0x54F21, its window WIND 14000 opened by sub_5F6F0 exe 0x54DB0); its modal wait takes the
        // recording's choice as the native recorder gives it: the accelerator letter of the chosen button (overland_playthrough.py, "combat-popup-accelerator"), typed once the window is up
        if (session.World.PlacedButtonMenuHost is { } popup)
        {
            session.World.PlacedButtonMenuHost = (x, y, title, labels) =>
            {
                rig._popup = (title, labels);
                try
                {
                    return popup(x, y, title, labels);
                }
                finally
                {
                    rig._popup = null;
                }
            };
        }
        else
        {
            session.World.PlacedButtonMenuHost = (_, _, title, labels) => input.ChooseCombatItem(title, labels.Count);
        }
        if (session.Presentation is { } presentation)
        {
            var damage = presentation.DamageBubble;
            var target = presentation.TargetBubble;
            presentation.DamageBubble = (d, t, m) => { rig.DamageBubbles++; damage?.Invoke(d, t, m); };
            presentation.TargetBubble = t => { rig.TargetBubbles++; target?.Invoke(t); };
        }
        // the recording's process ran the title screen before the save was loaded, and the title's Music(17) (TitleScreen.Open, sub_80388 exe 0x77E68) left the Music opcode's word DS:1671 as the
        // packet's first audio observation shows; this rig opens the save without the title, so the word starts from that observation (CAPTURE: process history, the save has no block for it)
        var audioPath = Path.Combine(Path.GetDirectoryName(c.RequestPath)!, "audio.json");
        if (File.Exists(audioPath) && JsonNode.Parse(File.ReadAllText(audioPath))?["initial"]?["state"]?["music_cache"] is { } cache)
        {
            session.World.Engine.Music.OpcodeSound = (short)(int)cache;
        }
        var start = c.Start;
        var clock = start["clock"]!;
        var play = PlaythroughSession.Over(session.Played, input, folder, 0, (uint)start["random_state"]!,
            new ClockSeed((uint)clock["initial_tick"]!, (bool)clock["initial_tick_pending"]!, (bool)clock["initial_palette_due"]!), services, saveFolder);
        rig.Play = play;
        // the game's own sound settings: a save writes them into the roster's preferences record (PlaythroughServices.SelectorServices.Preferences)
        play.Audio = session.Sound?.Settings;
        // game over is the game's own window (AppCommand.Play: GameOver with StackGameOver over the GUI session; orig: sub_862E9 exe 0x7E459 opens WIND 3004 and waits for its button 2099):
        // the hidden session answers with the click on that button at once, as the recording's game_over_ack does (cr15_gameover.py: the click on control 0x833)
        session.World.Flow.Links.GameOver = () => new GameOver(session.World) { Host = new StackGameOver(gui) }.Run();
        // the recorded-session sound stages call the original's play-sound request (sub_41C11 exe 0x37011) directly, on the session's own sound engine
        play.SoundPlay = sound.Engine.Play;
        // the product's frame as the idle callback of the events' frames: the main loop's colour-cycle step, the world frame, the interface's idle pass
        // orig: _main's loop at exe 0x1A935 (WorldWindow.Run: SyncClock, RunFrame, IdleStep)
        // CAPTURE: the recorder's frame calls the idle pump sub_27661 directly, outside _main, so the passive regeneration sub_2D3E5 after it does not run
        // in a frame event (GameSession.RunIdleFrame); a regeneration stage calls it as the next event (the service cr16_regeneration), which makes the pair RunFrame
        play.Clock.Frame = () =>
        {
            rig.FramesRun++;
            session.RunIdleFrame();
            window.IdleStep();
        };
        // the modal waits of a hidden session (the message window) take the recording's next acknowledgement where a player would press a key
        ((IReplaySeam<Func<GuiMessage>>)gui).Answer = () =>
        {
            if (rig._popup is var (title, labels))
            {
                // the command popup's wait: the event's next menu answer, typed as its button's accelerator (the first letter of the label, lower case as the recorder types it)
                rig._popup = null;
                var item = input.ChooseCombatItem(title, labels.Count);
                return GuiMessage.KeyPressed(LetterKey(char.ToLowerInvariant(labels[item - 1][0])));
            }
            rig.ModalAcknowledgements++;
            input.Notice("");
            return GuiMessage.KeyPressed(EnterKey);
        };
        return rig;
    }

    /// <summary>Runs the request's events on the wired game and returns the response (the actual schema).</summary>
    public JsonObject Run(PlaythroughRequest request, Action<string, PlaythroughSession>? observe = null, Action<JsonObject, JsonObject>? report = null) =>
        PlaythroughLockstep.Execute(request, "", Play, observe, connect: _ => true, service: Cr12 is null ? null : Cr12.Run, interfaces: Cr12 is null ? null : Cr12.Interfaces, report: report);

    /// <summary>the recorded sessions' interface services (set for a recorded-session stage), run on the game's own interface.</summary>
    public SdlCr12Services? Cr12 { get; set; }

    public void Dispose()
    {
        _sound.Dispose();
        Window.Dispose();
        Gui.Dispose();
    }

    /// <summary>The recording's answers to the text window, counted.</summary>
    private sealed class CountingAnswers(EventInput inner, Action counted) : ITextWindowInput
    {
        public void WaitForDismiss(TextWindow window)
        {
            counted();
            inner.WaitForDismiss(window);
        }

        public int ChooseItem(TextWindow window)
        {
            counted();
            return inner.ChooseItem(window);
        }

        public byte[] ReadLine(TextWindow window)
        {
            counted();
            return inner.ReadLine(window);
        }
    }

    /// <summary>Counts the clips started and never sounds.</summary>
    private sealed class CountingPcm : IPcmOutput
    {
        public int Plays { get; private set; }

        /// <summary>The clips started: rate, length in samples, volume and pan (the sound witness compares them with the original's DSP starts).</summary>
        public List<(int Rate, int Length, int Volume, int Pan)> Clips { get; } = [];

        /// <summary>Whether the digital output reports a stream playing (a recorded-session stage: the original had its music playing when the options window read its volume); with a
        /// <see cref="Clock"/>, whether the last clip's length has not yet passed.</summary>
        public bool Playing
        {
            get => Clock is { } clock ? clock() < _end : _pretend;
            set => _pretend = value;
        }

        private bool _pretend;
        private long _end;

        /// <summary>Music service ticks (120 a second), when the clips are timed.</summary>
        public Func<long>? Clock { get; set; }

        public void Play(PcmClip clip, int volume, int pan)
        {
            Plays++;
            if (Clock is { } clock && clip.Rate > 0)
            {
                _end = clock() + (clip.Pcm.Length * 120L + clip.Rate - 1) / clip.Rate;
            }
            Clips.Add((clip.Rate, clip.Pcm.Length, volume, pan));
        }

        public void Stop()
        {
            _end = 0;
        }

        public void Dispose()
        {
        }
    }
}
