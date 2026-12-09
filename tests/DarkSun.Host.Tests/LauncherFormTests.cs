using DarkSun.Host.Sdl;

namespace DarkSun.Host.Tests;

/// <summary>The launcher's pages, choices, links, release-note parsing and settings round trip (headless).</summary>
public sealed class LauncherFormTests
{
    private static LauncherForm NewForm(HostSettings? settings = null, LauncherContext? context = null) =>
        new(settings ?? new HostSettings(), "settings.json", () => null, () => null, null, context);

    private static void ClickItem(LauncherForm form, string id)
    {
        var item = form.Items.Single(i => i.Id == id);
        form.Click(item.X + item.W / 2, item.Y + item.H / 2);
    }

    [Fact]
    public void TheTogglesAndCyclesEditTheSettings()
    {
        var settings = new HostSettings();
        var form = NewForm(settings);

        foreach (var id in new[] { "fullscreen", "filter", "scale" })
        {
            ClickItem(form, id);
        }
        ClickItem(form, "tab-sound");
        foreach (var id in new[] { "sound", "music", "device" })
        {
            ClickItem(form, id);
        }
        ClickItem(form, "tab-advanced");
        foreach (var id in new[] { "integer", "aspect", "smooth", "quick", "intro", "cursor", "ticks" })
        {
            ClickItem(form, id);
        }

        Assert.True(settings.Fullscreen);
        Assert.True(settings.IntegerScaling);
        Assert.True(settings.AspectCorrect);
        Assert.True(settings.Linear);
        Assert.False(settings.Smooth);
        Assert.True(settings.QuickSkip);
        Assert.True(settings.NoIntro);
        Assert.True(settings.SystemCursor);
        Assert.False(settings.Sound);
        Assert.False(settings.Music);
        Assert.Equal(MusicDevice.Mt32, settings.MusicDevice);
        Assert.Equal(1, settings.Scale);
        Assert.Equal(6, settings.FrameTicks);                 // 4 -> the next preset

        ClickItem(form, "tab-sound");
        ClickItem(form, "device");
        Assert.Equal(MusicDevice.GeneralMidi, settings.MusicDevice);
        ClickItem(form, "device");
        Assert.Equal(MusicDevice.Fm, settings.MusicDevice);
        ClickItem(form, "device");
        Assert.Equal(MusicDevice.Auto, settings.MusicDevice);  // automatic, MT-32, General MIDI, FM, and round

        ClickItem(form, "tab-general");
        for (var i = 0; i < 5; i++)
        {
            ClickItem(form, "scale");
        }
        Assert.Equal(0, settings.Scale);                      // 1, 2, 3, 4, 6, then back to fit
        ClickItem(form, "tab-advanced");
        for (var i = 0; i < 7; i++)
        {
            ClickItem(form, "ticks");
        }
        Assert.Equal(4, settings.FrameTicks);                 // 6, 8, 12, 24, 1, 2, 3, 4: the presets cycle
    }

