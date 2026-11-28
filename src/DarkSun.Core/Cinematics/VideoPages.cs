namespace DarkSun.Core.Cinematics;

/// <summary>
/// The two screen pages the cinematic code draws on, by their handles in the graphics surface table (the first two slots).
/// </summary>
// UNCERTAIN: the roles come from the callers: a movie frame is drawn straight onto page 0 and a still onto page 1 before the pages are flipped
// (the page flip, sub_1F014 with -1, swaps the two pages' memory), so 0 is the page the player sees and 1 the page drawn behind it.
public static class VideoPages
{
    /// <summary>The page the player sees.</summary>
    public const int Visible = 0;

    /// <summary>The page drawn behind it.</summary>
    public const int Hidden = 1;
}
