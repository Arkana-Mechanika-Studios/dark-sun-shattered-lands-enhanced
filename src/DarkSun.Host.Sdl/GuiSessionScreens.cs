using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Frontend;
using DarkSun.Presentation.Gui.Inventory;

namespace DarkSun.Host.Sdl;

/// <summary>The character screens of a running game on the GUI session: the openers a host calls, over the session's stack.</summary>
internal static class GuiSessionScreens
{
    /// <summary>
    /// Connects a game's world to the session's GUI and makes the openers of the character inventory and the statistics screen over the session's stack. The host calls
    /// <see cref="GuiCharacterScreens.OpenInventory"/> or <see cref="GuiCharacterScreens.OpenStatistics"/> and runs the session's loop; nothing else draws.
    /// </summary>
    /// <param name="session">the GUI session</param>
    /// <param name="game">the running game</param>
    /// <param name="folder">the game folder (DSUN.EXE's creation tables are read)</param>
    /// <param name="objects">the object archives of the game (SEGOBJEX.GFF, then the region's)</param>
    // orig: the openers sub_7536B exe 0x6C1AB and sub_916D2 exe 0x8A492 (see GuiCharacterScreens)
    public static GuiCharacterScreens CharacterScreens(this GuiSession session, GameSession game, string folder, IReadOnlyList<GffArchive> objects)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(game);
        session.Attach(game.World);
        return new GuiCharacterScreens(session.Stack, game.World, CreationTables.FromExecutable(GameFiles.ReadExecutable(folder)), objects);
    }
}
