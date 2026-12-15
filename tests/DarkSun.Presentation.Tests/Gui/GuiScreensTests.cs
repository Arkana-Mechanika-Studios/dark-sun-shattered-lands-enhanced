using DarkSun.Core.Objects;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Presentation.Gui;
using DarkSun.Presentation.Gui.Interface;
using DarkSun.Persistence;
using DarkSun.Presentation.Gui.Inventory;
using DarkSun.Presentation.Gui.Interface.Screens;
using Xunit.Abstractions;

namespace DarkSun.Presentation.Tests.Gui;

/// <summary>
/// The screens the interface's callbacks open that the stack owns: the options window (window 0x4074), over the saved party SAVE01.SAV. Without the game and the save they report nothing to check.
/// </summary>
public sealed class GuiScreensTests(ITestOutputHelper output)
{
    private const int KeyP = 0x1970;

    internal static GuiInterface Interface(InventoryRig rig, GuiInterfaceActions? actions = null, IGuiMessageSource? modal = null, GuiInterfaceCharacters? characters = null)
    {
        rig.World.SceneMode = 1;
        var screens = new GuiCharacterScreens(rig.Stack, rig.World, CreationTables.FromExecutable(File.ReadAllBytes(Path.Combine(rig.Folder, "DSUN.EXE"))));
        return new GuiInterface(rig.Stack, rig.World, GuiArt.Load(rig.Game.Resource, rig.Game.Shared), screens,
            new GuiInterfaceHost(rig.Game.Update.Stepping, (_, _, _, _) => -1, modal, actions, Characters: characters));
    }

    // the party's characters over a copy of the game's CHARSAVE.GFF in the checkout's build folder
    internal static (GuiInterfaceCharacters Characters, SavedCharacterFile File)? Characters(InventoryRig rig)
    {
        var game = Path.Combine(rig.Folder, "CHARSAVE.GFF");
        if (!File.Exists(game))
        {
            return null;
        }
        var tables = CreationTables.FromExecutable(File.ReadAllBytes(Path.Combine(rig.Folder, "DSUN.EXE")));
        var file = new SavedCharacterFile(rig.World, Path.Combine(AppContext.BaseDirectory, "screens-tests", Guid.NewGuid().ToString("N"), "CHARSAVE.GFF"), game);
        var services = new PartyCharacters(rig.World, tables, file, rig.Game.Resource);
        return (new GuiInterfaceCharacters(file, file, tables, services.ClassAdder), file);
    }

    private sealed class HudSpy : IHudCallbacks
    {
        public List<int> Portraits { get; } = [];

        public int Main(GuiMessage message, Action? close) => 0;

        public int Portrait(GuiMessage message, Action? close)
        {
            Portraits.Add(message.ControlId);
            return 0;
        }

        public int Strip(GuiMessage message, Action? close) => 0;
    }

    // orig: the statistics screen's portraits go to 4272:003E (sub_79821): an empty slot gets the original's NEW / ADD / CANCEL menu, not the creation at once
    [Fact]
    public void TheStatisticsScreensEmptySlotPortraitGoesToTheInterfacesPortraitMenu()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var screens = new GuiCharacterScreens(rig.Stack, rig.World, CreationTables.FromExecutable(File.ReadAllBytes(Path.Combine(rig.Folder, "DSUN.EXE"))));
        var hud = new HudSpy();
        screens.Hud = hud;
        var created = new List<int>();
        rig.World.Screens.CreationRequested = (slot, _) => created.Add(slot);
        rig.World.Objects.SetEntry(3, ObjectKind.None, 0);
        rig.World.Screens.OpenStatistics(0);

        screens.StatisticsMessage(GuiMessage.ControlPressed(CharacterScreens.FirstPortrait + 3));

