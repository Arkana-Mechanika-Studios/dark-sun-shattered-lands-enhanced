using DarkSun.Core.Audio;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>The options window's opener (sub_870F0, symbolic assembly). No original case captured it; the expectations are worked out from the code.</summary>
public sealed class OptionsOpenerTests
{
    private sealed class Rig
    {
        public Rig(bool soundOn = true, bool playing = true, short musicSetting = 1, short sceneMode = 1)
        {
            Base = new EffectScreenOpenerTests.Rig(sceneMode);
            Music = new MusicState { Enabled = soundOn };
            var engine = new SoundEngine(new SoundTable(), new SoundEngineTests.RecordingDevice(), Music.Driver) { MusicSlot = 9 };
            Audio = new AudioSettings(engine, Music) { MusicSetting = musicSetting, Volume = 70 };
            Options = new OptionsWindow(Base.World.HudText, Music, new SoundGate(Music));
            Window = new GuiOpenWindow(new GuiControls([new GuiControlRecord(GuiControlTag.Apfm, OptionsOpener.CallbackControl, 0, 0, 5, 5)]))
            {
                Id = 3, Frame = new GuiRectangle(0, 0, 99, 59), Body = new GuiControlRecord("WIND", 0, 0, 0, 100, 60),
            };
            Window.Clip.SetToRectangle(new GuiRectangle(0, 0, 319, 199));
            var services = Base.Services with
            {
                OpenWindow = (template, x, y, callback) =>
                {
                    Base.Opened.Add($"{template:X} {x},{y}");
                    Window.MessageCallback = callback;
                    Base.Manager.Windows.Windows.Insert(0, Window);
                    return Window;
                },
            };
            Opener = new OptionsOpener(Base.World, Options, Music, Audio, engine, services, new ScreenHandles(_ => 1, _ => 2, _ => 3, 0x7FAD8), () =>
            {
                Queries.Add("playing");
                return playing;
            }, () =>
            {
                Queries.Add("volume");
                return 33;
            });
        }

        public EffectScreenOpenerTests.Rig Base { get; }

        public MusicState Music { get; }

        public AudioSettings Audio { get; }

        public OptionsWindow Options { get; }

        public GuiOpenWindow Window { get; }

        public OptionsOpener Opener { get; }

        public List<string> Queries { get; } = [];
    }

    [Fact]
    public void TheSceneIsSuspendedInTheInputModeOfTheWindow()
    {
        var rig = new Rig();

        rig.Opener.Open();

        Assert.Equal(2, rig.Base.World.SceneMode);
        Assert.Equal("mode 2", rig.Base.Log[0]);
    }

    [Fact]
    public void WithSoundOnThePlayingMusicIsRememberedWithItsSlotAndTheVolumeIsReadWhenTheMusicToggleIsOn()
    {
        var rig = new Rig();

        rig.Opener.Open();

        Assert.Equal(["playing", "volume"], rig.Queries);
        Assert.True(rig.Options.MusicWasPlaying);
        Assert.Equal(9, rig.Options.MusicSound);
        Assert.Equal(33, rig.Audio.Volume);
    }

    [Fact]
    public void WithoutPlayingMusicTheSlotIsNotRemembered()
    {
        var rig = new Rig(playing: false);
        rig.Options.MusicSound = 4;

        rig.Opener.Open();

        Assert.False(rig.Options.MusicWasPlaying);
        Assert.Equal(4, rig.Options.MusicSound);
        Assert.Equal(33, rig.Audio.Volume);
    }

    [Fact]
    public void WithTheMusicToggleOffTheVolumeIsNotRead()
    {
        var rig = new Rig(musicSetting: 0);

        rig.Opener.Open();

        Assert.Equal(["playing"], rig.Queries);
        Assert.Equal(70, rig.Audio.Volume);
    }

    [Fact]
    public void WithSoundOffNothingIsAskedOfTheDriver()
    {
        var rig = new Rig(soundOn: false);

        rig.Opener.Open();

        Assert.Empty(rig.Queries);
        Assert.False(rig.Options.MusicWasPlaying);
    }

    [Fact]
    public void TheWindowIsOpenedAtItsPlaceAndTakesTheMainWindowsPlace()
    {
        var rig = new Rig();

        rig.Opener.Open();

        Assert.Equal(["4074 55,42"], rig.Base.Opened);
        Assert.Same(rig.Base.Canvas, rig.Options.Window);
        Assert.Same(rig.Base.Canvas, rig.Base.World.HudText.Window);
        Assert.Same(rig.Window, rig.Opener.GuiWindow);
    }

    [Fact]
    public void TheHooksAreSetTheFirstControlGetsItsCallbackAndTheWindowIsShownWithTheWaitCursor()
    {
        var rig = new Rig();

        rig.Opener.Open();

        Assert.Equal(3, rig.Window.BeforeControlsCallback!(rig.Window));
        Assert.Equal(2, rig.Window.AfterControlsCallback!(rig.Window));
        Assert.Equal(0x7FAD8u, rig.Window.Controls.Find(GuiControlTag.Apfm, OptionsOpener.CallbackControl)!.UserData);
        Assert.Contains("cursor 1771 1", rig.Base.Log);
        Assert.Contains(rig.Window, rig.Base.Manager.Windows.Windows);
    }
}
