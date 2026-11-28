namespace DarkSun.Core.Frontend;

/// <summary>
/// The key words of the original's keyboard: the BIOS key word, the scan code in the high byte and the character (or 0 for an extended
/// key) in the low byte, as the GUI's key messages carry them. Not the host's SDL key symbols (those are the host's SdlKey names).
/// </summary>
// orig: the key words the GUI loops compare (the roster, save menu, string dialog, ebox, automap and the scene's key table sub_79E43)
public static class BiosKey
{
    /// <summary>The key word of Escape.</summary>
    public const int Escape = 0x011B;

    /// <summary>The key word of Enter (Return).</summary>
    public const int Enter = 0x1C0D;

    /// <summary>The key word of the space bar.</summary>
    public const int Space = 0x3920;

    /// <summary>The key word of the up arrow.</summary>
    public const int Up = 0x4800;

    /// <summary>The key word of the down arrow.</summary>
    public const int Down = 0x5000;

    /// <summary>The key word of the left arrow.</summary>
    public const int Left = 0x4B00;

    /// <summary>The key word of the right arrow.</summary>
    public const int Right = 0x4D00;

    /// <summary>The key word of Home.</summary>
    public const int Home = 0x4700;

    /// <summary>The key word of End.</summary>
    public const int End = 0x4F00;

    /// <summary>The key word of Page Up.</summary>
    public const int PageUp = 0x4900;

    /// <summary>The key word of Page Down.</summary>
    public const int PageDown = 0x5100;

    /// <summary>The key word of Delete.</summary>
    public const int Delete = 0x5300;

    /// <summary>The key word of Backspace.</summary>
    public const int Backspace = 0x0E08;

    /// <summary>The key word of Alt-X.</summary>
    public const int AltX = 0x2D00;

    /// <summary>The key word of Control-C.</summary>
    public const int ControlC = 0x2E03;

    /// <summary>The key word of Tab.</summary>
    public const int Tab = 0x0F09;

    /// <summary>The key word of the equals sign.</summary>
    public const int EqualsSign = 0x0D3D;

    /// <summary>The key word of the question mark.</summary>
    public const int Question = 0x353F;

    /// <summary>The key word of F1.</summary>
    public const int F1 = 0x3B00;

    /// <summary>The key word of F2.</summary>
    public const int F2 = 0x3C00;

    /// <summary>The key word of F3.</summary>
    public const int F3 = 0x3D00;

    /// <summary>The key word of F4.</summary>
    public const int F4 = 0x3E00;

    /// <summary>The key word of F5.</summary>
    public const int F5 = 0x3F00;

    /// <summary>The key word of F6.</summary>
    public const int F6 = 0x4000;

    /// <summary>The key word of the digit 1.</summary>
    public const int One = 0x0231;

    /// <summary>The key word of the digit 2.</summary>
    public const int Two = 0x0332;

    /// <summary>The key word of the digit 3.</summary>
    public const int Three = 0x0433;

    /// <summary>The key word of the digit 4.</summary>
    public const int Four = 0x0534;

    /// <summary>The key word of the capital Q.</summary>
    public const int UpperQ = 0x1051;

    /// <summary>The key word of the lower-case q.</summary>
    public const int LowerQ = 0x1071;

    /// <summary>The key word of the capital W.</summary>
    public const int UpperW = 0x1157;

    /// <summary>The key word of the lower-case w.</summary>
    public const int LowerW = 0x1177;

    /// <summary>The key word of the capital T.</summary>
    public const int UpperT = 0x1454;

    /// <summary>The key word of the lower-case t.</summary>
    public const int LowerT = 0x1474;

    /// <summary>The key word of the capital A.</summary>
    public const int UpperA = 0x1E41;

    /// <summary>The key word of the lower-case a.</summary>
    public const int LowerA = 0x1E61;

    /// <summary>The key word of the capital S.</summary>
    public const int UpperS = 0x1F53;

    /// <summary>The key word of the lower-case s.</summary>
    public const int LowerS = 0x1F73;

    /// <summary>The key word of the capital G.</summary>
    public const int UpperG = 0x2247;

    /// <summary>The key word of the lower-case g.</summary>
    public const int LowerG = 0x2267;

    /// <summary>The key word of the capital H.</summary>
    public const int UpperH = 0x2348;

    /// <summary>The key word of the lower-case h.</summary>
    public const int LowerH = 0x2368;

    /// <summary>The key word of the capital M.</summary>
    public const int UpperM = 0x324D;

    /// <summary>The key word of the lower-case m.</summary>
    public const int LowerM = 0x326D;
}
