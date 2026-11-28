namespace DarkSun.Core.Frontend;

/// <summary>
/// The highlight of the text box that has the keyboard: the state the blink and the removal share, and the two surfaces that hold the pixels under it. Only the
/// removal is ported here.
/// </summary>
/// <param name="surfaces">the surface operations the restore and the release use</param>
/// <param name="cursor">the software cursor, which is taken off the screen and put back around the restore</param>
// orig: the cells DS:A1A3 (state_4356_A1A3_wor_N_7470b6), DS:67747D (mechanic_item_N_67747d), DS:A1AD (state_4356_A1AD_dwo_N_00758c), DS:CF3651 (mechanic_item_N_cf3651) and
// DS:A1BB (state_4356_A1BB_wor_N_897c22) that the highlight routines sub_3D610, sub_3D23F and sub_3D6AB read and write
// UNCERTAIN: the names; the blink timer sub_3D6AB (not ported) moves the mode between 1 and 2 and posts a message each time, which reads like the blink of a caret or
// selection bar, but the code that makes the highlight and saves the pixels is not ported
public sealed partial class GuiEboxHighlight(IGuiSurfaceOps surfaces, IGuiCursor cursor)
{
    private const int FirstReleasableHandle = 2;

    /// <summary>The highlight mode (DS:A1A3): 0 when there is none, 1 and 2 the two phases of the blink.</summary>
    public short Mode { get; set; }

    /// <summary>The box the highlight belongs to (DS:67747D), or null.</summary>
    public GuiEbox? Box { get; set; }

    /// <summary>The second pointer of the highlight (DS:A1AD): the removal needs it to be set.</summary>
    // UNCERTAIN: the code that sets it is not ported; DrawCaret reads the origin, the clip and the clip bounds' top from it, which makes it the window of the highlighted box
    public object? Target { get; set; }

    /// <summary>The surface that holds the pixels the highlight covered (DS:A1BB), or -1.</summary>
    public short SavedPixels { get; set; } = -1;

    /// <summary>The surface over the screen rectangle the highlight covers (DS:CF3651), or -1.</summary>
    public short ScreenArea { get; set; } = -1;

    /// <summary>
    /// Takes the highlight off a box: when the highlight is on and belongs to that box, the saved pixels are copied back over the screen (with the software cursor
    /// erased before and drawn after), both surfaces are freed and forgotten. Nothing happens for another box.
    /// </summary>
    /// <param name="box">the box the highlight is to be removed from</param>
    /// <returns>0 always</returns>
    // orig: sub_3D610 exe 0x32A10 matched; tests: GuiEboxHighlightTests
    // C: the removal needs the mode nonzero, the box, the second pointer and the argument all set and the argument the same box (compared by identity, as the far
    // pointers are). The restore needs both surface handles set (not -1); the release of each handle is a signed "above 1", so the two screen pages are never freed,
    // and both handles are reset to -1 whether or not they were set. The mode and the box are not cleared here (sub_3D23F clears them).
    public int Remove(GuiEbox? box)
    {
        if (Mode == 0 || Box is null || Target is null || box is null || !ReferenceEquals(box, Box))
        {
            return 0;
        }
        if (ScreenArea != -1 && SavedPixels != -1)
        {
            cursor.Erase();
            surfaces.CopyPixels(SavedPixels, ScreenArea);
            cursor.Draw();
        }
        if (ScreenArea >= FirstReleasableHandle)
        {
            surfaces.DeleteSurface(ScreenArea);
        }
        if (SavedPixels >= FirstReleasableHandle)
        {
            surfaces.DeleteSurface(SavedPixels);
        }
        SavedPixels = -1;
        ScreenArea = -1;
        return 0;
    }
}
