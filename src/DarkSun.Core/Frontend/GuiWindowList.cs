namespace DarkSun.Core.Frontend;

/// <summary>The open windows of the GUI, in the original's list order, and the window that is active.</summary>
// orig: the window list the lookup by id walks: its head DS:3FA90B (mechanic_item_N_3fa90b), the count word DS:A12D (mechanic_item_N_0196ec) and each record's
// next link at +0xEE; the active window is the dword DS:A147 (state_4356_A147_dwo_N_9a724d)
public sealed partial class GuiWindowList
{
    /// <summary>The open windows, first (the list head) to last. The original links the records through +0xEE and keeps their number in a word; the list holds both.</summary>
    public List<GuiOpenWindow> Windows { get; } = [];

    /// <summary>The active window (DS:A147), or null.</summary>
    public GuiOpenWindow? Active { get; set; }

    /// <summary>
    /// The window with an id, looked up as find_control does for the tag WIND: with no window given the lookup answers null at once; otherwise it walks the
    /// open windows from the head and returns the first whose id equals the (zero-extended) word. The window given is not otherwise used.
    /// </summary>
    /// <param name="scope">the window argument of the original's lookup (a null pointer answers null)</param>
    /// <param name="id">the id, one word</param>
    // the WIND branch of find_control (exe 0x2ABAE, ported as GuiControls.Find for the other tags); checked against the bytes: the window argument is tested
    // against 0 first, then the loop runs for DS:A12D windows comparing the dword at +8 with the id word
    public GuiOpenWindow? Find(GuiOpenWindow? scope, int id)
    {
        if (scope is null)
        {
            return null;
        }
        var wanted = (uint)(ushort)id;
        foreach (var window in Windows)
        {
            if (window.Id == wanted)
            {
                return window;
            }
        }
        return null;
    }

    /// <summary>
    /// The state word of the window with an id: 1 when there is no such window, 0x10 when it is the active window, otherwise the low five bits of its flags.
    /// </summary>
    // orig: window_state sub_36AF6 exe 0x2BEF6 matched; tests: GuiWindowListTests
    // BUG: the call passes a null window to the lookup, which answers null for it at once, so the original always returns 1 and the two other answers are
    // never reached; the branches are kept as the original has them (DORMANT: they would run if the lookup were given a window)
    public int State(int id)
    {
        var window = Find(null, id);
        if (window is null)
        {
            return 1;
        }
        if (Active == window)
        {
            return 0x10;
        }
        return window.Flags & 0x1F;
    }
}
