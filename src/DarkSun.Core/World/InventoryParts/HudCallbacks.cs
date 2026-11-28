using System.Buffers.Binary;
using DarkSun.Core.Audio;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.World.Inventory;

/// <summary>What the interface's common callbacks hand over to the rest of the game.</summary>
/// <param name="Spells">opens the spell and psionic screen of a party slot</param>
/// <param name="Effects">opens the effect screen of a party slot</param>
/// <param name="Classes">opens the class selection of a party slot</param>
/// <param name="CreateCharacter">opens the creation of a new character for a party slot</param>
/// <param name="EditCharacter">opens the editing of the character of a party slot</param>
/// <param name="AddFromRoster">opens the roster to add a character to a party slot</param>
/// <param name="RosterComplete">whether the roster is complete</param>
/// <param name="RemoveMember">takes the selected member out of the party</param>
/// <param name="OpenCommandBar">opens the command bar</param>
/// <param name="Title">opens the title screen with a flag</param>
/// <param name="SaveGame">opens the selector to save</param>
/// <param name="LoadGame">opens the selector to load</param>
/// <param name="Options">opens the options window</param>
/// <param name="Stop">sets the word that tells the selectors the game was stopped</param>
/// <param name="ForceLevels">gives every member a level</param>
/// <param name="Highlight">updates the hover highlight for an actor (<c>HoverHighlight.Update</c>)</param>
/// <param name="FreeMemory">the free memory, for the memory key</param>
/// <param name="Pointer">the pointer's position on the screen</param>
/// <param name="StatisticsMessage">the statistics screen's message callback</param>
/// <param name="SpellMessage">the spell and psionic screen's message callback</param>
/// <param name="EffectMessage">the effect screen's message callback</param>
/// <param name="InventoryMessage">the inventory screen's message callback</param>
// orig: the calls sub_79821 exe 0x70B31, sub_7929B exe 0x705AB and sub_79E43 exe 0x71153 make into other overlays: sub_8F535 / sub_866C7 / sub_8DE77 (430A:0039), 422E:003E / 0048, 41AE:0020,
// 4239:0048, 41AE:0025, 420D:0020, 42A0:0020, 428A:0025, sub_7CBF0, 42DB:0048, DS:54FE, 4312:006B, sub_2932F, sub_411AE, 431F:0043, 4319:003E, 42D6:002F and 4265:0057
public sealed record HudActions(Action<short> Spells, Action<short> Effects, Action<short> Classes, Action<int> CreateCharacter, Action<int> EditCharacter, Action<int> AddFromRoster,
    Func<bool> RosterComplete, Action RemoveMember, Action OpenCommandBar, Action<int> Title, Action SaveGame, Action LoadGame, Action Options, Action Stop, Action ForceLevels,
    Action<short> Highlight, Func<long> FreeMemory, Func<(int X, int Y)> Pointer, Func<GuiMessage, int> StatisticsMessage, Func<GuiMessage, int> SpellMessage, Func<GuiMessage, int> EffectMessage,
    Func<GuiMessage, int> InventoryMessage);

/// <summary>What the interface's common callbacks work through.</summary>
/// <param name="Screen">the GUI manager, the display, the input queue, the dispatcher, the canvas of a window, the cursor and the input mode</param>
/// <param name="Active">the window that is active (the pointer DS:11A4), or null</param>
/// <param name="Menu">runs a button menu (<c>ButtonMenu.Run</c>): the left and top edges, the title, whether cancel is allowed and the labels; the answer</param>
/// <param name="Audio">the music and sound toggles</param>
/// <param name="Music">the music state, whose enabled flag is the sound gate</param>
/// <param name="Sound">the sound rules</param>
/// <param name="Do">what the callbacks hand over to the rest of the game</param>
public sealed record HudServices(ScreenOpenServices Screen, Func<GuiOpenWindow?> Active, Func<int, int, string, int, string?[], int> Menu, AudioSettings Audio, MusicState Music,
    SoundEngine Sound, HudActions Do);

