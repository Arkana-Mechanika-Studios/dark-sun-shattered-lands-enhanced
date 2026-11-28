namespace DarkSun.Core.World.Inventory;

/// <summary>The colour a class name is written in on the character screens.</summary>
public static class ClassColours
{
    /// <summary>
    /// The palette index of a class id: the ids 1..16 repeat in groups of four (1, 5 and 13 are 0x27; 2, 6 and 14 are 0x40; 3, 7 and 15 are 0x4D; 4, 8 and 16
    /// are 0x38); every other id, 9..12 included, takes the interface's text colour.
    /// </summary>
    /// <param name="classId">the class id of the character record (bytes +33..+35)</param>
    /// <param name="textColor">the interface's text colour (DS:326E)</param>
    // orig: sub_7BA19 exe 0x72D29 (matched); tests: ClassColoursTests
    // C: the id is a signed 16-bit int (the callers pass a sign-extended byte)
    public static int Of(int classId, int textColor) => (short)classId switch
    {
        1 or 5 or 13 => 0x27,
        2 or 6 or 14 => 0x40,
        3 or 7 or 15 => 0x4D,
        4 or 8 or 16 => 0x38,
        _ => textColor,
    };
}
