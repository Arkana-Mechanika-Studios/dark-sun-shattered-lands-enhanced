namespace DarkSun.Presentation;

/// <summary>Where the current portrait is drawn and which frame of its bitmap: in the script text window or in the inventory window.</summary>
// orig: sub_85F7F exe 0x7DEDF (portrait; matched, overlay 185): the portrait is loaded when it is not the cached one (the loader sub_85EBA:
// TextWindowArt.Portrait / EmptyPortrait); with the text window (DS:728C21) or the inventory window (3B6A:003C) open and a bitmap loaded, the
// bitmap is drawn at (16, 13), or at (260, 18) when the inventory window is open, frame 1 for portrait 0 and frame 0 for any other, and the
// screen is presented; tests: PortraitPlacementTests
public static class PortraitPlacement
{
    /// <summary>The text window's portrait frame position.</summary>
    public static readonly (int X, int Y) InTextWindow = (0x10, 0xD);

    /// <summary>The inventory window's portrait position.</summary>
    public static readonly (int X, int Y) InInventoryWindow = (0x104, 0x12);

    /// <summary>
    /// The top-left of the portrait, or null when neither window is open (nothing is drawn). The inventory window wins when both are open.
    /// </summary>
    public static (int X, int Y)? Where(bool textWindowOpen, bool inventoryWindowOpen) =>
        inventoryWindowOpen ? InInventoryWindow : textWindowOpen ? InTextWindow : null;

    /// <summary>The frame of the portrait's bitmap: 1 for portrait 0 (the empty frame), 0 for a character's portrait.</summary>
    public static int Frame(int portrait) => portrait == 0 ? 1 : 0;
}
