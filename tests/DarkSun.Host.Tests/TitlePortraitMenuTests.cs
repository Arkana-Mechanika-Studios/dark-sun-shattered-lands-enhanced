using System.Security.Cryptography;
using DarkSun.Content;
using DarkSun.Content.Gff;
using Race = DarkSun.Core.Characters.Race;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// Issue #12: the title's Create Characters statistics screen gives a portrait's right click the original's menus (sub_79821, HudCallbacks.Portrait): a member's EDIT opens the creation for
/// that member, REMOVE takes the member out of the party (exported to the save folder's CHARSAVE.GFF, the game folder's file untouched), an empty slot's NEW opens a new creation. The menus
/// are answered through the hidden session's modal seam. Needs the player's game; says NOT REPLAYABLE otherwise.
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class TitlePortraitMenuTests(ITestOutputHelper output)
{
    private const int Done = 0x7D0;

    private sealed class NoText : IScriptText
    {
        public void Print(ReadOnlySpan<byte> text, int mode) { }
        public void PrintValue(int value, int mode) { }
        public void NewLine() { }
        public void Continue() { }
        public int YesNo() => 0;
        public void ShowPicture(int picture) { }
        public void ClearPicture() { }
        public void MenuLine(int line, ReadOnlySpan<byte> text) { }
        public int MenuChoice() => 1;
    }

    private sealed class Rig : IDisposable
    {
        public required GuiSession Session;
        public required StackTitle Title;
        public required string Saves;
        public required string Folder;
        public readonly Queue<int> Answers = new();
        public int Asked;

        public CharacterScreensHost Screens => Title.Screens;

        public void Dispose()
        {
            Session.Dispose();
            SDL_Quit();
            try
            {
                Directory.Delete(Saves, true);
            }
            catch (IOException)
            {
            }
        }

        // a party slot's creation left with DONE: the member joins the party and the statistics screen comes back
        public void Create(int slot)
        {
            Screens.BeginCreation(slot, false);
            Assert.True(Screens.CreationActive);
            var screen = Screens.Creation!.Screen;
            var window = screen.Window!;
            var at = window.Controls.Find("BUTN", Done) ?? throw new InvalidOperationException("no DONE button");
            Screens.Click(window.X + at.Left + at.Width / 2, window.Y + at.Top + at.Height / 2, false);
            Assert.False(Screens.CreationActive);
            Assert.True(Screens.Active);
        }

        // a click on a portrait of the statistics screen
        public void Portrait(int member, bool right)
        {
            var window = Screens.Window ?? throw new InvalidOperationException("the statistics screen is not open");
            var control = CharacterScreens.FirstPortrait + member;
            var record = window.Controls.Find(GuiControlTag.Apfm, control) ?? window.Controls.Button(control) ?? throw new InvalidOperationException($"no portrait {member}");
            Screens.Click(window.X + record.Left + record.Width / 2, window.Y + record.Top + record.Height / 2, right);
            Title.Settle();
        }
    }

    private static string? Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "CONTRIBUTING.md")) && Directory.Exists(Path.Combine(dir.FullName)))
            {
                return dir.FullName;
            }
        }
        return null;
    }

    private Rig? Open()
    {
        var folder = GameDirectory.Locate();
        var root = Root();
        if (folder is null || root is null || !File.Exists(Path.Combine(folder, "SEGOBJEX.GFF")) || !File.Exists(Path.Combine(folder, "DSUN.EXE")) || !SDL_Init(InitVideo))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game is not at hand");
            return null;
        }
        PlayCommand.SetFolder(folder);
        GffArchive Archive(string name) => GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, name)));
        var resource = Archive("RESOURCE.GFF");
        var art = GuiArt.Load(resource, Archive("GPLDATA.GFF"), Archive("SEGOBJEX.GFF"), resource);
        var saves = Path.Combine(root, "build", "tests", $"title-portraits-{Guid.NewGuid():N}");
        Directory.CreateDirectory(saves);
        var session = new GuiSession(folder, visible: false);
        var title = new StackTitle(session, GameSession.NewGame(folder, new NoText(), PlayCommand.MakeView, output.WriteLine), art, saves);
        var rig = new Rig { Session = session, Title = title, Saves = saves, Folder = folder };
        // the menus' answers: the button of the answer (1 to 3), or Escape when none is queued
        ((IReplaySeam<Func<GuiMessage>>)session).Answer = () =>
        {
            rig.Asked++;
            return rig.Answers.TryDequeue(out var answer) ? GuiMessage.ControlPressed(PopupButtonMenu.FirstLargeButton + answer - 1) : GuiMessage.KeyPressed(BiosKey.Escape);
        };
        title.Open();
        title.Choose("create");
        Assert.True(title.Screens.Active);
        return rig;
    }

    private static string? Hash(string path) => File.Exists(path) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) : null;

    [Fact]
    public void AMembersRightClickOffersEditAndEditOpensTheCreationForTheMember()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        rig.Create(0);
        Assert.Equal(ObjectKind.Combatant, rig.Title.Screens.Screens.World.Objects.Entry(0).Kind);

        // a left click on the member shows it, as before: no menu
        rig.Portrait(0, right: false);
        Assert.Equal(0, rig.Asked);
        Assert.False(rig.Screens.CreationActive);

        // the right click: the member's menu, its first button (EDIT for a member made here) opens the creation for the slot
        rig.Answers.Enqueue(1);
        rig.Portrait(0, right: true);
        Assert.Equal(1, rig.Asked);
        Assert.True(rig.Screens.CreationActive);
        Assert.Equal(0, rig.Screens.EditSlot);
        output.WriteLine(rig.Screens.Status);
    }

    [Fact]
    public void RemoveTakesTheMemberOutAndWritesOnlyTheSaveFoldersFile()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var gameFile = Path.Combine(rig.Folder, "CHARSAVE.GFF");
        var before = Hash(gameFile);
        rig.Create(0);
        rig.Create(1);
        var world = rig.Screens.Screens.World;
        Assert.Equal(ObjectKind.Combatant, world.Objects.Entry(1).Kind);

        // the right click on the second member: REMOVE (the second button), then the question's YES (its first)
        rig.Answers.Enqueue(2);
        rig.Answers.Enqueue(1);
        rig.Portrait(1, right: true);
        output.WriteLine($"menus asked {rig.Asked}; {rig.Screens.Status}; screens {rig.Screens.Screens.Open}");
        Assert.Equal(2, rig.Asked);
        Assert.NotEqual(ObjectKind.Combatant, world.Objects.Entry(1).Kind);
        Assert.Equal(ObjectKind.Combatant, world.Objects.Entry(0).Kind);
        // the statistics screen stays up on the title
        Assert.True(rig.Screens.Active);
        Assert.Equal(CharacterScreen.Statistics, rig.Screens.Screens.Open);
        // the character went to the save folder's file; the game folder is only read
        Assert.True(File.Exists(Path.Combine(rig.Saves, "CHARSAVE.GFF")));
        Assert.Equal(before, Hash(gameFile));
    }

    [Fact]
    public void TheLeaderRemovedPassesTheLeadToTheOtherMember()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        rig.Create(0);
        rig.Create(1);
        var world = rig.Screens.Screens.World;
        output.WriteLine($"selected actor {world.Registers.SelectedActor}");
        rig.Answers.Enqueue(2);
        rig.Answers.Enqueue(1);
        rig.Portrait(0, right: true);
        output.WriteLine($"menus asked {rig.Asked}; selected actor {world.Registers.SelectedActor}; {rig.Screens.Status}");
        Assert.Equal(2, rig.Asked);
        Assert.NotEqual(ObjectKind.Combatant, world.Objects.Entry(0).Kind);
        Assert.Equal(ObjectKind.Combatant, world.Objects.Entry(1).Kind);
        Assert.Equal(1, world.Registers.SelectedActor);
        Assert.True(rig.Screens.Active);
    }

    [Fact]
    public void AddOpensTheRosterOverTheTitleAndItsExitBringsBackTheStatisticsScreen()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var world = rig.Screens.Screens.World;
        void Press(int control)
        {
            var window = rig.Title.RosterWindow ?? throw new InvalidOperationException("the roster is not open");
            var at = window.Controls.Button(control) ?? throw new InvalidOperationException($"no control {control:X}");
            rig.Title.Click(window.X + at.Left + at.Width / 2, window.Y + at.Top + at.Height / 2);
            output.WriteLine($"{control:X}: {rig.Title.Status}");
        }

        // ADD (the empty slot's second button): the roster, a window of the stack over the title (the title does not come back under it)
        rig.Answers.Enqueue(2);
        rig.Portrait(1, right: true);
        Assert.Equal(1, rig.Asked);
        Assert.True(rig.Title.RosterOpen);
        Assert.False(rig.Screens.Active);
        Assert.False(rig.Title.Title.IsOpen);

        // the first row and the roster's ADD: the saved character joins the party in the slot (when the file holds one)
        Press(CharacterRoster.FirstRowControl);
        Press(RosterWindow.AddControl);
        output.WriteLine($"slot 1: {world.Objects.Entry(1).Kind}; roster {(rig.Title.RosterOpen ? "open" : "closed")}; screens {rig.Screens.Screens.Open}");
        if (rig.Title.RosterOpen)
        {
            Press(RosterWindow.ExitControl);
        }

        // the roster left: the statistics screen again, not the title
        Assert.False(rig.Title.RosterOpen);
        Assert.True(rig.Screens.Active);
        Assert.Equal(CharacterScreen.Statistics, rig.Screens.Screens.Open);
        Assert.False(rig.Title.Title.IsOpen);
        rig.Screens.Tick();
        rig.Title.Capture();
        var runtime = Path.GetFullPath(Path.Combine(rig.Saves, "..", "..", "runtime", "2026-12-14-title-portraits"));
        Directory.CreateDirectory(runtime);
        PngWriter.WriteScreen(Path.Combine(runtime, "roster-left.png"), rig.Session.Capture());
    }

    [Fact]
    public void AnEmptySlotsRightClickOffersNewAndCancelLeavesTheScreen()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        // CANCEL (Escape): nothing opens, the statistics screen stays
        rig.Portrait(2, right: true);
        Assert.Equal(1, rig.Asked);
        Assert.False(rig.Screens.CreationActive);
        Assert.True(rig.Screens.Active);
        Assert.Equal(CharacterScreen.Statistics, rig.Screens.Screens.Open);

        // NEW: the creation of a new character for the slot
        rig.Answers.Enqueue(1);
        rig.Portrait(2, right: true);
        Assert.Equal(2, rig.Asked);
        Assert.True(rig.Screens.CreationActive);
        Assert.Equal(-1, rig.Screens.EditSlot);

        // an empty slot's left click at the title still opens the creation at once
        for (var press = 0; press < 10 && rig.Screens.CreationActive; press++)
        {
            rig.Screens.Key(SdlKeyEscape);
        }
        Assert.True(rig.Screens.Active);
        rig.Portrait(3, right: false);
        Assert.Equal(2, rig.Asked);
        Assert.True(rig.Screens.CreationActive);
    }

    // a member that is no longer new (a character brought in from the roster, or one that has played): the first button is NAME, which puts the member's name in the statistics
    // screen's name box and gives it the keys. orig: sub_79821's member menu, answer 1 with the status word not 0 (SetEditText and FocusEdit on the control 0x2C06's box)
    [Fact]
    public void NameOnAMemberThatIsNotNewPutsTheNameInTheNameBox()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        rig.Create(0);
        var world = rig.Screens.Screens.World;
        world.CombatRecords.Combatant(0)[CombatRecords.Status] = (byte)CombatStatus.Okay;

        rig.Answers.Enqueue(1);
        rig.Portrait(0, right: true);
        Assert.Equal(1, rig.Asked);
        Assert.False(rig.Screens.CreationActive);
        Assert.True(rig.Screens.Active);
        // the menu's close shows the statistics window again, which is the active one the name goes to
        var window = rig.Screens.Window!;
        Assert.Same(window, rig.Session.Stack.Windows.Active);
        var buffer = new byte[16];
        Assert.True(rig.Session.Stack.Manager.GetEditText(window, HudCallbacks.NameBox, buffer, 15) >= 0);
        var name = System.Text.Encoding.Latin1.GetString(buffer).TrimEnd('\0');
        var member = DarkSun.Core.World.Inventory.GameText.CString(world.CombatRecords.Combatant(0).Slice(CombatRecords.NameOffset, CombatRecords.NameFieldLength));
        output.WriteLine($"name box: '{name}', member '{member}'; {rig.Screens.Status}");
        Assert.Equal(member, name);
    }

    // a human whose first class has reached level 2 may take another class: the third button is CLASSES, which closes the statistics screen and opens the class window for the member.
    // orig: sub_79821's member menu, answer 3 with the class check: the closer, then 430A:0039 (sub_8DE77)
    [Fact]
    public void ClassesOpensTheClassWindowForAHumanOfLevelTwo()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        rig.Create(0);
        var world = rig.Screens.Screens.World;
        var character = world.CombatRecords.Character(0);
        character[CombatRecords.Race] = (byte)Race.Human;
        character[0x24] = 2;

        // the class window runs its own loop: the rig's answers reach it too, so what was up when it was asked is recorded (its Escape then closes it)
        var seam = (IReplaySeam<Func<GuiMessage>>)rig.Session;
        var answer = seam.Answer!;
        var asked = new List<(bool Classes, CharacterScreen Screen)>();
        seam.Answer = () =>
        {
            asked.Add((world.ClassWindow.IsOpen, rig.Screens.Screens.Open));
            return answer();
        };
        rig.Answers.Enqueue(3);
        rig.Portrait(0, right: true);
        output.WriteLine($"asked {string.Join(", ", asked)}; {rig.Screens.Status}; screens {rig.Screens.Screens.Open}; class window {world.ClassWindow.IsOpen}");
        Assert.Equal(2, asked.Count);
        // the member's menu over the statistics screen, then the class window with the screen closed
        Assert.Equal((false, CharacterScreen.Statistics), asked[0]);
        Assert.Equal((true, CharacterScreen.None), asked[1]);
    }
}
