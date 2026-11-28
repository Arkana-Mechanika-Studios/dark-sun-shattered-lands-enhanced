namespace DarkSun.Core.Frontend;

// The drawing of the highlight: a one-pixel-wide vertical line at the caret of the box that has the keyboard, with the two surfaces that hold the pixels under it.
public sealed partial class GuiEboxHighlight
{
    /// <summary>The GUI colour slot the caret line is drawn in (the word at DS:A1C7).</summary>
    public const int CaretColorSlot = 4;

    private const int CaretWidth = 2;
    private const int DrawSurfaceError = 0x13;

    /// <summary>The caret's x on the screen (the word at DS:A1B5).</summary>
    // UNCERTAIN: the name; sub_3D406 (DrawCaret) reads it as the column of the line and as the left edge of the 2-pixel surface over it. The routine that sets it (the blink timer sub_3D6AB) is not ported
    public short CaretX { get; set; }

    /// <summary>The y of the caret's lowest pixel, relative to the window (the word at DS:A1B7).</summary>
    // UNCERTAIN: the name; the window's clip bounds top is added to it for the surface over the screen
    public short CaretY { get; set; }

    /// <summary>The caret's height in pixels (the word at DS:A1B3).</summary>
    // UNCERTAIN: the name; the line runs from y - (height - 1) to y
    public short CaretHeight { get; set; }

    /// <summary>
    /// Draws the highlight's caret on the screen, if the highlight is on and belongs to the box: the pixels under the line are saved into a surface of their own (the surface over
    /// the screen is made again, the old pair being removed first) and the line is drawn in the caret colour on the whole of screen page 0, with the software cursor taken off the
    /// screen before and drawn again after.
    /// </summary>
    /// <param name="box">the box the highlight is drawn for</param>
    /// <param name="page">the drawing page the surface over the screen is made on (the word at DS:A05D)</param>
    /// <param name="context">the drawing context: the clip list and origin are set to the box's text area inside the window, the draw surface is swapped, and everything is put back</param>
    /// <param name="shapes">the line drawing</param>
    /// <param name="colors">the GUI colours; the caret uses slot <see cref="CaretColorSlot"/></param>
    /// <param name="errors">the GUI error state a surface that could not be made is reported to</param>
    /// <returns>0, or -1 when a surface could not be made (the drawing context is then left set to the box)</returns>
    // orig: sub_3D406 exe 0x32806 asm (checked against the disassembly; the matched C drops the arguments of the pixel copy); tests: GuiEboxHighlightCaretTests
    // C: nothing is drawn unless the mode, the box, the target and the argument are all set and the argument is the highlight's box. The context is saved, the clip list becomes the box's
    // text area moved by the target's origin and cut to the target's clip, and the origin is the target's; the earlier pair of surfaces is removed (sub_3D610) when the screen-area surface exists.
    // The surface over the screen is page + left = x, top = y - (height - 1) + the bounds top of the target's clip (the word at +0x10 of the window record), right = x + 1,
    // bottom = y + that top; the saved-pixel surface is 2 x height (0, 0, 1, height - 1). Both are made before the cursor is erased and the screen pixels are copied into the saved surface.
    // A failure of either leaves the error code 0x13 and answers -1 with the context still set and nothing restored. The line is drawn on a sub-surface made over the whole of page 0
    // (0, 0, 319, 199), which is released afterwards; the draw surface is put back whether or not that sub-surface could be made. The cursor is drawn again (unconditionally), the context
    // restored. The redraw word DS:38D2 is saved and restored around the drawing; the host's primitives do not touch it, so that is a no-op here.
    // C: y - (height - 1) and the sums with the window's clip top are 16-bit words. The two rectangle settings in the original (a pixel rectangle that nothing reads) are not made.
    // DIVERGENCE: only a window can be the target (the original's pointer is the window record); another target draws nothing.
    public int DrawCaret(GuiEbox? box, int page, IGuiDrawContext context, IGuiWidgetPainter shapes, GuiColors colors, GuiErrorState errors)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(shapes);
        ArgumentNullException.ThrowIfNull(colors);
        ArgumentNullException.ThrowIfNull(errors);
        if (Mode == 0 || Box is null || Target is not GuiOpenWindow window || box is null || !ReferenceEquals(box, Box))
        {
            return 0;
        }
        var saved = new SavedDrawContext();
        context.Save(saved);
        var clip = new GuiRegion();
        clip.SetToRectangle(box.TextArea);
        GuiRegion.Translate(clip, window.X, window.Y, clip);
        GuiRegion.Intersect(clip, window.Clip, clip);
        context.LoadClip(clip);
        context.SetOrigin(window.X, window.Y);
        if (ScreenArea != -1)
        {
            Remove(box);
        }
        var windowTop = window.Clip.Bounds.Top;
        var height = (short)(CaretHeight - 1);
        var top = (short)(CaretY - height);
        ScreenArea = surfaces.CreateSubSurface(page, CaretX, (short)(top + windowTop), (short)(CaretX + 1), (short)(CaretY + windowTop));
        if (ScreenArea == -1)
        {
            errors.Code = DrawSurfaceError;
            return -1;
        }
        SavedPixels = surfaces.CreateSurface(0, 0, CaretWidth - 1, height);
        if (SavedPixels == -1)
        {
            errors.Code = DrawSurfaceError;
            return -1;
        }
        cursor.Erase();
        surfaces.CopyPixels(ScreenArea, SavedPixels);
        var previous = context.DrawSurface;
        context.DrawSurface = surfaces.CreateSubSurface(0, 0, 0, 319, 199);
        if (context.DrawSurface != -1)
        {
            shapes.Line(CaretX, top, CaretX, CaretY, colors[CaretColorSlot]);
            surfaces.DeleteSurface(context.DrawSurface);
        }
        context.DrawSurface = previous;
        cursor.Draw();
        context.Restore(saved);
        return 0;
    }
}
