namespace DarkSun.Core.Frontend;

public sealed partial class GuiOpenWindow
{

    /// <summary>
    /// The text box with an id: the first EBOX entry of the window with that id. A missing box leaves the code 0x10 and the text "EBOX" and the id in the error state.
    /// </summary>
    /// <param name="id">the id, a word compared with the entries' dwords</param>
    /// <param name="errors">the GUI error state a missing box is reported to</param>
    /// <returns>the box, or null</returns>
    // the EBOX case of find_control sub_357AE (exe 0x2ABAE): the entries are walked in order for the tag and the id (the id zero-extended); the entry's first dword is the box; the failure message
    // is the format "%c%c%c%c %u" with the four characters of the tag and the id as an unsigned word; tests: GuiEboxActivationTests
    // C: an entry that has the tag and the id but no loaded box answers null without a message, as the original answers the entry's null pointer.
    public GuiEbox? FindEbox(int id, GuiErrorState errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        var wanted = (uint)(ushort)id;
        foreach (var entry in Entries)
        {
            if (entry.Tag == GuiControlTag.Ebox && entry.Id == wanted)
            {
                return entry.Resource as GuiEbox;
            }
        }
        errors.Code = GuiErrorState.MissingControlCode;
        errors.Message = $"{GuiControlTag.Ebox} {(ushort)id}";
        return null;
    }
}
