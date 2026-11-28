namespace DarkSun.Core.World.PartyScreens;

/// <summary>The control ids and picture chunk ids that several party screens use for the same thing.</summary>
// orig: the control ids and ICON chunk numbers the screens' callbacks and drawing routines compare and add to (the same numbers appear in each overlay)
public static class ScreenIds
{
    /// <summary>The first of the list controls (the six-cell container's cells, the spell and effect icons, the quick-spell slots); the others follow.</summary>
    public const int FirstListControl = 0x2BCD;

    /// <summary>The last of the list controls; the secondary owner's cell 35 is on it.</summary>
    public const int LastListControl = 0x2BEF;

    /// <summary>The control that closes a window (the container, the class window and the picker).</summary>
    public const int CloseControl = 0x4396;

    /// <summary>The window's body or item art control, which the pointer's motion and presses arrive on.</summary>
    public const int ArtControl = 0x3B60;

    /// <summary>The ICON chunk number of the first spell; a spell's descriptor is added to it.</summary>
    public const int SpellIconBase = 0x5208;

    /// <summary>The number added to a psionic power's descriptor (from 0x8A up) to get its ICON chunk, 0xBB8 for the first.</summary>
    public const int PsionicIconBase = 0xB2E;

    /// <summary>The ICON chunk of an empty or unknown entry.</summary>
    public const int UnknownIcon = 0x2B5F;
}