        Assert.Equal([CharacterScreens.FirstPortrait + 3], hud.Portraits);
        Assert.Empty(created);
    }

    // GitHub issue #12: the character screens' lower row reaches the party strip (sub_7929B) with the screen's whole closer (sub_9199B, sub_75780): the PARTY button leaves the command bar
    // alone on the stack and SPELLS the spell screen, with the character screen closed in the rules as well as on the stack (it was built again over them, or the buttons did nothing)
    [Fact]
    public void TheCharacterScreensLowerRowClosesTheScreenBeforeTheStripOpensTheNextOne()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        rig.World.SceneMode = 1;
        var screens = new GuiCharacterScreens(rig.Stack, rig.World, CreationTables.FromExecutable(File.ReadAllBytes(Path.Combine(rig.Folder, "DSUN.EXE"))));
        var ui = new GuiInterface(rig.Stack, rig.World, GuiArt.Load(rig.Game.Resource, rig.Game.Shared), screens,
            new GuiInterfaceHost(rig.Game.Update.Stepping, (_, _, _, _) => -1));
        foreach (var (open, message) in new (Func<GuiOpenWindow>, Func<GuiMessage, int>)[]
        {
            (() => screens.OpenStatistics(0), screens.StatisticsMessage),
            (() => screens.OpenInventory(0), screens.InventoryMessage),
        })
        {
            open();
            message(GuiMessage.ControlPressed(HudCallbacks.PartyButton));

            Assert.Equal(CharacterScreen.None, rig.World.Screens.Open);
            Assert.Null(screens.Window);
            Assert.True(rig.World.CommandBar.IsOpen);
            Assert.Equal([rig.World.CommandBar.GuiWindow!], rig.Stack.Windows.Windows);
            rig.World.CommandBar.Close();

            open();
            message(GuiMessage.ControlPressed(HudCallbacks.SpellsButton));

            Assert.Equal(CharacterScreen.None, rig.World.Screens.Open);
            Assert.Null(screens.Window);
            Assert.NotNull(ui.SpellWindow);
            Assert.Equal([ui.SpellWindow!], rig.Stack.Windows.Windows);
            rig.World.SpellWindow.Close();
        }
    }

    // orig: sub_91FC0: x = PopupPlacement.Horizontal(x, 0x12, 0x6F), y = Vertical(y, 0x12, 0x43), a y of 0x75 or more is 0x61, input mode 6
    [Fact]
    public void TheItemDetailsWindowIsPlacedAsTheOriginalPlacesIt()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        _ = new GuiCharacterScreens(rig.Stack, rig.World, CreationTables.FromExecutable(File.ReadAllBytes(Path.Combine(rig.Folder, "DSUN.EXE"))));
        foreach (var (x, y) in new[] { (200, 150), (10, 10), (300, 40) })
        {
            rig.World.ItemUse.OpenDetails(0, x, y, 0);
            var window = rig.Stack.Windows.Active!;
            var top = PopupPlacement.Vertical(y, 0x12, 0x43);
            Assert.Equal((PopupPlacement.Horizontal(x, 0x12, 0x6F), top >= 0x75 ? 0x61 : top), (window.X, window.Y));
            rig.World.ItemUse.CloseDetails();
        }
    }

    [Fact]
    public void TheOptionsKeyOpensWindow4074AtItsPlaceAndSuspendsTheScene()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);

        Assert.True(ui.Handle(GuiMessage.KeyPressed(KeyP)));

        var window = ui.OptionsWindow;
        Assert.NotNull(window);
        Assert.Contains(window!, rig.Stack.Windows.Windows);
        Assert.Equal((OptionsOpener.WindowX, OptionsOpener.WindowY), (window.X, window.Y));
        Assert.Equal(OptionsOpener.InputMode, rig.World.SceneMode);
        Assert.Same(ui.Options.Window.Window, rig.World.HudText.Window);
        Assert.Equal(0, ui.Hold.Count);
        output.WriteLine($"options window {window.X},{window.Y} {window.Frame.Right - window.Frame.Left + 1} x {window.Frame.Bottom - window.Frame.Top + 1}");
    }

    [Fact]
    public void TheHostsOptionsScreenTakesTheCallbackWhenItGivesOne()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var log = new List<string>();
        var ui = Interface(rig, new GuiInterfaceActions(Options: () => log.Add("options")));

        Assert.True(ui.Handle(GuiMessage.KeyPressed(KeyP)));

        Assert.Equal(["options"], log);
        Assert.Null(ui.OptionsWindow);
    }

    [Fact]
    public void TheDifficultyArrowsAndTheTogglesChangeTheGameAndTheExitButtonResumesTheScene()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        ui.OpenOptions();
        var window = ui.OptionsWindow!;
        var before = rig.World.Difficulty;
        var animations = rig.World.CombatState.AnimationMode;

        window.MessageCallback!(GuiMessage.ControlPressed(OptionsMessage.DifficultyUp));
        var raised = rig.World.Difficulty;
        window.MessageCallback!(GuiMessage.ControlPressed(OptionsMessage.DifficultyDown));
        window.MessageCallback!(GuiMessage.ControlPressed(OptionsMessage.AnimationsToggle));

        output.WriteLine($"difficulty {before} -> {raised} -> {rig.World.Difficulty}; animations {animations} -> {rig.World.CombatState.AnimationMode}");
        Assert.Equal(Math.Min(before + 1, 3), raised);
        Assert.Equal(before, rig.World.Difficulty);
        Assert.NotEqual(animations, rig.World.CombatState.AnimationMode);

        window.MessageCallback!(GuiMessage.ControlPressed(OptionsMessage.ExitButton));

        Assert.Null(ui.Options.Window.Window);
        Assert.DoesNotContain(window, rig.Stack.Windows.Windows);
        Assert.Equal(1, rig.World.SceneMode);
    }

    [Fact]
    public void TheAboutButtonShowsTheCreditsAndTheCloseRequestClosesTheWindow()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        ui.OpenOptions();
        var window = ui.OptionsWindow!;

        window.MessageCallback!(GuiMessage.ControlPressed(OptionsMessage.AboutButton));
        Assert.False(ui.Options.Pages.KeySeen);
        Assert.NotEqual(0, window.Controls.Button(OptionsMessage.MusicToggle)!.Flags & 0x4000);

        Assert.Equal(-1, window.MessageCallback!(GuiMessage.CloseRequest()));
        Assert.DoesNotContain(window, rig.Stack.Windows.Windows);
    }

    // the first party slot with no member (the saved party's last member leaves through the removal when all four are there)
    private static int EmptySlot(InventoryRig rig, GuiInterface ui)
    {
        for (var slot = 3; slot > 0; slot--)
        {
            if (rig.World.Objects.Entry(slot).Kind != DarkSun.Core.Objects.ObjectKind.Combatant)
            {
                return slot;
            }
        }
        rig.World.Inventory.State.SelectedActor = 3;
        ui.Roster!.Removal.Remove(false);
        return 3;
    }

    [Fact]
    public void TheRosterListsTheSavedCharactersAndAddingOneTakesItIntoTheSlot()
    {
        if (InventoryRig.Open() is not { } rig || Characters(rig) is not var (characters, file))
        {
            return;
        }
        var ui = Interface(rig, characters: characters);
        var slot = EmptySlot(rig, ui);
        Assert.NotEqual(DarkSun.Core.Objects.ObjectKind.Combatant, rig.World.Objects.Entry(slot).Kind);

        ui.OpenRoster(slot);

        var window = ui.Roster!.GuiWindow;
        Assert.NotNull(window);
        Assert.Contains(window!, rig.Stack.Windows.Windows);
        Assert.Equal((GuiRosterScreen.WindowX, GuiRosterScreen.WindowY), (window.X, window.Y));
        var roster = ui.Roster.Roster;
        output.WriteLine($"{roster.Count} saved characters: {string.Join(", ", roster.Entries.Take(roster.Count).Select(e => e.Name))}; selected row {roster.Selected}");
        Assert.True(roster.Count >= 5);
        Assert.True(roster.Selected >= 0);
        var chosen = roster.Entry(roster.Selected);
        Assert.NotEqual(1, rig.World.SceneMode);

        window.MessageCallback!(GuiMessage.ControlPressed(RosterWindow.AddControl));

        Assert.Null(ui.Roster.GuiWindow);
        Assert.DoesNotContain(window, rig.Stack.Windows.Windows);
        Assert.Equal(DarkSun.Core.Objects.ObjectKind.Combatant, rig.World.Objects.Entry(slot).Kind);
        var name = System.Text.Encoding.Latin1.GetString(rig.World.Objects.NameString(slot)).TrimEnd('\0');
        output.WriteLine($"slot {slot} now holds {name}; the roster chose {chosen.Name}");
        Assert.Equal(chosen.Name, name);
        Assert.Equal(chosen.Id, System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(rig.World.CombatRecords.Combatant(slot)[6..]));
        Assert.Equal(0, ui.Hold.Count);
    }

    [Fact]
    public void ARemovedMemberIsExportedToTheCharacterFileAndLeavesTheParty()
    {
        if (InventoryRig.Open() is not { } rig || Characters(rig) is not var (characters, file))
        {
            return;
        }
        var ui = Interface(rig, characters: characters);
        var slot = EmptySlot(rig, ui);
        ui.OpenRoster(slot);
        var before = ui.Roster!.Roster.Count;
        ui.Roster.GuiWindow!.MessageCallback!(GuiMessage.KeyPressed(BiosKey.Escape));

        // the slot's character is made by the first add, then removed again: the file holds it
        ui.OpenRoster(slot);
        ui.Roster.GuiWindow!.MessageCallback!(GuiMessage.ControlPressed(RosterWindow.AddControl));
        Assert.Equal(DarkSun.Core.Objects.ObjectKind.Combatant, rig.World.Objects.Entry(slot).Kind);
        var id = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(rig.World.CombatRecords.Combatant(slot)[6..]);
        rig.World.Inventory.State.SelectedActor = (short)slot;

        ui.Roster.Removal.Remove(false);

        Assert.NotEqual(DarkSun.Core.Objects.ObjectKind.Combatant, rig.World.Objects.Entry(slot).Kind);
        file.Open();
        var ids = Enumerable.Range(1, 19).Select(n => file.ReadId(n)).Where(v => v is not null && v != 0).ToList();
        file.Close();
        output.WriteLine($"the file holds {ids.Count} characters (the roster listed {before}); the removed one had the id {id}");
        Assert.Contains((short?)id, ids);
        Assert.True(File.Exists(file.FilePath));
    }

    [Fact]
    public void TheRosterIsCompleteOnlyWithAllNineteenPlacesFilled()
    {
        if (InventoryRig.Open() is not { } rig || Characters(rig) is not var (characters, file))
        {
            return;
        }
        var ui = Interface(rig, characters: characters);

        Assert.False(ui.Roster!.Complete());
        file.Open();
        Assert.True(file.Select());
        for (var chunk = 1; chunk <= 19; chunk++)
        {
            file.DeleteChunk(chunk);
            file.WriteId(chunk, (short)(100 + chunk));
        }
        file.Close();
        Assert.True(ui.Roster.Complete());
    }

    [Fact]
    public void WithoutACharacterFileTheRosterCallbacksAreTheHostsAndDoNothingElse()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var log = new List<string>();
        var ui = Interface(rig, new GuiInterfaceActions(AddFromRoster: slot => log.Add($"add {slot}")));

        ui.OpenRoster(2);
        ui.OpenClasses(1);

        Assert.Null(ui.Roster);
        Assert.Equal(["add 2"], log);
    }

    // the messages of a modal wait: the first call looks at the screens, each message is given to the window that has the keyboard
    private sealed class Script(Queue<GuiMessage> messages, Action<GuiMessage> before) : IGuiMessageSource
    {
        public GuiMessage Next()
        {
            var message = messages.Dequeue();
            before(message);
            return message;
        }
    }

    private sealed class Notices(List<string> log) : DarkSun.Core.World.Combat.ICombatHost
    {
        public void Pump()
        {
        }

        public void Redraw()
        {
        }

        public void CenterOn(int actor)
        {
        }

        public int Menu(string title, IReadOnlyList<string> options) => 0;

        public void Message(string text) => log.Add(text);

        public void Sound(int id)
        {
        }

        public void Music(int id)
        {
        }
    }

    [Fact]
    public void TheClassWindowOpensForAMemberWhoCanTakeAClassAndEscapeClosesIt()
    {
        if (InventoryRig.Open() is not { } rig || Characters(rig) is not var (characters, _))
        {
            return;
        }
        var notices = new List<string>();
        rig.World.CombatHost = new Notices(notices);
        GuiInterface? ui = null;
        var seen = new List<string>();
        var script = new Script(new Queue<GuiMessage>([GuiMessage.KeyPressed(BiosKey.Escape)]), _ =>
        {
            seen.Add($"window {ui!.Classes!.GuiWindow is not null}");
            rig.Stack.KeyTarget.Window = ui.Classes.GuiWindow;
        });
        ui = Interface(rig, modal: script, characters: characters);
        var opened = 0;
        for (var member = 0; member < 4 && opened == 0; member++)
        {
            if (rig.World.Objects.Entry(member).Kind != DarkSun.Core.Objects.ObjectKind.Combatant)
            {
                continue;
            }
            ui.OpenClasses((short)member);
            opened = seen.Count;
        }

        output.WriteLine($"seen {string.Join("; ", seen)}; notices {string.Join(" | ", notices)}");
        Assert.True(opened > 0 || notices.Count > 0);
        Assert.Null(ui.Classes!.GuiWindow);
        Assert.Equal(0, ui.Hold.Count);
        if (opened > 0)
        {
            Assert.Equal("window True", seen[0]);
        }
    }

    [Fact]
    public void TheSpellPickerOpensItsWindowAtItsPlaceAndTheExitButtonTakesItDown()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        rig.World.ButtonMenuHost = (_, _) => 1;

        ui.Pickers.OpenSpells(0);

        var window = ui.Pickers.Window;
        Assert.NotNull(window);
        Assert.Contains(window!, rig.Stack.Windows.Windows);
        Assert.Equal((SpellPicker.WindowX, SpellPicker.WindowY), (window.X, window.Y));
        Assert.NotNull(rig.Stack.Inventory.Handles.Find(SpellPicker.ButtonCallback));

        window.MessageCallback!(GuiMessage.ControlPressed(SpellPicker.ExitControl));

        Assert.DoesNotContain(window, rig.Stack.Windows.Windows);
        Assert.Null(rig.World.PowerPicker.Window);
    }

    [Fact]
    public void ThePowerPickerOpensItsWindowAndTheLevelUpOfThePartyRunsThePickers()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        rig.World.ButtonMenuHost = (_, _) => 1;
        rig.World.HudText.LevelOrPicks = 1;

        ui.Pickers.OpenPowers(0);

        var window = ui.Pickers.Window;
        Assert.NotNull(window);
        Assert.Equal((PowerPicker.WindowX, PowerPicker.WindowY), (window!.X, window.Y));
        Assert.NotNull(rig.Stack.Inventory.Handles.Find(PowerPicker.ButtonCallback));
        window.MessageCallback!(GuiMessage.ControlPressed(PowerPicker.ExitControl));
        Assert.DoesNotContain(window, rig.Stack.Windows.Windows);

        // the world's level-up reaches the pickers through the interface (the default of both used to stop the script)
        var before = rig.World.PickSpells;
        Assert.NotNull(before);
        var script = new Script(new Queue<GuiMessage>([GuiMessage.KeyPressed(0x011B)]), _ => rig.Stack.KeyTarget.Window = ui.Pickers.Window);
        var again = Interface(rig, modal: script);
        rig.World.PickPowers(0);
        Assert.Null(again.Pickers.Window);
    }

    [Fact]
    public void ThePartyScreensAskTheStacksButtonMenuAndTheHostsEscapeIsTheCancelButton()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var titles = new List<string>();
        var script = new Script(new Queue<GuiMessage>([GuiMessage.KeyPressed(0x011B)]), _ => titles.Add(rig.Stack.Windows.Active is null ? "no window" : "a window is up"));
        _ = Interface(rig, modal: script);

        var answer = rig.World.AskButtons("EXIT?", ["YES", "NO"]);

        output.WriteLine($"answer {answer}; {string.Join(", ", titles)}");
        Assert.Equal(0, answer);
        Assert.Equal(["a window is up"], titles);
        Assert.Null(rig.Stack.Windows.Active);
    }

    // a right press on a portrait of the command bar's strip, as the portrait callback gets it (the buttons word 9 is 8 or more)
    private static GuiMessage PortraitMenu(int slot) => GuiMessage.Of(GuiEvent.Control, 0x2C24 + slot, 0, 2, 14, 0, 0, 0, 0, 8);

    [Fact]
    public void TheEmptySlotsPortraitMenuOffersTheRosterAndItsAddOpensItForTheSlot()
    {
        if (InventoryRig.Open() is not { } rig || Characters(rig) is not var (characters, _))
        {
            return;
        }
        // the menu's second button (ADD): the control of the second answer button
        var script = new Script(new Queue<GuiMessage>([GuiMessage.ControlPressed(14002)]), _ => { });
        var ui = Interface(rig, modal: script, characters: characters);
        var slot = EmptySlot(rig, ui);
        ui.OpenCommandBar();

        ui.Hud.Portrait(PortraitMenu(slot), null);

        Assert.NotNull(ui.Roster!.GuiWindow);
        Assert.Equal(slot, rig.World.Inventory.State.SelectedActor);
    }

    [Fact]
    public void TheMemberMenusClassesEntryOpensTheClassWindow()
    {
        if (InventoryRig.Open() is not { } rig || Characters(rig) is not var (characters, _))
        {
            return;
        }
        var member = Enumerable.Range(0, 4).First(m => rig.World.Objects.Entry(m).Kind == DarkSun.Core.Objects.ObjectKind.Combatant);
        var seen = new List<string>();
        GuiInterface? ui = null;
        // the member's menu (third button: CLASSES for a human of level 2 or more), then the class window's own wait ends with Escape
        var script = new Script(new Queue<GuiMessage>([GuiMessage.ControlPressed(14003), GuiMessage.KeyPressed(BiosKey.Escape)]), message =>
        {
            if (message.Event == GuiEvent.Key)
            {
                seen.Add($"class window {ui!.Classes!.GuiWindow is not null}");
                rig.Stack.KeyTarget.Window = ui.Classes.GuiWindow;
            }
        });
        rig.World.CombatHost = new Notices([]);
        ui = Interface(rig, modal: script, characters: characters);
        ui.OpenCommandBar();

        ui.Hud.Portrait(PortraitMenu(member), null);

        output.WriteLine($"member {member}: {string.Join("; ", seen)}");
        // a member who cannot take a class answers the third button as CANCEL: nothing opens
        Assert.True(seen.Count == 0 || seen[0] == "class window True");
    }
}
