namespace DarkSun.Core.Frontend;

// The rest of the window record that the window show, close and activation read: the title, the surface that saves what the window covers, and the flag bits.
public sealed partial class GuiOpenWindow
{
    /// <summary>Flag bit 0x4000 of the window flags: the window has a surface (<see cref="SavedSurface"/>) that the close frees.</summary>
    // UNCERTAIN: the name and the meaning of the surface (a saved copy of what the window covers is the guess); only the window close tests the bit
    public const ushort SavedSurfaceFlag = 0x4000;

    /// <summary>Flag bit 0x100 of the window flags: the pointer search does not look below this window.</summary>
    // UNCERTAIN: the name (modal is the guess); only the pointer search sub_39BC3 tests the bit
    public const ushort ModalFlag = 0x100;

    /// <summary>The window's title: the name of the window record (the length byte at +0xF2 and the characters from +0x105), which the show draws at the top of the window.</summary>
    public string Title { get; set; } = "";

    /// <summary>The surface handle at +0xA0, or -1 (freed by the close when <see cref="SavedSurfaceFlag"/> is set).</summary>
    public short SavedSurface { get; set; } = -1;
}
