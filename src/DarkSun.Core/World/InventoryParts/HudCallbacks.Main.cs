using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Text;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Inventory;

// The main callback (overlay 176): the keys that every screen shares.
public sealed partial class HudCallbacks
{
    // the letter keys (the character, lower case) that open a screen, and what they open
    private const int LetterSpells = 'c';
    private const int LetterEffects = 'e';
    private const int LetterInventory = 'i';
    private const int LetterMap = 'o';
    private const int LetterOptions = 'p';
    private const int LetterSpellsToo = 'u';
    private const int LetterStatistics = 'v';
    private const int LetterRest = 'm';
    private const int LetterMask = 0xFF;
    private const int LowerCase = 0x20;

    // the data segment: the notices, the formats and the labels of the menu
    private const int MemoryNotice = 0x1C12;
    private const int MemoryFormat = 0x1C30;
    private const int PointerFormat = 0x1BFF;
    private const int GuardFormat = 0x1C43;
    private const int WaitFormat = 0x1C4E;
    private const int NoSaveNotice = 0x1C58;
    private const int MusicOnNotice = 0x1C71;
    private const int MusicOffNotice = 0x1C7A;
    private const int EffectsOnNotice = 0x1C84;
    private const int SoundOffNotice = 0x1C95;
    private const int AnimationsOnNotice = 0x1CA7;
    private const int AnimationsOffNotice = 0x1CB5;
    private const int QuitTitle = 0x1CCF;
    private const int QuitCombatTitle = 0x1CC4;
    private const int QuitSaveLabel = 0x1CE0;
    private const int QuitLabel = 0x1CE5;

    private const int MenuPlaceX = 0x5C;
    private const int MenuPlaceY = 0x47;
    private const int TopExperience = 10_000_000;
    private const int ClockStep = 1000;
    private const int TileShift = 4;
    private const int Guard = 1;
    private const int WaitCommand = 2;
    private const int EffectsTrack = 0x47;
    private const int CommandButton = 0x283E;

    /// <summary>
    /// A message of the main window. A key does what it is for: the screens' keys (c u v i e o p), the portraits (1 to 4, Space), the menus and notices (Escape, Alt-X, Control-C and F3
    /// ask to quit; F1 saves; F2 loads), the options (F4, F5, A and F6), Tab for the command bar, the combat keys (Q, G, W, H) and the testing keys (S, T, M, ?, = with the option
    /// DS:11B0 where the original has it). A key a screen does not know does nothing.
    /// </summary>
    /// <param name="message">the GUI message: the key in word 6</param>
    /// <param name="close">closes the window the message came from</param>
    /// <returns>0</returns>
    // orig: sub_79E43 exe 0x71153 (symbolic assembly read against the disassembly; the tables at overlay offset 0x1E4B (the 33 key words), 0x1E3B (the number keys), 0x1DD3 and 0x1E13 (the
    // letter keys) and 0x1DFB (the press looks)); the words of the message at word 6 (the key), word 9 and word 1 are read and written in place, the last word is the closer
    public int Main(GuiMessage message, Action? close)
    {
        switch (message.KeyWord)
        {
            case BiosKey.Escape or BiosKey.AltX or BiosKey.ControlC or BiosKey.F3:
                Quit(message.KeyWord, close);
                break;
            case BiosKey.One or BiosKey.Two or BiosKey.Three or BiosKey.Four or BiosKey.Space:
                ForwardToScreen(message);
                break;
            case BiosKey.EqualsSign:
                Memory();
                break;
            case BiosKey.Tab:
                close?.Invoke();
                Do.OpenCommandBar();
                break;
            case BiosKey.UpperQ or BiosKey.LowerQ:
                CommandMenu(close);
                break;
            case BiosKey.UpperW or BiosKey.LowerW:
                Command(WaitFormat, WaitCommand);
                break;
            case BiosKey.UpperG or BiosKey.LowerG:
                Command(GuardFormat, Guard);
                break;
            case BiosKey.UpperT or BiosKey.LowerT:
                Cheat(message.KeyWord, close);
                break;
            case BiosKey.UpperA or BiosKey.LowerA or BiosKey.F6:
                ToggleAnimations();
                break;
            case BiosKey.UpperS or BiosKey.LowerS:
                if (_world.CombatInput.Lenient)
                {
                    _world.Registers.Time += ClockStep;
                }
                break;
            case BiosKey.UpperH or BiosKey.LowerH:
                Centre();
                break;
            case BiosKey.UpperM or BiosKey.LowerM:
                if (_world.CombatInput.Lenient)
                {
                    for (var member = 0; member < PartyRoster.Size; member++)
                    {
                        _world.Rest.Cache.Rebuild(member);
                    }
                }
                break;
            case BiosKey.Question:
                Pointer();
                break;
            case BiosKey.F1:
                Save(close);
                break;
            case BiosKey.F2:
                Load(close);
                break;
            case BiosKey.F4:
                ToggleMusic();
                break;
            case BiosKey.F5:
                ToggleEffects();
                break;
            default:
                Letter(message.KeyWord, close);
                break;
        }
        return 0;
    }

