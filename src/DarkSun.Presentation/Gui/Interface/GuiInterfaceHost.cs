using DarkSun.Core.Audio;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;

namespace DarkSun.Presentation.Gui.Interface;

/// <summary>What the game screens the host owns do for the interface's callbacks: the screens that are not part of the interface itself (save and load, options, the title, the roster).</summary>
/// <param name="SaveGame">opens the selector to save (sub_7CBF0 with the save flag)</param>
/// <param name="LoadGame">opens the selector to load</param>
/// <param name="Options">opens the options window</param>
/// <param name="Title">opens the title screen with a flag (the quit menu's choice)</param>
/// <param name="Stop">sets the word that tells the selectors the game was stopped (DS:54FE)</param>
/// <param name="Classes">opens the class selection of a party slot</param>
/// <param name="CreateCharacter">opens the creation of a new character for a party slot</param>
/// <param name="EditCharacter">opens the editing of the character of a party slot</param>
/// <param name="AddFromRoster">opens the roster to add a character to a party slot</param>
/// <param name="RosterComplete">whether the roster is complete</param>
/// <param name="RemoveMember">takes the selected member out of the party</param>
/// <param name="ForceLevels">gives every member a level (the testing key)</param>
// orig: the calls the interface overlays make into other overlays: 42DB:0048 (the selectors), 428A:0025 (the options), 4239:0048 (the title), DS:54FE, 422E:003E / 0048, 41AE:0020 / 0025, 4312:006B
// DIVERGENCE: each is a seam of the host that overrides the interface's own screen when it is given: the options window, the roster (add and removal, with <see cref="GuiInterfaceHost.Characters"/>), the
// class window and the level testing key are the stack's (Interface/Screens); one left null with no screen of the stack behind it does nothing (the title, the stop word, the creation and the editing,
// which the host's creation screen answers)
public sealed record GuiInterfaceActions(Action? SaveGame = null, Action? LoadGame = null, Action? Options = null, Action<int>? Title = null, Action? Stop = null, Action<short>? Classes = null,
    Action<int>? CreateCharacter = null, Action<int>? EditCharacter = null, Action<int>? AddFromRoster = null, Func<bool>? RosterComplete = null, Action? RemoveMember = null,
    Action? ForceLevels = null);

/// <summary>What the host gives <see cref="GuiInterface"/>: the game's view and clock, and the screens it owns.</summary>
/// <param name="Stepping">the animation stepping of the world's update (<c>WorldUpdate.Stepping</c>), which the hover highlight marks</param>
/// <param name="ObjectAt">the object under a screen point given the view's origin and the point (<c>IWorldView.ObjectAt</c>)</param>
/// <param name="Modal">the message source of the modal loops (the popup menus, the quick spell window): it must wait for input the way the host does (<c>GuiSession</c> pumps SDL); the stack's poll by default</param>
/// <param name="Actions">the host's screens</param>
/// <param name="RedrawView">the host's redraw of the view's changed rectangles (sub_2F51A); answers nonzero when it drew the panels itself. The page is redrawn whole every frame, so the default answers 0</param>
/// <param name="Wait">the host's wait for a number of engine ticks (the clock DS:11D6); the default presents the page once</param>
/// <param name="Sound">the sound engine, or null for one over <see cref="SilentSoundDevice"/></param>
/// <param name="Audio">the audio toggles, or null for the ones over the sound engine and the world's music</param>
/// <param name="ObjectFlags">the script flags of an object for the action menu (the world's Look script event, 039D:08AA)</param>
/// <param name="Look">the action menu's look: the actor and the object</param>
/// <param name="Talk">the action menu's talk: the actor and the object</param>
/// <param name="CenterOn">centres the view on an object (the action menu's talk and look)</param>
/// <param name="Characters">the party's characters: the saved-character file and the class rule; null leaves the roster and the class window out (the host's actions answer those callbacks)</param>
public sealed record GuiInterfaceHost(AnimationStepping Stepping, Func<int, int, int, int, int> ObjectAt, IGuiMessageSource? Modal = null, GuiInterfaceActions? Actions = null,
    Func<int, int, int>? RedrawView = null, Action<int>? Wait = null, SoundEngine? Sound = null, AudioSettings? Audio = null, Func<int, int>? ObjectFlags = null, Action<int, int>? Look = null,
    Action<int, int>? Talk = null, Action<int, int>? CenterOn = null, GuiInterfaceCharacters? Characters = null);
