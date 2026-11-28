namespace DarkSun.Core.Frontend;

/// <summary>The palette indexes the screens' text and cells are drawn with.</summary>
// orig: the colour arguments 0xFF, 0xFE and 0x14 of the screens' text drawing (the sheet, the party screens, the inventory and the pickers)
public static class GuiColor
{
    /// <summary>The index that is not drawn.</summary>
    public const int Transparent = 0xFF;

    /// <summary>The ink of the screens' text.</summary>
    public const int Font = 0xFE;

    /// <summary>The shade of the screens' text.</summary>
    public const int FontShade = 0x14;
}