    // Escape (with a closer): the screen is closed and the party returns to the game; any of the four keys otherwise: the menu to save or quit
    // orig: the 0x516 case: with a closer and the key 0x011B the closer, the loop that revives the members, then DS:0BC9 0 opens the title (42A0:0020 with 0) else sub_27CC9, sub_39A8E and
    // sub_284FD(1); else the menu sub_5F861 (0x5C, 0x47, the title DS:1CCF or in combat DS:1CC4, cancel allowed, the labels DS:1CE0 (none in combat), DS:1CE5 and DS:1B7F): 1 runs the closer,
    // sets DS:54FE and opens the selector to save (428A:0025); 2 runs the closer and clears DS:11DA; any other answer shows the active window again when there is a closer and a window
    private void Quit(int key, Action? close)
    {
        if (close is not null && key == BiosKey.Escape)
        {
            close();
            ReviveMembers();
            if (_world.SceneMode == 0)
            {
                Do.Title(0);
            }
            else
            {
                LeaveScreens();
            }
            return;
        }
        var combat = _world.Registers.Mode != 0;
        var answer = _services.Menu(MenuPlaceX, MenuPlaceY, Text(combat ? QuitCombatTitle : QuitTitle), 1, [combat ? null : Text(QuitSaveLabel), Text(QuitLabel), Text(CancelLabelOffset)]);
        switch (answer)
        {
            case 1:
                close?.Invoke();
                Do.Stop();
                Do.SaveGame();
                break;
            case 2:
                close?.Invoke();
                _world.Screens.ModalLoopRunning = false;
                break;
            default:
                if (close is not null && _services.Active() is { } window)
                {
                    _services.Screen.Gui.ShowWindow(window);
                }
                break;
        }
    }

    private const int CancelLabelOffset = 0x1B7F;

    // a number key or Space: the message becomes a press of a portrait button and goes to the callback of the screen that is up
    // orig: the 0x18A case: with an active window; Space makes word 9 8 and the control the selected member's portrait (3931:025B + 0x2C24), a number key the control 0x2C24 + n and word 9 7;
    // word 0 becomes 2; the message goes by value to 431F:0043 for the statistics screen, 4319:003E for the spell screen, 42D6:002F for the effect screen or 4265:0057 for the inventory
    private void ForwardToScreen(GuiMessage message)
    {
        if (_services.Active() is null)
        {
            return;
        }
        var control = message.KeyWord switch
        {
            BiosKey.Space => FirstPortrait + Selected,
            BiosKey.One => FirstPortrait,
            BiosKey.Two => FirstPortrait + 1,
            BiosKey.Three => FirstPortrait + 2,
            _ => FirstPortrait + 3,
        };
        var sent = message.WithWord(0, GuiEvent.Control).WithWord(1, (ushort)control).WithWord(9, (ushort)(message.KeyWord == BiosKey.Space ? RightButtons : RightButtons - 1));
        switch (Screen)
        {
            case Shown.Statistics:
                Do.StatisticsMessage(sent);
                break;
            case Shown.Spells:
                Do.SpellMessage(sent);
                break;
            case Shown.Effects:
                Do.EffectMessage(sent);
                break;
            case Shown.Inventory:
                Do.InventoryMessage(sent);
                break;
        }
    }

    // the letter keys, first step: the button of the screen that is up is released; true when a screen was up
    private bool ReleaseShownScreenButton()
    {
        switch (Screen)
        {
            case Shown.Statistics:
                State(StatisticsButton, Released);
                return true;
            case Shown.Spells:
                State(SpellsButton, Released);
                return true;
            case Shown.Effects:
                State(BarEffectsButton, Released);
                return true;
            case Shown.Inventory:
                State(InventoryButton, Released);
                return true;
            default:
                return false;
        }
    }

    // the letter keys, second step: the key's own button is pressed (the options key has none)
    private void PressLetterButton(int letter)
    {
        switch (letter)
        {
            case LetterStatistics:
                State(StatisticsButton, Pressed);
                break;
            case LetterInventory:
                State(InventoryButton, Pressed);
                break;
            case LetterSpells or LetterSpellsToo:
                State(SpellsButton, Pressed);
                break;
            case LetterEffects:
                State(BarEffectsButton, Pressed);
                break;
            case LetterMap:
                State(MapButton, Pressed);
                break;
        }
    }

