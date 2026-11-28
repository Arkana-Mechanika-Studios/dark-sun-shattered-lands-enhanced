using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Presentation.Gui.Interface;

/// <summary>What the host gives the interface to work on the party's characters: the saved-character file the roster reads and the exports write, and the rule that gives a member a class.</summary>
/// <param name="File">the saved-character file (CHARSAVE.GFF), opened and closed around each use</param>
/// <param name="Chunks">the file's other chunks (CHAR, SPST, PSST, PSIN)</param>
/// <param name="Tables">the executable's creation tables</param>
/// <param name="ClassAdder">the rule that gives a member a class</param>
/// <param name="Placement">the placement of a member added from the roster (null: the world's own)</param>
// orig: the saved-character file wrapper sub_71419 / sub_71455 and its archive calls (ISavedCharacterFile, ICharacterChunks), the creation tables of the executable, sub_8E430 (PartyClassAdder)
// DIVERGENCE: the file is the player's copy in the save folder, never the game's (the host's SavedCharacterFile)
public sealed record GuiInterfaceCharacters(ISavedCharacterFile File, ICharacterChunks Chunks, CreationTables Tables, PartyClassAdder ClassAdder, MemberPlacement? Placement = null);
