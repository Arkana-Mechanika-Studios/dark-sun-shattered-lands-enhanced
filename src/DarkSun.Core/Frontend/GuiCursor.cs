namespace DarkSun.Core.Frontend;

/// <summary>
/// The surface table operations the software cursor and the text highlight use to save and restore the pixels under them. The host implements them over its
/// surfaces (<c>GuiSurfaceOps</c> in the presentation layer is the one over <c>GraphicsSurfaces</c> and <c>SurfaceCanvases</c>). A handle is a word; -1 (0xFFFF) means none.
/// </summary>
// the routines it stands for: gfx_create_sub sub_1C02D exe 0x1142D, gfx_surface_create sub_1BFA8 exe 0x113A8, gfx_delete_surface sub_1C0C5 exe 0x114C5, sub_1DBAE exe 0x12FAE (the surface copy)
public interface IGuiSurfaceOps
{
    /// <summary>Makes a sub-surface: a window onto a rectangle of a surface.</summary>
    /// <returns>the handle, or -1 when there is no free slot or the rectangle is outside the parent</returns>
    short CreateSubSurface(int parent, int left, int top, int right, int bottom);

    /// <summary>Makes a surface of its own from four corners.</summary>
    /// <returns>the handle, or -1 when there is no room</returns>
    short CreateSurface(int left, int top, int right, int bottom);

    /// <summary>Frees a surface.</summary>
    void DeleteSurface(int handle);

    /// <summary>Copies the pixels of the source surface onto the destination surface.</summary>
    void CopyPixels(int source, int destination);
}

/// <summary>What the software cursor draws with: the surface operations, the bitmap blit and measures, and the exclusive-or lines of the rubber band.</summary>
/// <typeparam name="TBitmap">the host's bitmap type (the original passes a far pointer to a bitmap resource)</typeparam>
// the routines it stands for: gfx_bitmap_width sub_20EC2 exe 0x162C2 and gfx_bitmap_height sub_20F1C exe 0x1631C (-1 for a frame the bitmap does not have), gfx_draw_bitmap_checked sub_2D220 exe 0x22620
public interface IGuiCursorSurfaces<in TBitmap> : IGuiSurfaceOps, IGuiBitmapPainter<TBitmap>, IGuiXorSurface
{
    /// <summary>The width of a frame of a bitmap, or -1 when it has no such frame.</summary>
    int BitmapWidth(TBitmap bitmap, uint frame);

    /// <summary>The height of a frame of a bitmap, or -1 when it has no such frame.</summary>
    int BitmapHeight(TBitmap bitmap, uint frame);
}

/// <summary>The two handlers a control keeps for the cursor while the pointer is pressed on it: a draw handler and an erase handler.</summary>
// orig: the dwords at +0x5E (called with the page, x and y) and +0x5A (called with nothing) of the control record the cursor kind 2 reaches through DS:E2D733
public interface IGuiCursorHandlers
{
    /// <summary>Calls the control's draw handler (+0x5E) with the page and the cursor position. The original does not test the handler for null.</summary>
    void Draw(GuiControlRecord? control, int page, int x, int y);

    /// <summary>Calls the control's erase handler (+0x5A).</summary>
    /// <returns>false when the control has none (the dword is null), true when the handler was called</returns>
    bool Erase(GuiControlRecord? control);
}

/// <summary>The cursor as the widgets that draw over it see it: it can be drawn and erased.</summary>
public interface IGuiCursor
{
    /// <summary>Draws the cursor (sub_3964D).</summary>
    void Draw();

    /// <summary>Erases the cursor (sub_3988F).</summary>
    void Erase();

    /// <summary>Draws the cursor unless the display flips between two pages that differ (sub_39628).</summary>
    void DrawIfPagesAgree();

    /// <summary>Erases the cursor unless the display flips between two pages that differ (sub_3986A).</summary>
    void EraseIfPagesAgree();
}

