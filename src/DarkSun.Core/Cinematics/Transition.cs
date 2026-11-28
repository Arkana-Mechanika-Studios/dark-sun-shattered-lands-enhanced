namespace DarkSun.Core.Cinematics;

/// <summary>
/// The screen transition effects (wipes, slides and the iris): they work out which part of the screen an effect step uncovers and copy it from one
/// screen page to the other. This file has the copy routines every effect uses; <c>Transition.Wipes.cs</c> has the routines that choose what to copy
/// and <c>Transition.Edges.cs</c> the builders of the edge tables. The effects' own steppers are not part of these files.
/// </summary>
// orig: the transition overlay (overlay 202); its near routines are called here by the offsets they have in the file
public sealed partial class Transition
{
    private readonly TransitionState _state;
    private readonly ITransitionVideo _video;
    private readonly ILineTracer _tracer;
    private readonly Movie? _movie;

    /// <summary>The effects over a state, the video they copy and the line generator they trace with.</summary>
    /// <param name="state">the effects' data</param>
    /// <param name="video">the surfaces they copy between</param>
    /// <param name="tracer">the line generator</param>
    /// <param name="movie">the player the effects run in (they read their operands from its script, poll its keyboard and wait on its tick counter);
    /// only the effects need it</param>
    public Transition(TransitionState state, ITransitionVideo video, ILineTracer tracer, Movie? movie = null)
    {
        _state = state;
        _video = video;
        _tracer = tracer;
        _movie = movie;
    }

    private Movie Player => _movie ?? throw new InvalidOperationException("the transition effects run inside a movie player");

    /// <summary>Limits a word to the range 0 to a maximum (signed compares: a negative word becomes 0).</summary>
    /// <param name="value">the word, changed in place</param>
    /// <param name="maximum">the largest value allowed</param>
    // orig: sub_976D3 exe 0x907E3 matched; tests: TransitionTests
    public static void Clamp(ref short value, int maximum)
    {
        if (value < 0)
        {
            value = 0;
        }
        if (value > maximum)
        {
            value = (short)maximum;
        }
    }

    /// <summary>A handler that does nothing and answers 1.</summary>
    /// <returns>1</returns>
    // orig: sub_95E48 exe 0x8EF58 matched (one of the four routines that share the constant-success body); tests: TransitionTests
    public static int Succeed() => 1;

    /// <summary>
    /// Copies the pixels of a rectangle, one by one, from a surface to the hidden page (nothing when the rectangle is empty).
    /// </summary>
    /// <param name="surface">the surface to read</param>
    /// <param name="left">the left edge</param>
    /// <param name="top">the top edge</param>
    /// <param name="right">the right edge, inclusive</param>
    /// <param name="bottom">the bottom edge, inclusive</param>
    // orig: sub_97685 exe 0x90795 matched (a ported callee of the exposed-area routines); tests: TransitionTests
    public void CopyPixels(int surface, int left, int top, int right, int bottom)
    {
        if (left > right || top > bottom)
        {
            return;
        }
        for (var y = top; y <= bottom; y++)
        {
            for (var x = left; x <= right; x++)
            {
                _video.PutPixel(VideoPages.Hidden, x, y, _video.GetPixel(surface, x, y));
            }
        }
    }

    /// <summary>
    /// Copies a rectangle from one surface to the same place on another; when the rectangle is not inside either surface the whole surface is copied.
    /// </summary>
    // orig: sub_976EF exe 0x907FF matched (a ported callee of the wipe routines); tests: TransitionTests
    public void CopyRectangle(int source, int destination, ScreenRect area)
    {
        var from = _video.CreateSubSurface(source, area);
        var to = _video.CreateSubSurface(destination, area);
        if (from == -1 || to == -1)
        {
            _video.CopySurface(source, destination);
        }
        else
        {
            _video.CopySurface(from, to);
        }
        if (to != -1)
        {
            _video.ReleaseSurface(to);
        }
        if (from != -1)
        {
            _video.ReleaseSurface(from);
        }
    }

    /// <summary>Copies two rectangles from one surface to the same places on another; when any is not inside the surfaces the whole surface is copied.</summary>
    // orig: sub_97756 exe 0x90866 matched (a ported callee of the wipe routines); tests: TransitionTests
    // C: the four sub-surfaces are made first, and when any failed the ones that were made are not released (the original leaks their slots)
    public void CopyTwoRectangles(int source, int destination, ScreenRect first, ScreenRect second)
    {
        var fromFirst = _video.CreateSubSurface(source, first);
        var toFirst = _video.CreateSubSurface(destination, first);
        var fromSecond = _video.CreateSubSurface(source, second);
        var toSecond = _video.CreateSubSurface(destination, second);
        if (fromFirst == -1 || toFirst == -1 || fromSecond == -1 || toSecond == -1)
        {
            _video.CopySurface(source, destination);
            return;
        }
        _video.CopySurface(fromFirst, toFirst);
        _video.CopySurface(fromSecond, toSecond);
        _video.ReleaseSurface(toSecond);
        _video.ReleaseSurface(fromSecond);
        _video.ReleaseSurface(toFirst);
        _video.ReleaseSurface(fromFirst);
    }

    /// <summary>Copies four rectangles from one surface to the same places on another; when any is not inside the surfaces the whole surface is copied.</summary>
    // orig: sub_9781C exe 0x9092C matched (a ported callee of the wipe routines); tests: TransitionTests
    // C: the eight sub-surfaces are made first, and when any failed the ones that were made are not released (the original leaks their slots)
    public void CopyFourRectangles(int source, int destination, ScreenRect first, ScreenRect second, ScreenRect third, ScreenRect fourth)
    {
        var fromFirst = _video.CreateSubSurface(source, first);
        var toFirst = _video.CreateSubSurface(destination, first);
        var fromSecond = _video.CreateSubSurface(source, second);
        var toSecond = _video.CreateSubSurface(destination, second);
        var fromThird = _video.CreateSubSurface(source, third);
        var toThird = _video.CreateSubSurface(destination, third);
        var fromFourth = _video.CreateSubSurface(source, fourth);
        var toFourth = _video.CreateSubSurface(destination, fourth);
        if (fromFirst == -1 || toFirst == -1 || fromSecond == -1 || toSecond == -1
            || fromThird == -1 || toThird == -1 || fromFourth == -1 || toFourth == -1)
        {
            _video.CopySurface(source, destination);
            return;
        }
        _video.CopySurface(fromFirst, toFirst);
        _video.CopySurface(fromSecond, toSecond);
        _video.CopySurface(fromThird, toThird);
        _video.CopySurface(fromFourth, toFourth);
        _video.ReleaseSurface(toFourth);
        _video.ReleaseSurface(fromFourth);
        _video.ReleaseSurface(toThird);
        _video.ReleaseSurface(fromThird);
        _video.ReleaseSurface(toSecond);
        _video.ReleaseSurface(fromSecond);
        _video.ReleaseSurface(toFirst);
        _video.ReleaseSurface(fromFirst);
    }
}