    [Fact]
    public void WhatTheLauncherEditsIsWhatTheSettingsFileKeeps()
    {
        var settings = new HostSettings();
        var form = NewForm(settings);
        ClickItem(form, "fullscreen");
        ClickItem(form, "tab-sound");
        ClickItem(form, "device");
        ClickItem(form, "tab-advanced");
        ClickItem(form, "quick");
        ClickItem(form, "ticks");

        var path = Path.Combine(Path.GetTempPath(), "dsun-launcher-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            Assert.True(settings.Save(path, out var error), error);
            var back = HostSettings.Load(path, []);
            Assert.True(back.Fullscreen);
            Assert.True(back.QuickSkip);
            Assert.Equal(MusicDevice.Mt32, back.MusicDevice);
            Assert.Equal(6, back.FrameTicks);
            Assert.Equal(settings.ToJson(), back.ToJson());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void EveryPageHasItsOwnItemsAndTheTabsSwitchBetweenThem()
    {
        var form = NewForm();

        Assert.Equal(LauncherTab.General, form.CurrentTab);
        Assert.Contains(form.Items, i => i.Id == "scale");
        Assert.DoesNotContain(form.Items, i => i.Id == "ticks");

        ClickItem(form, "tab-advanced");
        Assert.Equal(LauncherTab.Advanced, form.CurrentTab);
        Assert.Contains(form.Items, i => i.Id == "ticks");
        Assert.DoesNotContain(form.Items, i => i.Id == "scale");
        Assert.Contains(form.Items, i => i.Id == "play");           // the buttons belong to every page

        ClickItem(form, "tab-sound");
        Assert.Equal(LauncherTab.Sound, form.CurrentTab);
        Assert.Contains(form.Items, i => i.Id == "device");
        Assert.Contains(form.Items, i => i.Id == "roms-browse");
        Assert.DoesNotContain(form.Items, i => i.Id == "ticks");

        // a click where the other page's item lies does nothing
        var settings = new HostSettings();
        var other = NewForm(settings);
        var fullscreen = other.AllItems.Single(i => i.Id == "fullscreen");
        other.SelectTab(LauncherTab.Advanced);
        other.Click(fullscreen.X + 2, fullscreen.Y + 2);
        Assert.False(settings.Fullscreen);
    }

    [Fact]
    public void EverySettingTheOldLauncherEditedIsStillEditable()
    {
        var ids = NewForm().AllItems.Select(i => i.Id).ToHashSet();

        foreach (var id in new[] { "browse", "paste", "fullscreen", "scale", "integer", "filter", "aspect", "ticks", "smooth", "quick", "intro", "cursor", "sound", "music", "device", "play", "savequit" })
        {
            Assert.Contains(id, ids);
        }
    }

    [Fact]
    public void SaveAndQuitAsksForTheSettingsToBeSavedAndEscapeDoesNot()
    {
        var form = NewForm();
        ClickItem(form, "savequit");
        Assert.Equal(LauncherResult.Quit, form.Result);
        Assert.True(form.SaveRequested);

        var esc = NewForm();
        esc.Key(27, 0);
        Assert.Equal(LauncherResult.Quit, esc.Result);
        Assert.False(esc.SaveRequested);
    }

    [Fact]
    public void AButtonLooksPressedOnTheWayDownAndClicksOnlyWhenTheButtonComesUpOnIt()
    {
        var settings = new HostSettings();
        var form = NewForm(settings);
        var item = form.Items.Single(i => i.Id == "fullscreen");

        form.Down(item.X + 3, item.Y + 3);
        Assert.Same(item, form.Pressed);
        form.Up(item.X + item.W + 40, item.Y + 3);                // let go elsewhere: no click
        Assert.False(settings.Fullscreen);
        Assert.Null(form.Pressed);

        form.Down(item.X + 3, item.Y + 3);
        form.Up(item.X + 5, item.Y + 5);
        Assert.True(settings.Fullscreen);

        var play = form.Items.Single(i => i.Id == "play");         // no folder: Play is disabled and does not press
        form.Down(play.X + 3, play.Y + 3);
        Assert.Null(form.Pressed);
    }

    [Fact]
    public void TheHoverFollowsThePointerAndAChangeAsksForARedraw()
    {
        var form = NewForm();
        form.Draw(new uint[LauncherForm.Width * LauncherForm.Height]);
        Assert.False(form.NeedsDraw);

        var item = form.Items.Single(i => i.Id == "scale");
        form.Move(item.X + 4, item.Y + 4);
        Assert.Same(item, form.Hovered);
        Assert.True(form.NeedsDraw);

        form.Draw(new uint[LauncherForm.Width * LauncherForm.Height]);
        form.Move(item.X + 5, item.Y + 5);                         // still on the same item: nothing to redraw
        Assert.False(form.NeedsDraw);
        form.Move(0, 0);
        Assert.Null(form.Hovered);
        Assert.True(form.NeedsDraw);
    }

    [Fact]
    public void TheLinksOpenTheNotesAndTheGuideBesideTheProgram()
    {
        var opened = new List<string>();
        var context = new LauncherContext
        {
            Version = "1.2.3",
            ReleaseNotes = "# Notes\n\n* **A new launcher.** A painted window.\n* Sound and music: fixes\n\n## Getting started\n* skip me\n",
            ReleaseNotesPath = "RELEASE_NOTES.md",
            ProblemsPath = "docs/REPORTING.md",
            Open = target => { opened.Add(target); return true; },
        };
        var form = NewForm(context: context);

        ClickItem(form, "notes");
        ClickItem(form, "problems");

        Assert.Equal(["RELEASE_NOTES.md", "docs/REPORTING.md"], opened);
        Assert.Contains(form.Lines, l => l.Text == "What's new in 1.2.3");
        Assert.Contains(form.Lines, l => l.Text == "A new launcher");
        Assert.Contains(form.Lines, l => l.Text == "Sound and music");
        Assert.DoesNotContain(form.Lines, l => l.Text.Contains("skip me"));
    }

    [Fact]
    public void WithoutNotesOrGuideTheCardShowsItsBuiltInLineAndTheRightsNotice()
    {
        var form = NewForm();

        Assert.DoesNotContain(form.Items, i => i.Id == "notes");
        Assert.False(form.Items.Single(i => i.Id == "problems").Enabled());
        Assert.Contains(form.Lines, l => l.Text.Contains("without DOSBox"));
        Assert.Contains(form.Lines, l => l.Text.Contains("not affiliated with or endorsed by them"));
        Assert.Contains(form.Lines, l => l.Text.Contains("(c) 1993 SSI / TSR"));
        Assert.Contains(form.Lines, l => l.Text == "About this project");
    }

    [Fact]
    public void ReleaseNoteItemsAreTheBoldLeadOrTheFirstSentenceAndStopAtGettingStarted()
    {
        const string notes = "# 1.0\n\nIntro text.\n\n* **Crash on the map fixed** (details). Later.\n* The opening, the title: walking,\n  talking and more. Next sentence.\n- Plain item. Second.\n\n## Getting started\n* never shown\n";

        Assert.Equal(["Crash on the map fixed", "The opening, the title", "Plain item."], LauncherReleaseNotes.Items(notes));
        Assert.Empty(LauncherReleaseNotes.Items("nothing here"));
    }

    [Fact]
    public void ASliceFileNamesFourBordersAndAnythingElseIsNotASlice()
    {
        Assert.Equal((94, 0, 94, 0), LauncherArt.ParseSlice("94 0 94 0\n"));
        Assert.Equal((1, 2, 3, 4), LauncherArt.ParseSlice(" 1\t2 3\r\n4 "));
        Assert.Null(LauncherArt.ParseSlice("1 2 3"));
        Assert.Null(LauncherArt.ParseSlice("1 2 3 x"));
        Assert.Null(LauncherArt.ParseSlice("1 2 -3 4"));
    }

    [Fact]
    public void TheEmbeddedFontsMeasureAndFitText()
    {
        Assert.True(LauncherArt.Face(LauncherArt.Display, 40).Measure("Dark Sun") > 100);
        Assert.True(LauncherArt.Face(LauncherArt.Strong, 18).Measure("Play") > 20);
        Assert.NotEqual(0, LauncherArt.Face(LauncherArt.Italic, 15).LineHeight);
        Assert.NotEqual(0, LauncherArt.Face(LauncherArt.Light, 27).LineHeight);
        Assert.NotEqual(0, LauncherArt.Face(LauncherArt.Heading, 22).LineHeight);

        var text = LauncherArt.Face(LauncherArt.Text, 19);
        var fitted = text.Fit("Hello world, this is long", text.Measure("Hello wor..."));
        Assert.EndsWith("...", fitted);
        Assert.True(text.Measure(fitted) <= text.Measure("Hello wor..."));
        Assert.Equal("short", text.Fit("short", 500));
        Assert.StartsWith("...", text.Fit("C:/a/very/long/path/to/the/game", text.Measure("...the/game"), middle: true));
        Assert.Equal(["one two", "three"], text.Wrap("one two three", text.Measure("one two")));
    }

    [Fact]
    public void ASlicedPictureKeepsItsCornersAndStretchesTheRest()
    {
        // a 6 x 6 picture: red corners of 2 x 2, blue elsewhere, drawn into 20 x 10
        var argb = new uint[36];
        for (var y = 0; y < 6; y++)
        {
            for (var x = 0; x < 6; x++)
            {
                argb[y * 6 + x] = (x is < 2 or > 3) && (y is < 2 or > 3) ? 0xFFFF0000 : 0xFF0000FF;
            }
        }
        var canvas = new LauncherCanvas(20, 10);
        canvas.NineSlice(new LauncherImage(6, 6, argb), (2, 2, 2, 2), new LauncherRect(0, 0, 20, 10));

        Assert.Equal(0xFFFF0000u, canvas.Pixels[0]);
        Assert.Equal(0xFFFF0000u, canvas.Pixels[19]);
        Assert.Equal(0xFFFF0000u, canvas.Pixels[9 * 20]);
        Assert.Equal(0xFFFF0000u, canvas.Pixels[9 * 20 + 19]);
        Assert.Equal(0xFF0000FFu, canvas.Pixels[5 * 20 + 10]);
        Assert.Equal(0xFF0000FFu, canvas.Pixels[0 * 20 + 10]);
    }

    [Fact]
    public void ItemsStayInsideTheFormAndDoNotOverlapOnEitherPage()
    {
        var form = NewForm(context: new LauncherContext
        {
            ReleaseNotes = "* one\n* two\n* three\n* four\n* five\n* six",
            ReleaseNotesPath = "n",
            ProblemsPath = "p",
            CommunityLinks = [("Chat", "https://example.invalid")],
        });

        foreach (var tab in Enum.GetValues<LauncherTab>())
        {
            form.SelectTab(tab);
            foreach (var item in form.Items)
            {
                Assert.True(item.X >= 0 && item.Y >= 0 && item.X + item.W <= LauncherForm.Width && item.Y + item.H <= LauncherForm.Height, item.Id);
            }
            foreach (var a in form.Items)
            {
                foreach (var b in form.Items.Where(b => b != a))
                {
                    Assert.False(a.Bounds.Intersects(b.Bounds), $"{a.Id} overlaps {b.Id}");
                }
            }
        }
        // the cards hold their controls: the settings pages' items lie inside the settings card, the links inside the left card
        foreach (var item in form.AllItems.Where(i => i.Tab is not null))
        {
            Assert.True(LauncherForm.SettingsCard.Holds(item.Bounds), item.Id);
        }
        foreach (var item in form.AllItems.Where(i => i.Kind == LauncherKind.Link))
        {
            Assert.True(LauncherForm.LeftCard.Holds(item.Bounds), item.Id);
        }
        Assert.Contains(form.AllItems, i => i.Id == "community-chat");
        foreach (var line in form.Lines)
        {
            Assert.True(line.Y >= LauncherForm.LeftCard.Y && line.Y < LauncherForm.LeftCard.Bottom - 8, line.Text);
        }
    }

    [Fact]
    public void TheModsPageTurnsModsOnInOrderAndPagesThroughTheFolder()
    {
        var mods = Path.Combine(AppContext.BaseDirectory, "launcher-mods-tests", Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var name in new[] { "Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot" })
            {
                Directory.CreateDirectory(Path.Combine(mods, name));
            }
            var settings = new HostSettings { ModsFolder = mods, Mods = ["Gone"] };
            var opened = new List<string>();
            var form = NewForm(settings, new LauncherContext { Open = path => { opened.Add(path); return true; } });
            form.SelectTab(LauncherTab.Mods);

            // the mod turned on comes first (even when its folder is gone), then the folder's others; five rows a page
            Assert.Equal(["Gone", "Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot"], form.ModList);
            Assert.Equal("1. Gone (not found)", form.Items.Single(i => i.Id == "mod-0").Label());
            Assert.Equal("off", form.Items.Single(i => i.Id == "mod-1").Value());
            Assert.Contains(form.Items, i => i.Id == "mods-next");

            ClickItem(form, "mod-0");                      // Gone off
            ClickItem(form, "mod-2");                      // Charlie on (the list is now Charlie, then the others)
            Assert.Equal(["Charlie"], settings.Mods);
            Assert.Equal("Charlie", form.ModList[0]);
            ClickItem(form, "mod-1");                      // Alpha on, after Charlie
            Assert.Equal(["Charlie", "Alpha"], settings.Mods);
            Assert.False(form.Items.Single(i => i.Id == "mod-0-up").Enabled());
            Assert.False(form.Items.Single(i => i.Id == "mod-2-up").Enabled());  // a mod that is off has no place in the order
            ClickItem(form, "mod-1-up");
            Assert.Equal(["Alpha", "Charlie"], settings.Mods);
            ClickItem(form, "mod-0-down");
            Assert.Equal(["Charlie", "Alpha"], settings.Mods);

            ClickItem(form, "mods-next");
            Assert.Equal("Foxtrot", form.Items.Single(i => i.Id == "mod-0").Label());
            Assert.DoesNotContain(form.Items, i => i.Id == "mod-1");
            ClickItem(form, "mods-previous");

            Directory.CreateDirectory(Path.Combine(mods, "Golf"));
            ClickItem(form, "mods-rescan");
            Assert.Contains("Golf", form.ModList);
            ClickItem(form, "mods-open");
            Assert.Equal([mods], opened);
            Assert.Contains("\"mods\": [", settings.ToJson(), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(mods, recursive: true);
        }
    }

    [Fact]
    public void AnEmptyModsFolderShowsNoRows()
    {
        var form = NewForm(new HostSettings { ModsFolder = Path.Combine(AppContext.BaseDirectory, "no-such-mods-folder") });
        form.SelectTab(LauncherTab.Mods);

        Assert.Empty(form.ModList);
        Assert.DoesNotContain(form.Items, i => i.Id.StartsWith("mod-", StringComparison.Ordinal));
        Assert.Contains(form.Items, i => i.Id == "mods-open");
    }
}
