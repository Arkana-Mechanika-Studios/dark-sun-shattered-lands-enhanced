namespace DarkSun.Core.Frontend;

/// <summary>
/// The four-letter kind tags of the GUI resources and controls, as the game's files spell them (the original's tag dwords, little-endian:
/// "BUTN" 0x4E545542, "EBOX" 0x584F4245, "APFM" 0x4D465041, "MENU", "WIND").
/// </summary>
// orig: the tag dwords at +4 of the resource records and window entries the GUI manager compares (sub_357AE, sub_3A5F6 and their callers)
public static class GuiControlTag
{
    /// <summary>A push button.</summary>
    public const string Button = "BUTN";

    /// <summary>A text box.</summary>
    public const string Ebox = "EBOX";

    /// <summary>A control with handlers (the picture buttons and cells of the screens); the tag spells "APFM".</summary>
    public const string Apfm = "APFM";

    /// <summary>A menu.</summary>
    public const string Menu = "MENU";

    /// <summary>An icon resource (a picture a button or menu shows).</summary>
    public const string Icon = "ICON";

    /// <summary>The window's own body.</summary>
    public const string Window = "WIND";
}
