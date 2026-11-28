namespace DarkSun.Core.World;

/// <summary>The scroll cache's strip, moved back by the margin the cache keeps beyond the screen.</summary>
public static class ScrollStrip
{
    private const short Margin = 0x40;

    /// <summary>
    /// Adjusts the origin of a strip when the scroll cache is on and the direction's byte is negative: an origin that stays inside the margin
    /// is moved back by what is left of the margin; one that does not is set to 0 and the second cell takes the negated overshoot.
    /// </summary>
    /// <param name="enabled">the scroll cache word (DS:2F44)</param>
    /// <param name="scale">the step word DS:9B5A (<see cref="CameraScroll.StepY"/>; DS:9B5C for the x strips)</param>
    /// <param name="direction">the direction byte, signed</param>
    /// <param name="origin">the strip's origin, adjusted in place</param>
    /// <param name="overshoot">receives the overshoot when the origin is cut</param>
    // orig: sub_31F03 exe 0x27303 (matched C, seg 2191): both cells are words; nothing happens when the cache word is 0 or the byte is 0 or more
    // C: all the arithmetic is on signed words except the sum of the overshoot, which is unsigned and negated back to a word
    // UNCERTAIN: the cells' meaning (the origin and the width of a cache strip); its caller is the scroll redraw sub_31F58 (CameraScroll.Redraw), which also uses it for the x strips (sub_31EB9)
    public static void Adjust(bool enabled, short scale, sbyte direction, ref short origin, ref short overshoot)
    {
        if (!enabled || direction >= 0)
        {
            return;
        }
        var inside = (short)(origin - Margin);
        if ((short)-scale <= inside)
        {
            origin = (short)(origin - (short)(Margin - scale));
            return;
        }
        overshoot = (short)-(ushort)(inside + scale);
        origin = 0;
    }
}
