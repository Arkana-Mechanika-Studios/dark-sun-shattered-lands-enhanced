namespace DarkSun.Core.Frontend;

/// <summary>
/// The drawing context as the GUI routines use it: the clip list every primitive is cut by and the offset every primitive is moved by, which the widgets set to
/// draw inside a window and put back afterwards. <c>DrawContext</c> (the presentation layer) is the implementation.
/// </summary>
// the routines it stands for: sub_3E8C5 exe 0x33CC5 (LoadClip), sub_3E8E7 exe 0x33CE7 (StoreClip), sub_3E909 exe 0x33D09 (SetOrigin), sub_3E927 exe 0x33D27 (GetOrigin),
// sub_3E94B exe 0x33D4B (Save) and sub_3E983 exe 0x33D83 (Restore), all matched and ported as DrawContext's members
public interface IGuiDrawContext
{
    /// <summary>The surface the primitives draw into (DS:A37C); a routine that draws on another surface swaps it in and puts it back.</summary>
    short DrawSurface { get; set; }

    /// <summary>Loads the clip list from a region; nothing happens when the region is missing.</summary>
    int LoadClip(GuiRegion? list);

    /// <summary>Copies the clip list out to a region; nothing happens when the region is missing.</summary>
    int StoreClip(GuiRegion? list);

    /// <summary>Sets the offset added to every primitive's coordinates.</summary>
    void SetOrigin(int x, int y);

    /// <summary>Reads the offset back.</summary>
    (short X, short Y) GetOrigin();

    /// <summary>Saves the clip list and the origin into a record.</summary>
    int Save(SavedDrawContext window);

    /// <summary>Restores the clip list and the origin from a record.</summary>
    int Restore(SavedDrawContext window);
}
