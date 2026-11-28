namespace DarkSun.Core.Cinematics;

/// <summary>
/// The video the transition effects copy between: the graphics surfaces of the original (handles into the surface table) and their pixels.
/// </summary>
// orig: the surface routines the transition overlay calls; the host implements them over its canvas (replaced.csv names IndexedCanvas for the copy)
public interface ITransitionVideo
{
    /// <summary>Makes a surface of its own, with room for a rectangle of the screen.</summary>
    /// <returns>the handle, or -1 when there is no room</returns>
    // orig: sub_1BFA8 exe 0x113A8 (GraphicsSurfaces.Create; replaced.csv: a new canvas)
    int CreateSurface(ScreenRect area);

    /// <summary>Makes a surface of a rectangle of another surface.</summary>
    /// <returns>the handle, or -1 when the rectangle is not inside the parent</returns>
    // orig: sub_1C02D exe 0x1142D (owned by the graphics port)
    int CreateSubSurface(int parent, ScreenRect area);

    /// <summary>Moves the left edge of a surface (a sub-surface then looks at another slice of its parent).</summary>
    // orig: sub_1DA3F exe 0x12E3F (GraphicsSurfaces.SetLeft)
    void SetSurfaceLeft(int surface, short value);

    /// <summary>Moves the right edge of a surface.</summary>
    // orig: sub_1DA58 exe 0x12E58 (GraphicsSurfaces.SetRight)
    void SetSurfaceRight(int surface, short value);

    /// <summary>Moves the top edge of a surface.</summary>
    // orig: sub_1DA71 exe 0x12E71 (GraphicsSurfaces.SetTop)
    void SetSurfaceTop(int surface, short value);

    /// <summary>Moves the bottom edge of a surface.</summary>
    // orig: sub_1DA8A exe 0x12E8A (GraphicsSurfaces.SetBottom)
    void SetSurfaceBottom(int surface, short value);

    /// <summary>Copies a surface onto another of the same size.</summary>
    // orig: sub_2D163 exe 0x22563 (replaced.csv)
    void CopySurface(int source, int destination);

    /// <summary>Gives a surface back.</summary>
    // orig: gfx_release_surface sub_2D205 exe 0x22605 (GraphicsSurfaces.Release)
    void ReleaseSurface(int surface);

    /// <summary>The colour of a pixel.</summary>
    // orig: sub_1C418 exe 0x11818
    int GetPixel(int surface, int x, int y);

    /// <summary>Sets the colour of a pixel.</summary>
    // orig: sub_1C2F4 exe 0x116F4
    void PutPixel(int surface, int x, int y, int colour);
}

/// <summary>The integer line generator the effects trace their edges with.</summary>
// orig: sub_18B92 (sets the output buffer and its size in bytes) and sub_18AFE (the point list), the world port's
public interface ILineTracer
{
    /// <summary>
    /// The points of the line from the first point to the second, in order, both ends included.
    /// </summary>
    /// <param name="x1">the first point's x</param>
    /// <param name="y1">the first point's y</param>
    /// <param name="x2">the second point's x</param>
    /// <param name="y2">the second point's y</param>
    /// <param name="capacityBytes">the size of the buffer the points go into, four bytes a point</param>
    /// <returns>the points, or null when the generator reports its sentinel (the line does not fit or is empty)</returns>
    IReadOnlyList<(short X, short Y)>? Trace(int x1, int y1, int x2, int y2, int capacityBytes);
}
