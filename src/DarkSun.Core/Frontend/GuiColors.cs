namespace DarkSun.Core.Frontend;

/// <summary>The ten palette indices the GUI widgets paint with (the words at DS:A1BF..A1D1, two bytes apart), set one at a time.</summary>
// orig: sub_356B8 exe 0x2AAB8 matched; tests: PrimitivesTests
// VERIFIED: 6 original cases oracle/contracts/unverified/numeric-boundaries.json (NumericBoundariesReplayTests); ported from the matched C. The roles of the ten slots are not named by the source (the widget draw routine sub_38665 reads slots 0, 1, 2, 4, 5 and 6).
public sealed class GuiColors
{
    /// <summary>The number of colour slots.</summary>
    public const int Count = 10;

    private readonly short[] _colors = new short[Count];

    /// <summary>The colour in a slot.</summary>
    public short this[int slot] => _colors[slot];

    /// <summary>The values the game's start-up gives the slots (9 is left at 0); the GUI stack starts with them.</summary>
    // orig: sub_60CF5 (ovl_155, matched C), after the GUI is installed: sub_356B8 of (slot 0, 0x12), (8, 0x34), (7, 0), (1, 0x14), (2, 0x18), (3, 0x1D), (6, 0x1B), (5, 0xFE), (4, 0x34)
    public void SetStartUp()
    {
        foreach (var (slot, color) in new (int, short)[] { (0, 0x12), (8, 0x34), (7, 0), (1, 0x14), (2, 0x18), (3, 0x1D), (6, 0x1B), (5, 0xFE), (4, 0x34) })
        {
            Set(slot, color);
        }
    }

    /// <summary>Sets a slot; a slot outside 0..9 changes nothing.</summary>
    /// <returns>0 always</returns>
    // orig: sub_356B8 exe 0x2AAB8 matched; tests: PrimitivesTests
    public int Set(int slot, short color)
    {
        if ((uint)slot < Count)
        {
            _colors[slot] = color;
        }
        return 0;
    }
}
