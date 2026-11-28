namespace DarkSun.Core.Cinematics;

/// <summary>
/// The data the screen transition effects (wipes, slides and the iris) share: the wipe rectangle now and before, and the size words of the effect.
/// </summary>
// orig: DS:34B4..34BA and DS:34F4..34FA (rectangles) and the words 40E0:0000..0008 of the transition overlay; tests: TransitionTests
public sealed class TransitionState
{
    /// <summary>The rectangle of the screen the effect has reached now (-1 in a word: not set).</summary>
    // orig: four words DS:34B4 (left), 34B6 (top), 34B8 (right), 34BA (bottom)
    public ScreenRect Current { get; set; }

    /// <summary>The rectangle before the last step (-1 in a word: not set).</summary>
    // orig: four words DS:34F4 (left), 34F6 (top), 34F8 (right), 34FA (bottom)
    public ScreenRect Previous { get; set; }

    /// <summary>The 45-degree point's row offset, which the iris builders leave for the stepper: half the size for the ellipse.</summary>
    // UNCERTAIN: named from the circle builder (sub_95E50), which stores its octant's end point here and in <see cref="OctantX"/>; the ellipse builder
    // stores half of <see cref="Size"/> in both
    // orig: word 40E0:0000
    public short OctantY { get; set; }

    /// <summary>The 45-degree point's column offset.</summary>
    // orig: word 40E0:0002
    public short OctantX { get; set; }

    /// <summary>How far the effect reaches vertically.</summary>
    // UNCERTAIN: the slide builder draws a line from the screen edge to this far along the other axis, and the ellipse builder uses it as the vertical
    // radius; what sets it is in the effect's stepper
    // orig: word 40E0:0004
    public short ExtentY { get; set; }

    /// <summary>How far the effect reaches horizontally (the horizontal radius of the ellipse).</summary>
    // orig: word 40E0:0006
    public short ExtentX { get; set; }

    /// <summary>The effect's current size (the iris radius, 189 at the start).</summary>
    // orig: word 40E0:0008
    public short Size { get; set; }

    /// <summary>The size the opening circle's last step reached (0: none yet).</summary>
    // orig: word DS:34EC, written by sub_9653B; tests: TransitionTests
    public short OpeningCircleSize { get; set; }

    /// <summary>The box the opening circle's last step uncovered up to.</summary>
    // orig: four words DS:9D0C..9D12 (left, top, right, bottom), written by sub_9653B
    public ScreenRect OpeningCircleBox { get; set; }

    /// <summary>The size the closing circle's last step reached (0: none yet).</summary>
    // orig: word DS:34EE, written by sub_966AD
    public short ClosingCircleSize { get; set; }

    /// <summary>The box the closing circle's last step left uncovered.</summary>
    // orig: four words DS:9D14..9D1A, written by sub_966AD
    public ScreenRect ClosingCircleBox { get; set; }

    /// <summary>The horizontal extent the opening ellipse's last step reached (0: none yet).</summary>
    // orig: word DS:34F0, written by sub_96827
    public short OpeningEllipseExtent { get; set; }

    /// <summary>The box the opening ellipse's last step uncovered up to.</summary>
    // orig: four words DS:9D1C..9D22, written by sub_96827
    public ScreenRect OpeningEllipseBox { get; set; }

    /// <summary>The horizontal extent the closing ellipse's last step reached (0: none yet).</summary>
    // orig: word DS:34F2, written by sub_9699F
    public short ClosingEllipseExtent { get; set; }

    /// <summary>The box the closing ellipse's last step left uncovered.</summary>
    // orig: four words DS:9D24..9D2A, written by sub_9699F
    public ScreenRect ClosingEllipseBox { get; set; }
}