    // the memory key: two notices, the second with the free memory
    // orig: the 0x152 case: sub_5FCAE(DS:1C12), then sub_2932F (the free memory, a long) formatted by DS:1C30 into the second notice
    private void Memory()
    {
        _world.Notice(Text(MemoryNotice));
        _world.Notice(System.Text.Encoding.Latin1.GetString(PrintfFormatter.Format(System.Text.Encoding.Latin1.GetBytes(Text(MemoryFormat)), [FormatArgument.DoubleWord(Do.FreeMemory())])));
    }

    // Q in combat: the active actor's command menu
    // orig: the 0x4CA case: DS:4979 below 4; the closer; DS:377E:0019 nonzero; 1587:2EAF (sub_2871F, CombatCommands.CommandMenu) with the actor's sprite origin less the view's
    // the two words sub_2871F is given are the actor's sprite origin less the view's (the parameterless CommandMenu computes them)
    private void CommandMenu(Action? close)
    {
        if (_world.Engine.Input.CursorSource >= PartyRoster.Size)
        {
            return;
        }
        close?.Invoke();
        if (_world.Registers.Mode != 0)
        {
            _world.CombatInput.CommandMenu();
        }
    }

    // G (guard) and W (wait) in combat: a notice with the active actor's name, then the command
    // orig: the 0x29C and 0x338 cases: DS:377E:0019 nonzero and DS:4979 below 4; sub_5FCAE(sprintf(DS:1C43 or DS:1C4E, the name)); sub_637F4 (TurnOrder.Delay) with the actor and 1 or 2
    private void Command(int format, int command)
    {
        var actor = _world.Engine.Input.CursorSource;
        if (_world.Registers.Mode == 0 || actor >= PartyRoster.Size)
        {
            return;
        }
        _world.Notice(PrintfFormatter.Format(Text(format), NameOf(_world.CombatRecords.Combatant(actor))));
        _world.Flow.Order.Delay(actor, command);
    }

    // T and t with the option DS:11B0: the closer; T gives every member 10,000,000 experience points and refreshes the interface after combat (4312:0057); t gives every member a level
    // (4312:006B)
    private void Cheat(int key, Action? close)
    {
        if (!_world.CombatInput.Lenient)
        {
            return;
        }
        close?.Invoke();
        if (key == BiosKey.UpperT)
        {
            var records = _world.CombatRecords;
            for (var member = 0; member < PartyRoster.Size; member++)
            {
                if (_world.Objects.Entry(member).Kind == ObjectKind.Combatant)
                {
                    System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(records.CharacterOf(member), TopExperience);
                }
            }
            _world.Flow.End.Refresh();
        }
        else
        {
            Do.ForceLevels();
        }
    }

    // A and F6: the animations are switched, told, and the scroll steps follow
    // orig: the 0x47A case: DS:11AC toggled; sub_5FCAE(DS:1CA7 on, DS:1CB5 off); sub_6C0D6 (CameraScroll.SetSteps) with (4, 4, 0x10, 0x10) on, (0x10, 0x10, 0x10, 0x10) off
    private void ToggleAnimations()
    {
        var combat = _world.CombatState;
        combat.AnimationMode = (short)(combat.AnimationMode == 0 ? 1 : 0);
        _world.Notice(Text(combat.AnimationMode != 0 ? AnimationsOnNotice : AnimationsOffNotice));
        if (combat.AnimationMode != 0)
        {
            _world.Camera.SetSteps(4, 4, 0x10, 0x10);
        }
        else
        {
            _world.Camera.SetSteps(0x10, 0x10, 0x10, 0x10);
        }
    }

    // H: the view is centred on the active actor again and the selected member highlighted three times (out of combat, with the scene running)
    // orig: the 0x2ED case: DS:4979 below 4; DS:0BC9 1; sub_293EF(DS:4979, 1); three times sub_28D26(the selected member); sub_293EF(DS:4979, 1)
    private void Centre()
    {
        var actor = _world.Engine.Input.CursorSource;
        if (actor >= PartyRoster.Size || _world.SceneMode != 1)
        {
            return;
        }
        _world.Engine.View.CenterOn(actor, 1);
        for (var pass = 0; pass < 3; pass++)
        {
            Do.Highlight(_world.Registers.SelectedActor);
        }
        _world.Engine.View.CenterOn(actor, 1);
    }

    // ?: a notice with the region, the selected member's tile and the tile under the pointer
    // orig: the 0xD3 case with the option DS:11B0: the pointer (sub_411AE); sub_2D532(DS:1BFF, DS:117C, the member's cached x and y over 16, the pointer plus the view's origin (DS:1178,
    // DS:117A) over 16) into the notice
    private void Pointer()
    {
        if (!_world.CombatInput.Lenient)
        {
            return;
        }
        var (x, y) = Do.Pointer();
        var (cachedX, cachedY) = _world.Actors.CachedPosition(_world.Registers.SelectedActor);
        var view = _world.Engine.View;
        _world.Notice(PrintfFormatter.Format(Text(PointerFormat), _world.Region, (short)(cachedX >> TileShift), (short)(cachedY >> TileShift),
            (short)((short)(view.X + x) / (1 << TileShift)), (short)((short)(view.Y + y) / (1 << TileShift))));
    }