/// <summary>
/// The interface's common callbacks (overlay 176): what a click on a portrait, a button of the party strip or a key does on whatever screen is up. The screens' windows forward the
/// messages they do not take to these.
/// </summary>
/// <param name="world">the world whose party, notices and texts the callbacks use</param>
/// <param name="services">what the callbacks work through</param>
// orig: overlay 176: sub_79821 exe 0x70B31 (HudCallbacks.Portrait, HudCallbacks.Portrait.cs), sub_7929B exe 0x705AB (Strip, HudCallbacks.Strip.cs) and sub_79E43 exe 0x71153 (Main,
// HudCallbacks.Main.cs); all symbolic assembly read against the disassembly; tests: HudPortraitTests, HudStripTests, HudMainTests
// DIVERGENCE: the original answers whatever the last call left in AX; the callbacks answer 0. Which screen is up is derived from the screens (the statistics and inventory screens, the
// spell and effect windows) where the original compares the window pointers 40DE:0000, 3B6A:003C, 40BC:0000 and DS:1FE8 with DS:11A4, and the pointers are not written; the third
// argument of the original (the far pointer a window pushes before the message) is the closer of the window the message came from
public sealed partial class HudCallbacks(GameWorld world, HudServices services) : IHudCallbacks
{
    /// <summary>The controls of the party strip's screen buttons.</summary>
    public const int StatisticsButton = ScreenButton.Statistics;
    public const int InventoryButton = ScreenButton.Inventory;
    public const int SpellsButton = ScreenButton.Spells;
    // the effects button of the party strip and the command bar is 0x2C2A; the character screens' own button row (CharacterScreens) puts the psionics there and the effects at 0x2C2B
    public const int BarEffectsButton = 0x2C2A;
    public const int MapButton = 0x2841;

    /// <summary>The first control of the portraits (the strip's buttons).</summary>
    public const int FirstPortrait = HudText.FirstPortraitControl;

    /// <summary>The description line's control.</summary>
    public const int DescriptionControl = HudText.DescriptionControl;

    /// <summary>The state of a pressed button and of a released one.</summary>
    public const int Pressed = GuiButtonState.Press;
    public const int Released = GuiButtonState.Release;

    /// <summary>The input mode the screens leave.</summary>
    public const int SceneInputMode = 4;

    /// <summary>The value of the second owner when the inventory is opened for no one.</summary>
    public const int NoSecondOwner = ObjectStore.NoObject;

    private const int WaitCursor = 1;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly HudServices _services = services ?? throw new ArgumentNullException(nameof(services));

    /// <summary>The screens there are.</summary>
    private enum Shown
    {
        None,
        Statistics,
        Spells,
        Effects,
        Inventory,
    }

    private PartsData Data => _world.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    private HudActions Do => _services.Do;

    // the active window's controls (the pointer DS:11A4)
    private GuiControls? Controls => _services.Active()?.Controls;

    private IWindowCanvas? Canvas => _services.Active() is { } window ? _services.Screen.Canvas(window) : null;

    // the screen that is up, derived from the screens: the statistics screen and the inventory by what the character screens say, the spell and effect screens by their windows
    private Shown Screen =>
        _world.Screens.Open == CharacterScreen.Statistics ? Shown.Statistics
        : _world.SpellWindow.Window is not null ? Shown.Spells
        : _world.EffectScreen.Window is not null ? Shown.Effects
        : _world.Screens.Open == CharacterScreen.Inventory ? Shown.Inventory
        : Shown.None;

    // the member the screens work on (3931:025B)
    private short Selected => _world.Inventory.State.SelectedActor;

    // sub_3A8EA on the active window
    private void State(int control, int state) => Controls?.SetState(control, state);

    // the text at an offset of the data segment
    private string Text(int offset) => Data.Text(offset);

    // the name in a combat record
    private static string NameOf(ReadOnlySpan<byte> combat) => GameText.CString(combat.Slice(CombatRecords.NameOffset, CombatRecords.NameFieldLength));

    // the display exchange sub_284FD(1)
    private void Present() => _services.Screen.Display.Present();

    // the idle callback and the input mode a screen's popup leaves behind
    private void RestoreScreen()
    {
        _services.Screen.Dispatcher.SetIdleCallback(ScreenOpening.Help(_world));
        _services.Screen.SetInputMode(SceneInputMode);
    }

    // the status of a member that is there but is not in condition (0) is put back to 1 (the loop of the exit buttons)
    private void ReviveMembers()
    {
        var records = _world.CombatRecords;
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            var combat = records.Combatant(member);
            if (CombatRecords.Word(combat, CombatRecords.ExternalId) != 0 && (sbyte)combat[CombatRecords.Status] == (sbyte)CombatStatus.New)
            {
                combat[CombatRecords.Status] = (byte)CombatStatus.Okay;
            }
        }
    }

    // a user of the screens' windows that has left the scene suspended resumes it and refreshes the display (the tail of the exit buttons)
    private void LeaveScreens()
    {
        _world.ResumeScene();
        _services.Screen.Gui.RefreshDisplay();
        Present();
    }
}
