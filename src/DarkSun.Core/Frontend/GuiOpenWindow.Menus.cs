namespace DarkSun.Core.Frontend;

public sealed partial class GuiOpenWindow
{

    /// <summary>
    /// The menu with an id: the first MENU entry of the window whose id is the word, or, failing that, the menu the entry's menu holds below it (a submenu of any depth) with that id.
    /// A missing menu leaves the code 0x10 and the text "MENU" and the id in the error state.
    /// </summary>
    /// <param name="id">the id, a word compared with the entries' dwords</param>
    /// <param name="errors">the GUI error state a missing menu is reported to</param>
    /// <returns>the menu, or null</returns>
    // the MENU branch of find_control sub_357AE (exe 0x2ABAE; GuiControls.Find is the branch for the other tags and GuiWindowList.Find the one for windows): the entries are walked in order;
    // an entry that has the tag and the id is taken; an entry that has the tag and another id is searched below (sub_37ACB, GuiMenu.FindById, whose answer other than 0 ends the search
    // as a failure); the failure message is the format "%c%c%c%c %u" with the four characters of the tag and the id as an unsigned word; tests: GuiMenuStateTests
    // C: the id is zero-extended for the comparison with the entry's dword; an entry whose menu is not loaded is passed over in the search below.
    public GuiMenu? FindMenu(int id, GuiErrorState errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        var wanted = (uint)(ushort)id;
        foreach (var entry in Entries)
        {
            if (entry.Tag != GuiControlTag.Menu)
            {
                continue;
            }
            if (entry.Id == wanted)
            {
                return entry.Resource as GuiMenu;
            }
            GuiMenu? found = null;
            if (entry.Resource is GuiMenu menu)
            {
                if (menu.FindById((ushort)id, ref found) != 0)
                {
                    break;
                }
                if (found is not null)
                {
                    return found;
                }
            }
        }
        errors.Code = GuiErrorState.MissingControlCode;
        errors.Message = $"{GuiControlTag.Menu} {(ushort)id}";
        return null;
    }
}