    // F1: the selector to save, unless a fight is on
    // orig: the 0x392 case: DS:377E:0019 nonzero gives the notice DS:1C58; else the command bar button 0x283E is pressed when the bar's window 38CC:0000 is set, the closer runs and
    // 428A:0025 opens the selector to save
    private void Save(Action? close)
    {
        if (_world.Registers.Mode != 0)
        {
            _world.Notice(Text(NoSaveNotice));
            return;
        }
        PressCommandButton();
        close?.Invoke();
        Do.SaveGame();
    }

    // F2: the selector to load
    // orig: the 0x3DC case: the same button, the closer, sub_7CBF0
    private void Load(Action? close)
    {
        PressCommandButton();
        close?.Invoke();
        Do.LoadGame();
    }

    private void PressCommandButton()
    {
        if (_world.CommandBar.IsOpen)
        {
            State(CommandButton, Pressed);
        }
    }

    // F4: the music is switched
    // orig: the 0x411 case: sub_87674 (AudioSettings.Apply) with the music toggle DS:11AA flipped and the sound toggle DS:11A8 as it is; the notice DS:1C71 when the music is on, else DS:1C7A
    private void ToggleMusic()
    {
        _services.Audio.Apply(_services.Audio.MusicSetting == 0 ? 1 : 0, _services.Audio.SoundSetting);
        _world.Notice(Text(_services.Audio.MusicSetting != 0 ? MusicOnNotice : MusicOffNotice));
    }

    // F5: the sound effects are switched
    // orig: the 0x43B case: sub_87674 with the music toggle as it is and the sound toggle flipped; with the sound gate DS:1162 on: the effects track 0x47 is played at the effects volume
    // (sub_414B5 with DS:232F) when the effects are on, and the notice DS:1C84; off: the notice DS:1C95
    private void ToggleEffects()
    {
        _services.Audio.Apply(_services.Audio.MusicSetting, _services.Audio.SoundSetting == 0 ? 1 : 0);
        if (_services.Music.Enabled)
        {
            if (_services.Audio.SoundSetting != 0)
            {
                _services.Sound.PlayTrack(EffectsTrack, _services.Audio.EffectsVolume);
            }
            _world.Notice(Text(EffectsOnNotice));
        }
        else
        {
            _world.Notice(Text(SoundOffNotice));
        }
    }

    // the letter keys of the screens: the button of the screen that is up is released, the key's own button is pressed, the screen is closed and the one the key stands for opens, for the member
    // the screens were on (or the selected member when none was up)
    // orig: the 0x62A case: the key's character OR 0x20 less 'c' above 19 does nothing; 'o' and 'p' need DS:0BC9 nonzero; DS:4979 must be below 4; with the active window the screen that is up
    // has its button released (state 5) and is marked; the key's button (c and u 0x2C29, e 0x2C2A, i 0x2C28, o 0x2841, v 0x283C) is pressed (state 4) and the display exchanged; the closer
    // runs; v opens the statistics screen, i the inventory, c and u the spell screen, e the effect screen (the member 3931:025B when a screen was up else the selected 3781:0369), o the map
    // (42D1:0020) and p the options (42DB:0048)
    private void Letter(int key, Action? close)
    {
        var letter = (key | LowerCase) & LetterMask;
        switch (letter)
        {
            case LetterSpells or LetterEffects or LetterInventory or LetterSpellsToo or LetterStatistics:
                break;
            case LetterMap or LetterOptions:
                if (_world.SceneMode == 0)
                {
                    return;
                }
                break;
            default:
                return;
        }
        if (_world.Engine.Input.CursorSource >= PartyRoster.Size)
        {
            return;
        }
        var screenUp = false;
        if (_services.Active() is not null)
        {
            screenUp = ReleaseShownScreenButton();
            PressLetterButton(letter);
            Present();
        }
        close?.Invoke();
        var member = screenUp ? Selected : _world.Registers.SelectedActor;
        switch (letter)
        {
            case LetterStatistics:
                _world.Screens.OpenStatistics(member);
                break;
            case LetterInventory:
                _world.Screens.OpenInventory(member, NoSecondOwner);
                break;
            case LetterSpells or LetterSpellsToo:
                Do.Spells(member);
                break;
            case LetterEffects:
                Do.Effects(member);
                break;
            case LetterMap:
                _world.Automap.Open();
                break;
            case LetterOptions:
                Do.Options();
                break;
        }
    }
}
