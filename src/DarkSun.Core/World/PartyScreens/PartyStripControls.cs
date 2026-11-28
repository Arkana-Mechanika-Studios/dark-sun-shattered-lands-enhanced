namespace DarkSun.Core.World.PartyScreens;

/// <summary>The controls the party strip of the character screens is made of: the four portraits, the rows under them, the name header and its two labels.</summary>
// orig: the control ids of the screens' shared strip (the effect, spell, statistics and inventory screens and the party strip all use the same ids)
public static class PartyStripControls
{
    /// <summary>The first of the four portrait buttons (party members 0..3, ids 0x2C24..0x2C27); the member's number is added.</summary>
    public const int FirstPortrait = 0x2C24;

    /// <summary>The first of the four mode buttons under the portraits (ids 0x2C2D..0x2C30).</summary>
    public const int ModeRow = 0x2C2D;

    /// <summary>The first of the four status-mark toggles (ids 0x2C31..0x2C34), the computer-control toggles of the party strip.</summary>
    public const int MarkRow = 0x2C31;

    /// <summary>The text box the selected member's name is put in (the header shows it).</summary>
    public const int NameBox = 0xFA3;

    /// <summary>The header button that shows the selected member's name.</summary>
    public const int Header = 0x2C36;

    /// <summary>The first label next to the header (the spell kind, or the picks left of a picker).</summary>
    public const int HeaderLabelA = 0x2C37;

    /// <summary>The second label next to the header (the spell level, or the power group's name).</summary>
    public const int HeaderLabelB = 0x2C38;
}