/// <summary>
/// The software cursor: a bitmap, a drag line or a drag rectangle drawn on the drawing page over the picture, with the pixels under a bitmap saved so that the erase
/// puts them back. The kind of cursor is the pointer's press state: 0 the cursor bitmap, 2 the remembered control's own handlers, 3 a rubber band (a line when the repeat
/// word is 1, a rectangle when it is 2), any other value (but -1, which draws nothing) a frame of the default cursor bitmap.
/// </summary>
/// <typeparam name="TBitmap">the host's bitmap type</typeparam>
// orig: gui_draw_cursor sub_3964D exe 0x2EA4D asm; gui_erase_cursor sub_3988F exe 0x2EC8F asm; the cells are DS:3C46 (no drawing), DS:3C48 (no erasing), DS:3C4A (page flipping),
// DS:3CD0 and DS:3CD2 (the two pages), DS:A05D (the drawing page), DS:A167 / A16B / E2D733 (GuiPointerState), DS:43F766 / A139 (the cursor), DS:5396F9 / CE1D89 (the mouse),
// DS:76F285 / C3CBE0 (the drag start), DS:57F2DE / 953D6F / 06ADF8 / DE7626 / 30C1DC / C0A8B2 (what was drawn last), DS:56E4FE / EEE0DF (the saved-pixel surfaces),
// DS:A16F / 6DFE64 / A173 / A17B (the bitmaps), DS:D2A1F5 / 7DC9C6 (the screen's right and bottom) and DS:38D2 (the redraw flag the routines keep)
// UNCERTAIN: the names of the cells are read from these routines; the cursor position, the mouse and the drag start are written by code that is not ported (the mouse driver
// poll, sub_411AE, and the drag start). The two font-selection calls around the control handlers (sub_3591B and sub_358F3) are the per-renderer font selection of
// replaced.csv and are not made.
public sealed partial class GuiCursor<TBitmap>(IGuiCursorSurfaces<TBitmap> surfaces, IGuiCursorHandlers handlers, GuiPointerState pointer, GuiColors colors) : IGuiCursor, IGuiMouseCursor
    where TBitmap : class
{
    private const int FirstReleasableHandle = 2;

    // what the host's one page holds of the bitmap cursor: unknown (nothing drawn through this object yet), drawn (its pixels are on the page, the saved ones in a surface) or restored (taken off)
    private enum PageState { Unknown, Drawn, Restored }

    private PageState _pageState;

    /// <summary>Whether the bitmap cursor's pixels are on the page now (drawn, and not erased since).</summary>
    // DIVERGENCE: not a cell of the original; the one-page host's drawings under the cursor take it off first while it is there (GuiStack.UnderCursor)
    public bool OnPage => _pageState == PageState.Drawn;

    /// <summary>
    /// The host draws on one page and never flips (the stack's setting). The nested erase and draw pairs of the original, which only work with the flip's two pages, are then made safe: a draw that
    /// finds the bitmap cursor still on the page takes it off first, and an erase that finds it already taken off does nothing. Off (the original's behaviour, which the unit and differential cases pin) by default.
    /// </summary>
    // DIVERGENCE: not in the original; see Draw and Erase
    public bool SinglePage { get; set; }

    /// <summary>The drawing page (DS:A05D).</summary>
    public short Page { get; set; }

    /// <summary>While nonzero the cursor is not drawn (DS:3C46).</summary>
    public short DrawLocked { get; set; }

    /// <summary>While nonzero the cursor is not erased (DS:3C48).</summary>
    public short EraseLocked { get; set; }

    /// <summary>Whether the display flips between two pages (DS:3C4A); the page-gated draw and erase act only when the pages agree.</summary>
    public short PageFlipping { get; set; }

    /// <summary>The first page of the flipping pair (DS:3CD0).</summary>
    public short ShownPage { get; set; }

    /// <summary>The second page of the flipping pair (DS:3CD2, the cell <c>DrawContext.PendingImage</c> holds).</summary>
    public short WorkPage { get; set; }

    /// <summary>The word the draw and erase keep unchanged across their work (DS:38D2); the drawing routines they call set it to ask for a redraw.</summary>
    // UNCERTAIN: the name; sub_3F3B7 (the present) tests and clears it, sub_39A8E and sub_71403 set it
    public short RedrawPending { get; set; }

    /// <summary>The cursor's x (DS:43F766).</summary>
    public short X { get; set; }

    /// <summary>The cursor's y (DS:A139).</summary>
    public short Y { get; set; }

    /// <summary>The mouse's x (DS:5396F9).</summary>
    public short MouseX { get; set; }

    /// <summary>The mouse's y (DS:CE1D89).</summary>
    public short MouseY { get; set; }

    /// <summary>The x where the drag began (DS:76F285).</summary>
    public short DragStartX { get; set; }

    /// <summary>The y where the drag began (DS:C3CBE0).</summary>
    public short DragStartY { get; set; }

    /// <summary>The right edge of the screen (DS:D2A1F5): a bitmap is cut off where it would pass it.</summary>
    public short ScreenRight { get; set; } = 319;

    /// <summary>The bottom edge of the screen (DS:7DC9C6).</summary>
    public short ScreenBottom { get; set; } = 199;

    /// <summary>The default cursor bitmap (DS:A16F); the kinds other than 0, 2 and 3 draw a frame of it.</summary>
    public TBitmap? DefaultBitmap { get; set; }

    /// <summary>The cursor bitmap in use (DS:6DFE64): the default one, or the one <see cref="SetBitmap"/> was given.</summary>
    public TBitmap? Bitmap { get; set; }

    /// <summary>Whether the cursor bitmap in use belongs to the cursor and is freed when it is replaced (DS:A173).</summary>
    // DIVERGENCE: the original frees such a bitmap with sub_3FB3C; a bitmap here is managed memory, so the flag is kept and nothing is freed.
    public bool OwnsBitmap { get; set; }

    /// <summary>The frame of <see cref="Bitmap"/> that kind 0 draws (the word at DS:A17B).</summary>
    public short Frame { get; set; }

    /// <summary>The kind of cursor drawn last, or -1 when none was (DS:30C1DC); the erase acts on this kind.</summary>
    public short DrawnKind { get; private set; } = -1;

    /// <summary>The cursor x it was drawn at (DS:57F2DE).</summary>
    public short DrawnX { get; private set; }

    /// <summary>The cursor y it was drawn at (DS:953D6F).</summary>
    public short DrawnY { get; private set; }

    /// <summary>The mouse x when it was drawn (DS:06ADF8).</summary>
    public short DrawnMouseX { get; private set; }

    /// <summary>The mouse y when it was drawn (DS:DE7626).</summary>
    public short DrawnMouseY { get; private set; }

    /// <summary>Set to 1 whenever a cursor was drawn (DS:C0A8B2); nothing ported reads it.</summary>
    // UNCERTAIN: the name and use; the start-up routine sets it to 1 and only the draw routine writes it
    public short Drawn { get; private set; } = 1;

    /// <summary>The surface over the screen rectangle under the cursor bitmap (DS:56E4FE), or -1.</summary>
    public short ScreenArea { get; private set; } = -1;

    /// <summary>The surface holding the saved pixels (DS:EEE0DF), or -1.</summary>
    public short SavedPixels { get; private set; } = -1;

    /// <summary>
    /// Draws the cursor of the pointer's kind on the drawing page. Nothing happens while drawing is locked. The surfaces of the earlier bitmap cursor are freed first.
    /// A bitmap kind saves the screen rectangle under the bitmap (the part inside the screen) into a surface of its own and draws the bitmap; the control kind calls the
    /// remembered control's draw handler; the rubber-band kind draws a line or a rectangle. The kind, the positions and the redraw word are recorded, except when a bitmap
    /// kind found nothing to draw.
    /// </summary>
    // orig: gui_draw_cursor sub_3964D exe 0x2EA4D asm (the far entry; the near entry 28D1:093D is the same code); tests: GuiCursorTests
    // C: every compare of a cell is a signed word compare; the bitmap's width and height are cut to the screen with 16-bit sums (x + width - screen right above 0 is taken off
    // the width), and the surface over the screen is made with the right and bottom corners x + width and y + height (one beyond the bitmap's last pixel, as the original
    // does). A surface handle above 1 is freed (the two screen pages, 0 and 1, never are). When the saved-pixel surfaces cannot be made nothing is drawn or saved,
    // but the cursor is still recorded as drawn.
    // C: the rectangle of the rubber band is made from the drag start and the cursor, smaller coordinates first.
    public void Draw()
    {
        if (DrawLocked != 0)
        {
            return;
        }
        var saved = RedrawPending;
        // DIVERGENCE (SinglePage): the original draws and erases in pairs that nest (a window's show erases, each of its buttons erases and draws, the show draws), which only works with the two pages of
        // the flip (the page-gated calls do nothing while the pages differ). The host's one page has no flip, so a draw that finds the bitmap cursor still on the page takes it off first: the saved
        // pixels then are the page's own and not the cursor's, and an erase that follows brings back the picture and not the cursor's earlier image
        if (SinglePage && PageFlipping == 0 && _pageState == PageState.Drawn && ScreenArea != -1 && SavedPixels != -1)
        {
            surfaces.CopyPixels(SavedPixels, ScreenArea);
            _pageState = PageState.Restored;
        }
        ReleaseSavedPixels();
        TBitmap? bitmap;
        short frame;
        switch (pointer.PressState)
        {
            case 0:
                bitmap = Bitmap;
                frame = Frame;
                break;
            case 2:
                handlers.Draw(pointer.Remembered, Page, X, Y);
                Record(saved);
                return;
            case 3:
                DrawBand();
                Record(saved);
                return;
            default:
                bitmap = DefaultBitmap;
                frame = (short)pointer.PressState;
                break;
        }
        if (pointer.PressState == -1 || bitmap is null)
        {
            return;
        }
        if (!Measure(bitmap, frame, X, Y, out var width, out var height))
        {
            return;
        }
        ScreenArea = surfaces.CreateSubSurface(Page, X, Y, (short)(X + width), (short)(Y + height));
        SavedPixels = surfaces.CreateSurface(0, 0, width, height);
        if (ScreenArea != -1 && SavedPixels != -1)
        {
            surfaces.CopyPixels(ScreenArea, SavedPixels);
            surfaces.DrawBitmap(Page, X, Y, 0, bitmap, (ushort)frame);
            _pageState = PageState.Drawn;
        }
        Record(saved);
    }

    /// <summary>
    /// Erases the cursor that was drawn: nothing happens while erasing is locked or when no cursor was drawn. A bitmap kind copies the saved pixels back (or, while the
    /// display flips between two pages and the cursor was drawn on the other one, copies the same rectangle from the work page to the shown page); the control kind calls
    /// the remembered control's erase handler; the rubber-band kind draws its line or rectangle again, which exclusive-ors it away.
    /// </summary>
    // orig: gui_erase_cursor sub_3988F exe 0x2EC8F asm (the far entry; the near entry 28D1:0B7F is the same code); tests: GuiCursorTests
    // C: the kind compared is the one recorded by the draw (DS:30C1DC); after the control and rubber-band kinds it is set to the pointer's current kind, whatever that is
    // (the original does the same); the control kind returns without restoring the redraw word, the rubber-band kind and the bitmap kinds restore it.
    // C: the rubber-band rectangle is made from the drag start and the position drawn last: the drag start is compared with the mouse position drawn last, and the other
    // corner is the cursor position drawn last (so the two are expected to agree); the line runs from the drag start to the cursor position drawn last.
    // C: the page-flip case recomputes the rectangle from the cursor bitmap (not from the kind drawn) and the position drawn last, makes a sub-surface of each page over it,
    // copies the work page's onto the shown page's and frees both (handles above 1).
    public void Erase()
    {
        if (EraseLocked != 0)
        {
            return;
        }
        var saved = RedrawPending;
        if (DrawnKind == -1)
        {
            return;
        }
        switch (DrawnKind)
        {
            case 2:
                if (handlers.Erase(pointer.Remembered))
                {
                    DrawnKind = (short)pointer.PressState;
                }
                return;
            case 3:
                EraseBand();
                DrawnKind = (short)pointer.PressState;
                RedrawPending = saved;
                return;
        }
        if (PageFlipping != 0 && ShownPage != WorkPage && WorkPage != Page)
        {
            CopyOtherPage(saved);
            return;
        }
        // DIVERGENCE (SinglePage): a second erase with no draw between (the nesting above) would put the saved pixels over whatever was drawn on the page since; it does nothing
        if (ScreenArea != -1 && SavedPixels != -1 && !(SinglePage && PageFlipping == 0 && _pageState == PageState.Restored))
        {
            surfaces.CopyPixels(SavedPixels, ScreenArea);
            _pageState = PageState.Restored;
        }
        RedrawPending = saved;
    }

    /// <summary>Draws the cursor unless the display flips between two pages that differ.</summary>
    // orig: sub_39628 exe 0x2EA28 matched; tests: GuiCursorTests
    // C: the flip flag is tested first; with it clear the cursor is drawn whatever the pages are.
    public void DrawIfPagesAgree()
    {
        if (PageFlipping == 0 || ShownPage == WorkPage)
        {
            Draw();
        }
    }

    /// <summary>Erases the cursor unless the display flips between two pages that differ.</summary>
    // orig: sub_3986A exe 0x2EC6A matched; tests: GuiCursorTests
    public void EraseIfPagesAgree()
    {
        if (PageFlipping == 0 || ShownPage == WorkPage)
        {
            Erase();
        }
    }

    /// <summary>Draws the cursor on a page: the drawing page is set to it for the drawing and put back.</summary>
    /// <param name="page">the page to draw on</param>
    /// <returns>0 always</returns>
    // orig: sub_39AF0 exe 0x2EEF0 asm (saves DS:A05D, stores the argument, calls the near draw 28D1:093D, restores); tests: GuiCursorTests
    public int DrawOnPage(int page)
    {
        var previous = Page;
        Page = (short)page;
        Draw();
        Page = previous;
        return 0;
    }

    /// <summary>Erases the cursor on a page: the drawing page is set to it for the erase and put back.</summary>
    /// <param name="page">the page to erase on</param>
    /// <returns>0 always</returns>
    // orig: sub_39B1B exe 0x2EF1B asm (saves DS:A05D, stores the argument, calls the near erase 28D1:0B7F, restores); tests: GuiCursorTests
    public int EraseOnPage(int page)
    {
        var previous = Page;
        Page = (short)page;
        Erase();
        Page = previous;
        return 0;
    }

    /// <summary>
    /// Changes the cursor bitmap: the old cursor is erased, the new bitmap (or, for null, the default one) becomes the one in use, and the cursor is drawn again.
    /// </summary>
    /// <param name="bitmap">the new cursor bitmap, or null for the default cursor</param>
    /// <param name="frame">the frame of the bitmap that is drawn (ignored for null, which uses frame 0)</param>
    /// <returns>0 always</returns>
    // orig: sub_39FF8 exe 0x2F3F8 asm; tests: GuiCursorTests
    // C: both branches set the ownership word to 0 (a bitmap given here is never freed by the cursor) and store the frame with a dword store that also clears the word after
    // it (DS:A17D), which nothing ported reads. The null branch frees the bitmap in use when the ownership word is set (which only other code sets); that is sub_3FB3C, managed here.
    public int SetBitmap(TBitmap? bitmap, int frame)
    {
        Erase();
        if (bitmap is null)
        {
            Bitmap = DefaultBitmap;
            OwnsBitmap = false;
            Frame = 0;
        }
        else
        {
            Bitmap = bitmap;
            OwnsBitmap = false;
            Frame = (short)(ushort)frame;
        }
        Draw();
        return 0;
    }

    private void ReleaseSavedPixels()
    {
        if (ScreenArea >= FirstReleasableHandle)
        {
            surfaces.DeleteSurface(ScreenArea);
        }
        if (SavedPixels >= FirstReleasableHandle)
        {
            surfaces.DeleteSurface(SavedPixels);
        }
        ScreenArea = -1;
        SavedPixels = -1;
    }

    // the width and height of a frame cut to the screen at a position: what passes the right or the bottom edge is taken off (16-bit sums); false when the frame
    // has no size (the test is made before the cut, so a cut that leaves nothing is not refused)
    private bool Measure(TBitmap bitmap, short frame, short x, short y, out short width, out short height)
    {
        width = (short)surfaces.BitmapWidth(bitmap, (ushort)frame);
        height = (short)surfaces.BitmapHeight(bitmap, (ushort)frame);
        if (width < 1 || height < 1)
        {
            return false;
        }
        var overWidth = (short)(x + width - ScreenRight);
        if (overWidth > 0)
        {
            width = (short)(width - overWidth);
        }
        var overHeight = (short)(y + height - ScreenBottom);
        if (overHeight > 0)
        {
            height = (short)(height - overHeight);
        }
        return true;
    }

    private void Record(short saved)
    {
        DrawnMouseX = MouseX;
        DrawnMouseY = MouseY;
        DrawnX = X;
        DrawnY = Y;
        DrawnKind = (short)pointer.PressState;
        Drawn = 1;
        RedrawPending = saved;
    }

    private int BandColor() => (ushort)(colors[1] ^ colors[8]);

    private void DrawBand()
    {
        switch (pointer.RepeatWord)
        {
            case 1:
                surfaces.XorLine(Page, DragStartX, DragStartY, X, Y, BandColor());
                break;
            case 2:
                var (left, right) = DragStartX < X ? (DragStartX, X) : (X, DragStartX);
                var (top, bottom) = DragStartY < Y ? (DragStartY, Y) : (Y, DragStartY);
                GuiOutline.Draw(surfaces, Page, colors, left, top, right, bottom);
                break;
        }
    }

    private void EraseBand()
    {
        switch (pointer.RepeatWord)
        {
            case 1:
                surfaces.XorLine(Page, DragStartX, DragStartY, DrawnX, DrawnY, BandColor());
                break;
            case 2:
                var (left, right) = DragStartX < DrawnMouseX ? (DragStartX, DrawnX) : (DrawnX, DragStartX);
                var (top, bottom) = DragStartY < DrawnMouseY ? (DragStartY, DrawnY) : (DrawnY, DragStartY);
                GuiOutline.Draw(surfaces, Page, colors, left, top, right, bottom);
                break;
        }
    }

    private void CopyOtherPage(short saved)
    {
        var bitmap = Bitmap;
        if (bitmap is null)
        {
            return;
        }
        if (!Measure(bitmap, Frame, DrawnX, DrawnY, out var width, out var height))
        {
            return;
        }
        var work = surfaces.CreateSubSurface(WorkPage, DrawnX, DrawnY, (short)(DrawnX + width), (short)(DrawnY + height));
        var shown = surfaces.CreateSubSurface(ShownPage, DrawnX, DrawnY, (short)(DrawnX + width), (short)(DrawnY + height));
        surfaces.CopyPixels(work, shown);
        if (work >= FirstReleasableHandle)
        {
            surfaces.DeleteSurface(work);
        }
        if (shown >= FirstReleasableHandle)
        {
            surfaces.DeleteSurface(shown);
        }
        RedrawPending = saved;
    }
}
